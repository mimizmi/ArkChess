using System;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SpineDots
{
    public enum SpineInheritMode : byte
    {
        Normal = 0,
        OnlyTranslation = 1,
        NoRotationOrReflection = 2,
        NoScale = 3,
        NoScaleOrReflection = 4
    }

    public enum SpineBlendMode : byte
    {
        Normal = 0,
        Additive = 1,
        Multiply = 2,
        Screen = 3
    }

    public enum SpineAttachmentType : byte
    {
        None = 0,
        Region = 1,
        Mesh = 2,
        Clipping = 3
    }

    public enum SpineScaleYMode : byte
    {
        None = 0,
        Uniform = 1,
        Volume = 2
    }

    public enum SpineUpdateOpType : byte
    {
        Bone = 0,
        IkConstraint = 1,
        TransformConstraint = 2
    }

    public enum SpineTimelineType : byte
    {
        Rotate = 0,
        Translate = 1,
        TranslateX = 2,
        TranslateY = 3,
        Scale = 4,
        ScaleX = 5,
        ScaleY = 6,
        Shear = 7,
        ShearX = 8,
        ShearY = 9,
        Inherit = 10,
        RGBA = 11,
        RGB = 12,
        Alpha = 13,
        Attachment = 14,
        Deform = 15,
        IkConstraint = 16,
        TransformConstraint = 17,
        DrawOrder = 18,
        Event = 19
    }

    public enum SpineTransformPropType : byte
    {
        Rotation = 0,
        X = 1,
        Y = 2,
        ScaleX = 3,
        ScaleY = 4,
        ShearY = 5
    }

    public struct SpineBoneData
    {
        public int ParentIndex; // -1 for root
        public float Length;
        public float X;
        public float Y;
        public float Rotation;
        public float ScaleX;
        public float ScaleY;
        public float ShearX;
        public float ShearY;
        public SpineInheritMode Inherit;
        public byte Active; // 1 = active (not skinRequired or in default skin)
        public int ChildrenStart;
        public int ChildrenCount;
    }

    public struct SpineSlotData
    {
        public int BoneIndex;
        public float4 Color;
        public int DefaultAttachmentIndex; // -1 if none
        public SpineBlendMode BlendMode;
    }

    public struct SpineAttachmentData
    {
        public SpineAttachmentType Type;
        public int SlotIndex;
        public int NameHash;
        public float4 Color;

        // Shared vertex/mesh/clipping fields
        public byte IsWeighted;
        public int WorldVerticesLength; // number of floats (vertexCount * 2)
        public int VerticesStart;       // index into AttachmentFloats
        public int VerticesCount;
        public int BonesStart;          // index into AttachmentInts (for weighted attachments)
        public int BonesCount;
        public int UvsStart;            // index into AttachmentFloats (length = WorldVerticesLength or 8 for Region)
        public int TrianglesStart;      // index into AttachmentInts (for Mesh)
        public int TrianglesCount;

        // Clipping-specific fields
        public int EndSlotIndex;        // -1 if clips until end of draw order
        public byte Convex;
        public byte Inverse;
    }

    public struct SpineIkConstraintData
    {
        public int Bone0Index;
        public int Bone1Index; // -1 if 1-bone IK
        public int TargetBoneIndex;
        public SpineScaleYMode ScaleYMode;
        public float SetupMix;
        public float SetupSoftness;
        public sbyte SetupBendDirection;
        public byte SetupCompress;
        public byte SetupStretch;
        public byte Active;
    }

    public struct SpineTransformFromProp
    {
        public SpineTransformPropType PropType;
        public float Offset;
        public int ToStart;
        public int ToCount;
    }

    public struct SpineTransformToProp
    {
        public SpineTransformPropType PropType;
        public float Offset;
        public float Max;
        public float Scale;
    }

    public struct SpineTransformConstraintData
    {
        public int SourceBoneIndex;
        public int BonesStart;
        public int BonesCount;

        public float OffsetRotation;
        public float OffsetX;
        public float OffsetY;
        public float OffsetScaleX;
        public float OffsetScaleY;
        public float OffsetShearY;

        public byte LocalSource;
        public byte LocalTarget;
        public byte Additive;
        public byte Clamp;
        public byte Active;

        public float SetupMixRotate;
        public float SetupMixX;
        public float SetupMixY;
        public float SetupMixScaleX;
        public float SetupMixScaleY;
        public float SetupMixShearY;

        public int FromPropsStart;
        public int FromPropsCount;
    }

    public struct SpineUpdateOp
    {
        public SpineUpdateOpType Type;
        public int Index;
    }

    public struct SpineEventData
    {
        public FixedString64Bytes Name;
        public int NameHash;
        public int IntValue;
        public float FloatValue;
        public FixedString64Bytes StringValue;
    }

    public struct SpineEventKeyData
    {
        public float Time;
        public int EventDataIndex;
        public int IntValue;
        public float FloatValue;
        public FixedString64Bytes StringValue;
    }

    public struct SpineTimelineData
    {
        public SpineTimelineType Type;
        public int TargetIndex;     // BoneIndex, SlotIndex, or ConstraintIndex
        public int ExtraIndex;      // AttachmentIndex for Deform; DrawOrder slot count for DrawOrder
        public int FrameCount;
        public int FrameEntries;
        public int FramesStart;     // Index into TimelineFloats
        public int CurvesStart;     // Index into TimelineFloats
        public int CurvesCount;
        public int IntDataStart;    // Index into TimelineInts (Attachment indices, DrawOrder slot indices, EventKey indices)
        public int IntDataCount;
        public int DeformFloatStart; // Index into TimelineFloats for Deform vertices (FrameCount * DeformVertexCount)
        public int DeformVertexCount;
    }

    public struct SpineAnimationData
    {
        public FixedString64Bytes Name;
        public int NameHash;
        public float Duration;
        public int TimelinesStart;
        public int TimelinesCount;
        public int EventTimelineIndex; // -1 if this animation has no EventTimeline (O(1) event lookup)
    }

    public struct SpineMixEntry
    {
        public int FromAnimIndex;
        public int ToAnimIndex;
        public float Duration;
    }

    public struct SpineSkeletonBlob
    {
        public float DefaultScale;
        public float DefaultMix;
        public int MaxVerticesEstimate;
        public int MaxIndicesEstimate;
        public byte HasClipping;

        public BlobArray<SpineBoneData> Bones;
        public BlobArray<int> BoneChildren;
        public BlobArray<SpineSlotData> Slots;
        public BlobArray<SpineAttachmentData> Attachments;
        public BlobArray<float> AttachmentFloats;
        public BlobArray<int> AttachmentInts;

        public BlobArray<SpineIkConstraintData> IkConstraints;
        public BlobArray<SpineTransformConstraintData> TransformConstraints;
        public BlobArray<int> TransformConstraintBones;
        public BlobArray<SpineTransformFromProp> TransformFromProps;
        public BlobArray<SpineTransformToProp> TransformToProps;

        public BlobArray<SpineUpdateOp> UpdateOps;

        public BlobArray<SpineEventData> Events;
        public BlobArray<SpineAnimationData> Animations;
        public BlobArray<SpineTimelineData> Timelines;
        public BlobArray<float> TimelineFloats;
        public BlobArray<int> TimelineInts;
        public BlobArray<SpineEventKeyData> EventKeys;
        public BlobArray<SpineMixEntry> MixTable;

        public int FindAnimationIndex(int nameHash)
        {
            for (int i = 0; i < Animations.Length; i++)
            {
                if (Animations[i].NameHash == nameHash)
                    return i;
            }
            return -1;
        }

        public int FindAnimationIndex(in FixedString64Bytes name)
        {
            return FindAnimationIndex(SpineHash.Compute(name));
        }

        public float GetMixDuration(int fromAnimIndex, int toAnimIndex)
        {
            if (fromAnimIndex < 0 || toAnimIndex < 0 || fromAnimIndex == toAnimIndex)
                return 0f;
            for (int i = 0; i < MixTable.Length; i++)
            {
                ref var entry = ref MixTable[i];
                if (entry.FromAnimIndex == fromAnimIndex && entry.ToAnimIndex == toAnimIndex)
                    return entry.Duration;
            }
            return DefaultMix;
        }
    }

    public static class SpineHash
    {
        public static int Compute(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            unchecked
            {
                uint hash = 2166136261u;
                for (int i = 0; i < s.Length; i++)
                {
                    hash ^= s[i];
                    hash *= 16777619u;
                }
                return (int)hash;
            }
        }

        public static int Compute(in FixedString64Bytes s)
        {
            if (s.Length == 0) return 0;
            unchecked
            {
                uint hash = 2166136261u;
                for (int i = 0; i < s.Length; i++)
                {
                    hash ^= s[i];
                    hash *= 16777619u;
                }
                return (int)hash;
            }
        }
    }
}
