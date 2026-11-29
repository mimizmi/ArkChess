using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SpineDots
{
    public enum SpineMixFrom : byte
    {
        Current = 0,
        Setup = 1,
        First = 2
    }

    /// <summary>
    /// Burst-compiled Spine 4.3 Timeline and AnimationState pose evaluator.
    /// Faithfully matches Spine 4.3 CurveTimeline, DeformTimeline, ConstraintTimelines,
    /// DrawOrderTimeline, AttachmentTimeline, and EventTimeline.
    /// </summary>
    [BurstCompile]
    public static class SpineTimelineEvaluator
    {
        private const int LINEAR = 0;
        private const int STEPPED = 1;
        private const int BEZIER = 2;
        private const int BEZIER_SIZE = 18;

        /// <summary>
        /// Evaluates the entity's SpineAnimationState (including crossfade mixing between Previous and Current)
        /// into the temporary SpinePoseWorkspace.
        /// </summary>
        public static void ApplyAnimationState(
            ref SpineSkeletonBlob blob,
            in SpineAnimationState state,
            ref SpinePoseWorkspace ws)
        {
            if (state.CurrentAnimIndex < 0 || state.CurrentAnimIndex >= blob.Animations.Length)
                return;

            bool isMixing = state.PreviousAnimIndex >= 0
                            && state.PreviousAnimIndex < blob.Animations.Length
                            && state.MixDuration > 0f
                            && state.MixTime < state.MixDuration;

            if (!isMixing)
            {
                ApplyAnimation(ref blob, state.CurrentAnimIndex, state.TrackTime, state.Loop != 0,
                    1f, SpineMixFrom.Setup, false, false, ref ws);
                return;
            }

            float mixAlpha = math.clamp(state.MixTime / state.MixDuration, 0f, 1f);

            // 1. Apply Previous animation at full weight from Setup with mixOut=true
            //    (matches Spine AnimationState: discrete timelines like Attachment/DrawOrder
            //     hand off cleanly at transition start instead of snapping when mix ends)
            ApplyAnimation(ref blob, state.PreviousAnimIndex, state.PrevTrackTime, state.PrevLoop != 0,
                1f, SpineMixFrom.Setup, true, false, ref ws);

            // 2. Apply Current animation on top with MixFrom.First and mark touched properties
            ApplyAnimation(ref blob, state.CurrentAnimIndex, state.TrackTime, state.Loop != 0,
                mixAlpha, SpineMixFrom.First, false, true, ref ws);

            // 3. Smoothly return any untouched properties from Previous back toward Setup pose
            BlendUntouchedToSetup(ref blob, mixAlpha, ref ws);
        }

        private static float WrapAngle180(float delta)
        {
            return delta - (16384 - (int)(16384.499999999996 - delta / 360f)) * 360f;
        }

        private static void BlendUntouchedToSetup(ref SpineSkeletonBlob blob, float alpha, ref SpinePoseWorkspace ws)
        {
            for (int i = 0; i < ws.Bones.Length; i++)
            {
                var bp = ws.Bones[i];
                byte mask = bp.TouchedMask;
                if (mask == 0xFF) continue;
                ref var bd = ref blob.Bones[i];
                if ((mask & 1) == 0) bp.Rotation += WrapAngle180(bd.Rotation - bp.Rotation) * alpha;
                if ((mask & 2) == 0) bp.X += (bd.X - bp.X) * alpha;
                if ((mask & 4) == 0) bp.Y += (bd.Y - bp.Y) * alpha;
                if ((mask & 8) == 0) bp.ScaleX += (bd.ScaleX - bp.ScaleX) * alpha;
                if ((mask & 16) == 0) bp.ScaleY += (bd.ScaleY - bp.ScaleY) * alpha;
                if ((mask & 32) == 0) bp.ShearX += (bd.ShearX - bp.ShearX) * alpha;
                if ((mask & 64) == 0) bp.ShearY += (bd.ShearY - bp.ShearY) * alpha;
                if ((mask & 128) == 0) bp.Inherit = bd.Inherit;
                ws.Bones[i] = bp;
            }

            for (int i = 0; i < ws.Slots.Length; i++)
            {
                var sp = ws.Slots[i];
                byte mask = sp.TouchedMask;
                ref var sd = ref blob.Slots[i];
                if ((mask & 1) == 0)
                {
                    sp.Color.xyz += (sd.Color.xyz - sp.Color.xyz) * alpha;
                }
                if ((mask & 2) == 0)
                {
                    sp.Color.w += (sd.Color.w - sp.Color.w) * alpha;
                }
                if ((mask & 4) == 0 && sp.DeformOffset >= 0 && sp.DeformLength > 0 && sp.AttachmentIndex >= 0)
                {
                    ref var att = ref blob.Attachments[sp.AttachmentIndex];
                    if (att.IsWeighted == 0)
                    {
                        for (int k = 0; k < sp.DeformLength; k++)
                        {
                            float setup = blob.AttachmentFloats[att.VerticesStart + k];
                            float cur = ws.DeformFloats[sp.DeformOffset + k];
                            ws.DeformFloats[sp.DeformOffset + k] = cur + (setup - cur) * alpha;
                        }
                    }
                    else
                    {
                        float inv = 1f - alpha;
                        for (int k = 0; k < sp.DeformLength; k++)
                            ws.DeformFloats[sp.DeformOffset + k] *= inv;
                    }
                }
                ws.Slots[i] = sp;
            }

            for (int i = 0; i < ws.IkPoses.Length; i++)
            {
                var ikp = ws.IkPoses[i];
                if (ikp.Touched != 0) continue;
                ref var ikd = ref blob.IkConstraints[i];
                ikp.Mix += (ikd.SetupMix - ikp.Mix) * alpha;
                ikp.Softness += (ikd.SetupSoftness - ikp.Softness) * alpha;
                ws.IkPoses[i] = ikp;
            }

            for (int i = 0; i < ws.TransformPoses.Length; i++)
            {
                var tfp = ws.TransformPoses[i];
                if (tfp.Touched != 0) continue;
                ref var tfd = ref blob.TransformConstraints[i];
                tfp.MixRotate += (tfd.SetupMixRotate - tfp.MixRotate) * alpha;
                tfp.MixX += (tfd.SetupMixX - tfp.MixX) * alpha;
                tfp.MixY += (tfd.SetupMixY - tfp.MixY) * alpha;
                tfp.MixScaleX += (tfd.SetupMixScaleX - tfp.MixScaleX) * alpha;
                tfp.MixScaleY += (tfd.SetupMixScaleY - tfp.MixScaleY) * alpha;
                tfp.MixShearY += (tfd.SetupMixShearY - tfp.MixShearY) * alpha;
                ws.TransformPoses[i] = tfp;
            }
        }

        public static void ApplyAnimation(
            ref SpineSkeletonBlob blob,
            int animIndex,
            float time,
            bool loop,
            float alpha,
            SpineMixFrom from,
            bool mixOut,
            bool markTouched,
            ref SpinePoseWorkspace ws)
        {
            ref var anim = ref blob.Animations[animIndex];
            if (loop && anim.Duration > 0f)
                time %= anim.Duration;

            int start = anim.TimelinesStart;
            int end = start + anim.TimelinesCount;
            for (int i = start; i < end; i++)
            {
                ref var tl = ref blob.Timelines[i];
                ApplyTimeline(ref blob, ref tl, time, alpha, from, mixOut, markTouched, ref ws);
            }
        }

        private static void ApplyTimeline(
            ref SpineSkeletonBlob blob,
            ref SpineTimelineData tl,
            float time,
            float alpha,
            SpineMixFrom from,
            bool mixOut,
            bool markTouched,
            ref SpinePoseWorkspace ws)
        {
            if (tl.FrameCount <= 0) return;

            switch (tl.Type)
            {
                case SpineTimelineType.Rotate:
                    ApplyBone1(ref blob, ref tl, time, alpha, from, mixOut, markTouched, 0, ref ws);
                    break;
                case SpineTimelineType.TranslateX:
                    ApplyBone1(ref blob, ref tl, time, alpha, from, mixOut, markTouched, 1, ref ws);
                    break;
                case SpineTimelineType.TranslateY:
                    ApplyBone1(ref blob, ref tl, time, alpha, from, mixOut, markTouched, 2, ref ws);
                    break;
                case SpineTimelineType.ScaleX:
                    ApplyBone1(ref blob, ref tl, time, alpha, from, mixOut, markTouched, 3, ref ws);
                    break;
                case SpineTimelineType.ScaleY:
                    ApplyBone1(ref blob, ref tl, time, alpha, from, mixOut, markTouched, 4, ref ws);
                    break;
                case SpineTimelineType.ShearX:
                    ApplyBone1(ref blob, ref tl, time, alpha, from, mixOut, markTouched, 5, ref ws);
                    break;
                case SpineTimelineType.ShearY:
                    ApplyBone1(ref blob, ref tl, time, alpha, from, mixOut, markTouched, 6, ref ws);
                    break;
                case SpineTimelineType.Translate:
                    ApplyBone2(ref blob, ref tl, time, alpha, from, mixOut, markTouched, 0, ref ws);
                    break;
                case SpineTimelineType.Scale:
                    ApplyBone2(ref blob, ref tl, time, alpha, from, mixOut, markTouched, 1, ref ws);
                    break;
                case SpineTimelineType.Shear:
                    ApplyBone2(ref blob, ref tl, time, alpha, from, mixOut, markTouched, 2, ref ws);
                    break;
                case SpineTimelineType.Inherit:
                    ApplyInherit(ref blob, ref tl, time, from, mixOut, markTouched, ref ws);
                    break;
                case SpineTimelineType.RGBA:
                    ApplyRGBA(ref blob, ref tl, time, alpha, from, markTouched, ref ws);
                    break;
                case SpineTimelineType.RGB:
                    ApplyRGB(ref blob, ref tl, time, alpha, from, markTouched, ref ws);
                    break;
                case SpineTimelineType.Alpha:
                    ApplyAlpha(ref blob, ref tl, time, alpha, from, markTouched, ref ws);
                    break;
                case SpineTimelineType.Attachment:
                    ApplyAttachment(ref blob, ref tl, time, from, mixOut, ref ws);
                    break;
                case SpineTimelineType.Deform:
                    ApplyDeform(ref blob, ref tl, time, alpha, from, markTouched, ref ws);
                    break;
                case SpineTimelineType.IkConstraint:
                    ApplyIkConstraint(ref blob, ref tl, time, alpha, from, mixOut, markTouched, ref ws);
                    break;
                case SpineTimelineType.TransformConstraint:
                    ApplyTransformConstraint(ref blob, ref tl, time, alpha, from, markTouched, ref ws);
                    break;
                case SpineTimelineType.DrawOrder:
                    ApplyDrawOrder(ref blob, ref tl, time, from, mixOut, ref ws);
                    break;
            }
        }

        // ---- Curve Search & Bezier Helpers ----

        private static int SearchFrames(ref BlobArray<float> floats, int framesStart, int frameCount, int step, float time)
        {
            int n = frameCount * step;
            for (int i = step; i < n; i += step)
            {
                if (floats[framesStart + i] > time)
                    return i - step;
            }
            return n - step;
        }

        private static float GetBezierValue(
            ref BlobArray<float> floats,
            int framesStart,
            int curvesStart,
            int frameEntries,
            float time,
            int frameIndex,
            int valueOffset,
            int curveIndex)
        {
            int cIdx = curvesStart + curveIndex;
            if (floats[cIdx] > time)
            {
                float x = floats[framesStart + frameIndex];
                float y = floats[framesStart + frameIndex + valueOffset];
                return y + (time - x) / (floats[cIdx] - x) * (floats[cIdx + 1] - y);
            }
            int n = cIdx + BEZIER_SIZE;
            for (int i = cIdx + 2; i < n; i += 2)
            {
                if (floats[i] >= time)
                {
                    float x = floats[i - 2];
                    float y = floats[i - 1];
                    return y + (time - x) / (floats[i] - x) * (floats[i + 1] - y);
                }
            }
            int nextFrame = framesStart + frameIndex + frameEntries;
            float lx = floats[n - 2];
            float ly = floats[n - 1];
            return ly + (time - lx) / (floats[nextFrame] - lx) * (floats[nextFrame + valueOffset] - ly);
        }

        private static float GetCurveValue1(ref SpineSkeletonBlob blob, ref SpineTimelineData tl, float time)
        {
            ref var floats = ref blob.TimelineFloats;
            int i = SearchFrames(ref floats, tl.FramesStart, tl.FrameCount, 2, time);
            int curveType = (int)floats[tl.CurvesStart + (i >> 1)];
            if (curveType == LINEAR)
            {
                float before = floats[tl.FramesStart + i];
                float value = floats[tl.FramesStart + i + 1];
                return value + (time - before) / (floats[tl.FramesStart + i + 2] - before) * (floats[tl.FramesStart + i + 3] - value);
            }
            if (curveType == STEPPED)
                return floats[tl.FramesStart + i + 1];

            return GetBezierValue(ref floats, tl.FramesStart, tl.CurvesStart, 2, time, i, 1, curveType - BEZIER);
        }

        private static void GetCurveValue2(ref SpineSkeletonBlob blob, ref SpineTimelineData tl, float time, out float v1, out float v2)
        {
            ref var floats = ref blob.TimelineFloats;
            int i = SearchFrames(ref floats, tl.FramesStart, tl.FrameCount, 3, time);
            int curveType = (int)floats[tl.CurvesStart + (i / 3)];
            if (curveType == LINEAR)
            {
                float before = floats[tl.FramesStart + i];
                v1 = floats[tl.FramesStart + i + 1];
                v2 = floats[tl.FramesStart + i + 2];
                float t = (time - before) / (floats[tl.FramesStart + i + 3] - before);
                v1 += (floats[tl.FramesStart + i + 4] - v1) * t;
                v2 += (floats[tl.FramesStart + i + 5] - v2) * t;
                return;
            }
            if (curveType == STEPPED)
            {
                v1 = floats[tl.FramesStart + i + 1];
                v2 = floats[tl.FramesStart + i + 2];
                return;
            }
            v1 = GetBezierValue(ref floats, tl.FramesStart, tl.CurvesStart, 3, time, i, 1, curveType - BEZIER);
            v2 = GetBezierValue(ref floats, tl.FramesStart, tl.CurvesStart, 3, time, i, 2, curveType + BEZIER_SIZE - BEZIER);
        }

        private static float BeforeFirstKey(SpineMixFrom from, float alpha, float current, float setup)
        {
            return from switch
            {
                SpineMixFrom.Setup => setup,
                SpineMixFrom.First => current + (setup - current) * alpha,
                _ => current
            };
        }

        private static float ApplyRelative(float value, float alpha, SpineMixFrom from, float current, float setup)
        {
            return from == SpineMixFrom.Setup
                ? setup + value * alpha
                : current + (value + setup - current) * alpha;
        }

        private static float ApplyScale(float curveVal, float alpha, SpineMixFrom from, bool mixOut, float current, float setup)
        {
            float value = curveVal * setup;
            if (alpha == 1f) return value;
            float baseValue = from == SpineMixFrom.Setup ? setup : current;
            if (mixOut)
            {
                float s = baseValue >= 0f ? 1f : -1f;
                return baseValue + (math.abs(value) * s - baseValue) * alpha;
            }
            if (value != 0f)
                baseValue = math.abs(baseValue) * (value > 0f ? 1f : -1f);
            return baseValue + (value - baseValue) * alpha;
        }

        // ---- Bone Timelines ----

        private static void ApplyBone1(
            ref SpineSkeletonBlob blob, ref SpineTimelineData tl, float time, float alpha,
            SpineMixFrom from, bool mixOut, bool markTouched, int propKind, ref SpinePoseWorkspace ws)
        {
            int boneIdx = tl.TargetIndex;
            ref var bd = ref blob.Bones[boneIdx];
            if (bd.Active == 0) return;

            var bp = ws.Bones[boneIdx];
            if (markTouched) bp.TouchedMask |= (byte)(1 << propKind);

            float firstTime = blob.TimelineFloats[tl.FramesStart];
            bool beforeFirst = time < firstTime;

            switch (propKind)
            {
                case 0: // Rotate
                    if (beforeFirst)
                    {
                        if (from == SpineMixFrom.Setup)
                            bp.Rotation = bd.Rotation;
                        else if (from == SpineMixFrom.First)
                            bp.Rotation += WrapAngle180(bd.Rotation - bp.Rotation) * alpha;
                    }
                    else
                    {
                        float r = GetCurveValue1(ref blob, ref tl, time);
                        if (from == SpineMixFrom.Setup)
                            bp.Rotation = bd.Rotation + r * alpha;
                        else
                        {
                            r = WrapAngle180(bd.Rotation + r - bp.Rotation);
                            bp.Rotation += r * alpha;
                        }
                    }
                    break;
                case 1: // TranslateX
                    bp.X = beforeFirst ? BeforeFirstKey(from, alpha, bp.X, bd.X)
                        : ApplyRelative(GetCurveValue1(ref blob, ref tl, time), alpha, from, bp.X, bd.X);
                    break;
                case 2: // TranslateY
                    bp.Y = beforeFirst ? BeforeFirstKey(from, alpha, bp.Y, bd.Y)
                        : ApplyRelative(GetCurveValue1(ref blob, ref tl, time), alpha, from, bp.Y, bd.Y);
                    break;
                case 3: // ScaleX
                    bp.ScaleX = beforeFirst ? BeforeFirstKey(from, alpha, bp.ScaleX, bd.ScaleX)
                        : ApplyScale(GetCurveValue1(ref blob, ref tl, time), alpha, from, mixOut, bp.ScaleX, bd.ScaleX);
                    break;
                case 4: // ScaleY
                    bp.ScaleY = beforeFirst ? BeforeFirstKey(from, alpha, bp.ScaleY, bd.ScaleY)
                        : ApplyScale(GetCurveValue1(ref blob, ref tl, time), alpha, from, mixOut, bp.ScaleY, bd.ScaleY);
                    break;
                case 5: // ShearX
                    bp.ShearX = beforeFirst ? BeforeFirstKey(from, alpha, bp.ShearX, bd.ShearX)
                        : ApplyRelative(GetCurveValue1(ref blob, ref tl, time), alpha, from, bp.ShearX, bd.ShearX);
                    break;
                case 6: // ShearY
                    bp.ShearY = beforeFirst ? BeforeFirstKey(from, alpha, bp.ShearY, bd.ShearY)
                        : ApplyRelative(GetCurveValue1(ref blob, ref tl, time), alpha, from, bp.ShearY, bd.ShearY);
                    break;
            }

            ws.Bones[boneIdx] = bp;
        }

        private static void ApplyBone2(
            ref SpineSkeletonBlob blob, ref SpineTimelineData tl, float time, float alpha,
            SpineMixFrom from, bool mixOut, bool markTouched, int pairKind, ref SpinePoseWorkspace ws)
        {
            int boneIdx = tl.TargetIndex;
            ref var bd = ref blob.Bones[boneIdx];
            if (bd.Active == 0) return;

            var bp = ws.Bones[boneIdx];
            float firstTime = blob.TimelineFloats[tl.FramesStart];
            bool beforeFirst = time < firstTime;

            if (pairKind == 0) // Translate
            {
                if (markTouched) bp.TouchedMask |= (2 | 4);
                if (beforeFirst)
                {
                    bp.X = BeforeFirstKey(from, alpha, bp.X, bd.X);
                    bp.Y = BeforeFirstKey(from, alpha, bp.Y, bd.Y);
                }
                else
                {
                    GetCurveValue2(ref blob, ref tl, time, out float vx, out float vy);
                    bp.X = ApplyRelative(vx, alpha, from, bp.X, bd.X);
                    bp.Y = ApplyRelative(vy, alpha, from, bp.Y, bd.Y);
                }
            }
            else if (pairKind == 1) // Scale
            {
                if (markTouched) bp.TouchedMask |= (8 | 16);
                if (beforeFirst)
                {
                    bp.ScaleX = BeforeFirstKey(from, alpha, bp.ScaleX, bd.ScaleX);
                    bp.ScaleY = BeforeFirstKey(from, alpha, bp.ScaleY, bd.ScaleY);
                }
                else
                {
                    GetCurveValue2(ref blob, ref tl, time, out float vx, out float vy);
                    bp.ScaleX = ApplyScale(vx, alpha, from, mixOut, bp.ScaleX, bd.ScaleX);
                    bp.ScaleY = ApplyScale(vy, alpha, from, mixOut, bp.ScaleY, bd.ScaleY);
                }
            }
            else // Shear
            {
                if (markTouched) bp.TouchedMask |= (32 | 64);
                if (beforeFirst)
                {
                    bp.ShearX = BeforeFirstKey(from, alpha, bp.ShearX, bd.ShearX);
                    bp.ShearY = BeforeFirstKey(from, alpha, bp.ShearY, bd.ShearY);
                }
                else
                {
                    GetCurveValue2(ref blob, ref tl, time, out float vx, out float vy);
                    bp.ShearX = ApplyRelative(vx, alpha, from, bp.ShearX, bd.ShearX);
                    bp.ShearY = ApplyRelative(vy, alpha, from, bp.ShearY, bd.ShearY);
                }
            }

            ws.Bones[boneIdx] = bp;
        }

        private static void ApplyInherit(
            ref SpineSkeletonBlob blob, ref SpineTimelineData tl, float time,
            SpineMixFrom from, bool mixOut, bool markTouched, ref SpinePoseWorkspace ws)
        {
            int boneIdx = tl.TargetIndex;
            ref var bd = ref blob.Bones[boneIdx];
            if (bd.Active == 0) return;

            var bp = ws.Bones[boneIdx];
            if (markTouched) bp.TouchedMask |= 128;

            if (mixOut || time < blob.TimelineFloats[tl.FramesStart])
            {
                if (from != SpineMixFrom.Current) bp.Inherit = bd.Inherit;
            }
            else
            {
                int i = SearchFrames(ref blob.TimelineFloats, tl.FramesStart, tl.FrameCount, 2, time);
                bp.Inherit = (SpineInheritMode)(int)blob.TimelineFloats[tl.FramesStart + i + 1];
            }
            ws.Bones[boneIdx] = bp;
        }

        // ---- Slot Timelines ----

        private static void ApplyRGBA(
            ref SpineSkeletonBlob blob, ref SpineTimelineData tl, float time, float alpha,
            SpineMixFrom from, bool markTouched, ref SpinePoseWorkspace ws)
        {
            int slotIdx = tl.TargetIndex;
            ref var sd = ref blob.Slots[slotIdx];
            if (blob.Bones[sd.BoneIndex].Active == 0) return;

            var sp = ws.Slots[slotIdx];
            if (markTouched) sp.TouchedMask |= (1 | 2);

            ref var floats = ref blob.TimelineFloats;
            if (time < floats[tl.FramesStart])
            {
                if (from == SpineMixFrom.Setup)
                    sp.Color = sd.Color;
                else if (from == SpineMixFrom.First)
                    sp.Color += (sd.Color - sp.Color) * alpha;
                ws.Slots[slotIdx] = sp;
                return;
            }

            int i = SearchFrames(ref floats, tl.FramesStart, tl.FrameCount, 5, time);
            int curveType = (int)floats[tl.CurvesStart + (i / 5)];
            float4 c;
            if (curveType == LINEAR)
            {
                float before = floats[tl.FramesStart + i];
                c = new float4(
                    floats[tl.FramesStart + i + 1],
                    floats[tl.FramesStart + i + 2],
                    floats[tl.FramesStart + i + 3],
                    floats[tl.FramesStart + i + 4]);
                float t = (time - before) / (floats[tl.FramesStart + i + 5] - before);
                float4 next = new float4(
                    floats[tl.FramesStart + i + 6],
                    floats[tl.FramesStart + i + 7],
                    floats[tl.FramesStart + i + 8],
                    floats[tl.FramesStart + i + 9]);
                c += (next - c) * t;
            }
            else if (curveType == STEPPED)
            {
                c = new float4(
                    floats[tl.FramesStart + i + 1],
                    floats[tl.FramesStart + i + 2],
                    floats[tl.FramesStart + i + 3],
                    floats[tl.FramesStart + i + 4]);
            }
            else
            {
                c = new float4(
                    GetBezierValue(ref floats, tl.FramesStart, tl.CurvesStart, 5, time, i, 1, curveType - BEZIER),
                    GetBezierValue(ref floats, tl.FramesStart, tl.CurvesStart, 5, time, i, 2, curveType + BEZIER_SIZE - BEZIER),
                    GetBezierValue(ref floats, tl.FramesStart, tl.CurvesStart, 5, time, i, 3, curveType + BEZIER_SIZE * 2 - BEZIER),
                    GetBezierValue(ref floats, tl.FramesStart, tl.CurvesStart, 5, time, i, 4, curveType + BEZIER_SIZE * 3 - BEZIER));
            }

            if (alpha == 1f)
                sp.Color = math.saturate(c);
            else
            {
                float4 baseC = from == SpineMixFrom.Setup ? sd.Color : sp.Color;
                sp.Color = math.saturate(baseC + (c - baseC) * alpha);
            }
            ws.Slots[slotIdx] = sp;
        }

        private static void ApplyRGB(
            ref SpineSkeletonBlob blob, ref SpineTimelineData tl, float time, float alpha,
            SpineMixFrom from, bool markTouched, ref SpinePoseWorkspace ws)
        {
            int slotIdx = tl.TargetIndex;
            ref var sd = ref blob.Slots[slotIdx];
            if (blob.Bones[sd.BoneIndex].Active == 0) return;

            var sp = ws.Slots[slotIdx];
            if (markTouched) sp.TouchedMask |= 1;

            ref var floats = ref blob.TimelineFloats;
            if (time < floats[tl.FramesStart])
            {
                if (from == SpineMixFrom.Setup)
                    sp.Color.xyz = sd.Color.xyz;
                else if (from == SpineMixFrom.First)
                    sp.Color.xyz += (sd.Color.xyz - sp.Color.xyz) * alpha;
                ws.Slots[slotIdx] = sp;
                return;
            }

            int i = SearchFrames(ref floats, tl.FramesStart, tl.FrameCount, 4, time);
            int curveType = (int)floats[tl.CurvesStart + (i >> 2)];
            float3 c;
            if (curveType == LINEAR)
            {
                float before = floats[tl.FramesStart + i];
                c = new float3(floats[tl.FramesStart + i + 1], floats[tl.FramesStart + i + 2], floats[tl.FramesStart + i + 3]);
                float t = (time - before) / (floats[tl.FramesStart + i + 4] - before);
                float3 next = new float3(floats[tl.FramesStart + i + 5], floats[tl.FramesStart + i + 6], floats[tl.FramesStart + i + 7]);
                c += (next - c) * t;
            }
            else if (curveType == STEPPED)
            {
                c = new float3(floats[tl.FramesStart + i + 1], floats[tl.FramesStart + i + 2], floats[tl.FramesStart + i + 3]);
            }
            else
            {
                c = new float3(
                    GetBezierValue(ref floats, tl.FramesStart, tl.CurvesStart, 4, time, i, 1, curveType - BEZIER),
                    GetBezierValue(ref floats, tl.FramesStart, tl.CurvesStart, 4, time, i, 2, curveType + BEZIER_SIZE - BEZIER),
                    GetBezierValue(ref floats, tl.FramesStart, tl.CurvesStart, 4, time, i, 3, curveType + BEZIER_SIZE * 2 - BEZIER));
            }

            if (alpha == 1f)
                sp.Color.xyz = math.saturate(c);
            else
            {
                float3 baseC = from == SpineMixFrom.Setup ? sd.Color.xyz : sp.Color.xyz;
                sp.Color.xyz = math.saturate(baseC + (c - baseC) * alpha);
            }
            ws.Slots[slotIdx] = sp;
        }

        private static void ApplyAlpha(
            ref SpineSkeletonBlob blob, ref SpineTimelineData tl, float time, float alpha,
            SpineMixFrom from, bool markTouched, ref SpinePoseWorkspace ws)
        {
            int slotIdx = tl.TargetIndex;
            ref var sd = ref blob.Slots[slotIdx];
            if (blob.Bones[sd.BoneIndex].Active == 0) return;

            var sp = ws.Slots[slotIdx];
            if (markTouched) sp.TouchedMask |= 2;

            if (time < blob.TimelineFloats[tl.FramesStart])
            {
                sp.Color.w = BeforeFirstKey(from, alpha, sp.Color.w, sd.Color.w);
            }
            else
            {
                float a = GetCurveValue1(ref blob, ref tl, time);
                if (alpha == 1f)
                    sp.Color.w = math.saturate(a);
                else
                {
                    float baseA = from == SpineMixFrom.Setup ? sd.Color.w : sp.Color.w;
                    sp.Color.w = math.saturate(baseA + (a - baseA) * alpha);
                }
            }
            ws.Slots[slotIdx] = sp;
        }

        private static void ApplyAttachment(
            ref SpineSkeletonBlob blob, ref SpineTimelineData tl, float time,
            SpineMixFrom from, bool mixOut, ref SpinePoseWorkspace ws)
        {
            int slotIdx = tl.TargetIndex;
            ref var sd = ref blob.Slots[slotIdx];
            if (blob.Bones[sd.BoneIndex].Active == 0) return;

            var sp = ws.Slots[slotIdx];
            if (mixOut || time < blob.TimelineFloats[tl.FramesStart])
            {
                if (from != SpineMixFrom.Current)
                {
                    if (sp.AttachmentIndex != sd.DefaultAttachmentIndex)
                    {
                        sp.AttachmentIndex = sd.DefaultAttachmentIndex;
                        sp.DeformOffset = -1;
                        sp.DeformLength = 0;
                    }
                }
            }
            else
            {
                int frame = SearchFrames(ref blob.TimelineFloats, tl.FramesStart, tl.FrameCount, 1, time);
                int attIdx = blob.TimelineInts[tl.IntDataStart + frame];
                if (sp.AttachmentIndex != attIdx)
                {
                    sp.AttachmentIndex = attIdx;
                    sp.DeformOffset = -1;
                    sp.DeformLength = 0;
                }
            }
            ws.Slots[slotIdx] = sp;
        }

        private static float GetDeformCurvePercent(ref SpineSkeletonBlob blob, ref SpineTimelineData tl, float time, int frame)
        {
            ref var floats = ref blob.TimelineFloats;
            int i = (int)floats[tl.CurvesStart + frame];
            if (i == LINEAR)
            {
                float x = floats[tl.FramesStart + frame];
                return (time - x) / (floats[tl.FramesStart + frame + 1] - x);
            }
            if (i == STEPPED)
                return 0f;

            int cIdx = tl.CurvesStart + (i - BEZIER);
            if (floats[cIdx] > time)
            {
                float x = floats[tl.FramesStart + frame];
                return floats[cIdx + 1] * (time - x) / (floats[cIdx] - x);
            }
            int n = cIdx + BEZIER_SIZE;
            for (int k = cIdx + 2; k < n; k += 2)
            {
                if (floats[k] >= time)
                {
                    float x = floats[k - 2];
                    float y = floats[k - 1];
                    return y + (time - x) / (floats[k] - x) * (floats[k + 1] - y);
                }
            }
            float lx = floats[n - 2];
            float ly = floats[n - 1];
            return ly + (1f - ly) * (time - lx) / (floats[tl.FramesStart + frame + 1] - lx);
        }

        private static void ApplyDeform(
            ref SpineSkeletonBlob blob, ref SpineTimelineData tl, float time, float alpha,
            SpineMixFrom from, bool markTouched, ref SpinePoseWorkspace ws)
        {
            int slotIdx = tl.TargetIndex;
            ref var sd = ref blob.Slots[slotIdx];
            if (blob.Bones[sd.BoneIndex].Active == 0) return;

            var sp = ws.Slots[slotIdx];
            if (sp.AttachmentIndex != tl.ExtraIndex || sp.AttachmentIndex < 0) return;

            int vertCount = tl.DeformVertexCount;
            if (vertCount <= 0) return;

            if (markTouched) sp.TouchedMask |= 4;
            ref var att = ref blob.Attachments[sp.AttachmentIndex];
            ref var floats = ref blob.TimelineFloats;

            if (time < floats[tl.FramesStart])
            {
                if (sp.DeformLength == 0) from = SpineMixFrom.Setup;
                if (from == SpineMixFrom.Setup)
                {
                    sp.DeformOffset = -1;
                    sp.DeformLength = 0;
                }
                else if (from == SpineMixFrom.First)
                {
                    if (alpha == 1f)
                    {
                        sp.DeformOffset = -1;
                        sp.DeformLength = 0;
                    }
                    else if (sp.DeformOffset >= 0)
                    {
                        if (att.IsWeighted == 0)
                        {
                            for (int k = 0; k < vertCount; k++)
                            {
                                float setup = blob.AttachmentFloats[att.VerticesStart + k];
                                float cur = ws.DeformFloats[sp.DeformOffset + k];
                                ws.DeformFloats[sp.DeformOffset + k] = cur + (setup - cur) * alpha;
                            }
                        }
                        else
                        {
                            float inv = 1f - alpha;
                            for (int k = 0; k < vertCount; k++)
                                ws.DeformFloats[sp.DeformOffset + k] *= inv;
                        }
                    }
                }
                ws.Slots[slotIdx] = sp;
                return;
            }

            if (sp.DeformLength == 0)
                from = SpineMixFrom.Setup;

            if (sp.DeformOffset < 0 || sp.DeformLength < vertCount)
            {
                sp.DeformOffset = ws.DeformFloats.Length;
                sp.DeformLength = vertCount;
                ws.DeformFloats.Resize(sp.DeformOffset + vertCount, NativeArrayOptions.ClearMemory);
            }

            int v1Start, v2Start;
            float percent;
            if (time >= floats[tl.FramesStart + tl.FrameCount - 1])
            {
                percent = 0f;
                v1Start = tl.DeformFloatStart + (tl.FrameCount - 1) * vertCount;
                v2Start = -1;
            }
            else
            {
                int frame = SearchFrames(ref floats, tl.FramesStart, tl.FrameCount, 1, time);
                percent = GetDeformCurvePercent(ref blob, ref tl, time, frame);
                v1Start = tl.DeformFloatStart + frame * vertCount;
                v2Start = tl.DeformFloatStart + (frame + 1) * vertCount;
            }

            bool fromSetup = from == SpineMixFrom.Setup;
            int dst = sp.DeformOffset;

            if (v2Start < 0)
            {
                if (alpha == 1f)
                {
                    for (int k = 0; k < vertCount; k++)
                        ws.DeformFloats[dst + k] = floats[v1Start + k];
                }
                else if (fromSetup)
                {
                    if (att.IsWeighted == 0)
                    {
                        for (int k = 0; k < vertCount; k++)
                        {
                            float setup = blob.AttachmentFloats[att.VerticesStart + k];
                            ws.DeformFloats[dst + k] = setup + (floats[v1Start + k] - setup) * alpha;
                        }
                    }
                    else
                    {
                        for (int k = 0; k < vertCount; k++)
                            ws.DeformFloats[dst + k] = floats[v1Start + k] * alpha;
                    }
                }
                else
                {
                    for (int k = 0; k < vertCount; k++)
                    {
                        float cur = ws.DeformFloats[dst + k];
                        ws.DeformFloats[dst + k] = cur + (floats[v1Start + k] - cur) * alpha;
                    }
                }
            }
            else
            {
                if (alpha == 1f)
                {
                    for (int k = 0; k < vertCount; k++)
                    {
                        float prev = floats[v1Start + k];
                        ws.DeformFloats[dst + k] = prev + (floats[v2Start + k] - prev) * percent;
                    }
                }
                else if (fromSetup)
                {
                    if (att.IsWeighted == 0)
                    {
                        for (int k = 0; k < vertCount; k++)
                        {
                            float setup = blob.AttachmentFloats[att.VerticesStart + k];
                            float prev = floats[v1Start + k];
                            float target = prev + (floats[v2Start + k] - prev) * percent;
                            ws.DeformFloats[dst + k] = setup + (target - setup) * alpha;
                        }
                    }
                    else
                    {
                        for (int k = 0; k < vertCount; k++)
                        {
                            float prev = floats[v1Start + k];
                            ws.DeformFloats[dst + k] = (prev + (floats[v2Start + k] - prev) * percent) * alpha;
                        }
                    }
                }
                else
                {
                    for (int k = 0; k < vertCount; k++)
                    {
                        float prev = floats[v1Start + k];
                        float target = prev + (floats[v2Start + k] - prev) * percent;
                        float cur = ws.DeformFloats[dst + k];
                        ws.DeformFloats[dst + k] = cur + (target - cur) * alpha;
                    }
                }
            }

            ws.Slots[slotIdx] = sp;
        }

        // ---- Constraint & DrawOrder Timelines ----

        private static void ApplyIkConstraint(
            ref SpineSkeletonBlob blob, ref SpineTimelineData tl, float time, float alpha,
            SpineMixFrom from, bool mixOut, bool markTouched, ref SpinePoseWorkspace ws)
        {
            int idx = tl.TargetIndex;
            ref var ikd = ref blob.IkConstraints[idx];
            if (ikd.Active == 0) return;

            var ikp = ws.IkPoses[idx];
            if (markTouched) ikp.Touched = 1;

            ref var floats = ref blob.TimelineFloats;
            if (time < floats[tl.FramesStart])
            {
                if (from == SpineMixFrom.Setup)
                {
                    ikp.Mix = ikd.SetupMix;
                    ikp.Softness = ikd.SetupSoftness;
                    ikp.BendDirection = ikd.SetupBendDirection;
                    ikp.Compress = ikd.SetupCompress;
                    ikp.Stretch = ikd.SetupStretch;
                }
                else if (from == SpineMixFrom.First)
                {
                    ikp.Mix += (ikd.SetupMix - ikp.Mix) * alpha;
                    ikp.Softness += (ikd.SetupSoftness - ikp.Softness) * alpha;
                    ikp.BendDirection = ikd.SetupBendDirection;
                    ikp.Compress = ikd.SetupCompress;
                    ikp.Stretch = ikd.SetupStretch;
                }
                ws.IkPoses[idx] = ikp;
                return;
            }

            int i = SearchFrames(ref floats, tl.FramesStart, tl.FrameCount, 6, time);
            int curveType = (int)floats[tl.CurvesStart + (i / 6)];
            float mix, softness;
            if (curveType == LINEAR)
            {
                float before = floats[tl.FramesStart + i];
                mix = floats[tl.FramesStart + i + 1];
                softness = floats[tl.FramesStart + i + 2];
                float t = (time - before) / (floats[tl.FramesStart + i + 6] - before);
                mix += (floats[tl.FramesStart + i + 7] - mix) * t;
                softness += (floats[tl.FramesStart + i + 8] - softness) * t;
            }
            else if (curveType == STEPPED)
            {
                mix = floats[tl.FramesStart + i + 1];
                softness = floats[tl.FramesStart + i + 2];
            }
            else
            {
                mix = GetBezierValue(ref floats, tl.FramesStart, tl.CurvesStart, 6, time, i, 1, curveType - BEZIER);
                softness = GetBezierValue(ref floats, tl.FramesStart, tl.CurvesStart, 6, time, i, 2, curveType + BEZIER_SIZE - BEZIER);
            }

            float baseMix = from == SpineMixFrom.Setup ? ikd.SetupMix : ikp.Mix;
            float baseSoft = from == SpineMixFrom.Setup ? ikd.SetupSoftness : ikp.Softness;
            ikp.Mix = baseMix + (mix - baseMix) * alpha;
            ikp.Softness = baseSoft + (softness - baseSoft) * alpha;

            if (mixOut)
            {
                if (from == SpineMixFrom.Setup)
                {
                    ikp.BendDirection = ikd.SetupBendDirection;
                    ikp.Compress = ikd.SetupCompress;
                    ikp.Stretch = ikd.SetupStretch;
                }
            }
            else
            {
                ikp.BendDirection = (sbyte)(int)floats[tl.FramesStart + i + 3];
                ikp.Compress = (byte)(floats[tl.FramesStart + i + 4] != 0f ? 1 : 0);
                ikp.Stretch = (byte)(floats[tl.FramesStart + i + 5] != 0f ? 1 : 0);
            }
            ws.IkPoses[idx] = ikp;
        }

        private static void ApplyTransformConstraint(
            ref SpineSkeletonBlob blob, ref SpineTimelineData tl, float time, float alpha,
            SpineMixFrom from, bool markTouched, ref SpinePoseWorkspace ws)
        {
            int idx = tl.TargetIndex;
            ref var tfd = ref blob.TransformConstraints[idx];
            if (tfd.Active == 0) return;

            var tfp = ws.TransformPoses[idx];
            if (markTouched) tfp.Touched = 1;

            ref var floats = ref blob.TimelineFloats;
            if (time < floats[tl.FramesStart])
            {
                if (from == SpineMixFrom.Setup)
                {
                    tfp.MixRotate = tfd.SetupMixRotate;
                    tfp.MixX = tfd.SetupMixX;
                    tfp.MixY = tfd.SetupMixY;
                    tfp.MixScaleX = tfd.SetupMixScaleX;
                    tfp.MixScaleY = tfd.SetupMixScaleY;
                    tfp.MixShearY = tfd.SetupMixShearY;
                }
                else if (from == SpineMixFrom.First)
                {
                    tfp.MixRotate += (tfd.SetupMixRotate - tfp.MixRotate) * alpha;
                    tfp.MixX += (tfd.SetupMixX - tfp.MixX) * alpha;
                    tfp.MixY += (tfd.SetupMixY - tfp.MixY) * alpha;
                    tfp.MixScaleX += (tfd.SetupMixScaleX - tfp.MixScaleX) * alpha;
                    tfp.MixScaleY += (tfd.SetupMixScaleY - tfp.MixScaleY) * alpha;
                    tfp.MixShearY += (tfd.SetupMixShearY - tfp.MixShearY) * alpha;
                }
                ws.TransformPoses[idx] = tfp;
                return;
            }

            int i = SearchFrames(ref floats, tl.FramesStart, tl.FrameCount, 7, time);
            int curveType = (int)floats[tl.CurvesStart + (i / 7)];
            float r, x, y, sx, sy, sh;
            if (curveType == LINEAR)
            {
                float before = floats[tl.FramesStart + i];
                r = floats[tl.FramesStart + i + 1];
                x = floats[tl.FramesStart + i + 2];
                y = floats[tl.FramesStart + i + 3];
                sx = floats[tl.FramesStart + i + 4];
                sy = floats[tl.FramesStart + i + 5];
                sh = floats[tl.FramesStart + i + 6];
                float t = (time - before) / (floats[tl.FramesStart + i + 7] - before);
                r += (floats[tl.FramesStart + i + 8] - r) * t;
                x += (floats[tl.FramesStart + i + 9] - x) * t;
                y += (floats[tl.FramesStart + i + 10] - y) * t;
                sx += (floats[tl.FramesStart + i + 11] - sx) * t;
                sy += (floats[tl.FramesStart + i + 12] - sy) * t;
                sh += (floats[tl.FramesStart + i + 13] - sh) * t;
            }
            else if (curveType == STEPPED)
            {
                r = floats[tl.FramesStart + i + 1];
                x = floats[tl.FramesStart + i + 2];
                y = floats[tl.FramesStart + i + 3];
                sx = floats[tl.FramesStart + i + 4];
                sy = floats[tl.FramesStart + i + 5];
                sh = floats[tl.FramesStart + i + 6];
            }
            else
            {
                r = GetBezierValue(ref floats, tl.FramesStart, tl.CurvesStart, 7, time, i, 1, curveType - BEZIER);
                x = GetBezierValue(ref floats, tl.FramesStart, tl.CurvesStart, 7, time, i, 2, curveType + BEZIER_SIZE - BEZIER);
                y = GetBezierValue(ref floats, tl.FramesStart, tl.CurvesStart, 7, time, i, 3, curveType + BEZIER_SIZE * 2 - BEZIER);
                sx = GetBezierValue(ref floats, tl.FramesStart, tl.CurvesStart, 7, time, i, 4, curveType + BEZIER_SIZE * 3 - BEZIER);
                sy = GetBezierValue(ref floats, tl.FramesStart, tl.CurvesStart, 7, time, i, 5, curveType + BEZIER_SIZE * 4 - BEZIER);
                sh = GetBezierValue(ref floats, tl.FramesStart, tl.CurvesStart, 7, time, i, 6, curveType + BEZIER_SIZE * 5 - BEZIER);
            }

            if (from == SpineMixFrom.Setup)
            {
                tfp.MixRotate = tfd.SetupMixRotate + (r - tfd.SetupMixRotate) * alpha;
                tfp.MixX = tfd.SetupMixX + (x - tfd.SetupMixX) * alpha;
                tfp.MixY = tfd.SetupMixY + (y - tfd.SetupMixY) * alpha;
                tfp.MixScaleX = tfd.SetupMixScaleX + (sx - tfd.SetupMixScaleX) * alpha;
                tfp.MixScaleY = tfd.SetupMixScaleY + (sy - tfd.SetupMixScaleY) * alpha;
                tfp.MixShearY = tfd.SetupMixShearY + (sh - tfd.SetupMixShearY) * alpha;
            }
            else
            {
                tfp.MixRotate += (r - tfp.MixRotate) * alpha;
                tfp.MixX += (x - tfp.MixX) * alpha;
                tfp.MixY += (y - tfp.MixY) * alpha;
                tfp.MixScaleX += (sx - tfp.MixScaleX) * alpha;
                tfp.MixScaleY += (sy - tfp.MixScaleY) * alpha;
                tfp.MixShearY += (sh - tfp.MixShearY) * alpha;
            }
            ws.TransformPoses[idx] = tfp;
        }

        private static void ApplyDrawOrder(
            ref SpineSkeletonBlob blob, ref SpineTimelineData tl, float time,
            SpineMixFrom from, bool mixOut, ref SpinePoseWorkspace ws)
        {
            int slotCount = ws.DrawOrder.Length;
            if (mixOut || time < blob.TimelineFloats[tl.FramesStart])
            {
                if (from != SpineMixFrom.Current)
                {
                    for (int s = 0; s < slotCount; s++)
                        ws.DrawOrder[s] = s;
                }
                return;
            }

            int frame = SearchFrames(ref blob.TimelineFloats, tl.FramesStart, tl.FrameCount, 1, time);
            int offset = tl.IntDataStart + frame * slotCount;
            for (int s = 0; s < slotCount; s++)
                ws.DrawOrder[s] = blob.TimelineInts[offset + s];
        }

        // ---- Action Event Firing (called in SimulationSystemGroup) ----

        public static void CollectAnimationEvents(
            ref SpineSkeletonBlob blob,
            int animIndex,
            float lastTime,
            float time,
            bool loop,
            ref DynamicBuffer<SpineEventBufferElement> outEvents)
        {
            if (animIndex < 0 || animIndex >= blob.Animations.Length)
                return;

            ref var anim = ref blob.Animations[animIndex];
            if (anim.EventTimelineIndex < 0)
                return;

            float duration = anim.Duration;
            if (loop && duration > 0f)
            {
                time %= duration;
                if (lastTime > 0f) lastTime %= duration;
            }

            ref var tl = ref blob.Timelines[anim.EventTimelineIndex];
            if (tl.FrameCount > 0)
                FireEventTimeline(ref blob, ref tl, lastTime, time, ref outEvents);
        }

        private static void FireEventTimeline(
            ref SpineSkeletonBlob blob,
            ref SpineTimelineData tl,
            float lastTime,
            float time,
            ref DynamicBuffer<SpineEventBufferElement> outEvents)
        {
            ref var floats = ref blob.TimelineFloats;
            int frameCount = tl.FrameCount;
            int framesStart = tl.FramesStart;

            if (lastTime > time)
            {
                // Loop wrapped around: fire events in (lastTime, +inf) then [-1, time]
                FireEventTimelineRange(ref blob, ref tl, lastTime, float.MaxValue, ref outEvents);
                lastTime = -1f;
            }
            else if (lastTime >= floats[framesStart + frameCount - 1])
            {
                return;
            }

            FireEventTimelineRange(ref blob, ref tl, lastTime, time, ref outEvents);
        }

        private static void FireEventTimelineRange(
            ref SpineSkeletonBlob blob,
            ref SpineTimelineData tl,
            float lastTime,
            float time,
            ref DynamicBuffer<SpineEventBufferElement> outEvents)
        {
            ref var floats = ref blob.TimelineFloats;
            int frameCount = tl.FrameCount;
            int framesStart = tl.FramesStart;

            if (time < floats[framesStart])
                return;

            int i;
            if (lastTime < floats[framesStart])
            {
                i = 0;
            }
            else
            {
                i = SearchFrames(ref floats, framesStart, frameCount, 1, lastTime) + 1;
                if (i < frameCount)
                {
                    float frameTime = floats[framesStart + i];
                    while (i > 0 && floats[framesStart + i - 1] == frameTime)
                        i--;
                }
            }

            for (; i < frameCount && time >= floats[framesStart + i]; i++)
            {
                ref var evKey = ref blob.EventKeys[tl.IntDataStart + i];
                FixedString64Bytes name = default;
                int nameHash = 0;
                if (evKey.EventDataIndex >= 0 && evKey.EventDataIndex < blob.Events.Length)
                {
                    ref var evData = ref blob.Events[evKey.EventDataIndex];
                    name = evData.Name;
                    nameHash = evData.NameHash;
                }

                outEvents.Add(new SpineEventBufferElement
                {
                    EventDataIndex = evKey.EventDataIndex,
                    NameHash = nameHash,
                    Name = name,
                    Time = evKey.Time,
                    IntValue = evKey.IntValue,
                    FloatValue = evKey.FloatValue,
                    StringValue = evKey.StringValue
                });
            }
        }
    }
}
