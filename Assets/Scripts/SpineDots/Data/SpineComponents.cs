using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SpineDots
{
    /// <summary>
    /// Reference to the baked immutable Spine 4.3 skeleton blob and its registered Material ID.
    /// </summary>
    public struct SpineSkeletonRef : IComponentData
    {
        public BlobAssetReference<SpineSkeletonBlob> Blob;
        public int MaterialId;
    }

    /// <summary>
    /// Track 0 animation state supporting smooth crossfade transitions (Previous -> Current),
    /// looping, playback speed, and completion tracking.
    /// </summary>
    public struct SpineAnimationState : IComponentData
    {
        // Current active animation
        public int CurrentAnimIndex;
        public float TrackTime;
        public float LastTrackTime;
        public byte Loop;
        public float TimeScale;
        public byte IsComplete;

        // Previous animation during crossfade mixing
        public int PreviousAnimIndex;
        public float PrevTrackTime;
        public float PrevLastTrackTime;
        public byte PrevLoop;
        public float MixTime;
        public float MixDuration;

        // Event threshold (events on previous track fire while alpha >= EventThreshold)
        public float EventThreshold;

        public static SpineAnimationState CreateDefault(int animIndex = -1, bool loop = true, float timeScale = 1f)
        {
            return new SpineAnimationState
            {
                CurrentAnimIndex = animIndex,
                TrackTime = 0f,
                LastTrackTime = -1f,
                Loop = (byte)(loop ? 1 : 0),
                TimeScale = timeScale,
                IsComplete = 0,
                PreviousAnimIndex = -1,
                PrevTrackTime = 0f,
                PrevLastTrackTime = -1f,
                PrevLoop = 0,
                MixTime = 0f,
                MixDuration = 0f,
                EventThreshold = 0f
            };
        }

        /// <summary>
        /// Immediately transitions to a new animation with crossfade mixing.
        /// Pass mixDuration &lt; 0 to use SkeletonData's configured mix duration.
        /// </summary>
        public void SetAnimation(ref SpineSkeletonBlob blob, int animIndex, bool loop, float mixDuration = -1f)
        {
            if (animIndex < 0 || animIndex >= blob.Animations.Length)
                return;

            float resolvedMix = mixDuration >= 0f
                ? mixDuration
                : (CurrentAnimIndex >= 0 ? blob.GetMixDuration(CurrentAnimIndex, animIndex) : 0f);

            if (CurrentAnimIndex >= 0 && resolvedMix > 0f)
            {
                PreviousAnimIndex = CurrentAnimIndex;
                PrevTrackTime = TrackTime;
                PrevLastTrackTime = LastTrackTime;
                PrevLoop = Loop;
                MixTime = 0f;
                MixDuration = resolvedMix;
            }
            else
            {
                PreviousAnimIndex = -1;
                MixTime = 0f;
                MixDuration = 0f;
            }

            CurrentAnimIndex = animIndex;
            TrackTime = 0f;
            LastTrackTime = -1f;
            Loop = (byte)(loop ? 1 : 0);
            IsComplete = 0;
        }
    }

    /// <summary>
    /// Queued animation entry (equivalent to Spine's AddAnimation).
    /// Consumed automatically when the current animation finishes or reaches Delay.
    /// </summary>
    [InternalBufferCapacity(4)]
    public struct SpineAnimationQueueElement : IBufferElementData
    {
        public int AnimIndex;
        public byte Loop;
        public float Delay;       // <= 0 means start when current finishes (minus mixDuration)
        public float MixDuration; // < 0 means use default mix from blob
    }

    /// <summary>
    /// Action events fired during the current frame (e.g., OnAttack, OnStart).
    /// Cleared automatically at the start of SpineAnimationSystem each frame.
    /// </summary>
    [InternalBufferCapacity(4)]
    public struct SpineEventBufferElement : IBufferElementData
    {
        public int EventDataIndex;
        public int NameHash;
        public FixedString64Bytes Name;
        public float Time;
        public int IntValue;
        public float FloatValue;
        public FixedString64Bytes StringValue;
    }

    public enum SpineRenderTier : byte
    {
        /// <summary>
        /// Full per-entity Burst bone/constraint/clipping/mesh evaluation + dynamic batching.
        /// Recommended for 50-100 high-poly hero/operator/boss units.
        /// </summary>
        FullDynamic = 0,

        /// <summary>
        /// Quantized pose frame cache (30fps) + GPU Instancing (Graphics.RenderMeshInstanced).
        /// Supports per-entity Transform, smooth FlipX, TintColor, and hit-flash OverlayColor.
        /// Automatically falls back to FullDynamic during crossfade mixing.
        /// Recommended for 100-1000+ mob waves on PC &amp; Mobile.
        /// </summary>
        InstancedSharedPose = 1
    }

    /// <summary>
    /// Per-entity visual modifiers: FlipX (with optional smooth scale transition),
    /// TintColor (multiplicative), OverlayColor (hit-flash/highlight),
    /// RenderTier, Frustum CullingRadius, ZSpacing, and SortingOrder.
    /// </summary>
    public struct SpineVisualState : IComponentData
    {
        public float4 TintColor;     // Default (1, 1, 1, 1)
        public float4 OverlayColor;  // RGB = overlay color, A = blend factor (0 = none, 1 = full flash)
        public byte FlipX;           // Target facing: 0 = right (+1), 1 = left (-1)
        public byte FlipY;           // 0 = normal, 1 = mirrored vertically
        public SpineRenderTier RenderTier;
        public float CurrentScaleX;  // Smoothly interpolated between +1 and -1 (0 = uninitialized, auto-snaps)
        public float FlipSpeed;      // Units/sec for smooth flip (e.g. 12 = ~0.16s turn; <= 0 = instant flip)
        public float CullingRadius;  // World-space bounding radius for frustum culling (<= 0 disables culling)
        public float ZSpacing;       // Default -0.0001f per slot
        public float SortingOrder;   // Lower renders first (further back), higher renders on top

        public static SpineVisualState Default => new SpineVisualState
        {
            TintColor = new float4(1f, 1f, 1f, 1f),
            OverlayColor = new float4(1f, 1f, 1f, 0f),
            FlipX = 0,
            FlipY = 0,
            RenderTier = SpineRenderTier.FullDynamic,
            CurrentScaleX = 1f,
            FlipSpeed = 12f,
            CullingRadius = 6f,
            ZSpacing = -0.0001f,
            SortingOrder = 0f
        };
    }
}
