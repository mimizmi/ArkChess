using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ArkChess.Board
{
    /// <summary>
    /// Procedural mesh bundle produced for a board layout + theme.
    /// Separated by material layer so the entire 19x21 board renders in 3-5 draw calls.
    /// </summary>
    public sealed class BoardMeshSet
    {
        public Mesh MainTerrainMesh;
        public Mesh BackgroundMesh;
        public Mesh DecalMesh;
        public Mesh WaterBedMesh;
        public Mesh WaterSurfaceMesh;

        public void DestroyMeshes()
        {
            DestroyMesh(ref MainTerrainMesh);
            DestroyMesh(ref BackgroundMesh);
            DestroyMesh(ref DecalMesh);
            DestroyMesh(ref WaterBedMesh);
            DestroyMesh(ref WaterSurfaceMesh);
        }

        private static void DestroyMesh(ref Mesh mesh)
        {
            if (mesh == null) return;
            if (Application.isPlaying)
                Object.Destroy(mesh);
            else
                Object.DestroyImmediate(mesh);
            mesh = null;
        }
    }

    /// <summary>
    /// Generates 3D procedural meshes for a Stronghold Protocol board in Arknights/SpineDots coordinates:
    ///   XY = board grid plane (+X right, +Y up)
    ///   -Z = elevation (positive height rises toward camera, water sinks to +Z)
    /// </summary>
    public static class BoardMeshBuilder
    {
        private sealed class MeshBuffers
        {
            public readonly List<Vector3> Verts = new List<Vector3>(2048);
            public readonly List<Vector3> Normals = new List<Vector3>(2048);
            public readonly List<Vector2> Uvs = new List<Vector2>(2048);
            public readonly List<int> Tris = new List<int>(3072);

            public void AddQuad(
                Vector3 v0, Vector3 v1, Vector3 v2, Vector3 v3,
                Vector3 normal,
                Vector2 uv0, Vector2 uv1, Vector2 uv2, Vector2 uv3)
            {
                int i = Verts.Count;
                Verts.Add(v0);
                Verts.Add(v1);
                Verts.Add(v2);
                Verts.Add(v3);

                Normals.Add(normal);
                Normals.Add(normal);
                Normals.Add(normal);
                Normals.Add(normal);

                Uvs.Add(uv0);
                Uvs.Add(uv1);
                Uvs.Add(uv2);
                Uvs.Add(uv3);

                Tris.Add(i);
                Tris.Add(i + 3);
                Tris.Add(i + 2);
                Tris.Add(i);
                Tris.Add(i + 2);
                Tris.Add(i + 1);
            }

            public void AddSkirtQuad(
                Vector3 a, Vector3 b, Vector3 c, Vector3 d,
                Vector3 normal,
                Rect uvRect)
            {
                int i = Verts.Count;
                Verts.Add(a);
                Verts.Add(b);
                Verts.Add(c);
                Verts.Add(d);

                Normals.Add(normal);
                Normals.Add(normal);
                Normals.Add(normal);
                Normals.Add(normal);

                Uvs.Add(new Vector2(uvRect.xMin, uvRect.yMin));
                Uvs.Add(new Vector2(uvRect.xMin, uvRect.yMax));
                Uvs.Add(new Vector2(uvRect.xMax, uvRect.yMax));
                Uvs.Add(new Vector2(uvRect.xMax, uvRect.yMin));

                Tris.Add(i);
                Tris.Add(i + 1);
                Tris.Add(i + 2);
                Tris.Add(i);
                Tris.Add(i + 2);
                Tris.Add(i + 3);
            }

            public Mesh ToMesh(string name)
            {
                if (Verts.Count == 0)
                    return null;

                var mesh = new Mesh { name = name };
                if (Verts.Count > 65000)
                    mesh.indexFormat = IndexFormat.UInt32;

                mesh.SetVertices(Verts);
                mesh.SetNormals(Normals);
                mesh.SetUVs(0, Uvs);
                mesh.SetTriangles(Tris, 0);
                mesh.RecalculateTangents();
                mesh.RecalculateBounds();
                return mesh;
            }
        }

        public static BoardMeshSet Build(BoardLayoutAsset layout, BoardThemeAsset theme)
        {
            var result = new BoardMeshSet();
            if (layout == null || theme == null)
                return result;

            layout.EnsureAllocated();

            var converter = new BoardCoordConverter(layout.Cols, layout.Rows, layout.CellSize, Vector3.zero);
            var mainBuf = new MeshBuffers();
            var bgBuf = new MeshBuffers();
            var decalBuf = new MeshBuffers();
            var waterBedBuf = new MeshBuffers();
            var waterSurfBuf = new MeshBuffers();

            float cell = layout.CellSize;
            float baseSkirtElev = theme.BaseSkirtElevation;
            float waterTilesPerUv = Mathf.Max(0.1f, theme.WaterBedTilesPerUv);

            // 1. Background framing slab
            float margin = layout.BackgroundMargin;
            float bgX0 = converter.Origin.x - margin;
            float bgY0 = converter.Origin.y - margin;
            float bgX1 = converter.Origin.x + layout.Cols * cell + margin;
            float bgY1 = converter.Origin.y + layout.Rows * cell + margin;
            float bgZ = -theme.BackgroundElevation;

            bgBuf.AddQuad(
                new Vector3(bgX0, bgY0, bgZ),
                new Vector3(bgX1, bgY0, bgZ),
                new Vector3(bgX1, bgY1, bgZ),
                new Vector3(bgX0, bgY1, bgZ),
                Vector3.back,
                new Vector2(0f, 0f),
                new Vector2(theme.BackgroundUvScale.x, 0f),
                new Vector2(theme.BackgroundUvScale.x, theme.BackgroundUvScale.y),
                new Vector2(0f, theme.BackgroundUvScale.y));

            // 2. Per-cell geometry
            for (int r = 0; r < layout.Rows; r++)
            {
                for (int c = 0; c < layout.Cols; c++)
                {
                    TileCellData data = layout.GetCell(c, r);
                    if (data.TerrainType == TileTerrainType.Void)
                        continue;

                    float x0 = converter.Origin.x + c * cell;
                    float y0 = converter.Origin.y + r * cell;
                    float x1 = x0 + cell;
                    float y1 = y0 + cell;

                    if (data.TerrainType == TileTerrainType.Water)
                    {
                        float bedZ = -theme.WaterBedElevation;
                        float surfZ = -theme.WaterSurfaceElevation;
                        float u0 = c / waterTilesPerUv;
                        float v0 = r / waterTilesPerUv;
                        float u1 = (c + 1) / waterTilesPerUv;
                        float v1 = (r + 1) / waterTilesPerUv;

                        waterBedBuf.AddQuad(
                            new Vector3(x0, y0, bedZ),
                            new Vector3(x1, y0, bedZ),
                            new Vector3(x1, y1, bedZ),
                            new Vector3(x0, y1, bedZ),
                            Vector3.back,
                            new Vector2(u0, v0),
                            new Vector2(u1, v0),
                            new Vector2(u1, v1),
                            new Vector2(u0, v1));

                        waterSurfBuf.AddQuad(
                            new Vector3(x0, y0, surfZ),
                            new Vector3(x1, y0, surfZ),
                            new Vector3(x1, y1, surfZ),
                            new Vector3(x0, y1, surfZ),
                            Vector3.back,
                            new Vector2(u0, v0),
                            new Vector2(u1, v0),
                            new Vector2(u1, v1),
                            new Vector2(u0, v1));
                        continue;
                    }

                    float elev = theme.GetElevation(data);
                    float zTop = -elev;

                    theme.TryGetTerrainUv(data.TerrainType, out Rect topUv, out Rect sideUv);

                    // Top face (normal points toward -Z / camera)
                    mainBuf.AddQuad(
                        new Vector3(x0, y0, zTop),
                        new Vector3(x1, y0, zTop),
                        new Vector3(x1, y1, zTop),
                        new Vector3(x0, y1, zTop),
                        Vector3.back,
                        new Vector2(topUv.xMin, topUv.yMin),
                        new Vector2(topUv.xMax, topUv.yMin),
                        new Vector2(topUv.xMax, topUv.yMax),
                        new Vector2(topUv.xMin, topUv.yMax));

                    // Side skirts where neighboring cell is lower or out-of-bounds
                    EmitSkirtIfNeeded(layout, theme, mainBuf, c, r - 1, elev, baseSkirtElev, sideUv,
                        new Vector3(x0, y0, 0f), new Vector3(x1, y0, 0f), zTop, Vector3.down);
                    EmitSkirtIfNeeded(layout, theme, mainBuf, c, r + 1, elev, baseSkirtElev, sideUv,
                        new Vector3(x1, y1, 0f), new Vector3(x0, y1, 0f), zTop, Vector3.up);
                    EmitSkirtIfNeeded(layout, theme, mainBuf, c - 1, r, elev, baseSkirtElev, sideUv,
                        new Vector3(x0, y1, 0f), new Vector3(x0, y0, 0f), zTop, Vector3.left);
                    EmitSkirtIfNeeded(layout, theme, mainBuf, c + 1, r, elev, baseSkirtElev, sideUv,
                        new Vector3(x1, y0, 0f), new Vector3(x1, y1, 0f), zTop, Vector3.right);

                    // Optional buff/special decal quad slightly closer to camera (-Z)
                    if (data.Decal != TileDecalType.None && theme.TryGetDecalUv(data.Decal, out Rect decalUv))
                    {
                        float pad = cell * 0.06f;
                        float dz = zTop - theme.DecalZOffset;
                        decalBuf.AddQuad(
                            new Vector3(x0 + pad, y0 + pad, dz),
                            new Vector3(x1 - pad, y0 + pad, dz),
                            new Vector3(x1 - pad, y1 - pad, dz),
                            new Vector3(x0 + pad, y1 - pad, dz),
                            Vector3.back,
                            new Vector2(decalUv.xMin, decalUv.yMin),
                            new Vector2(decalUv.xMax, decalUv.yMin),
                            new Vector2(decalUv.xMax, decalUv.yMax),
                            new Vector2(decalUv.xMin, decalUv.yMax));
                    }
                }
            }

            result.MainTerrainMesh = mainBuf.ToMesh($"Board_MainTerrain_{theme.ThemeId}");
            result.BackgroundMesh = bgBuf.ToMesh($"Board_Background_{theme.ThemeId}");
            result.DecalMesh = decalBuf.ToMesh($"Board_Decals_{theme.ThemeId}");
            result.WaterBedMesh = waterBedBuf.ToMesh($"Board_WaterBed_{theme.ThemeId}");
            result.WaterSurfaceMesh = waterSurfBuf.ToMesh($"Board_WaterSurface_{theme.ThemeId}");
            return result;
        }

        private static void EmitSkirtIfNeeded(
            BoardLayoutAsset layout,
            BoardThemeAsset theme,
            MeshBuffers buf,
            int nCol,
            int nRow,
            float myElev,
            float baseSkirtElev,
            Rect sideUv,
            Vector3 edgeStartXY,
            Vector3 edgeEndXY,
            float zTop,
            Vector3 normal)
        {
            float neighborElev = baseSkirtElev;
            if (layout.IsInBounds(nCol, nRow))
            {
                TileCellData nCell = layout.GetCell(nCol, nRow);
                neighborElev = theme.GetElevation(nCell);
            }

            if (neighborElev >= myElev - 0.001f)
                return;

            float zBottom = -neighborElev;
            Vector3 a = new Vector3(edgeStartXY.x, edgeStartXY.y, zBottom);
            Vector3 b = new Vector3(edgeStartXY.x, edgeStartXY.y, zTop);
            Vector3 c = new Vector3(edgeEndXY.x, edgeEndXY.y, zTop);
            Vector3 d = new Vector3(edgeEndXY.x, edgeEndXY.y, zBottom);

            buf.AddSkirtQuad(a, b, c, d, normal, sideUv);
        }
    }
}
