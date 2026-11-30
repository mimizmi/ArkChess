using UnityEngine;

namespace ArkChess.Board
{
    /// <summary>
    /// Data-driven definition of a Stronghold Protocol / Arknights AutoChess board.
    /// Default dimensions are 19 rows x 21 columns per unpacked specification.
    /// </summary>
    [CreateAssetMenu(fileName = "BoardLayout_Stronghold19x21", menuName = "ArkChess/Board/Board Layout Asset")]
    public sealed class BoardLayoutAsset : ScriptableObject
    {
        public const int DefaultRows = 19;
        public const int DefaultCols = 21;

        [Header("Grid Dimensions")]
        [Min(1)] public int Cols = DefaultCols;
        [Min(1)] public int Rows = DefaultRows;
        [Min(0.1f)] public float CellSize = 1.0f;

        [Header("Background Framing")]
        [Tooltip("Extra margin around the 19x21 grid for the background slab (unpacked MARGIN = 1.25).")]
        public float BackgroundMargin = 1.25f;

        [SerializeField]
        private TileCellData[] m_Cells;

        public int CellCount => Cols * Rows;

        public bool IsInBounds(int col, int row) => col >= 0 && col < Cols && row >= 0 && row < Rows;

        public void EnsureAllocated()
        {
            int expected = Mathf.Max(1, Cols) * Mathf.Max(1, Rows);
            if (m_Cells == null || m_Cells.Length != expected)
                m_Cells = new TileCellData[expected];
        }

        public TileCellData GetCell(int col, int row)
        {
            EnsureAllocated();
            if (!IsInBounds(col, row))
                return default;
            return m_Cells[row * Cols + col];
        }

        public void SetCell(int col, int row, TileCellData data)
        {
            EnsureAllocated();
            if (!IsInBounds(col, row))
                return;
            m_Cells[row * Cols + col] = data;
        }

        /// <summary>
        /// Populates a faithful 19x21 Stronghold Protocol layout matching the unpacked STAGE_ROWS zoning:
        ///   Rows  0..6  : Boss / Bench / Divider
        ///   Row   7     : Hand / Reinforcements zone
        ///   Row   8     : Equipment zone (cols 12..19 side bar)
        ///   Rows  9..13 : Combat lanes (Road + HighGround + EnemySpawn + ProtectGoal + Water + Buff Decals)
        ///   Rows 14..18 : Upper staging / Preview bar
        /// </summary>
        [ContextMenu("Populate Default 19x21 Stronghold Layout")]
        public void PopulateStrongholdDefaultLayout()
        {
            Cols = DefaultCols;
            Rows = DefaultRows;
            CellSize = 1.0f;
            BackgroundMargin = 1.25f;
            m_Cells = new TileCellData[Cols * Rows];

            for (int r = 0; r < Rows; r++)
            {
                BoardZoneType zone = ResolveZone(r);
                for (int c = 0; c < Cols; c++)
                {
                    byte variant = (byte)((c * 7 + r * 13) & 3);
                    TileCellData cell;

                    if (r <= 4)
                    {
                        // Rows 0..4: Boss arena / lower staging
                        bool isBorder = c == 0 || c == Cols - 1 || r == 0;
                        bool isWaterTrench = (r == 2 || r == 3) && (c >= 1 && c <= 3 || c >= Cols - 4 && c <= Cols - 2);
                        if (isWaterTrench)
                            cell = TileCellData.Create(TileTerrainType.Water, zone, DeployabilityFlags.None, TileDecalType.None, variant);
                        else if (isBorder)
                            cell = TileCellData.Create(TileTerrainType.Forbidden, zone, DeployabilityFlags.None, TileDecalType.None, variant);
                        else if (r == 4 && c >= 4 && c <= 16)
                            cell = TileCellData.Create(TileTerrainType.HighGround, zone, DeployabilityFlags.Ranged, TileDecalType.None, variant);
                        else
                            cell = TileCellData.Create(TileTerrainType.Road, zone, DeployabilityFlags.Melee, TileDecalType.None, variant);
                    }
                    else if (r == 5 || r == 6)
                    {
                        // Rows 5..6: Bench & separator band
                        bool isBenchSlot = r == 6 && c >= 3 && c <= 17 && c != 10;
                        if (isBenchSlot)
                            cell = TileCellData.Create(TileTerrainType.HighGround, zone, DeployabilityFlags.All, TileDecalType.None, variant);
                        else if (r == 5 && (c == 0 || c == Cols - 1))
                            cell = TileCellData.Create(TileTerrainType.Forbidden, zone, DeployabilityFlags.None, TileDecalType.None, variant);
                        else
                            cell = TileCellData.Create(TileTerrainType.Road, zone, DeployabilityFlags.None, TileDecalType.None, variant);
                    }
                    else if (r == 7)
                    {
                        // Row 7: Hand / Reinforcements zone
                        if (c >= 2 && c <= 11)
                            cell = TileCellData.Create(TileTerrainType.ReinforcementPad, zone, DeployabilityFlags.All, TileDecalType.None, variant);
                        else if (c >= 12 && c <= 19)
                            cell = TileCellData.Create(TileTerrainType.HighGround, zone, DeployabilityFlags.None, TileDecalType.None, variant);
                        else
                            cell = TileCellData.Create(TileTerrainType.Forbidden, zone, DeployabilityFlags.None, TileDecalType.None, variant);
                    }
                    else if (r == 8)
                    {
                        // Row 8: Equipment zone (cols 12..19 side bar per GUIDE_TERRAIN.md)
                        if (c >= 12 && c <= 19)
                            cell = TileCellData.Create(TileTerrainType.EquipmentPad, zone, DeployabilityFlags.None, TileDecalType.None, variant);
                        else if (c >= 2 && c <= 11)
                            cell = TileCellData.Create(TileTerrainType.Forbidden, zone, DeployabilityFlags.None, TileDecalType.None, variant);
                        else
                            cell = TileCellData.Create(TileTerrainType.Forbidden, zone, DeployabilityFlags.None, TileDecalType.None, variant);
                    }
                    else if (r >= 9 && r <= 13)
                    {
                        // Rows 9..13: Main combat lanes (road half + tactical high ground)
                        bool isLeftSpawn = (c == 0 || c == 1) && (r == 10 || r == 12);
                        bool isRightGoal = (c == Cols - 1 || c == Cols - 2) && (r == 10 || r == 12);
                        bool isWaterPocket = r == 9 && (c == 9 || c == 10 || c == 11);
                        bool isHighGroundRow = (r == 9 || r == 13) && c >= 3 && c <= 17 && !isWaterPocket;
                        bool isMidIsland = r == 11 && (c == 6 || c == 7 || c == 13 || c == 14);

                        if (isLeftSpawn)
                            cell = TileCellData.Create(TileTerrainType.EnemySpawn, zone, DeployabilityFlags.None, TileDecalType.None, variant);
                        else if (isRightGoal)
                            cell = TileCellData.Create(TileTerrainType.ProtectGoal, zone, DeployabilityFlags.None, TileDecalType.None, variant);
                        else if (isWaterPocket)
                            cell = TileCellData.Create(TileTerrainType.Water, zone, DeployabilityFlags.None, TileDecalType.None, variant);
                        else if (isHighGroundRow || isMidIsland)
                            cell = TileCellData.Create(TileTerrainType.HighGround, zone, DeployabilityFlags.Ranged, TileDecalType.None, variant);
                        else if (c == 0 || c == Cols - 1)
                            cell = TileCellData.Create(TileTerrainType.Forbidden, zone, DeployabilityFlags.None, TileDecalType.None, variant);
                        else
                            cell = TileCellData.Create(TileTerrainType.Road, zone, DeployabilityFlags.Melee, TileDecalType.None, variant);
                    }
                    else
                    {
                        // Rows 14..18: Preview bar / upper perimeter
                        bool isOuterFrame = r == Rows - 1 || c == 0 || c == Cols - 1;
                        bool isWaterMoat = (r == 15 || r == 16) && (c == 1 || c == 2 || c == Cols - 2 || c == Cols - 3);
                        if (isOuterFrame)
                            cell = TileCellData.Create(TileTerrainType.Forbidden, zone, DeployabilityFlags.None, TileDecalType.None, variant);
                        else if (isWaterMoat)
                            cell = TileCellData.Create(TileTerrainType.Water, zone, DeployabilityFlags.None, TileDecalType.None, variant);
                        else if (r == 14 && c >= 4 && c <= 16)
                            cell = TileCellData.Create(TileTerrainType.HighGround, zone, DeployabilityFlags.Ranged, TileDecalType.None, variant);
                        else
                            cell = TileCellData.Create(TileTerrainType.Road, zone, DeployabilityFlags.None, TileDecalType.None, variant);
                    }

                    m_Cells[r * Cols + c] = cell;
                }
            }

            // Place representative Stronghold Protocol buff/special decals in combat zone for visual & gameplay verification
            SetDecal(5, 10, TileDecalType.DefenseUp);
            SetDecal(5, 12, TileDecalType.Heal);
            SetDecal(10, 11, TileDecalType.Haste);
            SetDecal(15, 10, TileDecalType.AttackRangeUp);
            SetDecal(15, 12, TileDecalType.Reflect);
            SetDecal(7, 13, TileDecalType.DeployUp);
            SetDecal(13, 9, TileDecalType.DeployDown);
            SetDecal(10, 6, TileDecalType.ForbiddenCross);
        }

        private void SetDecal(int col, int row, TileDecalType decal)
        {
            if (!IsInBounds(col, row))
                return;
            var cell = m_Cells[row * Cols + col];
            cell.Decal = decal;
            m_Cells[row * Cols + col] = cell;
        }

        public static BoardZoneType ResolveZone(int row)
        {
            if (row <= 6) return BoardZoneType.BossOrBench;
            if (row == 7) return BoardZoneType.HandZone;
            if (row == 8) return BoardZoneType.EquipmentZone;
            if (row <= 13) return BoardZoneType.BattleRoad;
            return BoardZoneType.PreviewBar;
        }
    }
}
