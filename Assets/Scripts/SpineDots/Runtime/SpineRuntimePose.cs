using System;
using Unity.Collections;
using Unity.Mathematics;

namespace SpineDots
{
    public struct BoneRuntimePose
    {
        public float X, Y, Rotation, ScaleX, ScaleY, ShearX, ShearY;
        public SpineInheritMode Inherit;

        // World 2x3 affine matrix
        public float A, B, WorldX;
        public float C, D, WorldY;

        // Spine 4.3 update tracking (matches BonePose.world / BonePose.local)
        public int WorldUpdateId;
        public int LocalUpdateId;

        // Bitmask of properties touched by Current animation during crossfade mixing
        // Bit 0: Rotate, 1: X, 2: Y, 3: ScaleX, 4: ScaleY, 5: ShearX, 6: ShearY, 7: Inherit
        public byte TouchedMask;
    }

    public struct SlotRuntimePose
    {
        public float4 Color;
        public int AttachmentIndex; // -1 if none
        public int DeformOffset;    // Offset into Workspace.DeformFloats, -1 if no deform
        public int DeformLength;
        public byte TouchedMask;    // Bit 0: RGB, Bit 1: Alpha, Bit 2: Deform
    }

    public struct IkRuntimePose
    {
        public float Mix;
        public float Softness;
        public sbyte BendDirection;
        public byte Compress;
        public byte Stretch;
        public byte Touched;
    }

    public struct TransformRuntimePose
    {
        public float MixRotate;
        public float MixX;
        public float MixY;
        public float MixScaleX;
        public float MixScaleY;
        public float MixShearY;
        public byte Touched;
    }

    /// <summary>
    /// Temporary per-entity pose workspace allocated with Allocator.Temp inside Burst worker jobs.
    /// Eliminates persistent per-entity bone/slot/deform memory overhead in ECS chunks.
    /// </summary>
    public struct SpinePoseWorkspace : IDisposable
    {
        public NativeArray<BoneRuntimePose> Bones;
        public NativeArray<SlotRuntimePose> Slots;
        public NativeArray<int> DrawOrder;
        public NativeArray<IkRuntimePose> IkPoses;
        public NativeArray<TransformRuntimePose> TransformPoses;
        public NativeList<float> DeformFloats;

        public float SkeletonScaleX;
        public float SkeletonScaleY;
        public int UpdateId;

        public SpinePoseWorkspace(ref SpineSkeletonBlob blob, float scaleX, float scaleY, Allocator allocator)
        {
            int boneCount = blob.Bones.Length;
            int slotCount = blob.Slots.Length;
            int ikCount = blob.IkConstraints.Length;
            int tfCount = blob.TransformConstraints.Length;

            Bones = new NativeArray<BoneRuntimePose>(boneCount, allocator, NativeArrayOptions.UninitializedMemory);
            Slots = new NativeArray<SlotRuntimePose>(slotCount, allocator, NativeArrayOptions.UninitializedMemory);
            DrawOrder = new NativeArray<int>(slotCount, allocator, NativeArrayOptions.UninitializedMemory);
            IkPoses = new NativeArray<IkRuntimePose>(ikCount, allocator, NativeArrayOptions.UninitializedMemory);
            TransformPoses = new NativeArray<TransformRuntimePose>(tfCount, allocator, NativeArrayOptions.UninitializedMemory);
            DeformFloats = new NativeList<float>(256, allocator);

            SkeletonScaleX = scaleX;
            SkeletonScaleY = scaleY;
            UpdateId = 1;

            ResetToSetupPose(ref blob);
        }

        public void ResetToSetupPose(ref SpineSkeletonBlob blob)
        {
            DeformFloats.Clear();

            for (int i = 0; i < blob.Bones.Length; i++)
            {
                ref var bd = ref blob.Bones[i];
                Bones[i] = new BoneRuntimePose
                {
                    X = bd.X,
                    Y = bd.Y,
                    Rotation = bd.Rotation,
                    ScaleX = bd.ScaleX,
                    ScaleY = bd.ScaleY,
                    ShearX = bd.ShearX,
                    ShearY = bd.ShearY,
                    Inherit = bd.Inherit,
                    A = 1f,
                    B = 0f,
                    WorldX = 0f,
                    C = 0f,
                    D = 1f,
                    WorldY = 0f,
                    WorldUpdateId = 0,
                    LocalUpdateId = 0,
                    TouchedMask = 0
                };
            }

            for (int i = 0; i < blob.Slots.Length; i++)
            {
                ref var sd = ref blob.Slots[i];
                Slots[i] = new SlotRuntimePose
                {
                    Color = sd.Color,
                    AttachmentIndex = sd.DefaultAttachmentIndex,
                    DeformOffset = -1,
                    DeformLength = 0,
                    TouchedMask = 0
                };
                DrawOrder[i] = i;
            }

            for (int i = 0; i < blob.IkConstraints.Length; i++)
            {
                ref var ik = ref blob.IkConstraints[i];
                IkPoses[i] = new IkRuntimePose
                {
                    Mix = ik.SetupMix,
                    Softness = ik.SetupSoftness,
                    BendDirection = ik.SetupBendDirection,
                    Compress = ik.SetupCompress,
                    Stretch = ik.SetupStretch,
                    Touched = 0
                };
            }

            for (int i = 0; i < blob.TransformConstraints.Length; i++)
            {
                ref var tf = ref blob.TransformConstraints[i];
                TransformPoses[i] = new TransformRuntimePose
                {
                    MixRotate = tf.SetupMixRotate,
                    MixX = tf.SetupMixX,
                    MixY = tf.SetupMixY,
                    MixScaleX = tf.SetupMixScaleX,
                    MixScaleY = tf.SetupMixScaleY,
                    MixShearY = tf.SetupMixShearY,
                    Touched = 0
                };
            }
        }

        public void Dispose()
        {
            if (Bones.IsCreated) Bones.Dispose();
            if (Slots.IsCreated) Slots.Dispose();
            if (DrawOrder.IsCreated) DrawOrder.Dispose();
            if (IkPoses.IsCreated) IkPoses.Dispose();
            if (TransformPoses.IsCreated) TransformPoses.Dispose();
            if (DeformFloats.IsCreated) DeformFloats.Dispose();
        }
    }
}
