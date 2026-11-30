using System.Collections.Generic;
using UnityEngine;

namespace ArkChess.Board
{
    /// <summary>
    /// Runtime &amp; Edit-Mode controller that builds and renders the 3D Stronghold Protocol board
    /// from a BoardLayoutAsset and supports instant switching between BoardThemeAssets
    /// (e.g., Industrial Initial and Desert Oasis).
    /// </summary>
    [ExecuteAlways]
    public sealed class BoardRenderer : MonoBehaviour
    {
        [Header("Board Assets")]
        public BoardLayoutAsset Layout;
        public TileBlockCatalog BlockCatalog;
        public List<BoardThemeAsset> Themes = new List<BoardThemeAsset>();
        [Min(0)] public int ActiveThemeIndex;

        [Header("Auto Rebuild")]
        public bool RebuildOnEnable = true;

        private BoardMeshSet m_MeshSet;
        private MeshFilter m_MainFilter;
        private MeshRenderer m_MainRenderer;
        private MeshFilter m_BgFilter;
        private MeshRenderer m_BgRenderer;
        private MeshFilter m_DecalFilter;
        private MeshRenderer m_DecalRenderer;
        private MeshFilter m_WaterBedFilter;
        private MeshRenderer m_WaterBedRenderer;
        private MeshFilter m_WaterSurfFilter;
        private MeshRenderer m_WaterSurfRenderer;

        public BoardThemeAsset ActiveTheme =>
            Themes != null && Themes.Count > 0
                ? Themes[Mathf.Clamp(ActiveThemeIndex, 0, Themes.Count - 1)]
                : null;

        public BoardCoordConverter GetCoordConverter()
        {
            int cols = Layout != null ? Layout.Cols : BoardLayoutAsset.DefaultCols;
            int rows = Layout != null ? Layout.Rows : BoardLayoutAsset.DefaultRows;
            float cellSize = Layout != null ? Layout.CellSize : 1f;
            return new BoardCoordConverter(cols, rows, cellSize, transform.position);
        }

        private void OnEnable()
        {
            if (RebuildOnEnable && Layout != null && ActiveTheme != null)
                RebuildBoard();
        }

        private void OnDisable()
        {
            m_MeshSet?.DestroyMeshes();
            m_MeshSet = null;
        }

        public void SetTheme(int themeIndex)
        {
            if (Themes == null || Themes.Count == 0)
                return;
            ActiveThemeIndex = Mathf.Clamp(themeIndex, 0, Themes.Count - 1);
            RebuildBoard();
        }

        public void CycleTheme()
        {
            if (Themes == null || Themes.Count <= 1)
                return;
            ActiveThemeIndex = (ActiveThemeIndex + 1) % Themes.Count;
            RebuildBoard();
        }

        [ContextMenu("Rebuild Board")]
        public void RebuildBoard()
        {
            BoardThemeAsset theme = ActiveTheme;
            if (Layout == null || theme == null)
                return;

            EnsureLayerObjects();

            m_MeshSet?.DestroyMeshes();
            m_MeshSet = BoardMeshBuilder.Build(Layout, theme);

            AssignLayer(m_MainFilter, m_MainRenderer, m_MeshSet.MainTerrainMesh, theme.MainTerrainMaterial);
            AssignLayer(m_BgFilter, m_BgRenderer, m_MeshSet.BackgroundMesh, theme.BackgroundMaterial);
            AssignLayer(m_DecalFilter, m_DecalRenderer, m_MeshSet.DecalMesh, theme.DecalMaterial);
            AssignLayer(m_WaterBedFilter, m_WaterBedRenderer, m_MeshSet.WaterBedMesh,
                theme.WaterBedMaterial != null ? theme.WaterBedMaterial : theme.BackgroundMaterial);
            AssignLayer(m_WaterSurfFilter, m_WaterSurfRenderer, m_MeshSet.WaterSurfaceMesh, theme.WaterSurfaceMaterial);
            RebuildCustomBlockPrefabs();
        }

        /// <summary>
        /// Replaces a single cell with the given modular block unit and optionally rebuilds the board mesh.
        /// </summary>
        public void ReplaceCell(int col, int row, TileBlockDefinition block, bool rebuild = true)
        {
            if (Layout == null || block == null || !Layout.IsInBounds(col, row))
                return;

            BoardZoneType zone = BoardLayoutAsset.ResolveZone(row);
            byte variant = (byte)((col * 7 + row * 13) & 3);
            Layout.SetCell(col, row, block.ToCellData(zone, variant));
            if (rebuild)
                RebuildBoard();
        }

        /// <summary>
        /// Batch-replaces every cell matching fromTerrain with the target block unit.
        /// </summary>
        public int ReplaceAllMatching(TileTerrainType fromTerrain, TileBlockDefinition toBlock, bool rebuild = true)
        {
            if (Layout == null || toBlock == null)
                return 0;

            int replaced = 0;
            for (int r = 0; r < Layout.Rows; r++)
            {
                BoardZoneType zone = BoardLayoutAsset.ResolveZone(r);
                for (int c = 0; c < Layout.Cols; c++)
                {
                    if (Layout.GetCell(c, r).TerrainType == fromTerrain)
                    {
                        byte variant = (byte)((c * 7 + r * 13) & 3);
                        Layout.SetCell(c, r, toBlock.ToCellData(zone, variant));
                        replaced++;
                    }
                }
            }

            if (rebuild && replaced > 0)
                RebuildBoard();
            return replaced;
        }

        private void RebuildCustomBlockPrefabs()
        {
            Transform container = transform.Find("Layer_CustomBlocks");
            if (container != null)
            {
                for (int i = container.childCount - 1; i >= 0; i--)
                {
                    GameObject child = container.GetChild(i).gameObject;
                    if (Application.isPlaying) Destroy(child);
                    else DestroyImmediate(child);
                }
            }

            if (Layout == null || BlockCatalog == null || ActiveTheme == null)
                return;

            var converter = GetCoordConverter();
            for (int r = 0; r < Layout.Rows; r++)
            {
                for (int c = 0; c < Layout.Cols; c++)
                {
                    TileCellData cell = Layout.GetCell(c, r);
                    TileBlockDefinition def = !string.IsNullOrEmpty(cell.BlockId)
                        ? BlockCatalog.FindById(cell.BlockId)
                        : BlockCatalog.FindFallback(cell.TerrainType, cell.Decal);
                    if (def == null || def.CustomPrefab == null) continue;

                    if (container == null)
                    {
                        var go = new GameObject("Layer_CustomBlocks");
                        go.transform.SetParent(transform, false);
                        container = go.transform;
                    }

                    GameObject inst = Instantiate(def.CustomPrefab, container);
                    inst.name = $"Block_{c}_{r}_{def.BlockId}";
                    inst.transform.localPosition = converter.GridToWorldCenter(c, r, ActiveTheme.GetElevation(cell)) - transform.position;
                }
            }
        }

        public Vector3 GetCellWorldTopCenter(int col, int row)
        {
            var converter = GetCoordConverter();
            float elev = 0f;
            if (Layout != null && ActiveTheme != null && Layout.IsInBounds(col, row))
                elev = ActiveTheme.GetElevation(Layout.GetCell(col, row));
            return converter.GridToWorldCenter(col, row, elev);
        }

        private void EnsureLayerObjects()
        {
            EnsureChildLayer("Layer_MainTerrain", ref m_MainFilter, ref m_MainRenderer);
            EnsureChildLayer("Layer_Background", ref m_BgFilter, ref m_BgRenderer);
            EnsureChildLayer("Layer_Decals", ref m_DecalFilter, ref m_DecalRenderer);
            EnsureChildLayer("Layer_WaterBed", ref m_WaterBedFilter, ref m_WaterBedRenderer);
            EnsureChildLayer("Layer_WaterSurface", ref m_WaterSurfFilter, ref m_WaterSurfRenderer);
        }

        private void EnsureChildLayer(string childName, ref MeshFilter mf, ref MeshRenderer mr)
        {
            Transform child = transform.Find(childName);
            if (child == null)
            {
                var go = new GameObject(childName);
                go.transform.SetParent(transform, false);
                child = go.transform;
            }

            mf = child.GetComponent<MeshFilter>();
            if (mf == null) mf = child.gameObject.AddComponent<MeshFilter>();

            mr = child.GetComponent<MeshRenderer>();
            if (mr == null) mr = child.gameObject.AddComponent<MeshRenderer>();
        }

        private static void AssignLayer(MeshFilter mf, MeshRenderer mr, Mesh mesh, Material mat)
        {
            if (mf == null || mr == null)
                return;

            mf.sharedMesh = mesh;
            mr.sharedMaterial = mat;
            mr.enabled = mesh != null && mat != null;
        }
    }
}
