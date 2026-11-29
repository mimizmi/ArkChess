using Unity.Burst;
using Unity.Mathematics;

namespace SpineDots
{
    /// <summary>
    /// Burst-compiled Spine 4.3 Skeleton world transform, IK constraint, and Transform constraint solver.
    /// Executes in the exact topological order baked from Skeleton.UpdateCache().
    /// </summary>
    [BurstCompile]
    public static class SpinePoseSolver
    {
        private const float DegRad = math.PI / 180f;
        private const float RadDeg = 180f / math.PI;
        private const float PI = math.PI;
        private const float PI2 = math.PI * 2f;
        private const float Epsilon = 1e-6f;
        private const float EpsilonSq = 1e-12f;

        public static void UpdateWorldTransform(ref SpineSkeletonBlob blob, ref SpinePoseWorkspace ws)
        {
            ws.UpdateId++;
            int opCount = blob.UpdateOps.Length;
            for (int i = 0; i < opCount; i++)
            {
                ref var op = ref blob.UpdateOps[i];
                switch (op.Type)
                {
                    case SpineUpdateOpType.Bone:
                        if (ws.Bones[op.Index].WorldUpdateId != ws.UpdateId)
                            UpdateBoneWorldTransform(ref blob, op.Index, ref ws);
                        break;
                    case SpineUpdateOpType.IkConstraint:
                        ApplyIkConstraint(ref blob, op.Index, ref ws);
                        break;
                    case SpineUpdateOpType.TransformConstraint:
                        ApplyTransformConstraint(ref blob, op.Index, ref ws);
                        break;
                }
            }
        }

        private static void UpdateBoneWorldTransform(ref SpineSkeletonBlob blob, int boneIdx, ref SpinePoseWorkspace ws)
        {
            var bp = ws.Bones[boneIdx];
            if (bp.LocalUpdateId == ws.UpdateId)
            {
                UpdateBoneLocalTransform(ref blob, boneIdx, ref ws);
                bp = ws.Bones[boneIdx];
            }
            else
            {
                bp.WorldUpdateId = ws.UpdateId;
            }

            ref var bd = ref blob.Bones[boneIdx];
            float sx = ws.SkeletonScaleX;
            float sy = ws.SkeletonScaleY;

            if (bd.ParentIndex < 0)
            {
                float rx = (bp.Rotation + bp.ShearX) * DegRad;
                float ry = (bp.Rotation + 90f + bp.ShearY) * DegRad;
                bp.A = math.cos(rx) * bp.ScaleX * sx;
                bp.B = math.cos(ry) * bp.ScaleY * sx;
                bp.C = math.sin(rx) * bp.ScaleX * sy;
                bp.D = math.sin(ry) * bp.ScaleY * sy;
                bp.WorldX = bp.X * sx;
                bp.WorldY = bp.Y * sy;
                ws.Bones[boneIdx] = bp;
                return;
            }

            var parent = ws.Bones[bd.ParentIndex];
            float pa = parent.A, pb = parent.B, pc = parent.C, pd = parent.D;
            bp.WorldX = pa * bp.X + pb * bp.Y + parent.WorldX;
            bp.WorldY = pc * bp.X + pd * bp.Y + parent.WorldY;

            switch (bp.Inherit)
            {
                case SpineInheritMode.Normal:
                {
                    float rx = (bp.Rotation + bp.ShearX) * DegRad;
                    float ry = (bp.Rotation + 90f + bp.ShearY) * DegRad;
                    float la = math.cos(rx) * bp.ScaleX;
                    float lb = math.cos(ry) * bp.ScaleY;
                    float lc = math.sin(rx) * bp.ScaleX;
                    float ld = math.sin(ry) * bp.ScaleY;
                    bp.A = pa * la + pb * lc;
                    bp.B = pa * lb + pb * ld;
                    bp.C = pc * la + pd * lc;
                    bp.D = pc * lb + pd * ld;
                    break;
                }
                case SpineInheritMode.OnlyTranslation:
                {
                    float rx = (bp.Rotation + bp.ShearX) * DegRad;
                    float ry = (bp.Rotation + 90f + bp.ShearY) * DegRad;
                    bp.A = math.cos(rx) * bp.ScaleX * sx;
                    bp.B = math.cos(ry) * bp.ScaleY * sx;
                    bp.C = math.sin(rx) * bp.ScaleX * sy;
                    bp.D = math.sin(ry) * bp.ScaleY * sy;
                    break;
                }
                case SpineInheritMode.NoRotationOrReflection:
                {
                    float sxi = 1f / sx, syi = 1f / sy;
                    pa *= sxi;
                    pc *= syi;
                    float s = pa * pa + pc * pc, r;
                    if (s > EpsilonSq)
                    {
                        s = math.abs(pa * pd * syi - pb * sxi * pc) / s;
                        pb = pc * s;
                        pd = pa * s;
                        r = bp.Rotation - math.atan2(pc, pa) * RadDeg;
                    }
                    else
                    {
                        pa = 0f;
                        pc = 0f;
                        r = bp.Rotation - 90f + math.atan2(pd, pb) * RadDeg;
                    }
                    float rx = (r + bp.ShearX) * DegRad;
                    float ry = (r + bp.ShearY + 90f) * DegRad;
                    float la = math.cos(rx) * bp.ScaleX;
                    float lb = math.cos(ry) * bp.ScaleY;
                    float lc = math.sin(rx) * bp.ScaleX;
                    float ld = math.sin(ry) * bp.ScaleY;
                    bp.A = (pa * la - pb * lc) * sx;
                    bp.B = (pa * lb - pb * ld) * sx;
                    bp.C = (pc * la + pd * lc) * sy;
                    bp.D = (pc * lb + pd * ld) * sy;
                    break;
                }
                case SpineInheritMode.NoScale:
                case SpineInheritMode.NoScaleOrReflection:
                {
                    float sxi = 1f / sx, syi = 1f / sy;
                    float r = bp.Rotation * DegRad;
                    float cos = math.cos(r), sin = math.sin(r);
                    float za = (pa * cos + pb * sin) * sxi;
                    float zc = (pc * cos + pd * sin) * syi;
                    float s = 1f / math.sqrt(za * za + zc * zc);
                    za *= s;
                    zc *= s;
                    float zb = -zc, zd = za;
                    if (bp.Inherit == SpineInheritMode.NoScale && (pa * pd - pb * pc < 0f) != ((sx < 0f) != (sy < 0f)))
                    {
                        zb = -zb;
                        zd = -zd;
                    }
                    float rx = bp.ShearX * DegRad;
                    float ry = (90f + bp.ShearY) * DegRad;
                    float la = math.cos(rx) * bp.ScaleX;
                    float lb = math.cos(ry) * bp.ScaleY;
                    float lc = math.sin(rx) * bp.ScaleX;
                    float ld = math.sin(ry) * bp.ScaleY;
                    bp.A = (za * la + zb * lc) * sx;
                    bp.B = (za * lb + zb * ld) * sx;
                    bp.C = (zc * la + zd * lc) * sy;
                    bp.D = (zc * lb + zd * ld) * sy;
                    break;
                }
            }

            ws.Bones[boneIdx] = bp;
        }

        private static void UpdateBoneLocalTransform(ref SpineSkeletonBlob blob, int boneIdx, ref SpinePoseWorkspace ws)
        {
            var bp = ws.Bones[boneIdx];
            bp.LocalUpdateId = 0;
            bp.WorldUpdateId = ws.UpdateId;

            ref var bd = ref blob.Bones[boneIdx];
            float sx = ws.SkeletonScaleX, sy = ws.SkeletonScaleY;

            if (bd.ParentIndex < 0)
            {
                float sxi = 1f / sx, syi = 1f / sy;
                bp.X = bp.WorldX * sxi;
                bp.Y = bp.WorldY * syi;
                DecomposeLocal(ref bp, bp.A * sxi, bp.B * sxi, bp.C * syi, bp.D * syi, 0f);
                ws.Bones[boneIdx] = bp;
                return;
            }

            var parent = ws.Bones[bd.ParentIndex];
            float pa = parent.A, pb = parent.B, pc = parent.C, pd = parent.D;
            float pad = pa * pd - pb * pc, pid = 1f / pad;
            float ia = pd * pid, ib = pb * pid, ic = pc * pid, id = pa * pid;
            float dx = bp.WorldX - parent.WorldX, dy = bp.WorldY - parent.WorldY;
            bp.X = dx * ia - dy * ib;
            bp.Y = dy * id - dx * ic;

            switch (bp.Inherit)
            {
                case SpineInheritMode.Normal:
                    DecomposeLocal(ref bp, ia * bp.A - ib * bp.C, ia * bp.B - ib * bp.D, id * bp.C - ic * bp.A, id * bp.D - ic * bp.B, 0f);
                    break;
                case SpineInheritMode.OnlyTranslation:
                {
                    float sxi = 1f / sx, syi = 1f / sy;
                    DecomposeLocal(ref bp, bp.A * sxi, bp.B * sxi, bp.C * syi, bp.D * syi, 0f);
                    break;
                }
                case SpineInheritMode.NoRotationOrReflection:
                {
                    float sxi = 1f / sx, syi = 1f / sy;
                    pa *= sxi;
                    pc *= syi;
                    float wa = bp.A * sxi, wb = bp.B * sxi, wc = bp.C * syi, wd = bp.D * syi;
                    float s = 1f / (pa * pa + pc * pc), det = 1f / math.abs(pad * sxi * syi);
                    DecomposeLocal(ref bp, (pa * wa + pc * wc) * s, (pa * wb + pc * wd) * s, (pa * wc - pc * wa) * det, (pa * wd - pc * wb) * det,
                        math.atan2(pc, pa) * RadDeg);
                    break;
                }
                case SpineInheritMode.NoScale:
                case SpineInheritMode.NoScaleOrReflection:
                {
                    float sxi = 1f / sx, syi = 1f / sy;
                    float wa = bp.A * sxi, wb = bp.B * sxi, wc = bp.C * syi, wd = bp.D * syi;
                    float tx = pd * bp.A - pb * bp.C, ty = pa * bp.C - pc * bp.A;
                    if (pad < 0f) { tx = -tx; ty = -ty; }
                    float r = math.atan2(ty, tx) * RadDeg;
                    bp.Rotation = r;
                    r *= DegRad;
                    float cos = math.cos(r), sin = math.sin(r);
                    float za = (pa * cos + pb * sin) * sxi;
                    float zc = (pc * cos + pd * sin) * syi;
                    float s = 1f / math.sqrt(za * za + zc * zc);
                    za *= s;
                    zc *= s;
                    float si = bp.Inherit == SpineInheritMode.NoScale && (pad < 0f) != ((sx < 0f) != (sy < 0f)) ? -1f : 1f;
                    DecomposeLocalNoRot(ref bp, za * wa + zc * wc, za * wb + zc * wd, (za * wc - zc * wa) * si, (za * wd - zc * wb) * si);
                    break;
                }
            }

            ws.Bones[boneIdx] = bp;
        }

        private static void DecomposeLocalNoRot(ref BoneRuntimePose bp, float ra, float rb, float rc, float rd)
        {
            float x = ra * ra + rc * rc, y = rb * rb + rd * rd;
            if (x > EpsilonSq)
            {
                bp.ShearX = math.atan2(rc, ra) * RadDeg;
                bp.ScaleX = math.sqrt(x);
            }
            else
            {
                bp.ShearX = 0f;
                bp.ScaleX = 0f;
            }
            bp.ScaleY = math.sqrt(y);
            if (y > EpsilonSq)
            {
                bp.ShearY = math.atan2(rd, rb) * RadDeg;
                if (ra * rd - rb * rc < 0f)
                {
                    bp.ScaleY = -bp.ScaleY;
                    bp.ShearY += 90f;
                }
                else
                    bp.ShearY -= 90f;
                if (bp.ShearY > 180f) bp.ShearY -= 360f;
                else if (bp.ShearY <= -180f) bp.ShearY += 360f;
            }
            else
                bp.ShearY = 0f;
        }

        private static void DecomposeLocal(ref BoneRuntimePose bp, float ra, float rb, float rc, float rd, float ro)
        {
            bp.ShearX = 0f;
            float x = ra * ra + rc * rc, y = rb * rb + rd * rd;
            if (x > EpsilonSq)
            {
                float r = math.atan2(rc, ra) * RadDeg;
                bp.Rotation = r + ro;
                bp.ScaleX = math.sqrt(x);
                bp.ScaleY = math.sqrt(y);
                if (y > EpsilonSq)
                {
                    bp.ShearY = math.atan2(rd, rb) * RadDeg;
                    if (ra * rd - rb * rc < 0f)
                    {
                        bp.ScaleY = -bp.ScaleY;
                        bp.ShearY += 90f - r;
                    }
                    else
                        bp.ShearY -= 90f + r;
                    if (bp.ShearY > 180f) bp.ShearY -= 360f;
                    else if (bp.ShearY <= -180f) bp.ShearY += 360f;
                }
                else
                    bp.ShearY = 0f;
            }
            else
            {
                bp.ScaleX = 0f;
                bp.ScaleY = math.sqrt(y);
                bp.ShearY = 0f;
                bp.Rotation = y > EpsilonSq ? math.atan2(rd, rb) * RadDeg - 90f + ro : ro;
            }
        }

        private static void ModifyLocal(ref SpineSkeletonBlob blob, int boneIdx, ref SpinePoseWorkspace ws)
        {
            var bp = ws.Bones[boneIdx];
            if (bp.LocalUpdateId == ws.UpdateId)
            {
                UpdateBoneLocalTransform(ref blob, boneIdx, ref ws);
                bp = ws.Bones[boneIdx];
            }
            bp.WorldUpdateId = 0;
            ws.Bones[boneIdx] = bp;
            ResetWorld(ref blob, boneIdx, ref ws);
        }

        private static void ModifyWorld(ref SpineSkeletonBlob blob, int boneIdx, ref SpinePoseWorkspace ws)
        {
            var bp = ws.Bones[boneIdx];
            bp.LocalUpdateId = ws.UpdateId;
            bp.WorldUpdateId = ws.UpdateId;
            ws.Bones[boneIdx] = bp;
            ResetWorld(ref blob, boneIdx, ref ws);
        }

        private static void ResetWorld(ref SpineSkeletonBlob blob, int boneIdx, ref SpinePoseWorkspace ws)
        {
            ref var bd = ref blob.Bones[boneIdx];
            int start = bd.ChildrenStart;
            int end = start + bd.ChildrenCount;
            for (int i = start; i < end; i++)
            {
                int childIdx = blob.BoneChildren[i];
                var child = ws.Bones[childIdx];
                if (child.WorldUpdateId == ws.UpdateId)
                {
                    if (child.LocalUpdateId == ws.UpdateId)
                    {
                        UpdateBoneLocalTransform(ref blob, childIdx, ref ws);
                        child = ws.Bones[childIdx];
                    }
                    child.WorldUpdateId = 0;
                    ws.Bones[childIdx] = child;
                    ResetWorld(ref blob, childIdx, ref ws);
                }
            }
        }

        // ---- IK Constraint (1-bone & 2-bone, Spine 4.3) ----

        private static void ApplyIkConstraint(ref SpineSkeletonBlob blob, int ikIdx, ref SpinePoseWorkspace ws)
        {
            var p = ws.IkPoses[ikIdx];
            if (p.Mix == 0f) return;

            ref var data = ref blob.IkConstraints[ikIdx];
            var target = ws.Bones[data.TargetBoneIndex];

            if (data.Bone1Index < 0)
            {
                ApplyIk1(ref blob, data.Bone0Index, target.WorldX, target.WorldY,
                    p.Compress != 0, p.Stretch != 0, data.ScaleYMode, p.Mix, ref ws);
            }
            else
            {
                ApplyIk2(ref blob, data.Bone0Index, data.Bone1Index, target.WorldX, target.WorldY,
                    p.BendDirection, p.Stretch != 0, data.ScaleYMode, p.Softness, p.Mix, ref ws);
            }
        }

        private static void ApplyIk1(
            ref SpineSkeletonBlob blob, int boneIdx, float targetX, float targetY,
            bool compress, bool stretch, SpineScaleYMode scaleY, float mix, ref SpinePoseWorkspace ws)
        {
            ModifyLocal(ref blob, boneIdx, ref ws);
            var bone = ws.Bones[boneIdx];
            ref var boneData = ref blob.Bones[boneIdx];
            if (boneData.ParentIndex < 0) return;

            var p = ws.Bones[boneData.ParentIndex];
            float pa = p.A, pb = p.B, pc = p.C, pd = p.D;
            float rotationIK = -bone.ShearX - bone.Rotation;
            float tx, ty;

            switch (bone.Inherit)
            {
                case SpineInheritMode.OnlyTranslation:
                    tx = (targetX - bone.WorldX) * math.sign(ws.SkeletonScaleX);
                    ty = (targetY - bone.WorldY) * math.sign(ws.SkeletonScaleY);
                    break;
                case SpineInheritMode.NoRotationOrReflection:
                {
                    float s = math.abs(pa * pd - pb * pc) / math.max(Epsilon, pa * pa + pc * pc);
                    float sa = pa / ws.SkeletonScaleX;
                    float sc = pc / ws.SkeletonScaleY;
                    pb = -sc * s * ws.SkeletonScaleX;
                    pd = sa * s * ws.SkeletonScaleY;
                    rotationIK += math.atan2(sc, sa) * RadDeg;
                    goto default;
                }
                default:
                {
                    float x = targetX - p.WorldX, y = targetY - p.WorldY;
                    float d = pa * pd - pb * pc;
                    if (math.abs(d) <= Epsilon)
                    {
                        tx = 0f;
                        ty = 0f;
                    }
                    else
                    {
                        tx = (x * pd - y * pb) / d - bone.X;
                        ty = (y * pa - x * pc) / d - bone.Y;
                    }
                    break;
                }
            }

            rotationIK += math.atan2(ty, tx) * RadDeg;
            if (bone.ScaleX < 0f) rotationIK += 180f;
            if (rotationIK > 180f) rotationIK -= 360f;
            else if (rotationIK <= -180f) rotationIK += 360f;
            bone.Rotation += rotationIK * mix;

            if (compress || stretch)
            {
                if (bone.Inherit == SpineInheritMode.NoScale || bone.Inherit == SpineInheritMode.NoScaleOrReflection)
                {
                    tx = targetX - bone.WorldX;
                    ty = targetY - bone.WorldY;
                }
                float b = boneData.Length * bone.ScaleX;
                if (b > Epsilon)
                {
                    float dd = tx * tx + ty * ty;
                    if ((compress && dd < b * b) || (stretch && dd > b * b))
                    {
                        float s = (math.sqrt(dd) / b - 1f) * mix + 1f;
                        bone.ScaleX *= s;
                        if (scaleY == SpineScaleYMode.Uniform)
                            bone.ScaleY *= s;
                        else if (scaleY == SpineScaleYMode.Volume)
                            bone.ScaleY /= s < 0.7f ? 0.25f + 0.642857f * s : s;
                    }
                }
            }

            ws.Bones[boneIdx] = bone;
        }

        private static void ApplyIk2(
            ref SpineSkeletonBlob blob, int parentIdx, int childIdx, float targetX, float targetY,
            int bendDir, bool stretch, SpineScaleYMode scaleY, float softness, float mix, ref SpinePoseWorkspace ws)
        {
            var parent = ws.Bones[parentIdx];
            var child = ws.Bones[childIdx];
            if (parent.Inherit != SpineInheritMode.Normal || child.Inherit != SpineInheritMode.Normal) return;

            ModifyLocal(ref blob, parentIdx, ref ws);
            ModifyLocal(ref blob, childIdx, ref ws);
            parent = ws.Bones[parentIdx];
            child = ws.Bones[childIdx];

            ref var parentData = ref blob.Bones[parentIdx];
            ref var childData = ref blob.Bones[childIdx];
            if (parentData.ParentIndex < 0) return;

            float px = parent.X, py = parent.Y, psx = parent.ScaleX, psy = parent.ScaleY, csx = child.ScaleX;
            int os1, os2, s2;
            if (psx < 0f) { psx = -psx; os1 = 180; s2 = -1; }
            else { os1 = 0; s2 = 1; }
            if (psy < 0f) { psy = -psy; s2 = -s2; }
            if (csx < 0f) { csx = -csx; os2 = 180; }
            else os2 = 0;

            float cwx, cwy, a = parent.A, b = parent.B, c = parent.C, d = parent.D;
            bool u = math.abs(psx - psy) <= Epsilon;
            if (!u || stretch)
            {
                child.Y = 0f;
                cwx = a * child.X + parent.WorldX;
                cwy = c * child.X + parent.WorldY;
            }
            else
            {
                cwx = a * child.X + b * child.Y + parent.WorldX;
                cwy = c * child.X + d * child.Y + parent.WorldY;
            }

            var pp = ws.Bones[parentData.ParentIndex];
            a = pp.A; b = pp.B; c = pp.C; d = pp.D;
            float id = a * d - b * c, x = cwx - pp.WorldX, y = cwy - pp.WorldY;
            id = math.abs(id) <= Epsilon ? 0f : 1f / id;
            float dx = (x * d - y * b) * id - px, dy = (y * a - x * c) * id - py;
            float l1 = math.sqrt(dx * dx + dy * dy), l2 = childData.Length * csx, a1, a2;

            if (l1 < Epsilon)
            {
                ws.Bones[parentIdx] = parent;
                ws.Bones[childIdx] = child;
                ApplyIk1(ref blob, parentIdx, targetX, targetY, false, stretch, SpineScaleYMode.None, mix, ref ws);
                child = ws.Bones[childIdx];
                child.Rotation = 0f;
                ws.Bones[childIdx] = child;
                return;
            }

            x = targetX - pp.WorldX;
            y = targetY - pp.WorldY;
            float tx = (x * d - y * b) * id - px, ty = (y * a - x * c) * id - py;
            float dd = tx * tx + ty * ty;

            if (softness != 0f)
            {
                softness *= psx * (csx + 1f) * 0.5f;
                float td = math.sqrt(dd), sd = td - l1 - l2 * psx + softness;
                if (sd > 0f)
                {
                    float p = math.min(1f, sd / (softness * 2f)) - 1f;
                    p = (sd - softness * (1f - p * p)) / td;
                    tx -= p * tx;
                    ty -= p * ty;
                    dd = tx * tx + ty * ty;
                }
            }

            if (u)
            {
                l2 *= psx;
                float cos = (dd - l1 * l1 - l2 * l2) / (2f * l1 * l2);
                if (cos < -1f)
                {
                    cos = -1f;
                    a2 = PI * bendDir;
                }
                else if (cos > 1f)
                {
                    cos = 1f;
                    a2 = 0f;
                    if (stretch)
                    {
                        a = (math.sqrt(dd) / (l1 + l2) - 1f) * mix + 1f;
                        parent.ScaleX *= a;
                        if (scaleY == SpineScaleYMode.Uniform)
                            parent.ScaleY *= a;
                        else if (scaleY == SpineScaleYMode.Volume)
                            parent.ScaleY /= a < 0.7f ? 0.25f + 0.642857f * a : a;
                    }
                }
                else
                    a2 = math.acos(cos) * bendDir;

                a = l1 + l2 * cos;
                b = l2 * math.sin(a2);
                a1 = math.atan2(ty * a - tx * b, tx * a + ty * b);
            }
            else
            {
                a = psx * l2;
                b = psy * l2;
                float aa = a * a, bb = b * b, ta = math.atan2(ty, tx);
                c = bb * l1 * l1 + aa * dd - aa * bb;
                float c1 = -2f * bb * l1, c2 = bb - aa;
                d = c1 * c1 - 4f * c2 * c;
                if (d >= 0f)
                {
                    float q = math.sqrt(d);
                    if (c1 < 0f) q = -q;
                    q = -(c1 + q) * 0.5f;
                    float r0 = q / c2, r1 = c / q;
                    float r = math.abs(r0) < math.abs(r1) ? r0 : r1;
                    r0 = dd - r * r;
                    if (r0 >= 0f)
                    {
                        y = math.sqrt(r0) * bendDir;
                        a1 = ta - math.atan2(y, r);
                        a2 = math.atan2(y / psy, (r - l1) / psx);
                        goto doneAngles;
                    }
                }
                float minAngle = PI, minX = l1 - a, minDist = minX * minX, minY = 0f;
                float maxAngle = 0f, maxX = l1 + a, maxDist = maxX * maxX, maxY = 0f;
                c = -a * l1 / (aa - bb);
                if (c >= -1f && c <= 1f)
                {
                    c = math.acos(c);
                    x = a * math.cos(c) + l1;
                    y = b * math.sin(c);
                    d = x * x + y * y;
                    if (d < minDist) { minAngle = c; minDist = d; minX = x; minY = y; }
                    if (d > maxDist) { maxAngle = c; maxDist = d; maxX = x; maxY = y; }
                }
                if (dd <= (minDist + maxDist) * 0.5f)
                {
                    a1 = ta - math.atan2(minY * bendDir, minX);
                    a2 = minAngle * bendDir;
                }
                else
                {
                    a1 = ta - math.atan2(maxY * bendDir, maxX);
                    a2 = maxAngle * bendDir;
                }
            }

            doneAngles:
            float os = math.atan2(child.Y, child.X) * s2;
            a1 = (a1 - os) * RadDeg + os1 - parent.Rotation;
            if (a1 > 180f) a1 -= 360f;
            else if (a1 <= -180f) a1 += 360f;
            parent.Rotation += a1 * mix;

            a2 = ((a2 + os) * RadDeg - child.ShearX) * s2 + os2 - child.Rotation;
            if (a2 > 180f) a2 -= 360f;
            else if (a2 <= -180f) a2 += 360f;
            child.Rotation += a2 * mix;

            ws.Bones[parentIdx] = parent;
            ws.Bones[childIdx] = child;
        }

        // ---- Transform Constraint (Spine 4.3 FromProperty -> ToProperty) ----

        private static void ApplyTransformConstraint(ref SpineSkeletonBlob blob, int tfIdx, ref SpinePoseWorkspace ws)
        {
            var p = ws.TransformPoses[tfIdx];
            if (p.MixRotate == 0f && p.MixX == 0f && p.MixY == 0f &&
                p.MixScaleX == 0f && p.MixScaleY == 0f && p.MixShearY == 0f)
                return;

            ref var data = ref blob.TransformConstraints[tfIdx];
            bool localSource = data.LocalSource != 0;
            bool localTarget = data.LocalTarget != 0;
            bool additive = data.Additive != 0;
            bool clamp = data.Clamp != 0;

            if (localSource && ws.Bones[data.SourceBoneIndex].LocalUpdateId == ws.UpdateId)
                UpdateBoneLocalTransform(ref blob, data.SourceBoneIndex, ref ws);

            var source = ws.Bones[data.SourceBoneIndex];

            int bStart = data.BonesStart;
            int bEnd = bStart + data.BonesCount;
            int fStart = data.FromPropsStart;
            int fEnd = fStart + data.FromPropsCount;

            for (int b = bStart; b < bEnd; b++)
            {
                int boneIdx = blob.TransformConstraintBones[b];
                if (localTarget) ModifyLocal(ref blob, boneIdx, ref ws);
                else ModifyWorld(ref blob, boneIdx, ref ws);

                var bone = ws.Bones[boneIdx];

                for (int f = fStart; f < fEnd; f++)
                {
                    ref var from = ref blob.TransformFromProps[f];
                    float value = ReadFromProp(from.PropType, ref data, in source, localSource, ws.SkeletonScaleX, ws.SkeletonScaleY) - from.Offset;

                    int tStart = from.ToStart;
                    int tEnd = tStart + from.ToCount;
                    for (int t = tStart; t < tEnd; t++)
                    {
                        ref var to = ref blob.TransformToProps[t];
                        float mix = ReadToMix(to.PropType, in p);
                        if (mix == 0f) continue;

                        float clamped = to.Offset + value * to.Scale;
                        if (clamp)
                        {
                            clamped = to.Offset < to.Max
                                ? math.clamp(clamped, to.Offset, to.Max)
                                : math.clamp(clamped, to.Max, to.Offset);
                        }

                        ApplyToProp(to.PropType, mix, ref bone, clamped, localTarget, additive, ws.SkeletonScaleX, ws.SkeletonScaleY);
                    }
                }

                ws.Bones[boneIdx] = bone;
            }
        }

        private static float ReadFromProp(
            SpineTransformPropType type, ref SpineTransformConstraintData data,
            in BoneRuntimePose source, bool local, float sx, float sy)
        {
            switch (type)
            {
                case SpineTransformPropType.Rotation:
                {
                    if (local) return source.Rotation + data.OffsetRotation;
                    float val = math.atan2(source.C / sy, source.A / sx) * RadDeg
                        + ((source.A * source.D - source.B * source.C) * sx * sy > 0f ? data.OffsetRotation : -data.OffsetRotation);
                    if (val < 0f) val += 360f;
                    return val;
                }
                case SpineTransformPropType.X:
                    return local ? source.X + data.OffsetX
                        : (data.OffsetX * source.A + data.OffsetY * source.B + source.WorldX) / sx;
                case SpineTransformPropType.Y:
                    return local ? source.Y + data.OffsetY
                        : (data.OffsetX * source.C + data.OffsetY * source.D + source.WorldY) / sy;
                case SpineTransformPropType.ScaleX:
                {
                    if (local) return source.ScaleX + data.OffsetScaleX;
                    float a = source.A / sx, c = source.C / sy;
                    return math.sqrt(a * a + c * c) + data.OffsetScaleX;
                }
                case SpineTransformPropType.ScaleY:
                {
                    if (local) return source.ScaleY + data.OffsetScaleY;
                    float b = source.B / sx, d = source.D / sy;
                    return math.sqrt(b * b + d * d) + data.OffsetScaleY;
                }
                default: // ShearY
                {
                    if (local) return source.ShearY + data.OffsetShearY;
                    float ix = 1f / sx, iy = 1f / sy;
                    return (math.atan2(source.D * iy, source.B * ix) - math.atan2(source.C * iy, source.A * ix)) * RadDeg - 90f + data.OffsetShearY;
                }
            }
        }

        private static float ReadToMix(SpineTransformPropType type, in TransformRuntimePose p)
        {
            return type switch
            {
                SpineTransformPropType.Rotation => p.MixRotate,
                SpineTransformPropType.X => p.MixX,
                SpineTransformPropType.Y => p.MixY,
                SpineTransformPropType.ScaleX => p.MixScaleX,
                SpineTransformPropType.ScaleY => p.MixScaleY,
                _ => p.MixShearY
            };
        }

        private static void ApplyToProp(
            SpineTransformPropType type, float mix, ref BoneRuntimePose bone,
            float value, bool local, bool additive, float sx, float sy)
        {
            switch (type)
            {
                case SpineTransformPropType.Rotation:
                {
                    if (local)
                        bone.Rotation += (additive ? value : value - bone.Rotation) * mix;
                    else
                    {
                        float ix = 1f / sx, iy = 1f / sy;
                        float a = bone.A * ix, b = bone.B * ix, c = bone.C * iy, d = bone.D * iy;
                        value *= DegRad;
                        if (!additive) value -= math.atan2(c, a);
                        if (value > PI) value -= PI2;
                        else if (value < -PI) value += PI2;
                        value *= mix;
                        float cos = math.cos(value), sin = math.sin(value);
                        bone.A = (cos * a - sin * c) * sx;
                        bone.B = (cos * b - sin * d) * sx;
                        bone.C = (sin * a + cos * c) * sy;
                        bone.D = (sin * b + cos * d) * sy;
                    }
                    break;
                }
                case SpineTransformPropType.X:
                {
                    if (local)
                        bone.X += (additive ? value : value - bone.X) * mix;
                    else
                    {
                        if (!additive) value -= bone.WorldX / sx;
                        bone.WorldX += value * mix * sx;
                    }
                    break;
                }
                case SpineTransformPropType.Y:
                {
                    if (local)
                        bone.Y += (additive ? value : value - bone.Y) * mix;
                    else
                    {
                        if (!additive) value -= bone.WorldY / sy;
                        bone.WorldY += value * mix * sy;
                    }
                    break;
                }
                case SpineTransformPropType.ScaleX:
                {
                    if (local)
                    {
                        if (additive) bone.ScaleX *= 1f + (value - 1f) * mix;
                        else if (bone.ScaleX != 0f) bone.ScaleX += (value - bone.ScaleX) * mix;
                    }
                    else if (additive)
                    {
                        float s = 1f + (value - 1f) * mix;
                        bone.A *= s;
                        bone.C *= s;
                    }
                    else
                    {
                        float a = bone.A / sx, c = bone.C / sy, s = math.sqrt(a * a + c * c);
                        if (s != 0f)
                        {
                            s = 1f + (value - s) * mix / s;
                            bone.A *= s;
                            bone.C *= s;
                        }
                    }
                    break;
                }
                case SpineTransformPropType.ScaleY:
                {
                    if (local)
                    {
                        if (additive) bone.ScaleY *= 1f + (value - 1f) * mix;
                        else if (bone.ScaleY != 0f) bone.ScaleY += (value - bone.ScaleY) * mix;
                    }
                    else if (additive)
                    {
                        float s = 1f + (value - 1f) * mix;
                        bone.B *= s;
                        bone.D *= s;
                    }
                    else
                    {
                        float b = bone.B / sx, d = bone.D / sy, s = math.sqrt(b * b + d * d);
                        if (s != 0f)
                        {
                            s = 1f + (value - s) * mix / s;
                            bone.B *= s;
                            bone.D *= s;
                        }
                    }
                    break;
                }
                case SpineTransformPropType.ShearY:
                {
                    if (local)
                    {
                        if (!additive) value -= bone.ShearY;
                        bone.ShearY += value * mix;
                    }
                    else
                    {
                        float b = bone.B / sx, d = bone.D / sy, by = math.atan2(d, b);
                        value = (value + 90f) * DegRad;
                        if (additive)
                            value -= PI * 0.5f;
                        else
                        {
                            value -= by - math.atan2(bone.C / sy, bone.A / sx);
                            if (value > PI) value -= PI2;
                            else if (value < -PI) value += PI2;
                        }
                        value = by + value * mix;
                        float s = math.sqrt(b * b + d * d);
                        bone.B = math.cos(value) * s * sx;
                        bone.D = math.sin(value) * s * sy;
                    }
                    break;
                }
            }
        }
    }
}
