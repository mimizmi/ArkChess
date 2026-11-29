using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Mathematics;

namespace SpineDots
{
    /// <summary>
    /// Unmanaged, Burst-compatible polygon clipper matching Spine 4.3 SkeletonClipping.
    /// Supports convex polygons, concave polygons (via ear-clipping triangulation), and inverse clipping.
    /// </summary>
    [BurstCompile]
    public struct SpineClipper : IDisposable
    {
        public NativeList<float> ClippingPolygon;
        public NativeList<float> PolyVertsFlat;    // Flattened convex polygons (each closed with first vertex repeated)
        public NativeList<int2> PolyRanges;        // (start, length) into PolyVertsFlat
        public NativeList<float> ClipOutput;
        public NativeList<float> Scratch;
        public NativeList<float> InverseVertices;

        public NativeList<float> ClippedVertices;
        public NativeList<float> ClippedUVs;
        public NativeList<int> ClippedTriangles;

        // Scratch for ear-clipping triangulation
        private NativeList<int> m_TriIndices;
        private NativeList<byte> m_IsConcave;
        private NativeList<int> m_TriOut;

        public int EndSlotIndex;
        public byte IsClipping;
        public byte IsInverse;

        public SpineClipper(Allocator allocator)
        {
            ClippingPolygon = new NativeList<float>(32, allocator);
            PolyVertsFlat = new NativeList<float>(64, allocator);
            PolyRanges = new NativeList<int2>(8, allocator);
            ClipOutput = new NativeList<float>(32, allocator);
            Scratch = new NativeList<float>(32, allocator);
            InverseVertices = new NativeList<float>(64, allocator);

            ClippedVertices = new NativeList<float>(128, allocator);
            ClippedUVs = new NativeList<float>(128, allocator);
            ClippedTriangles = new NativeList<int>(192, allocator);

            m_TriIndices = new NativeList<int>(16, allocator);
            m_IsConcave = new NativeList<byte>(16, allocator);
            m_TriOut = new NativeList<int>(48, allocator);

            EndSlotIndex = -1;
            IsClipping = 0;
            IsInverse = 0;
        }

        public void ClipStart(
            ref SpineAttachmentData clipAtt,
            in NativeList<float> worldPolyVerts)
        {
            if (IsClipping != 0 || worldPolyVerts.Length < 6)
                return;

            IsClipping = 1;
            IsInverse = clipAtt.Inverse;
            EndSlotIndex = clipAtt.EndSlotIndex;

            ClippingPolygon.Clear();
            ClippingPolygon.AddRange(worldPolyVerts.AsArray());

            PolyVertsFlat.Clear();
            PolyRanges.Clear();

            bool convex = MakeClockwise(ref ClippingPolygon);
            if (convex || IsInverse != 0 || clipAtt.Convex != 0)
            {
                if (!convex) MakeConvex(ref ClippingPolygon, ref ClipOutput);
                int start = PolyVertsFlat.Length;
                PolyVertsFlat.AddRange(ClippingPolygon.AsArray());
                PolyVertsFlat.Add(ClippingPolygon[0]);
                PolyVertsFlat.Add(ClippingPolygon[1]);
                PolyRanges.Add(new int2(start, PolyVertsFlat.Length - start));
            }
            else
            {
                Triangulate(ref ClippingPolygon, ref m_TriIndices, ref m_IsConcave, ref m_TriOut);
                for (int i = 0; i < m_TriOut.Length; i += 3)
                {
                    int t0 = m_TriOut[i] << 1;
                    int t1 = m_TriOut[i + 1] << 1;
                    int t2 = m_TriOut[i + 2] << 1;
                    int start = PolyVertsFlat.Length;
                    PolyVertsFlat.Add(ClippingPolygon[t0]);
                    PolyVertsFlat.Add(ClippingPolygon[t0 + 1]);
                    PolyVertsFlat.Add(ClippingPolygon[t1]);
                    PolyVertsFlat.Add(ClippingPolygon[t1 + 1]);
                    PolyVertsFlat.Add(ClippingPolygon[t2]);
                    PolyVertsFlat.Add(ClippingPolygon[t2 + 1]);
                    PolyVertsFlat.Add(ClippingPolygon[t0]);
                    PolyVertsFlat.Add(ClippingPolygon[t0 + 1]);
                    PolyRanges.Add(new int2(start, 8));
                }
            }
        }

        public void ClipEnd(int slotIndex)
        {
            if (IsClipping != 0 && EndSlotIndex == slotIndex)
                ClipEnd();
        }

        public void ClipEnd()
        {
            if (IsClipping == 0) return;
            IsClipping = 0;
            EndSlotIndex = -1;
            PolyVertsFlat.Clear();
            PolyRanges.Clear();
        }

        public bool ClipTriangles(
            in NativeList<float> vertices,
            in NativeList<int> triangles,
            in NativeList<float> uvs)
        {
            ClippedVertices.Clear();
            ClippedUVs.Clear();
            ClippedTriangles.Clear();

            int trianglesLength = triangles.Length;
            int index = 0;

            if (IsInverse != 0)
            {
                if (PolyRanges.Length == 0) return false;
                int2 polyRange = PolyRanges[0];
                for (int i = 0; i < trianglesLength; i += 3)
                {
                    int t0 = triangles[i] << 1, t1 = triangles[i + 1] << 1, t2 = triangles[i + 2] << 1;
                    float x1 = vertices[t0], y1 = vertices[t0 + 1];
                    float x2 = vertices[t1], y2 = vertices[t1 + 1];
                    float x3 = vertices[t2], y3 = vertices[t2 + 1];

                    ClipInverse(x1, y1, x2, y2, x3, y3, polyRange.x, polyRange.y);
                    int nn = InverseVertices.Length;
                    if (nn == 0) continue;

                    float u1 = uvs[t0], v1 = uvs[t0 + 1];
                    float u2 = uvs[t1], v2 = uvs[t1 + 1];
                    float u3 = uvs[t2], v3 = uvs[t2 + 1];
                    float d0 = y2 - y3, d1 = x3 - x2, d2 = x1 - x3, d4 = y3 - y1;
                    float denom = d0 * d2 + d1 * (y1 - y3);
                    float d = math.abs(denom) > 1e-12f ? 1f / denom : 0f;

                    for (int offset = 0; offset < nn;)
                    {
                        int polygonSize = (int)InverseVertices[offset++];
                        int vertexCount = polygonSize >> 1;

                        for (int ii = 0; ii < polygonSize; ii += 2)
                        {
                            float x = InverseVertices[offset + ii], y = InverseVertices[offset + ii + 1];
                            ClippedVertices.Add(x);
                            ClippedVertices.Add(y);
                            float c0 = x - x3, c1 = y - y3;
                            float a = (d0 * c0 + d1 * c1) * d;
                            float b = (d4 * c0 + d2 * c1) * d;
                            float c = 1f - a - b;
                            ClippedUVs.Add(u1 * a + u2 * b + u3 * c);
                            ClippedUVs.Add(v1 * a + v2 * b + v3 * c);
                        }

                        for (int ii = 1; ii < vertexCount - 1; ii++)
                        {
                            ClippedTriangles.Add(index);
                            ClippedTriangles.Add(index + ii);
                            ClippedTriangles.Add(index + ii + 1);
                        }
                        index += vertexCount;
                        offset += polygonSize;
                    }
                }
                return true;
            }

            int polyCount = PolyRanges.Length;
            bool anyClipped = false;

            for (int i = 0; i < trianglesLength; i += 3)
            {
                int t0 = triangles[i] << 1, t1 = triangles[i + 1] << 1, t2 = triangles[i + 2] << 1;
                float x1 = vertices[t0], y1 = vertices[t0 + 1];
                float u1 = uvs[t0], v1 = uvs[t0 + 1];
                float x2 = vertices[t1], y2 = vertices[t1 + 1];
                float u2 = uvs[t1], v2 = uvs[t1 + 1];
                float x3 = vertices[t2], y3 = vertices[t2 + 1];
                float u3 = uvs[t2], v3 = uvs[t2 + 1];

                float d0 = 0f, d1 = 0f, d2 = 0f, d4 = 0f, d = 0f;

                for (int p = 0; p < polyCount; p++)
                {
                    int2 pr = PolyRanges[p];
                    if (ClipTriangle(x1, y1, x2, y2, x3, y3, pr.x, pr.y))
                    {
                        anyClipped = true;
                        int clipLen = ClipOutput.Length;
                        if (clipLen == 0) continue;
                        int clipCount = clipLen >> 1;
                        if (d == 0f)
                        {
                            d0 = y2 - y3;
                            d1 = x3 - x2;
                            d2 = x1 - x3;
                            d4 = y3 - y1;
                            float denom = d0 * d2 - d1 * d4;
                            d = math.abs(denom) > 1e-12f ? 1f / denom : 0f;
                        }

                        for (int ii = 0; ii < clipLen; ii += 2)
                        {
                            float x = ClipOutput[ii], y = ClipOutput[ii + 1];
                            ClippedVertices.Add(x);
                            ClippedVertices.Add(y);
                            float c0 = x - x3, c1 = y - y3;
                            float a = (d0 * c0 + d1 * c1) * d;
                            float b = (d4 * c0 + d2 * c1) * d;
                            float c = 1f - a - b;
                            ClippedUVs.Add(u1 * a + u2 * b + u3 * c);
                            ClippedUVs.Add(v1 * a + v2 * b + v3 * c);
                        }

                        for (int ii = 1; ii < clipCount - 1; ii++)
                        {
                            ClippedTriangles.Add(index);
                            ClippedTriangles.Add(index + ii);
                            ClippedTriangles.Add(index + ii + 1);
                        }
                        index += clipCount;
                    }
                    else
                    {
                        ClippedVertices.Add(x1); ClippedVertices.Add(y1);
                        ClippedVertices.Add(x2); ClippedVertices.Add(y2);
                        ClippedVertices.Add(x3); ClippedVertices.Add(y3);
                        ClippedUVs.Add(u1); ClippedUVs.Add(v1);
                        ClippedUVs.Add(u2); ClippedUVs.Add(v2);
                        ClippedUVs.Add(u3); ClippedUVs.Add(v3);
                        ClippedTriangles.Add(index);
                        ClippedTriangles.Add(index + 1);
                        ClippedTriangles.Add(index + 2);
                        index += 3;
                        break;
                    }
                }
            }

            return anyClipped;
        }

        private bool ClipTriangle(float x1, float y1, float x2, float y2, float x3, float y3, int polyStart, int polyLen)
        {
            bool clipped = false;
            bool outputIsClip = (polyLen % 4) < 2;

            Scratch.Clear();
            ClipOutput.Clear();

            if (outputIsClip)
            {
                Scratch.Add(x1); Scratch.Add(y1);
                Scratch.Add(x2); Scratch.Add(y2);
                Scratch.Add(x3); Scratch.Add(y3);
                Scratch.Add(x1); Scratch.Add(y1);
            }
            else
            {
                ClipOutput.Add(x1); ClipOutput.Add(y1);
                ClipOutput.Add(x2); ClipOutput.Add(y2);
                ClipOutput.Add(x3); ClipOutput.Add(y3);
                ClipOutput.Add(x1); ClipOutput.Add(y1);
            }

            int last = polyLen - 4;
            bool useScratchAsInput = outputIsClip;

            for (int i = 0; ; i += 2)
            {
                float edgeX = PolyVertsFlat[polyStart + i];
                float edgeY = PolyVertsFlat[polyStart + i + 1];
                float ex = edgeX - PolyVertsFlat[polyStart + i + 2];
                float ey = edgeY - PolyVertsFlat[polyStart + i + 3];

                ref var input = ref (useScratchAsInput ? ref Scratch : ref ClipOutput);
                ref var output = ref (useScratchAsInput ? ref ClipOutput : ref Scratch);
                output.Clear();

                x1 = input[0];
                y1 = input[1];
                float s1 = ey * (edgeX - x1) - ex * (edgeY - y1);

                for (int ii = 2, nn = input.Length - 2; ii <= nn; ii += 2)
                {
                    x2 = input[ii];
                    y2 = input[ii + 1];
                    float s2 = ey * (edgeX - x2) - ex * (edgeY - y2);
                    if (s1 > 0f)
                    {
                        if (s2 > 0f)
                        {
                            output.Add(x2); output.Add(y2);
                        }
                        else
                        {
                            float ix = x2 - x1, iy = y2 - y1, t = s1 / (ix * ey - iy * ex);
                            if (t >= 0f && t <= 1f)
                            {
                                output.Add(x1 + ix * t); output.Add(y1 + iy * t);
                                clipped = true;
                            }
                            else
                            {
                                output.Add(x2); output.Add(y2);
                            }
                        }
                    }
                    else if (s2 > 0f)
                    {
                        float ix = x2 - x1, iy = y2 - y1, t = s1 / (ix * ey - iy * ex);
                        if (t >= 0f && t <= 1f)
                        {
                            output.Add(x1 + ix * t); output.Add(y1 + iy * t);
                            output.Add(x2); output.Add(y2);
                            clipped = true;
                        }
                        else
                        {
                            output.Add(x2); output.Add(y2);
                        }
                    }
                    else
                    {
                        clipped = true;
                    }
                    x1 = x2;
                    y1 = y2;
                    s1 = s2;
                }

                if (output.Length == 0)
                {
                    ClipOutput.Clear();
                    return true;
                }

                output.Add(output[0]);
                output.Add(output[1]);

                if (i == last)
                {
                    if (!useScratchAsInput)
                    {
                        // Result is in Scratch; copy without closing vertex into ClipOutput
                        ClipOutput.Clear();
                        for (int k = 0; k < Scratch.Length - 2; k++)
                            ClipOutput.Add(Scratch[k]);
                    }
                    else
                    {
                        ClipOutput.Length -= 2;
                    }
                    break;
                }

                useScratchAsInput = !useScratchAsInput;
            }

            return clipped;
        }

        private void ClipInverse(float x1, float y1, float x2, float y2, float x3, float y3, int polyStart, int polyLen)
        {
            InverseVertices.Clear();
            int vLast = polyLen - 4;
            bool useScratchAsInput = (polyLen % 4) < 2;

            Scratch.Clear();
            ClipOutput.Clear();

            if (useScratchAsInput)
            {
                Scratch.Add(x1); Scratch.Add(y1);
                Scratch.Add(x2); Scratch.Add(y2);
                Scratch.Add(x3); Scratch.Add(y3);
                Scratch.Add(x1); Scratch.Add(y1);
            }
            else
            {
                ClipOutput.Add(x1); ClipOutput.Add(y1);
                ClipOutput.Add(x2); ClipOutput.Add(y2);
                ClipOutput.Add(x3); ClipOutput.Add(y3);
                ClipOutput.Add(x1); ClipOutput.Add(y1);
            }

            for (int i = 0; ; i += 2)
            {
                float edgeX = PolyVertsFlat[polyStart + i];
                float edgeY = PolyVertsFlat[polyStart + i + 1];
                float ex = edgeX - PolyVertsFlat[polyStart + i + 2];
                float ey = edgeY - PolyVertsFlat[polyStart + i + 3];

                ref var input = ref (useScratchAsInput ? ref Scratch : ref ClipOutput);
                ref var output = ref (useScratchAsInput ? ref ClipOutput : ref Scratch);
                output.Clear();

                int fragmentStart = InverseVertices.Length;
                InverseVertices.Add(0f);

                x1 = input[0];
                y1 = input[1];
                float s1 = ey * (edgeX - x1) - ex * (edgeY - y1);

                for (int ii = 2, nn = input.Length - 2; ii <= nn; ii += 2)
                {
                    x2 = input[ii];
                    y2 = input[ii + 1];
                    float s2 = ey * (edgeX - x2) - ex * (edgeY - y2);
                    if (s1 > 0f)
                    {
                        if (s2 > 0f) { output.Add(x2); output.Add(y2); }
                        else
                        {
                            float ix = x2 - x1, iy = y2 - y1, t = s1 / (ix * ey - iy * ex);
                            if (t >= 0f && t <= 1f)
                            {
                                float cx = x1 + ix * t, cy = y1 + iy * t;
                                output.Add(cx); output.Add(cy);
                                InverseVertices.Add(cx); InverseVertices.Add(cy);
                                InverseVertices.Add(x2); InverseVertices.Add(y2);
                            }
                            else { output.Add(x2); output.Add(y2); }
                        }
                    }
                    else if (s2 > 0f)
                    {
                        float ix = x2 - x1, iy = y2 - y1, t = s1 / (ix * ey - iy * ex);
                        if (t >= 0f && t <= 1f)
                        {
                            float cx = x1 + ix * t, cy = y1 + iy * t;
                            InverseVertices.Add(cx); InverseVertices.Add(cy);
                            output.Add(cx); output.Add(cy);
                            output.Add(x2); output.Add(y2);
                        }
                        else { output.Add(x2); output.Add(y2); }
                    }
                    else
                    {
                        InverseVertices.Add(x2); InverseVertices.Add(y2);
                    }
                    x1 = x2; y1 = y2; s1 = s2;
                }

                int fragmentSize = InverseVertices.Length - fragmentStart - 1;
                if (fragmentSize >= 6)
                    InverseVertices[fragmentStart] = fragmentSize;
                else
                    InverseVertices.Length = fragmentStart;

                if (output.Length == 0) break;

                output.Add(output[0]);
                output.Add(output[1]);

                if (i == vLast) break;
                useScratchAsInput = !useScratchAsInput;
            }
        }

        private static bool MakeClockwise(ref NativeList<float> polygon)
        {
            int n = polygon.Length, flips = 0;
            bool noCW = true, noCCW = true;
            float x = polygon[n - 2], y = polygon[n - 1];
            float dx = x - polygon[n - 4], dy = y - polygon[n - 3];
            float dir = dx != 0f ? dx : dy, area = 0f;

            for (int i = 0; i < n; i += 2)
            {
                float nx = polygon[i], ny = polygon[i + 1];
                float ndx = nx - x, ndy = ny - y;
                float ndir = ndx != 0f ? ndx : ndy;
                area += x * ny - nx * y;
                float cross = dx * ndy - dy * ndx;
                noCCW &= cross <= 0f;
                noCW &= cross >= 0f;
                if (dir * ndir <= 0f) flips++;
                x = nx; y = ny; dx = ndx; dy = ndy; dir = ndir;
            }

            if (area >= 0f)
            {
                for (int i = 0, lastX = n - 2, half = n >> 1; i < half; i += 2)
                {
                    float tx = polygon[i], ty = polygon[i + 1];
                    int other = lastX - i;
                    polygon[i] = polygon[other];
                    polygon[i + 1] = polygon[other + 1];
                    polygon[other] = tx;
                    polygon[other + 1] = ty;
                }
                return noCW && flips <= 2;
            }
            return noCCW && flips <= 2;
        }

        private static void MakeConvex(ref NativeList<float> polygon, ref NativeList<float> sorted)
        {
            int n = polygon.Length;
            polygon.Capacity = math.max(polygon.Capacity, n * 2);
            sorted.Resize(n, NativeArrayOptions.UninitializedMemory);
            sorted[0] = polygon[0];
            sorted[1] = polygon[1];

            for (int i = 2; i < n; i += 2)
            {
                float x = polygon[i], y = polygon[i + 1];
                int p = i - 2;
                for (; p >= 0 && (sorted[p] > x || (sorted[p] == x && sorted[p + 1] > y)); p -= 2)
                {
                    sorted[p + 2] = sorted[p];
                    sorted[p + 3] = sorted[p + 1];
                }
                sorted[p + 2] = x;
                sorted[p + 3] = y;
            }

            polygon.Resize(n * 2, NativeArrayOptions.UninitializedMemory);
            polygon[0] = sorted[0];
            polygon[1] = sorted[1];
            polygon[2] = sorted[2];
            polygon[3] = sorted[3];
            int s = 4;
            for (int i = 4; i < n; i += 2, s += 2)
            {
                float x = sorted[i], y = sorted[i + 1];
                while ((polygon[s - 2] - polygon[s - 4]) * (y - polygon[s - 3]) - (polygon[s - 1] - polygon[s - 3]) * (x - polygon[s - 4]) >= 0f)
                {
                    s -= 2;
                    if (s == 2) break;
                }
                polygon[s] = x;
                polygon[s + 1] = y;
            }
            polygon[s] = sorted[n - 4];
            polygon[s + 1] = sorted[n - 3];
            int t = s;
            s += 2;
            for (int i = n - 6; i >= 0; i -= 2, s += 2)
            {
                float x = sorted[i], y = sorted[i + 1];
                while ((polygon[s - 2] - polygon[s - 4]) * (y - polygon[s - 3]) - (polygon[s - 1] - polygon[s - 3]) * (x - polygon[s - 4]) >= 0f)
                {
                    s -= 2;
                    if (s == t) break;
                }
                polygon[s] = x;
                polygon[s + 1] = y;
            }
            polygon.Length = s - 2;
        }

        private static void Triangulate(
            ref NativeList<float> vertices,
            ref NativeList<int> indices,
            ref NativeList<byte> isConcave,
            ref NativeList<int> triangles)
        {
            int vertexCount = vertices.Length >> 1;
            indices.Resize(vertexCount, NativeArrayOptions.UninitializedMemory);
            isConcave.Resize(vertexCount, NativeArrayOptions.UninitializedMemory);
            for (int i = 0; i < vertexCount; i++) indices[i] = i;
            for (int i = 0; i < vertexCount; i++) isConcave[i] = IsConcave(i, vertexCount, ref vertices, ref indices);

            triangles.Clear();
            while (vertexCount > 3)
            {
                int previous = vertexCount - 1, i = 0, next = 1;
                while (true)
                {
                    if (isConcave[i] == 0)
                    {
                        int p1 = indices[previous] << 1, p2 = indices[i] << 1, p3 = indices[next] << 1;
                        float p1x = vertices[p1], p1y = vertices[p1 + 1];
                        float p2x = vertices[p2], p2y = vertices[p2 + 1];
                        float p3x = vertices[p3], p3y = vertices[p3 + 1];
                        bool containsConcave = false;
                        for (int ii = next + 1 < vertexCount ? next + 1 : 0; ii != previous;)
                        {
                            if (isConcave[ii] != 0)
                            {
                                int v = indices[ii] << 1;
                                float vx = vertices[v], vy = vertices[v + 1];
                                if (PositiveArea(p3x, p3y, p1x, p1y, vx, vy)
                                    && PositiveArea(p1x, p1y, p2x, p2y, vx, vy)
                                    && PositiveArea(p2x, p2y, p3x, p3y, vx, vy))
                                {
                                    containsConcave = true;
                                    break;
                                }
                            }
                            if (++ii == vertexCount) ii = 0;
                        }
                        if (!containsConcave) break;
                    }

                    if (next == 0)
                    {
                        do
                        {
                            if (isConcave[i] == 0) break;
                            i--;
                        } while (i > 0);
                        previous = i > 0 ? i - 1 : vertexCount - 1;
                        next = i + 1 < vertexCount ? i + 1 : 0;
                        break;
                    }

                    previous = i;
                    i = next;
                    if (++next == vertexCount) next = 0;
                }

                triangles.Add(indices[previous]);
                triangles.Add(indices[i]);
                triangles.Add(indices[next]);
                indices.RemoveAt(i);
                isConcave.RemoveAt(i);
                vertexCount--;

                int prevIdx = i > 0 ? i - 1 : vertexCount - 1;
                int nextIdx = i < vertexCount ? i : 0;
                isConcave[prevIdx] = IsConcave(prevIdx, vertexCount, ref vertices, ref indices);
                isConcave[nextIdx] = IsConcave(nextIdx, vertexCount, ref vertices, ref indices);
            }

            if (vertexCount == 3)
            {
                triangles.Add(indices[2]);
                triangles.Add(indices[0]);
                triangles.Add(indices[1]);
            }
        }

        private static byte IsConcave(int index, int vertexCount, ref NativeList<float> vertices, ref NativeList<int> indices)
        {
            int previous = indices[(vertexCount + index - 1) % vertexCount] << 1;
            int current = indices[index] << 1;
            int next = indices[(index + 1) % vertexCount] << 1;
            return (byte)(!PositiveArea(vertices[previous], vertices[previous + 1], vertices[current], vertices[current + 1], vertices[next], vertices[next + 1]) ? 1 : 0);
        }

        private static bool PositiveArea(float p1x, float p1y, float p2x, float p2y, float p3x, float p3y)
        {
            return p1x * (p3y - p2y) + p2x * (p1y - p3y) + p3x * (p2y - p1y) >= 0f;
        }

        public void Dispose()
        {
            if (ClippingPolygon.IsCreated) ClippingPolygon.Dispose();
            if (PolyVertsFlat.IsCreated) PolyVertsFlat.Dispose();
            if (PolyRanges.IsCreated) PolyRanges.Dispose();
            if (ClipOutput.IsCreated) ClipOutput.Dispose();
            if (Scratch.IsCreated) Scratch.Dispose();
            if (InverseVertices.IsCreated) InverseVertices.Dispose();
            if (ClippedVertices.IsCreated) ClippedVertices.Dispose();
            if (ClippedUVs.IsCreated) ClippedUVs.Dispose();
            if (ClippedTriangles.IsCreated) ClippedTriangles.Dispose();
            if (m_TriIndices.IsCreated) m_TriIndices.Dispose();
            if (m_IsConcave.IsCreated) m_IsConcave.Dispose();
            if (m_TriOut.IsCreated) m_TriOut.Dispose();
        }
    }
}
