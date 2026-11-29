using System;
using System.Collections.Generic;
using System.Reflection;
using Spine;
using Spine.Unity;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace SpineDots
{
    /// <summary>
    /// Converts an official Spine 4.3 SkeletonDataAsset into an immutable, unmanaged
    /// BlobAssetReference&lt;SpineSkeletonBlob&gt; for Burst/DOTS runtime execution.
    /// </summary>
    public static class SpineBlobBuilder
    {
        private static readonly FieldInfo s_CurveTimelineCurvesField =
            typeof(CurveTimeline).GetField("curves", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly Dictionary<int, BlobAssetReference<SpineSkeletonBlob>> s_RuntimeCache =
            new Dictionary<int, BlobAssetReference<SpineSkeletonBlob>>();

        static SpineBlobBuilder()
        {
            Application.quitting += DisposeRuntimeCache;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += DisposeRuntimeCache;
#endif
        }

#if UNITY_EDITOR
        private static void OnPlayModeStateChanged(UnityEditor.PlayModeStateChange state)
        {
            if (state == UnityEditor.PlayModeStateChange.EnteredEditMode)
            {
                DisposeRuntimeCache();
                SpineMaterialRegistry.Clear();
            }
        }
#endif

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            DisposeRuntimeCache();
        }

        public static void DisposeRuntimeCache()
        {
            foreach (var kvp in s_RuntimeCache)
            {
                if (kvp.Value.IsCreated)
                    kvp.Value.Dispose();
            }
            s_RuntimeCache.Clear();
        }

        /// <summary>
        /// Gets or builds a cached runtime BlobAssetReference for the given SkeletonDataAsset.
        /// Use this for runtime spawning (non-Baker).
        /// </summary>
        public static BlobAssetReference<SpineSkeletonBlob> GetOrBuildRuntime(SkeletonDataAsset asset, out Material primaryMaterial)
        {
            primaryMaterial = GetPrimaryMaterial(asset);
            if (asset == null)
                return BlobAssetReference<SpineSkeletonBlob>.Null;

            int key = asset.GetInstanceID();
            if (s_RuntimeCache.TryGetValue(key, out var cached) && cached.IsCreated)
                return cached;

            var blob = Build(asset, Allocator.Persistent);
            if (blob.IsCreated)
                s_RuntimeCache[key] = blob;
            return blob;
        }

        public static Material GetPrimaryMaterial(SkeletonDataAsset asset)
        {
            if (asset == null || asset.atlasAssets == null)
                return null;
            for (int i = 0; i < asset.atlasAssets.Length; i++)
            {
                var atlas = asset.atlasAssets[i];
                if (atlas != null && atlas.PrimaryMaterial != null)
                    return atlas.PrimaryMaterial;
            }
            return null;
        }

        public static BlobAssetReference<SpineSkeletonBlob> Build(SkeletonDataAsset asset, Allocator allocator)
        {
            if (asset == null)
                return BlobAssetReference<SpineSkeletonBlob>.Null;

            SkeletonData data = asset.GetSkeletonData(true);
            if (data == null)
            {
                Debug.LogError($"[SpineDots] Failed to load SkeletonData from {asset.name}");
                return BlobAssetReference<SpineSkeletonBlob>.Null;
            }

            AnimationStateData stateData = asset.GetAnimationStateData();
            return BuildFromSkeletonData(data, stateData, asset.scale, allocator);
        }

        public static BlobAssetReference<SpineSkeletonBlob> BuildFromSkeletonData(
            SkeletonData data,
            AnimationStateData stateData,
            float defaultScale,
            Allocator allocator)
        {
            using var builder = new BlobBuilder(Allocator.Temp);
            ref var root = ref builder.ConstructRoot<SpineSkeletonBlob>();
            root.DefaultScale = defaultScale > 0f ? defaultScale : 0.01f;
            root.DefaultMix = stateData != null ? stateData.DefaultMix : 0.2f;

            // 1. Bones + Children list
            int boneCount = data.Bones.Count;
            var childrenLists = new List<int>[boneCount];
            for (int i = 0; i < boneCount; i++)
                childrenLists[i] = new List<int>(4);

            for (int i = 0; i < boneCount; i++)
            {
                BoneData bd = data.Bones.Items[i];
                if (bd.Parent != null)
                    childrenLists[bd.Parent.Index].Add(i);
            }

            var flatChildren = new List<int>(boneCount);
            var bonesArray = builder.Allocate(ref root.Bones, boneCount);
            var bonesTemp = new SpineBoneData[boneCount];
            for (int i = 0; i < boneCount; i++)
            {
                BoneData bd = data.Bones.Items[i];
                BonePose sp = bd.GetSetupPose();
                int cStart = flatChildren.Count;
                flatChildren.AddRange(childrenLists[i]);

                var bData = new SpineBoneData
                {
                    ParentIndex = bd.Parent != null ? bd.Parent.Index : -1,
                    Length = bd.Length,
                    X = sp.X,
                    Y = sp.Y,
                    Rotation = sp.Rotation,
                    ScaleX = sp.ScaleX,
                    ScaleY = sp.ScaleY,
                    ShearX = sp.ShearX,
                    ShearY = sp.ShearY,
                    Inherit = (SpineInheritMode)sp.Inherit,
                    Active = (byte)(bd.SkinRequired ? 0 : 1),
                    ChildrenStart = cStart,
                    ChildrenCount = childrenLists[i].Count
                };
                bonesArray[i] = bData;
                bonesTemp[i] = bData;
            }

            // Mark skin bones active if default skin has them
            Skin defaultSkin = data.DefaultSkin;
            if (defaultSkin != null)
            {
                foreach (BoneData skinBone in defaultSkin.Bones)
                {
                    int idx = skinBone.Index;
                    while (idx >= 0)
                    {
                        bonesArray[idx].Active = 1;
                        bonesTemp[idx].Active = 1;
                        idx = bonesTemp[idx].ParentIndex;
                    }
                }
            }

            var boneChildrenBlob = builder.Allocate(ref root.BoneChildren, flatChildren.Count);
            for (int i = 0; i < flatChildren.Count; i++)
                boneChildrenBlob[i] = flatChildren[i];

            // 2. Attachments (collect from default skin + all skins as fallback)
            var attachmentsList = new List<SpineAttachmentData>(256);
            var attachmentFloats = new List<float>(4096);
            var attachmentInts = new List<int>(4096);
            // Map (slotIndex, placeholderName) -> attachmentIndex in blob
            var slotNameToAttachment = new Dictionary<(int, string), int>(256);
            // Map Attachment object reference -> attachmentIndex in blob
            var attachmentObjToIndex = new Dictionary<Attachment, int>(256);

            bool hasClipping = false;
            int maxVertsEstimate = 0;
            int maxIndicesEstimate = 0;

            void RegisterSkinAttachments(Skin skin)
            {
                if (skin == null) return;
                foreach (Skin.SkinEntry entry in skin.Attachments)
                {
                    var key = (entry.SlotIndex, entry.Placeholder);
                    if (slotNameToAttachment.ContainsKey(key))
                        continue;

                    Attachment att = entry.Attachment;
                    if (att == null) continue;

                    int attIdx = attachmentsList.Count;
                    var attData = new SpineAttachmentData
                    {
                        Type = SpineAttachmentType.None,
                        SlotIndex = entry.SlotIndex,
                        NameHash = SpineHash.Compute(entry.Placeholder),
                        Color = new float4(1f, 1f, 1f, 1f),
                        EndSlotIndex = -1
                    };

                    if (att is RegionAttachment region)
                    {
                        attData.Type = SpineAttachmentType.Region;
                        Color c = region.GetColor();
                        attData.Color = new float4(c.r, c.g, c.b, c.a);
                        attData.WorldVerticesLength = 8;

                        float[] offsets = region.Sequence.GetOffsets(0);
                        float[] uvs = region.Sequence.GetUVs(0);

                        attData.VerticesStart = attachmentFloats.Count;
                        attData.VerticesCount = 8;
                        // Store in RegionAttachment.ComputeWorldVertices order: BR, BL, UL, UR
                        attachmentFloats.Add(offsets[RegionAttachment.BRX]);
                        attachmentFloats.Add(offsets[RegionAttachment.BRY]);
                        attachmentFloats.Add(offsets[RegionAttachment.BLX]);
                        attachmentFloats.Add(offsets[RegionAttachment.BLY]);
                        attachmentFloats.Add(offsets[RegionAttachment.ULX]);
                        attachmentFloats.Add(offsets[RegionAttachment.ULY]);
                        attachmentFloats.Add(offsets[RegionAttachment.URX]);
                        attachmentFloats.Add(offsets[RegionAttachment.URY]);

                        attData.UvsStart = attachmentFloats.Count;
                        // Match Spine-Unity MeshGenerator UVs order for RegionAttachment
                        // MeshGenerator uses uvs directly indexed 0..7 matching vertex 0..3:
                        // Note: RegionAttachment.ComputeUVs populates [BLX=0,BLY=1,ULX=2,ULY=3,URX=4,URY=5,BRX=6,BRY=7]
                        // and MeshGenerator reads uvs[0..7] directly while ComputeWorldVertices writes BR,BL,UL,UR.
                        for (int k = 0; k < 8; k++)
                            attachmentFloats.Add(uvs[k]);

                        maxVertsEstimate += 4;
                        maxIndicesEstimate += 6;
                    }
                    else if (att is MeshAttachment mesh)
                    {
                        attData.Type = SpineAttachmentType.Mesh;
                        Color c = mesh.GetColor();
                        attData.Color = new float4(c.r, c.g, c.b, c.a);
                        attData.WorldVerticesLength = mesh.WorldVerticesLength;
                        attData.IsWeighted = (byte)(mesh.Bones != null ? 1 : 0);

                        attData.VerticesStart = attachmentFloats.Count;
                        attData.VerticesCount = mesh.Vertices.Length;
                        attachmentFloats.AddRange(mesh.Vertices);

                        if (mesh.Bones != null)
                        {
                            attData.BonesStart = attachmentInts.Count;
                            attData.BonesCount = mesh.Bones.Length;
                            attachmentInts.AddRange(mesh.Bones);
                        }

                        float[] uvs = mesh.Sequence.GetUVs(0);
                        attData.UvsStart = attachmentFloats.Count;
                        attachmentFloats.AddRange(uvs);

                        attData.TrianglesStart = attachmentInts.Count;
                        attData.TrianglesCount = mesh.Triangles.Length;
                        attachmentInts.AddRange(mesh.Triangles);

                        maxVertsEstimate += mesh.WorldVerticesLength >> 1;
                        maxIndicesEstimate += mesh.Triangles.Length;
                    }
                    else if (att is ClippingAttachment clip)
                    {
                        hasClipping = true;
                        attData.Type = SpineAttachmentType.Clipping;
                        attData.WorldVerticesLength = clip.WorldVerticesLength;
                        attData.IsWeighted = (byte)(clip.Bones != null ? 1 : 0);
                        attData.EndSlotIndex = clip.EndSlot != null ? clip.EndSlot.Index : -1;
                        attData.Convex = (byte)(clip.Convex ? 1 : 0);
                        attData.Inverse = (byte)(clip.Inverse ? 1 : 0);

                        attData.VerticesStart = attachmentFloats.Count;
                        attData.VerticesCount = clip.Vertices.Length;
                        attachmentFloats.AddRange(clip.Vertices);

                        if (clip.Bones != null)
                        {
                            attData.BonesStart = attachmentInts.Count;
                            attData.BonesCount = clip.Bones.Length;
                            attachmentInts.AddRange(clip.Bones);
                        }
                    }

                    attachmentsList.Add(attData);
                    slotNameToAttachment[key] = attIdx;
                    attachmentObjToIndex[att] = attIdx;
                }
            }

            RegisterSkinAttachments(defaultSkin);
            foreach (Skin s in data.Skins)
            {
                if (s != defaultSkin)
                    RegisterSkinAttachments(s);
            }

            root.HasClipping = (byte)(hasClipping ? 1 : 0);
            root.MaxVerticesEstimate = math.max(maxVertsEstimate, 64);
            root.MaxIndicesEstimate = math.max(maxIndicesEstimate, 96);

            var attBlob = builder.Allocate(ref root.Attachments, attachmentsList.Count);
            for (int i = 0; i < attachmentsList.Count; i++) attBlob[i] = attachmentsList[i];

            var attFloatsBlob = builder.Allocate(ref root.AttachmentFloats, attachmentFloats.Count);
            for (int i = 0; i < attachmentFloats.Count; i++) attFloatsBlob[i] = attachmentFloats[i];

            var attIntsBlob = builder.Allocate(ref root.AttachmentInts, attachmentInts.Count);
            for (int i = 0; i < attachmentInts.Count; i++) attIntsBlob[i] = attachmentInts[i];

            // 3. Slots
            int slotCount = data.Slots.Count;
            var slotsBlob = builder.Allocate(ref root.Slots, slotCount);
            for (int i = 0; i < slotCount; i++)
            {
                SlotData sd = data.Slots.Items[i];
                Color c = sd.GetSetupPose().GetColor();
                int defAttIdx = -1;
                if (!string.IsNullOrEmpty(sd.AttachmentName))
                    slotNameToAttachment.TryGetValue((i, sd.AttachmentName), out defAttIdx);

                slotsBlob[i] = new SpineSlotData
                {
                    BoneIndex = sd.BoneData.Index,
                    Color = new float4(c.r, c.g, c.b, c.a),
                    DefaultAttachmentIndex = defAttIdx,
                    BlendMode = (SpineBlendMode)sd.BlendMode
                };
            }

            // 4. Constraints (IK & Transform) + Map from SkeletonData.Constraints index -> typed index
            var ikList = new List<SpineIkConstraintData>();
            var tfList = new List<SpineTransformConstraintData>();
            var tfBonesFlat = new List<int>();
            var tfFromPropsFlat = new List<SpineTransformFromProp>();
            var tfToPropsFlat = new List<SpineTransformToProp>();

            // Map SkeletonData.Constraints[i] -> (SpineUpdateOpType, typedIndex)
            int totalConstraints = data.Constraints.Count;
            var constraintMap = new (SpineUpdateOpType type, int index)[totalConstraints];
            for (int i = 0; i < totalConstraints; i++)
            {
                IConstraintData cData = data.Constraints.Items[i];
                if (cData is IkConstraintData ik)
                {
                    int ikIdx = ikList.Count;
                    constraintMap[i] = (SpineUpdateOpType.IkConstraint, ikIdx);
                    IkConstraintPose sp = ik.GetSetupPose();
                    bool active = !ik.SkinRequired || (defaultSkin != null && defaultSkin.Constraints.Contains(ik));
                    ikList.Add(new SpineIkConstraintData
                    {
                        Bone0Index = ik.Bones.Items[0].Index,
                        Bone1Index = ik.Bones.Count > 1 ? ik.Bones.Items[1].Index : -1,
                        TargetBoneIndex = ik.Target.Index,
                        ScaleYMode = (SpineScaleYMode)ik.ScaleY,
                        SetupMix = sp.Mix,
                        SetupSoftness = sp.Softness,
                        SetupBendDirection = (sbyte)sp.BendDirection,
                        SetupCompress = (byte)(sp.Compress ? 1 : 0),
                        SetupStretch = (byte)(sp.Stretch ? 1 : 0),
                        Active = (byte)(active ? 1 : 0)
                    });
                }
                else if (cData is TransformConstraintData tf)
                {
                    int tfIdx = tfList.Count;
                    constraintMap[i] = (SpineUpdateOpType.TransformConstraint, tfIdx);
                    TransformConstraintPose sp = tf.GetSetupPose();
                    bool active = !tf.SkinRequired || (defaultSkin != null && defaultSkin.Constraints.Contains(tf));

                    int bStart = tfBonesFlat.Count;
                    for (int b = 0; b < tf.Bones.Count; b++)
                        tfBonesFlat.Add(tf.Bones.Items[b].Index);

                    int fpStart = tfFromPropsFlat.Count;
                    for (int f = 0; f < tf.Properties.Count; f++)
                    {
                        var fp = tf.Properties.Items[f];
                        int tpStart = tfToPropsFlat.Count;
                        for (int t = 0; t < fp.to.Count; t++)
                        {
                            var tp = fp.to.Items[t];
                            tfToPropsFlat.Add(new SpineTransformToProp
                            {
                                PropType = GetToPropType(tp),
                                Offset = tp.offset,
                                Max = tp.max,
                                Scale = tp.scale
                            });
                        }
                        tfFromPropsFlat.Add(new SpineTransformFromProp
                        {
                            PropType = GetFromPropType(fp),
                            Offset = fp.offset,
                            ToStart = tpStart,
                            ToCount = fp.to.Count
                        });
                    }

                    tfList.Add(new SpineTransformConstraintData
                    {
                        SourceBoneIndex = tf.Source.Index,
                        BonesStart = bStart,
                        BonesCount = tf.Bones.Count,
                        OffsetRotation = tf.OffsetRotation,
                        OffsetX = tf.OffsetX,
                        OffsetY = tf.OffsetY,
                        OffsetScaleX = tf.OffsetScaleX,
                        OffsetScaleY = tf.OffsetScaleY,
                        OffsetShearY = tf.OffsetShearY,
                        LocalSource = (byte)(tf.LocalSource ? 1 : 0),
                        LocalTarget = (byte)(tf.LocalTarget ? 1 : 0),
                        Additive = (byte)(tf.Additive ? 1 : 0),
                        Clamp = (byte)(tf.Clamp ? 1 : 0),
                        Active = (byte)(active ? 1 : 0),
                        SetupMixRotate = sp.MixRotate,
                        SetupMixX = sp.MixX,
                        SetupMixY = sp.MixY,
                        SetupMixScaleX = sp.MixScaleX,
                        SetupMixScaleY = sp.MixScaleY,
                        SetupMixShearY = sp.MixShearY,
                        FromPropsStart = fpStart,
                        FromPropsCount = tf.Properties.Count
                    });
                }
                else
                {
                    constraintMap[i] = (SpineUpdateOpType.Bone, -1);
                }
            }

            var ikBlob = builder.Allocate(ref root.IkConstraints, ikList.Count);
            for (int i = 0; i < ikList.Count; i++) ikBlob[i] = ikList[i];

            var tfBlob = builder.Allocate(ref root.TransformConstraints, tfList.Count);
            for (int i = 0; i < tfList.Count; i++) tfBlob[i] = tfList[i];

            var tfBonesBlob = builder.Allocate(ref root.TransformConstraintBones, tfBonesFlat.Count);
            for (int i = 0; i < tfBonesFlat.Count; i++) tfBonesBlob[i] = tfBonesFlat[i];

            var tfFromBlob = builder.Allocate(ref root.TransformFromProps, tfFromPropsFlat.Count);
            for (int i = 0; i < tfFromPropsFlat.Count; i++) tfFromBlob[i] = tfFromPropsFlat[i];

            var tfToBlob = builder.Allocate(ref root.TransformToProps, tfToPropsFlat.Count);
            for (int i = 0; i < tfToPropsFlat.Count; i++) tfToBlob[i] = tfToPropsFlat[i];

            // 5. Build exact UpdateOps topological order matching Spine 4.3 Skeleton.UpdateCache()
            var updateOpsList = BuildUpdateCacheOrder(bonesTemp, boneCount, childrenLists, data.Constraints, constraintMap, ikList, tfList);
            var updateOpsBlob = builder.Allocate(ref root.UpdateOps, updateOpsList.Count);
            for (int i = 0; i < updateOpsList.Count; i++)
                updateOpsBlob[i] = updateOpsList[i];

            // 6. Events
            int eventCount = data.Events.Count;
            var eventObjToIndex = new Dictionary<EventData, int>(eventCount);
            var eventsBlob = builder.Allocate(ref root.Events, eventCount);
            for (int i = 0; i < eventCount; i++)
            {
                EventData ed = data.Events.Items[i];
                eventObjToIndex[ed] = i;
                eventsBlob[i] = new SpineEventData
                {
                    Name = TruncateFixed64(ed.Name),
                    NameHash = SpineHash.Compute(ed.Name),
                    IntValue = ed.SetupPose.Int,
                    FloatValue = ed.SetupPose.Float,
                    StringValue = TruncateFixed64(ed.SetupPose.String)
                };
            }

            // 7. Animations & Timelines
            int animCount = data.Animations.Count;
            var animsBlob = builder.Allocate(ref root.Animations, animCount);
            var timelinesList = new List<SpineTimelineData>(1024);
            var timelineFloats = new List<float>(16384);
            var timelineInts = new List<int>(4096);
            var eventKeysList = new List<SpineEventKeyData>(64);

            for (int a = 0; a < animCount; a++)
            {
                Spine.Animation anim = data.Animations.Items[a];
                int tlStart = timelinesList.Count;
                int eventTlIdx = -1;

                for (int t = 0; t < anim.Timelines.Count; t++)
                {
                    Timeline tl = anim.Timelines.Items[t];
                    if (TryBakeTimeline(tl, slotNameToAttachment, attachmentObjToIndex, eventObjToIndex, constraintMap,
                            slotCount, timelineFloats, timelineInts, eventKeysList, out SpineTimelineData bakedTl))
                    {
                        if (bakedTl.Type == SpineTimelineType.Event)
                            eventTlIdx = timelinesList.Count;
                        timelinesList.Add(bakedTl);
                    }
                }

                animsBlob[a] = new SpineAnimationData
                {
                    Name = TruncateFixed64(anim.Name),
                    NameHash = SpineHash.Compute(anim.Name),
                    Duration = anim.Duration,
                    TimelinesStart = tlStart,
                    TimelinesCount = timelinesList.Count - tlStart,
                    EventTimelineIndex = eventTlIdx
                };
            }

            var tlsBlob = builder.Allocate(ref root.Timelines, timelinesList.Count);
            for (int i = 0; i < timelinesList.Count; i++) tlsBlob[i] = timelinesList[i];

            var tlFloatsBlob = builder.Allocate(ref root.TimelineFloats, timelineFloats.Count);
            for (int i = 0; i < timelineFloats.Count; i++) tlFloatsBlob[i] = timelineFloats[i];

            var tlIntsBlob = builder.Allocate(ref root.TimelineInts, timelineInts.Count);
            for (int i = 0; i < timelineInts.Count; i++) tlIntsBlob[i] = timelineInts[i];

            var eventKeysBlob = builder.Allocate(ref root.EventKeys, eventKeysList.Count);
            for (int i = 0; i < eventKeysList.Count; i++) eventKeysBlob[i] = eventKeysList[i];

            // 8. Mix Table
            var mixEntries = new List<SpineMixEntry>();
            if (stateData != null)
            {
                for (int i = 0; i < animCount; i++)
                {
                    for (int j = 0; j < animCount; j++)
                    {
                        if (i == j) continue;
                        float mix = stateData.GetMix(data.Animations.Items[i], data.Animations.Items[j]);
                        if (math.abs(mix - root.DefaultMix) > 1e-5f)
                        {
                            mixEntries.Add(new SpineMixEntry
                            {
                                FromAnimIndex = i,
                                ToAnimIndex = j,
                                Duration = mix
                            });
                        }
                    }
                }
            }
            var mixBlob = builder.Allocate(ref root.MixTable, mixEntries.Count);
            for (int i = 0; i < mixEntries.Count; i++) mixBlob[i] = mixEntries[i];

            return builder.CreateBlobAssetReference<SpineSkeletonBlob>(allocator);
        }

        private static List<SpineUpdateOp> BuildUpdateCacheOrder(
            SpineBoneData[] bones,
            int boneCount,
            List<int>[] childrenLists,
            ExposedList<IConstraintData> constraints,
            (SpineUpdateOpType type, int index)[] constraintMap,
            List<SpineIkConstraintData> ikList,
            List<SpineTransformConstraintData> tfList)
        {
            var ops = new List<SpineUpdateOp>(boneCount + constraints.Count * 2);
            bool[] sorted = new bool[boneCount];
            for (int i = 0; i < boneCount; i++)
                sorted[i] = bones[i].Active == 0;

            void SortBone(int boneIdx)
            {
                if (sorted[boneIdx] || bones[boneIdx].Active == 0) return;
                int parent = bones[boneIdx].ParentIndex;
                if (parent >= 0) SortBone(parent);
                sorted[boneIdx] = true;
                ops.Add(new SpineUpdateOp { Type = SpineUpdateOpType.Bone, Index = boneIdx });
            }

            void SortReset(List<int> children)
            {
                for (int i = 0; i < children.Count; i++)
                {
                    int child = children[i];
                    if (bones[child].Active != 0)
                    {
                        if (sorted[child]) SortReset(childrenLists[child]);
                        sorted[child] = false;
                    }
                }
            }

            for (int i = 0; i < constraints.Count; i++)
            {
                var (opType, idx) = constraintMap[i];
                if (idx < 0) continue;

                if (opType == SpineUpdateOpType.IkConstraint)
                {
                    var ik = ikList[idx];
                    if (ik.Active == 0 || bones[ik.TargetBoneIndex].Active == 0) continue;
                    SortBone(ik.TargetBoneIndex);
                    int parent = ik.Bone0Index;
                    SortBone(parent);
                    ops.Add(new SpineUpdateOp { Type = SpineUpdateOpType.IkConstraint, Index = idx });
                    sorted[parent] = false;
                    SortReset(childrenLists[parent]);
                }
                else if (opType == SpineUpdateOpType.TransformConstraint)
                {
                    var tf = tfList[idx];
                    if (tf.Active == 0 || bones[tf.SourceBoneIndex].Active == 0) continue;
                    var tfData = (TransformConstraintData)constraints.Items[i];
                    if (!tfData.LocalSource) SortBone(tf.SourceBoneIndex);
                    bool worldTarget = !tfData.LocalTarget;
                    if (worldTarget)
                    {
                        for (int b = 0; b < tfData.Bones.Count; b++)
                            SortBone(tfData.Bones.Items[b].Index);
                    }
                    ops.Add(new SpineUpdateOp { Type = SpineUpdateOpType.TransformConstraint, Index = idx });
                    for (int b = 0; b < tfData.Bones.Count; b++)
                        SortReset(childrenLists[tfData.Bones.Items[b].Index]);
                    for (int b = 0; b < tfData.Bones.Count; b++)
                        sorted[tfData.Bones.Items[b].Index] = worldTarget;
                }
            }

            for (int i = 0; i < boneCount; i++)
                SortBone(i);

            return ops;
        }

        private static bool TryBakeTimeline(
            Timeline tl,
            Dictionary<(int, string), int> slotNameToAttachment,
            Dictionary<Attachment, int> attachmentObjToIndex,
            Dictionary<EventData, int> eventObjToIndex,
            (SpineUpdateOpType type, int index)[] constraintMap,
            int slotCount,
            List<float> timelineFloats,
            List<int> timelineInts,
            List<SpineEventKeyData> eventKeysList,
            out SpineTimelineData result)
        {
            result = default;

            void CopyCurveFrames(ref SpineTimelineData dst, CurveTimeline ctl)
            {
                dst.FrameCount = ctl.FrameCount;
                dst.FrameEntries = ctl.FrameEntries;
                dst.FramesStart = timelineFloats.Count;
                timelineFloats.AddRange(ctl.Frames);

                float[] curves = s_CurveTimelineCurvesField != null ? (float[])s_CurveTimelineCurvesField.GetValue(ctl) : null;
                if (curves != null && curves.Length > 0)
                {
                    dst.CurvesStart = timelineFloats.Count;
                    dst.CurvesCount = curves.Length;
                    timelineFloats.AddRange(curves);
                }
            }

            switch (tl)
            {
                case RotateTimeline t:
                    result.Type = SpineTimelineType.Rotate;
                    result.TargetIndex = t.BoneIndex;
                    CopyCurveFrames(ref result, t);
                    return true;
                case TranslateTimeline t:
                    result.Type = SpineTimelineType.Translate;
                    result.TargetIndex = t.BoneIndex;
                    CopyCurveFrames(ref result, t);
                    return true;
                case TranslateXTimeline t:
                    result.Type = SpineTimelineType.TranslateX;
                    result.TargetIndex = t.BoneIndex;
                    CopyCurveFrames(ref result, t);
                    return true;
                case TranslateYTimeline t:
                    result.Type = SpineTimelineType.TranslateY;
                    result.TargetIndex = t.BoneIndex;
                    CopyCurveFrames(ref result, t);
                    return true;
                case ScaleTimeline t:
                    result.Type = SpineTimelineType.Scale;
                    result.TargetIndex = t.BoneIndex;
                    CopyCurveFrames(ref result, t);
                    return true;
                case ScaleXTimeline t:
                    result.Type = SpineTimelineType.ScaleX;
                    result.TargetIndex = t.BoneIndex;
                    CopyCurveFrames(ref result, t);
                    return true;
                case ScaleYTimeline t:
                    result.Type = SpineTimelineType.ScaleY;
                    result.TargetIndex = t.BoneIndex;
                    CopyCurveFrames(ref result, t);
                    return true;
                case ShearTimeline t:
                    result.Type = SpineTimelineType.Shear;
                    result.TargetIndex = t.BoneIndex;
                    CopyCurveFrames(ref result, t);
                    return true;
                case ShearXTimeline t:
                    result.Type = SpineTimelineType.ShearX;
                    result.TargetIndex = t.BoneIndex;
                    CopyCurveFrames(ref result, t);
                    return true;
                case ShearYTimeline t:
                    result.Type = SpineTimelineType.ShearY;
                    result.TargetIndex = t.BoneIndex;
                    CopyCurveFrames(ref result, t);
                    return true;
                case InheritTimeline t:
                    result.Type = SpineTimelineType.Inherit;
                    result.TargetIndex = t.BoneIndex;
                    result.FrameCount = t.FrameCount;
                    result.FrameEntries = t.FrameEntries;
                    result.FramesStart = timelineFloats.Count;
                    timelineFloats.AddRange(t.Frames);
                    return true;
                case RGBATimeline t:
                    result.Type = SpineTimelineType.RGBA;
                    result.TargetIndex = t.SlotIndex;
                    CopyCurveFrames(ref result, t);
                    return true;
                case RGBTimeline t:
                    result.Type = SpineTimelineType.RGB;
                    result.TargetIndex = t.SlotIndex;
                    CopyCurveFrames(ref result, t);
                    return true;
                case AlphaTimeline t:
                    result.Type = SpineTimelineType.Alpha;
                    result.TargetIndex = t.SlotIndex;
                    CopyCurveFrames(ref result, t);
                    return true;
                case AttachmentTimeline t:
                    result.Type = SpineTimelineType.Attachment;
                    result.TargetIndex = t.SlotIndex;
                    result.FrameCount = t.FrameCount;
                    result.FrameEntries = 1;
                    result.FramesStart = timelineFloats.Count;
                    timelineFloats.AddRange(t.Frames);
                    result.IntDataStart = timelineInts.Count;
                    result.IntDataCount = t.AttachmentNames.Length;
                    for (int i = 0; i < t.AttachmentNames.Length; i++)
                    {
                        string name = t.AttachmentNames[i];
                        if (!string.IsNullOrEmpty(name) && slotNameToAttachment.TryGetValue((t.SlotIndex, name), out int attIdx))
                            timelineInts.Add(attIdx);
                        else
                            timelineInts.Add(-1);
                    }
                    return true;
                case DeformTimeline t:
                    if (t.Attachment == null || !attachmentObjToIndex.TryGetValue(t.Attachment, out int deformAttIdx))
                        return false;
                    result.Type = SpineTimelineType.Deform;
                    result.TargetIndex = t.SlotIndex;
                    result.ExtraIndex = deformAttIdx;
                    CopyCurveFrames(ref result, t);
                    int vertLen = t.Vertices.Length > 0 && t.Vertices[0] != null ? t.Vertices[0].Length : 0;
                    result.DeformVertexCount = vertLen;
                    result.DeformFloatStart = timelineFloats.Count;
                    for (int f = 0; f < t.Vertices.Length; f++)
                        timelineFloats.AddRange(t.Vertices[f]);
                    return true;
                case IkConstraintTimeline t:
                    if (t.ConstraintIndex < 0 || t.ConstraintIndex >= constraintMap.Length) return false;
                    var ikMap = constraintMap[t.ConstraintIndex];
                    if (ikMap.type != SpineUpdateOpType.IkConstraint || ikMap.index < 0) return false;
                    result.Type = SpineTimelineType.IkConstraint;
                    result.TargetIndex = ikMap.index;
                    CopyCurveFrames(ref result, t);
                    return true;
                case TransformConstraintTimeline t:
                    if (t.ConstraintIndex < 0 || t.ConstraintIndex >= constraintMap.Length) return false;
                    var tfMap = constraintMap[t.ConstraintIndex];
                    if (tfMap.type != SpineUpdateOpType.TransformConstraint || tfMap.index < 0) return false;
                    result.Type = SpineTimelineType.TransformConstraint;
                    result.TargetIndex = tfMap.index;
                    CopyCurveFrames(ref result, t);
                    return true;
                case DrawOrderTimeline t:
                    result.Type = SpineTimelineType.DrawOrder;
                    result.ExtraIndex = slotCount;
                    result.FrameCount = t.FrameCount;
                    result.FrameEntries = 1;
                    result.FramesStart = timelineFloats.Count;
                    timelineFloats.AddRange(t.Frames);
                    result.IntDataStart = timelineInts.Count;
                    for (int f = 0; f < t.DrawOrders.Length; f++)
                    {
                        int[] order = t.DrawOrders[f];
                        if (order == null)
                        {
                            for (int s = 0; s < slotCount; s++)
                                timelineInts.Add(s);
                        }
                        else
                        {
                            timelineInts.AddRange(order);
                        }
                    }
                    result.IntDataCount = timelineInts.Count - result.IntDataStart;
                    return true;
                case EventTimeline t:
                    result.Type = SpineTimelineType.Event;
                    result.FrameCount = t.FrameCount;
                    result.FrameEntries = 1;
                    result.FramesStart = timelineFloats.Count;
                    timelineFloats.AddRange(t.Frames);
                    result.IntDataStart = eventKeysList.Count;
                    result.IntDataCount = t.Events.Length;
                    for (int i = 0; i < t.Events.Length; i++)
                    {
                        Spine.Event ev = t.Events[i];
                        int edIdx = eventObjToIndex.TryGetValue(ev.Data, out int found) ? found : -1;
                        eventKeysList.Add(new SpineEventKeyData
                        {
                            Time = ev.Time,
                            EventDataIndex = edIdx,
                            IntValue = ev.Int,
                            FloatValue = ev.Float,
                            StringValue = TruncateFixed64(ev.String)
                        });
                    }
                    return true;
                default:
                    return false;
            }
        }

        private static SpineTransformPropType GetFromPropType(TransformConstraintData.FromProperty p)
        {
            if (p is TransformConstraintData.FromRotate) return SpineTransformPropType.Rotation;
            if (p is TransformConstraintData.FromX) return SpineTransformPropType.X;
            if (p is TransformConstraintData.FromY) return SpineTransformPropType.Y;
            if (p is TransformConstraintData.FromScaleX) return SpineTransformPropType.ScaleX;
            if (p is TransformConstraintData.FromScaleY) return SpineTransformPropType.ScaleY;
            return SpineTransformPropType.ShearY;
        }

        private static SpineTransformPropType GetToPropType(TransformConstraintData.ToProperty p)
        {
            if (p is TransformConstraintData.ToRotate) return SpineTransformPropType.Rotation;
            if (p is TransformConstraintData.ToX) return SpineTransformPropType.X;
            if (p is TransformConstraintData.ToY) return SpineTransformPropType.Y;
            if (p is TransformConstraintData.ToScaleX) return SpineTransformPropType.ScaleX;
            if (p is TransformConstraintData.ToScaleY) return SpineTransformPropType.ScaleY;
            return SpineTransformPropType.ShearY;
        }

        private static FixedString64Bytes TruncateFixed64(string s)
        {
            FixedString64Bytes fs = default;
            if (!string.IsNullOrEmpty(s))
                fs.CopyFromTruncated(s);
            return fs;
        }
    }
}
