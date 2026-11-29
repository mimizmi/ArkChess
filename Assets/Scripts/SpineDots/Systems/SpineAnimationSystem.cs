using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;

namespace SpineDots
{
    /// <summary>
    /// Advances all SpineAnimationState tracks in parallel using Burst, handles animation queue
    /// transitions and crossfade mixing, and populates SpineEventBufferElement for gameplay systems.
    /// </summary>
    [BurstCompile]
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    public partial struct SpineAnimationSystem : ISystem
    {
        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            float dt = SystemAPI.Time.DeltaTime;
            var animJob = new SpineAdvanceAnimationJob { DeltaTime = dt };
            var handle = animJob.ScheduleParallel(state.Dependency);

            var flipJob = new SpineSmoothFlipJob { DeltaTime = dt };
            state.Dependency = flipJob.ScheduleParallel(handle);
        }

        [BurstCompile]
        private partial struct SpineSmoothFlipJob : IJobEntity
        {
            public float DeltaTime;

            public void Execute(ref SpineVisualState visual)
            {
                float target = visual.FlipX != 0 ? -1f : 1f;
                if (visual.FlipSpeed <= 0f || visual.CurrentScaleX == 0f)
                {
                    visual.CurrentScaleX = target;
                    return;
                }

                float diff = target - visual.CurrentScaleX;
                float maxStep = visual.FlipSpeed * DeltaTime;
                if (math.abs(diff) <= maxStep)
                {
                    visual.CurrentScaleX = target;
                }
                else
                {
                    float next = visual.CurrentScaleX + math.sign(diff) * maxStep;
                    // Avoid exact 0 to prevent division-by-zero in BonePose NoScale/NoRotation inherit math
                    if (math.abs(next) < 0.005f)
                        next = diff > 0f ? 0.005f : -0.005f;
                    visual.CurrentScaleX = next;
                }
            }
        }

        [BurstCompile]
        private partial struct SpineAdvanceAnimationJob : IJobEntity
        {
            public float DeltaTime;

            public void Execute(
                in SpineSkeletonRef skeletonRef,
                ref SpineAnimationState animState,
                ref DynamicBuffer<SpineAnimationQueueElement> queue,
                ref DynamicBuffer<SpineEventBufferElement> events)
            {
                events.Clear();

                if (!skeletonRef.Blob.IsCreated)
                    return;

                ref var blob = ref skeletonRef.Blob.Value;
                if (blob.Animations.Length == 0)
                    return;

                float scaledDt = DeltaTime * animState.TimeScale;

                // 1. Advance previous animation if crossfading
                if (animState.PreviousAnimIndex >= 0 && animState.PreviousAnimIndex < blob.Animations.Length)
                {
                    animState.PrevLastTrackTime = animState.PrevTrackTime;
                    animState.PrevTrackTime += scaledDt;
                    animState.MixTime += scaledDt;

                    float mixAlpha = animState.MixDuration > 0f
                        ? math.saturate(animState.MixTime / animState.MixDuration)
                        : 1f;

                    // Fire events on outgoing animation if above threshold
                    if (1f - mixAlpha >= animState.EventThreshold && animState.MixTime < animState.MixDuration)
                    {
                        SpineTimelineEvaluator.CollectAnimationEvents(
                            ref blob,
                            animState.PreviousAnimIndex,
                            animState.PrevLastTrackTime,
                            animState.PrevTrackTime,
                            animState.PrevLoop != 0,
                            ref events);
                    }

                    if (animState.MixTime >= animState.MixDuration)
                    {
                        animState.PreviousAnimIndex = -1;
                        animState.MixTime = 0f;
                        animState.MixDuration = 0f;
                    }
                }

                // 2. Advance current animation
                if (animState.CurrentAnimIndex >= 0 && animState.CurrentAnimIndex < blob.Animations.Length)
                {
                    ref var curAnim = ref blob.Animations[animState.CurrentAnimIndex];
                    float duration = curAnim.Duration;

                    float eventLastTime = animState.LastTrackTime;
                    animState.TrackTime += scaledDt;
                    animState.LastTrackTime = animState.TrackTime;

                    bool alreadyEnded = animState.Loop == 0 && duration > 0f && eventLastTime >= duration;
                    float evalTime = animState.TrackTime;
                    if (animState.Loop == 0 && duration > 0f && animState.TrackTime >= duration)
                    {
                        animState.IsComplete = 1;
                        evalTime = duration;
                    }

                    if (!alreadyEnded)
                    {
                        SpineTimelineEvaluator.CollectAnimationEvents(
                            ref blob,
                            animState.CurrentAnimIndex,
                            eventLastTime,
                            evalTime,
                            animState.Loop != 0,
                            ref events);
                    }

                    // 3. Check queued animations (AddAnimation)
                    if (queue.Length > 0)
                    {
                        var next = queue[0];
                        float resolvedMix = next.MixDuration >= 0f
                            ? next.MixDuration
                            : blob.GetMixDuration(animState.CurrentAnimIndex, next.AnimIndex);

                        float triggerTime = next.Delay > 0f
                            ? next.Delay
                            : math.max(0f, duration - resolvedMix);

                        if (animState.TrackTime >= triggerTime)
                        {
                            queue.RemoveAt(0);
                            animState.SetAnimation(ref blob, next.AnimIndex, next.Loop != 0, resolvedMix);
                        }
                    }
                }
                else if (queue.Length > 0)
                {
                    var next = queue[0];
                    queue.RemoveAt(0);
                    animState.SetAnimation(ref blob, next.AnimIndex, next.Loop != 0, next.MixDuration);
                }
            }
        }
    }
}
