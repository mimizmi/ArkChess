using System;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEngine;
using UnityEngine.Rendering;

namespace SpineDots
{
    public struct SpineRenderPerfStats
    {
        public int EntityCount;
        public int Tier1DynamicCount;
        public int Tier2InstancedCount;
        public int CulledCount;
        public int DrawCalls;
        public int Tier2DrawCalls;
        public int PoseCacheSize;
        public int PoseCacheMissesThisFrame;
        public int TotalVertices;
        public int TotalIndices;
        public double GatherMs;
        public double BuildMeshesMs;
        public double PackAndUploadMs;
        public double Tier2InstancingMs;
        public double TotalRenderSystemMs;
    }

    /// <summary>
    /// Dual-Tier DOTS Spine 4.3 Presentation System (PC &amp; Mobile 60 FPS):
    /// - Frustum Culling: skips offscreen entities (simulation &amp; events still run in SpineAnimationSystem).
    /// - Tier 1 (FullDynamic): Parallel Burst bone/constraint/clipping mesh generation + 1 dynamic Mesh per Material.
    /// - Tier 2 (InstancedSharedPose): Quantized 30fps local-space pose Mesh cache + GPU Instancing
    ///   (Graphics.RenderMeshInstanced) with per-instance Transform, smooth FlipX, TintColor, and hit-flash OverlayColor.
    ///   Automatically falls back to Tier 1 during crossfade mixing.
    /// </summary>
    [UpdateInGroup(typeof(PresentationSystemGroup))]
    public partial class SpineRenderBatchSystem : SystemBase
    {
        public static SpineRenderPerfStats LastFrameStats;
        public static bool DisableRendering;
        public static bool EnableFrustumCulling = true;
        public static float Tier2SampleFps = 30f;

        private const int MaxInstancesPerDrawCall = 1023;
        private static readonly int s_InstanceTintId = Shader.PropertyToID("_InstanceTint");
        private static readonly int s_InstanceOverlayId = Shader.PropertyToID("_InstanceOverlay");

        private struct RenderItem : IComparable<RenderItem>
        {
            public BlobAssetReference<SpineSkeletonBlob> Blob;
            public int MaterialId;
            public SpineAnimationState AnimState;
            public SpineVisualState Visual;
            public float4x4 LocalToWorld;
            public float SortKey;

            public int CompareTo(RenderItem other)
            {
                int matCmp = MaterialId.CompareTo(other.MaterialId);
                if (matCmp != 0) return matCmp;
                return SortKey.CompareTo(other.SortKey);
            }
        }

        private struct PoseCacheKey : IEquatable<PoseCacheKey>
        {
            public long BlobPtr;
            public int AnimIndex;
            public int FrameIndex;

            public bool Equals(PoseCacheKey other) =>
                BlobPtr == other.BlobPtr && AnimIndex == other.AnimIndex && FrameIndex == other.FrameIndex;

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = BlobPtr.GetHashCode();
                    h = (h * 397) ^ AnimIndex;
                    h = (h * 397) ^ FrameIndex;
                    return h;
                }
            }
        }

        private struct InstancedItem : IComparable<InstancedItem>
        {
            public BlobAssetReference<SpineSkeletonBlob> Blob;
            public long BlobPtr;
            public int MaterialId;
            public int AnimIndex;
            public int FrameIndex;
            public float EvalTime;
            public float ZSpacing;
            public float4x4 InstanceMatrix;
            public float4 TintColor;
            public float4 OverlayColor;

            public int CompareTo(InstancedItem other)
            {
                int c = MaterialId.CompareTo(other.MaterialId);
                if (c != 0) return c;
                c = BlobPtr.CompareTo(other.BlobPtr);
                if (c != 0) return c;
                c = AnimIndex.CompareTo(other.AnimIndex);
                if (c != 0) return c;
                return FrameIndex.CompareTo(other.FrameIndex);
            }
        }

        private struct EntityMeshSlice
        {
            public UnsafeList<SpineVertex> Vertices;
            public UnsafeList<uint> Indices;
        }

        private struct PackSpan
        {
            public int ItemIndex;
            public int VertexOffset;
            public int IndexOffset;
        }

        private struct MaterialBatch
        {
            public Mesh Mesh;
            public NativeArray<SpineVertex> PackedVertices;
            public NativeArray<uint> PackedIndices;
        }

        private EntityQuery m_Query;
        private NativeList<RenderItem> m_Tier1Items;
        private NativeList<InstancedItem> m_Tier2Items;
        private NativeList<EntityMeshSlice> m_Slices;
        private NativeList<PackSpan> m_PackSpans;
        private readonly Dictionary<int, MaterialBatch> m_Batches = new Dictionary<int, MaterialBatch>();

        // Tier 2 pose mesh cache & instancing scratch buffers (zero GC per frame)
        private readonly Dictionary<PoseCacheKey, Mesh> m_PoseMeshCache = new Dictionary<PoseCacheKey, Mesh>(256);
        private NativeList<SpineVertex> m_SinglePoseVerts;
        private NativeList<uint> m_SinglePoseIndices;
        private readonly Matrix4x4[] m_InstMatrices = new Matrix4x4[MaxInstancesPerDrawCall];
        private readonly Vector4[] m_InstTints = new Vector4[MaxInstancesPerDrawCall];
        private readonly Vector4[] m_InstOverlays = new Vector4[MaxInstancesPerDrawCall];
        private MaterialPropertyBlock m_InstMpb;

        // Frustum planes scratch
        private readonly Plane[] m_FrustumPlanes = new Plane[6];

        protected override void OnCreate()
        {
            m_Query = GetEntityQuery(
                ComponentType.ReadOnly<SpineSkeletonRef>(),
                ComponentType.ReadOnly<SpineAnimationState>(),
                ComponentType.ReadOnly<SpineVisualState>(),
                ComponentType.ReadOnly<LocalToWorld>());

            m_Tier1Items = new NativeList<RenderItem>(128, Allocator.Persistent);
            m_Tier2Items = new NativeList<InstancedItem>(512, Allocator.Persistent);
            m_Slices = new NativeList<EntityMeshSlice>(128, Allocator.Persistent);
            m_PackSpans = new NativeList<PackSpan>(128, Allocator.Persistent);
            m_SinglePoseVerts = new NativeList<SpineVertex>(2048, Allocator.Persistent);
            m_SinglePoseIndices = new NativeList<uint>(4096, Allocator.Persistent);
            m_InstMpb = new MaterialPropertyBlock();
        }

        protected override void OnDestroy()
        {
            CompleteDependency();

            for (int i = 0; i < m_Slices.Length; i++)
            {
                var slice = m_Slices[i];
                if (slice.Vertices.IsCreated) slice.Vertices.Dispose();
                if (slice.Indices.IsCreated) slice.Indices.Dispose();
            }

            if (m_Slices.IsCreated) m_Slices.Dispose();
            if (m_Tier1Items.IsCreated) m_Tier1Items.Dispose();
            if (m_Tier2Items.IsCreated) m_Tier2Items.Dispose();
            if (m_PackSpans.IsCreated) m_PackSpans.Dispose();
            if (m_SinglePoseVerts.IsCreated) m_SinglePoseVerts.Dispose();
            if (m_SinglePoseIndices.IsCreated) m_SinglePoseIndices.Dispose();

            foreach (var kvp in m_Batches)
            {
                var b = kvp.Value;
                if (b.PackedVertices.IsCreated) b.PackedVertices.Dispose();
                if (b.PackedIndices.IsCreated) b.PackedIndices.Dispose();
                DestroyMesh(b.Mesh);
            }
            m_Batches.Clear();

            foreach (var kvp in m_PoseMeshCache)
                DestroyMesh(kvp.Value);
            m_PoseMeshCache.Clear();

            SpineBlobBuilder.DisposeRuntimeCache();
            SpineMaterialRegistry.Clear();
        }

        private static void DestroyMesh(Mesh mesh)
        {
            if (mesh == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(mesh);
            else UnityEngine.Object.DestroyImmediate(mesh);
        }

        protected override unsafe void OnUpdate()
        {
            if (DisableRendering)
            {
                LastFrameStats = default;
                return;
            }

            int entityCount = m_Query.CalculateEntityCount();
            if (entityCount == 0)
            {
                LastFrameStats = default;
                return;
            }

            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            double tickToMs = 1000.0 / System.Diagnostics.Stopwatch.Frequency;

            // Ensure prior jobs (SpineAnimationSystem, TransformSystemGroup) have completed
            Dependency.Complete();

            // Extract camera frustum planes once per frame (zero GC)
            bool useCulling = false;
            float4 p0 = default, p1 = default, p2 = default, p3 = default, p4 = default, p5 = default;
            if (EnableFrustumCulling)
            {
                Camera cam = Camera.main;
                if (cam != null)
                {
                    GeometryUtility.CalculateFrustumPlanes(cam, m_FrustumPlanes);
                    p0 = ToFloat4(m_FrustumPlanes[0]);
                    p1 = ToFloat4(m_FrustumPlanes[1]);
                    p2 = ToFloat4(m_FrustumPlanes[2]);
                    p3 = ToFloat4(m_FrustumPlanes[3]);
                    p4 = ToFloat4(m_FrustumPlanes[4]);
                    p5 = ToFloat4(m_FrustumPlanes[5]);
                    useCulling = true;
                }
            }

            // 1. Gather, Frustum Cull, and Split into Tier 1 (FullDynamic) vs Tier 2 (InstancedSharedPose)
            m_Tier1Items.Clear();
            m_Tier2Items.Clear();

            var skeletonHandle = GetComponentTypeHandle<SpineSkeletonRef>(true);
            var animHandle = GetComponentTypeHandle<SpineAnimationState>(true);
            var visualHandle = GetComponentTypeHandle<SpineVisualState>(true);
            var ltwHandle = GetComponentTypeHandle<LocalToWorld>(true);

            int culledCount = 0;
            float sampleFps = math.max(1f, Tier2SampleFps);

            var chunks = m_Query.ToArchetypeChunkArray(Allocator.Temp);
            for (int c = 0; c < chunks.Length; c++)
            {
                var chunk = chunks[c];
                var skeletons = chunk.GetNativeArray(ref skeletonHandle);
                var anims = chunk.GetNativeArray(ref animHandle);
                var visuals = chunk.GetNativeArray(ref visualHandle);
                var ltws = chunk.GetNativeArray(ref ltwHandle);

                for (int i = 0; i < chunk.Count; i++)
                {
                    var skel = skeletons[i];
                    if (!skel.Blob.IsCreated || skel.MaterialId < 0)
                        continue;

                    var vis = visuals[i];
                    var ltw = ltws[i].Value;

                    // Frustum culling check
                    if (useCulling && vis.CullingRadius > 0f)
                    {
                        float3 pos = ltw.c3.xyz;
                        float negR = -vis.CullingRadius;
                        if (math.dot(p0.xyz, pos) + p0.w < negR ||
                            math.dot(p1.xyz, pos) + p1.w < negR ||
                            math.dot(p2.xyz, pos) + p2.w < negR ||
                            math.dot(p3.xyz, pos) + p3.w < negR ||
                            math.dot(p4.xyz, pos) + p4.w < negR ||
                            math.dot(p5.xyz, pos) + p5.w < negR)
                        {
                            culledCount++;
                            continue;
                        }
                    }

                    var anim = anims[i];
                    bool isMixing = anim.PreviousAnimIndex >= 0 && anim.MixDuration > 0f && anim.MixTime < anim.MixDuration;

                    if (vis.RenderTier == SpineRenderTier.InstancedSharedPose && !isMixing && anim.CurrentAnimIndex >= 0)
                    {
                        ref var blob = ref skel.Blob.Value;
                        if (anim.CurrentAnimIndex < blob.Animations.Length)
                        {
                            float dur = blob.Animations[anim.CurrentAnimIndex].Duration;
                            float evalTime = anim.TrackTime;
                            if (dur > 0f)
                                evalTime = anim.Loop != 0 ? (evalTime % dur) : math.min(evalTime, dur);

                            int frameIdx = (int)math.floor(evalTime * sampleFps);
                            float quantizedTime = frameIdx / sampleFps;

                            // Bake smooth FlipX / FlipY directly into GPU instance matrix
                            float sx = vis.CurrentScaleX != 0f ? vis.CurrentScaleX : (vis.FlipX != 0 ? -1f : 1f);
                            float sy = vis.FlipY != 0 ? -1f : 1f;
                            float4x4 instMtx = ltw;
                            instMtx.c0 *= sx;
                            instMtx.c1 *= sy;

                            m_Tier2Items.Add(new InstancedItem
                            {
                                Blob = skel.Blob,
                                BlobPtr = (long)skel.Blob.GetUnsafePtr(),
                                MaterialId = skel.MaterialId,
                                AnimIndex = anim.CurrentAnimIndex,
                                FrameIndex = frameIdx,
                                EvalTime = quantizedTime,
                                ZSpacing = vis.ZSpacing,
                                InstanceMatrix = instMtx,
                                TintColor = vis.TintColor,
                                OverlayColor = vis.OverlayColor
                            });
                            continue;
                        }
                    }

                    m_Tier1Items.Add(new RenderItem
                    {
                        Blob = skel.Blob,
                        MaterialId = skel.MaterialId,
                        AnimState = anim,
                        Visual = vis,
                        LocalToWorld = ltw,
                        SortKey = vis.SortingOrder != 0f ? vis.SortingOrder : -ltw.c3.z
                    });
                }
            }
            chunks.Dispose();

            long t1 = System.Diagnostics.Stopwatch.GetTimestamp();

            // 2. Process Tier 1 (FullDynamic) in parallel Burst jobs
            int tier1Count = m_Tier1Items.Length;
            int drawCalls = 0;
            int sumVerts = 0;
            int sumIndices = 0;
            long t2 = t1;
            long t3 = t1;

            if (tier1Count > 0)
            {
                var sortJob = new SortRenderItemsJob { Items = m_Tier1Items.AsArray() };
                JobHandle sortHandle = sortJob.Schedule();

                while (m_Slices.Length < tier1Count)
                {
                    m_Slices.Add(new EntityMeshSlice
                    {
                        Vertices = new UnsafeList<SpineVertex>(512, Allocator.Persistent),
                        Indices = new UnsafeList<uint>(1024, Allocator.Persistent)
                    });
                }

                var buildJob = new BuildEntityMeshesJob
                {
                    Items = m_Tier1Items.AsArray(),
                    Slices = m_Slices.AsArray()
                };
                buildJob.Schedule(tier1Count, 1, sortHandle).Complete();

                t2 = System.Diagnostics.Stopwatch.GetTimestamp();

                int batchStart = 0;
                while (batchStart < tier1Count)
                {
                    int matId = m_Tier1Items[batchStart].MaterialId;
                    int batchEnd = batchStart + 1;
                    while (batchEnd < tier1Count && m_Tier1Items[batchEnd].MaterialId == matId)
                        batchEnd++;

                    Material mat = SpineMaterialRegistry.GetMaterial(matId);
                    if (mat != null)
                    {
                        SubmitMaterialBatch(matId, mat, batchStart, batchEnd, out int bv, out int bi);
                        if (bv > 0)
                        {
                            drawCalls++;
                            sumVerts += bv;
                            sumIndices += bi;
                        }
                    }

                    batchStart = batchEnd;
                }
                t3 = System.Diagnostics.Stopwatch.GetTimestamp();
            }

            // 3. Process Tier 2 (InstancedSharedPose) via Quantized Pose Cache + GPU Instancing
            int tier2Count = m_Tier2Items.Length;
            int tier2DrawCalls = 0;
            int cacheMisses = 0;

            if (tier2Count > 0)
            {
                var sortT2 = new SortInstancedItemsJob { Items = m_Tier2Items.AsArray() };
                sortT2.Schedule().Complete();

                int runStart = 0;
                while (runStart < tier2Count)
                {
                    var first = m_Tier2Items[runStart];
                    int runEnd = runStart + 1;
                    while (runEnd < tier2Count)
                    {
                        var cur = m_Tier2Items[runEnd];
                        if (cur.MaterialId != first.MaterialId ||
                            cur.BlobPtr != first.BlobPtr ||
                            cur.AnimIndex != first.AnimIndex ||
                            cur.FrameIndex != first.FrameIndex)
                            break;
                        runEnd++;
                    }

                    Material mat = SpineMaterialRegistry.GetMaterial(first.MaterialId);
                    if (mat != null)
                    {
                        var key = new PoseCacheKey
                        {
                            BlobPtr = first.BlobPtr,
                            AnimIndex = first.AnimIndex,
                            FrameIndex = first.FrameIndex
                        };

                        if (!m_PoseMeshCache.TryGetValue(key, out Mesh poseMesh))
                        {
                            poseMesh = BuildAndCachePoseMesh(first.Blob, first.AnimIndex, first.EvalTime, first.ZSpacing);
                            m_PoseMeshCache[key] = poseMesh;
                            cacheMisses++;
                        }

                        if (poseMesh != null)
                        {
                            int totalInRun = runEnd - runStart;
                            int offset = 0;
                            while (offset < totalInRun)
                            {
                                int chunkLen = math.min(MaxInstancesPerDrawCall, totalInRun - offset);
                                for (int k = 0; k < chunkLen; k++)
                                {
                                    var inst = m_Tier2Items[runStart + offset + k];
                                    m_InstMatrices[k] = inst.InstanceMatrix;
                                    m_InstTints[k] = new Vector4(inst.TintColor.x, inst.TintColor.y, inst.TintColor.z, inst.TintColor.w);
                                    m_InstOverlays[k] = new Vector4(inst.OverlayColor.x, inst.OverlayColor.y, inst.OverlayColor.z, inst.OverlayColor.w);
                                }

                                m_InstMpb.Clear();
                                m_InstMpb.SetVectorArray(s_InstanceTintId, m_InstTints);
                                m_InstMpb.SetVectorArray(s_InstanceOverlayId, m_InstOverlays);

                                var rp = new RenderParams(mat)
                                {
                                    matProps = m_InstMpb,
                                    shadowCastingMode = ShadowCastingMode.Off,
                                    receiveShadows = false,
                                    layer = 0
                                };
                                Graphics.RenderMeshInstanced(rp, poseMesh, 0, m_InstMatrices, chunkLen);
                                tier2DrawCalls++;
                                offset += chunkLen;
                            }
                        }
                    }

                    runStart = runEnd;
                }
            }

            long t4 = System.Diagnostics.Stopwatch.GetTimestamp();

            LastFrameStats = new SpineRenderPerfStats
            {
                EntityCount = tier1Count + tier2Count,
                Tier1DynamicCount = tier1Count,
                Tier2InstancedCount = tier2Count,
                CulledCount = culledCount,
                DrawCalls = drawCalls + tier2DrawCalls,
                Tier2DrawCalls = tier2DrawCalls,
                PoseCacheSize = m_PoseMeshCache.Count,
                PoseCacheMissesThisFrame = cacheMisses,
                TotalVertices = sumVerts,
                TotalIndices = sumIndices,
                GatherMs = (t1 - t0) * tickToMs,
                BuildMeshesMs = (t2 - t1) * tickToMs,
                PackAndUploadMs = (t3 - t2) * tickToMs,
                Tier2InstancingMs = (t4 - t3) * tickToMs,
                TotalRenderSystemMs = (t4 - t0) * tickToMs
            };
        }

        private unsafe Mesh BuildAndCachePoseMesh(
            BlobAssetReference<SpineSkeletonBlob> blob,
            int animIndex,
            float evalTime,
            float zSpacing)
        {
            var animState = SpineAnimationState.CreateDefault(animIndex, false, 1f);
            animState.TrackTime = evalTime;
            animState.LastTrackTime = evalTime;

            var visual = SpineVisualState.Default;
            visual.ZSpacing = zSpacing;

            var job = new BuildSinglePoseMeshJob
            {
                Blob = blob,
                AnimState = animState,
                Visual = visual,
                OutVertices = m_SinglePoseVerts,
                OutIndices = m_SinglePoseIndices
            };
            job.Run();

            int vCount = m_SinglePoseVerts.Length;
            int iCount = m_SinglePoseIndices.Length;
            if (vCount == 0 || iCount == 0)
                return null;

            var mesh = new Mesh { name = $"SpinePose_{animIndex}_{evalTime:F2}" };
            const MeshUpdateFlags flags = MeshUpdateFlags.DontRecalculateBounds
                                        | MeshUpdateFlags.DontValidateIndices
                                        | MeshUpdateFlags.DontNotifyMeshUsers;

            mesh.SetVertexBufferParams(vCount, SpineVertex.Layout);
            mesh.SetVertexBufferData(m_SinglePoseVerts.AsArray(), 0, 0, vCount, 0, flags);
            mesh.SetIndexBufferParams(iCount, IndexFormat.UInt32);
            mesh.SetIndexBufferData(m_SinglePoseIndices.AsArray(), 0, 0, iCount, flags);
            mesh.subMeshCount = 1;
            mesh.SetSubMesh(0, new SubMeshDescriptor(0, iCount, MeshTopology.Triangles), flags);
            mesh.bounds = new Bounds(Vector3.zero, new Vector3(30f, 30f, 5f));
            return mesh;
        }

        private void SubmitMaterialBatch(int matId, Material material, int start, int end, out int outTotalVerts, out int outTotalIndices)
        {
            outTotalVerts = 0;
            outTotalIndices = 0;

            int itemCount = end - start;
            m_PackSpans.Clear();
            if (m_PackSpans.Capacity < itemCount)
                m_PackSpans.Capacity = itemCount;

            int totalVerts = 0;
            int totalIndices = 0;
            for (int i = start; i < end; i++)
            {
                var slice = m_Slices[i];
                int vCount = slice.Vertices.Length;
                int iCount = slice.Indices.Length;
                if (vCount == 0 || iCount == 0)
                    continue;

                m_PackSpans.Add(new PackSpan
                {
                    ItemIndex = i,
                    VertexOffset = totalVerts,
                    IndexOffset = totalIndices
                });
                totalVerts += vCount;
                totalIndices += iCount;
            }

            if (totalVerts == 0 || totalIndices == 0)
                return;

            outTotalVerts = totalVerts;
            outTotalIndices = totalIndices;

            if (!m_Batches.TryGetValue(matId, out MaterialBatch batch))
            {
                batch = new MaterialBatch
                {
                    Mesh = new Mesh { name = $"SpineDotsBatch_{material.name}" }
                };
                batch.Mesh.MarkDynamic();
                m_Batches[matId] = batch;
            }

            if (!batch.PackedVertices.IsCreated || batch.PackedVertices.Length < totalVerts)
            {
                if (batch.PackedVertices.IsCreated) batch.PackedVertices.Dispose();
                batch.PackedVertices = new NativeArray<SpineVertex>(math.ceilpow2(totalVerts), Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            }
            if (!batch.PackedIndices.IsCreated || batch.PackedIndices.Length < totalIndices)
            {
                if (batch.PackedIndices.IsCreated) batch.PackedIndices.Dispose();
                batch.PackedIndices = new NativeArray<uint>(math.ceilpow2(totalIndices), Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            }
            m_Batches[matId] = batch;

            var packJob = new PackBatchJob
            {
                Spans = m_PackSpans.AsArray(),
                Slices = m_Slices.AsArray(),
                DstVertices = batch.PackedVertices,
                DstIndices = batch.PackedIndices
            };
            packJob.Schedule(m_PackSpans.Length, 4).Complete();

            const MeshUpdateFlags flags = MeshUpdateFlags.DontRecalculateBounds
                                        | MeshUpdateFlags.DontValidateIndices
                                        | MeshUpdateFlags.DontNotifyMeshUsers;

            Mesh mesh = batch.Mesh;
            mesh.SetVertexBufferParams(totalVerts, SpineVertex.Layout);
            mesh.SetVertexBufferData(batch.PackedVertices, 0, 0, totalVerts, 0, flags);
            mesh.SetIndexBufferParams(totalIndices, IndexFormat.UInt32);
            mesh.SetIndexBufferData(batch.PackedIndices, 0, 0, totalIndices, flags);
            mesh.subMeshCount = 1;
            mesh.SetSubMesh(0, new SubMeshDescriptor(0, totalIndices, MeshTopology.Triangles), flags);
            mesh.bounds = new Bounds(Vector3.zero, new Vector3(10000f, 10000f, 10000f));

            var rp = new RenderParams(material)
            {
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false,
                layer = 0
            };
            Graphics.RenderMesh(rp, mesh, 0, Matrix4x4.identity);
        }

        private static float4 ToFloat4(Plane p) => new float4(p.normal.x, p.normal.y, p.normal.z, p.distance);

        [BurstCompile]
        private struct SortRenderItemsJob : IJob
        {
            public NativeArray<RenderItem> Items;
            public void Execute() => Items.Sort();
        }

        [BurstCompile]
        private struct SortInstancedItemsJob : IJob
        {
            public NativeArray<InstancedItem> Items;
            public void Execute() => Items.Sort();
        }

        [BurstCompile]
        private unsafe struct BuildSinglePoseMeshJob : IJob
        {
            public BlobAssetReference<SpineSkeletonBlob> Blob;
            public SpineAnimationState AnimState;
            public SpineVisualState Visual;
            public NativeList<SpineVertex> OutVertices;
            public NativeList<uint> OutIndices;

            public void Execute()
            {
                ref var blob = ref Blob.Value;
                SpineMeshBuilder.BuildEntityMesh(
                    ref blob,
                    in AnimState,
                    in Visual,
                    float4x4.identity,
                    ref *OutVertices.GetUnsafeList(),
                    ref *OutIndices.GetUnsafeList());
            }
        }

        [BurstCompile]
        private struct BuildEntityMeshesJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<RenderItem> Items;
            [NativeDisableParallelForRestriction] public NativeArray<EntityMeshSlice> Slices;

            public void Execute(int index)
            {
                var item = Items[index];
                var slice = Slices[index];

                ref var blob = ref item.Blob.Value;
                SpineMeshBuilder.BuildEntityMesh(
                    ref blob,
                    in item.AnimState,
                    in item.Visual,
                    in item.LocalToWorld,
                    ref slice.Vertices,
                    ref slice.Indices);

                Slices[index] = slice;
            }
        }

        [BurstCompile]
        private unsafe struct PackBatchJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<PackSpan> Spans;
            [ReadOnly] public NativeArray<EntityMeshSlice> Slices;
            [NativeDisableParallelForRestriction] public NativeArray<SpineVertex> DstVertices;
            [NativeDisableParallelForRestriction] public NativeArray<uint> DstIndices;

            public void Execute(int spanIdx)
            {
                var span = Spans[spanIdx];
                var slice = Slices[span.ItemIndex];

                int vCount = slice.Vertices.Length;
                int iCount = slice.Indices.Length;

                SpineVertex* dstV = (SpineVertex*)DstVertices.GetUnsafePtr() + span.VertexOffset;
                UnsafeUtility.MemCpy(dstV, slice.Vertices.Ptr, (long)vCount * UnsafeUtility.SizeOf<SpineVertex>());

                uint* dstI = (uint*)DstIndices.GetUnsafePtr() + span.IndexOffset;
                uint* srcI = slice.Indices.Ptr;
                uint baseVert = (uint)span.VertexOffset;
                for (int i = 0; i < iCount; i++)
                    dstI[i] = srcI[i] + baseVert;
            }
        }
    }
}
