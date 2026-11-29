using System.Runtime.InteropServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SpineDots
{
    /// <summary>
    /// Packed 28-byte vertex layout for SpineDots URP batched rendering.
    /// Includes per-vertex OverlayColor (TEXCOORD1) for zero-batch-break hit flash &amp; status tints.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct SpineVertex
    {
        public float3 Position;
        public Color32 Color;
        public float2 UV;
        public Color32 OverlayColor;

        public static readonly VertexAttributeDescriptor[] Layout =
        {
            new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.UNorm8, 4)
        };
    }

    /// <summary>
    /// Burst-compiled Spine 4.3 mesh generator supporting Region, Mesh (unweighted + weighted + deform),
    /// Clipping, DrawOrder, FlipX/FlipY, TintColor, and OverlayColor.
    /// </summary>
    [BurstCompile]
    public static class SpineMeshBuilder
    {
        public static void BuildEntityMesh(
            ref SpineSkeletonBlob blob,
            in SpineAnimationState animState,
            in SpineVisualState visual,
            in float4x4 localToWorld,
            ref UnsafeList<SpineVertex> outVertices,
            ref UnsafeList<uint> outIndices)
        {
            outVertices.Clear();
            outIndices.Clear();

            float sx = visual.CurrentScaleX != 0f ? visual.CurrentScaleX : (visual.FlipX != 0 ? -1f : 1f);
            if (math.abs(sx) < 0.005f) sx = sx >= 0f ? 0.005f : -0.005f;
            float sy = visual.FlipY != 0 ? -1f : 1f;

            var ws = new SpinePoseWorkspace(ref blob, sx, sy, Allocator.Temp);
            var clipper = new SpineClipper(Allocator.Temp);
            var tempVerts = new NativeList<float>(128, Allocator.Temp);
            var tempUvs = new NativeList<float>(128, Allocator.Temp);
            var tempTris = new NativeList<int>(192, Allocator.Temp);

            try
            {
                // 1. Evaluate animation timelines & crossfade mixing
                SpineTimelineEvaluator.ApplyAnimationState(ref blob, in animState, ref ws);

                // 2. Solve world bone transforms & IK / Transform constraints
                SpinePoseSolver.UpdateWorldTransform(ref blob, ref ws);

                // 3. Emit deformed & clipped geometry in DrawOrder
                Color32 overlay32 = PackColor32(visual.OverlayColor);
                float4 entityTint = visual.TintColor;
                float zSpacing = visual.ZSpacing;
                int slotCount = ws.DrawOrder.Length;

                for (int orderIdx = 0; orderIdx < slotCount; orderIdx++)
                {
                    int slotIdx = ws.DrawOrder[orderIdx];
                    ref var slotData = ref blob.Slots[slotIdx];
                    if (blob.Bones[slotData.BoneIndex].Active == 0)
                    {
                        clipper.ClipEnd(slotIdx);
                        continue;
                    }

                    var slotPose = ws.Slots[slotIdx];
                    if (slotPose.Color.w <= 0f || slotPose.AttachmentIndex < 0)
                    {
                        clipper.ClipEnd(slotIdx);
                        continue;
                    }

                    ref var att = ref blob.Attachments[slotPose.AttachmentIndex];

                    if (att.Type == SpineAttachmentType.Clipping)
                    {
                        ComputeVertexAttachmentWorld(ref blob, ref att, slotData.BoneIndex, in slotPose, in ws, ref tempVerts);
                        clipper.ClipStart(ref att, in tempVerts);
                        continue;
                    }

                    if (att.Type != SpineAttachmentType.Region && att.Type != SpineAttachmentType.Mesh)
                    {
                        clipper.ClipEnd(slotIdx);
                        continue;
                    }

                    tempVerts.Clear();
                    tempUvs.Clear();
                    tempTris.Clear();

                    if (att.Type == SpineAttachmentType.Region)
                    {
                        ComputeRegionWorld(ref blob, ref att, slotData.BoneIndex, in ws, ref tempVerts, ref tempUvs, ref tempTris);
                    }
                    else // Mesh
                    {
                        ComputeVertexAttachmentWorld(ref blob, ref att, slotData.BoneIndex, in slotPose, in ws, ref tempVerts);
                        int uvCount = att.WorldVerticesLength;
                        tempUvs.Resize(uvCount, NativeArrayOptions.UninitializedMemory);
                        for (int k = 0; k < uvCount; k++)
                            tempUvs[k] = blob.AttachmentFloats[att.UvsStart + k];

                        int triCount = att.TrianglesCount;
                        tempTris.Resize(triCount, NativeArrayOptions.UninitializedMemory);
                        for (int k = 0; k < triCount; k++)
                            tempTris[k] = blob.AttachmentInts[att.TrianglesStart + k];
                    }

                    bool usedClipper = clipper.IsClipping != 0
                                       && clipper.ClipTriangles(in tempVerts, in tempTris, in tempUvs);

                    ref var srcVerts = ref (usedClipper ? ref clipper.ClippedVertices : ref tempVerts);
                    ref var srcUvs = ref (usedClipper ? ref clipper.ClippedUVs : ref tempUvs);
                    ref var srcTris = ref (usedClipper ? ref clipper.ClippedTriangles : ref tempTris);

                    int vertCount = srcVerts.Length >> 1;
                    int idxCount = srcTris.Length;

                    if (vertCount > 0 && idxCount > 0)
                    {
                        float4 combinedColor = entityTint * slotPose.Color * att.Color;
                        Color32 vertColor = PackColor32(combinedColor);
                        float localZ = orderIdx * zSpacing;
                        uint baseVert = (uint)outVertices.Length;

                        int oldVertLen = outVertices.Length;
                        outVertices.Resize(oldVertLen + vertCount);
                        for (int v = 0; v < vertCount; v++)
                        {
                            int v2 = v << 1;
                            float3 localPos = new float3(srcVerts[v2], srcVerts[v2 + 1], localZ);
                            float3 worldPos = math.transform(localToWorld, localPos);
                            outVertices[oldVertLen + v] = new SpineVertex
                            {
                                Position = worldPos,
                                Color = vertColor,
                                UV = new float2(srcUvs[v2], srcUvs[v2 + 1]),
                                OverlayColor = overlay32
                            };
                        }

                        int oldIdxLen = outIndices.Length;
                        outIndices.Resize(oldIdxLen + idxCount);
                        for (int k = 0; k < idxCount; k++)
                        {
                            outIndices[oldIdxLen + k] = baseVert + (uint)srcTris[k];
                        }
                    }

                    clipper.ClipEnd(slotIdx);
                }

                clipper.ClipEnd();
            }
            finally
            {
                tempVerts.Dispose();
                tempUvs.Dispose();
                tempTris.Dispose();
                clipper.Dispose();
                ws.Dispose();
            }
        }

        private static void ComputeRegionWorld(
            ref SpineSkeletonBlob blob,
            ref SpineAttachmentData att,
            int boneIdx,
            in SpinePoseWorkspace ws,
            ref NativeList<float> outVerts,
            ref NativeList<float> outUvs,
            ref NativeList<int> outTris)
        {
            var bone = ws.Bones[boneIdx];
            float bwx = bone.WorldX, bwy = bone.WorldY;
            float a = bone.A, b = bone.B, c = bone.C, d = bone.D;

            outVerts.Resize(8, NativeArrayOptions.UninitializedMemory);
            outUvs.Resize(8, NativeArrayOptions.UninitializedMemory);

            int vStart = att.VerticesStart;
            int uStart = att.UvsStart;
            for (int i = 0; i < 8; i += 2)
            {
                float ox = blob.AttachmentFloats[vStart + i];
                float oy = blob.AttachmentFloats[vStart + i + 1];
                outVerts[i] = ox * a + oy * b + bwx;
                outVerts[i + 1] = ox * c + oy * d + bwy;
                outUvs[i] = blob.AttachmentFloats[uStart + i];
                outUvs[i + 1] = blob.AttachmentFloats[uStart + i + 1];
            }

            outTris.Resize(6, NativeArrayOptions.UninitializedMemory);
            outTris[0] = 0;
            outTris[1] = 1;
            outTris[2] = 2;
            outTris[3] = 2;
            outTris[4] = 3;
            outTris[5] = 0;
        }

        private static void ComputeVertexAttachmentWorld(
            ref SpineSkeletonBlob blob,
            ref SpineAttachmentData att,
            int slotBoneIdx,
            in SlotRuntimePose slotPose,
            in SpinePoseWorkspace ws,
            ref NativeList<float> outVerts)
        {
            int count = att.WorldVerticesLength;
            outVerts.Resize(count, NativeArrayOptions.UninitializedMemory);

            bool hasDeform = slotPose.DeformOffset >= 0 && slotPose.DeformLength > 0;

            if (att.IsWeighted == 0)
            {
                var bone = ws.Bones[slotBoneIdx];
                float x = bone.WorldX, y = bone.WorldY;
                float a = bone.A, b = bone.B, c = bone.C, d = bone.D;

                if (hasDeform)
                {
                    int defStart = slotPose.DeformOffset;
                    for (int i = 0; i < count; i += 2)
                    {
                        float vx = ws.DeformFloats[defStart + i];
                        float vy = ws.DeformFloats[defStart + i + 1];
                        outVerts[i] = vx * a + vy * b + x;
                        outVerts[i + 1] = vx * c + vy * d + y;
                    }
                }
                else
                {
                    int vStart = att.VerticesStart;
                    for (int i = 0; i < count; i += 2)
                    {
                        float vx = blob.AttachmentFloats[vStart + i];
                        float vy = blob.AttachmentFloats[vStart + i + 1];
                        outVerts[i] = vx * a + vy * b + x;
                        outVerts[i + 1] = vx * c + vy * d + y;
                    }
                }
                return;
            }

            // Weighted mesh/clipping skinning
            int vIdx = att.BonesStart;
            int bIdx = att.VerticesStart;

            if (!hasDeform)
            {
                for (int w = 0; w < count; w += 2)
                {
                    float wx = 0f, wy = 0f;
                    int n = blob.AttachmentInts[vIdx++];
                    int end = vIdx + n;
                    for (; vIdx < end; vIdx++, bIdx += 3)
                    {
                        var bone = ws.Bones[blob.AttachmentInts[vIdx]];
                        float vx = blob.AttachmentFloats[bIdx];
                        float vy = blob.AttachmentFloats[bIdx + 1];
                        float weight = blob.AttachmentFloats[bIdx + 2];
                        wx += (vx * bone.A + vy * bone.B + bone.WorldX) * weight;
                        wy += (vx * bone.C + vy * bone.D + bone.WorldY) * weight;
                    }
                    outVerts[w] = wx;
                    outVerts[w + 1] = wy;
                }
            }
            else
            {
                int fIdx = slotPose.DeformOffset;
                for (int w = 0; w < count; w += 2)
                {
                    float wx = 0f, wy = 0f;
                    int n = blob.AttachmentInts[vIdx++];
                    int end = vIdx + n;
                    for (; vIdx < end; vIdx++, bIdx += 3, fIdx += 2)
                    {
                        var bone = ws.Bones[blob.AttachmentInts[vIdx]];
                        float vx = blob.AttachmentFloats[bIdx] + ws.DeformFloats[fIdx];
                        float vy = blob.AttachmentFloats[bIdx + 1] + ws.DeformFloats[fIdx + 1];
                        float weight = blob.AttachmentFloats[bIdx + 2];
                        wx += (vx * bone.A + vy * bone.B + bone.WorldX) * weight;
                        wy += (vx * bone.C + vy * bone.D + bone.WorldY) * weight;
                    }
                    outVerts[w] = wx;
                    outVerts[w + 1] = wy;
                }
            }
        }

        private static Color32 PackColor32(float4 c)
        {
            float4 s = math.saturate(c) * 255f;
            return new Color32((byte)s.x, (byte)s.y, (byte)s.z, (byte)s.w);
        }
    }
}
