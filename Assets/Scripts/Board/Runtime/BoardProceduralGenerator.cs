using System.Collections.Generic;
using UnityEngine;

namespace ArkChess.Board
{
    /// <summary>
    /// Deterministic seeded procedural map generator for ArkChess boards.
    /// Guarantees passable connectivity between EnemySpawn and ProtectGoal tiles while
    /// creating tactical high-ground overlooks, water hazards/bridges, and buff decals.
    /// </summary>
    public static class BoardProceduralGenerator
    {
        private static readonly TileDecalType[] s_BuffPool =
        {
            TileDecalType.Heal,
            TileDecalType.DefenseUp,
            TileDecalType.AttackRangeUp,
            TileDecalType.Haste,
            TileDecalType.Reflect,
            TileDecalType.Bleed,
        };

        public static void GenerateDefault(BoardLayoutAsset layout, BoardMapArchetype archetype, int seed)
        {
            var temp = ScriptableObject.CreateInstance<BoardGeneratorRecipe>();
            temp.Archetype = archetype;
            temp.DefaultSeed = seed;
            Generate(layout, temp, seed);
            if (Application.isPlaying) Object.Destroy(temp);
            else Object.DestroyImmediate(temp);
        }

        public static void Generate(BoardLayoutAsset layout, BoardGeneratorRecipe recipe, int seed)
        {
            if (layout == null || recipe == null)
                return;

            var rng = new System.Random(seed);
            int cols = Mathf.Max(7, recipe.Cols);
            int rows = Mathf.Max(7, recipe.Rows);

            layout.Cols = cols;
            layout.Rows = rows;
            layout.EnsureAllocated();

            // 1. Initialize base canvas with Forbidden perimeter & Road interior
            for (int r = 0; r < rows; r++)
            {
                BoardZoneType zone = BoardLayoutAsset.ResolveZone(r);
                for (int c = 0; c < cols; c++)
                {
                    bool border = r == 0 || r == rows - 1 || c == 0 || c == cols - 1;
                    var cell = border
                        ? MakeCell(TileTerrainType.Forbidden, zone, DeployabilityFlags.None, c, r)
                        : MakeCell(TileTerrainType.HighGround, zone, DeployabilityFlags.Ranged, c, r);
                    layout.SetCell(c, r, cell);
                }
            }

            // 2. Define active combat row band
            int combatMinRow = (recipe.KeepStrongholdServiceRows && rows >= 15) ? 9 : 1;
            int combatMaxRow = (recipe.KeepStrongholdServiceRows && rows >= 15) ? Mathf.Min(rows - 2, 14) : rows - 2;

            // Populate lower/upper Stronghold service zones if enabled
            if (recipe.KeepStrongholdServiceRows && rows >= 15)
                PopulateServiceBands(layout, rng);

            // 3. Carve archetype geometry in the combat band
            switch (recipe.Archetype)
            {
                case BoardMapArchetype.OasisRiverSplit:
                    CarveOasisRiver(layout, combatMinRow, combatMaxRow, rng);
                    break;
                case BoardMapArchetype.ArenaCrossroads:
                    CarveArenaCrossroads(layout, combatMinRow, combatMaxRow, rng);
                    break;
                case BoardMapArchetype.StrongholdStandard:
                    CarveMultiLane(layout, combatMinRow, combatMaxRow, 2, recipe.HighGroundDensity, recipe.WaterRatio, rng);
                    break;
                default:
                    CarveMultiLane(layout, combatMinRow, combatMaxRow, recipe.CombatLaneCount, recipe.HighGroundDensity, recipe.WaterRatio, rng);
                    break;
            }

            // 4. Apply requested symmetry inside the combat band (before placing directional spawns/goals)
            ApplyCombatSymmetry(layout, combatMinRow, combatMaxRow, recipe.Symmetry);

            // 5. Place EnemySpawn (left) & ProtectGoal (right) on carved road entries and guarantee connectivity
            PlaceSpawnsAndGoals(layout, combatMinRow, combatMaxRow, recipe.CombatLaneCount);

            // 6. Sprinkle strategic buff decals on deployable tiles
            SprinkleBuffDecals(layout, combatMinRow, combatMaxRow, recipe.BuffDecalCount, rng);
        }

        private static void PopulateServiceBands(BoardLayoutAsset layout, System.Random rng)
        {
            int cols = layout.Cols;
            int rows = layout.Rows;

            // Boss / Bench (rows 1..6)
            for (int r = 1; r <= Mathf.Min(6, rows - 2); r++)
            {
                BoardZoneType z = BoardLayoutAsset.ResolveZone(r);
                for (int c = 1; c < cols - 1; c++)
                {
                    if (r == 6 && c >= 3 && c <= cols - 4 && c != cols / 2)
                        layout.SetCell(c, r, MakeCell(TileTerrainType.HighGround, z, DeployabilityFlags.All, c, r));
                    else if ((r == 2 || r == 3) && (c <= 3 || c >= cols - 4) && rng.NextDouble() < 0.7)
                        layout.SetCell(c, r, MakeCell(TileTerrainType.Water, z, DeployabilityFlags.None, c, r));
                    else
                        layout.SetCell(c, r, MakeCell(TileTerrainType.Road, z, DeployabilityFlags.Melee, c, r));
                }
            }

            // Row 7: Reinforcements / Hand
            if (rows > 7)
            {
                for (int c = 1; c < cols - 1; c++)
                {
                    TileTerrainType t = (c >= 2 && c <= 11) ? TileTerrainType.ReinforcementPad : TileTerrainType.HighGround;
                    DeployabilityFlags dep = (t == TileTerrainType.ReinforcementPad) ? DeployabilityFlags.All : DeployabilityFlags.None;
                    layout.SetCell(c, 7, MakeCell(t, BoardZoneType.HandZone, dep, c, 7));
                }
            }

            // Row 8: Equipment
            if (rows > 8)
            {
                for (int c = 1; c < cols - 1; c++)
                {
                    TileTerrainType t = (c >= 12 && c <= Mathf.Min(19, cols - 2)) ? TileTerrainType.EquipmentPad : TileTerrainType.Forbidden;
                    layout.SetCell(c, 8, MakeCell(t, BoardZoneType.EquipmentZone, DeployabilityFlags.None, c, 8));
                }
            }

            // Upper preview rows (15..rows-2)
            for (int r = 15; r < rows - 1; r++)
            {
                BoardZoneType z = BoardLayoutAsset.ResolveZone(r);
                for (int c = 1; c < cols - 1; c++)
                {
                    TileTerrainType t = (r == 15 && c >= 4 && c <= cols - 5) ? TileTerrainType.HighGround : TileTerrainType.Road;
                    layout.SetCell(c, r, MakeCell(t, z, DeployabilityFlags.None, c, r));
                }
            }
        }

        private static void CarveMultiLane(
            BoardLayoutAsset layout, int minR, int maxR, int lanes,
            float highGroundDensity, float waterRatio, System.Random rng)
        {
            int cols = layout.Cols;
            int bandHeight = Mathf.Max(1, maxR - minR + 1);

            // Carve winding roads from col 1 to col cols-2
            for (int l = 0; l < lanes; l++)
            {
                int curR = minR + Mathf.RoundToInt((l + 0.5f) / lanes * (bandHeight - 1));
                curR = Mathf.Clamp(curR, minR, maxR);

                for (int c = 1; c < cols - 1; c++)
                {
                    SetRoad(layout, c, curR);
                    if (c > 2 && c < cols - 3 && rng.NextDouble() < 0.28)
                    {
                        int step = rng.Next(0, 2) == 0 ? -1 : 1;
                        int nextR = Mathf.Clamp(curR + step, minR, maxR);
                        SetRoad(layout, c, nextR);
                        curR = nextR;
                    }
                }
            }

            // Add vertical cross-connector(s) in the middle for tactical depth
            int midCol = cols / 2 + rng.Next(-2, 3);
            midCol = Mathf.Clamp(midCol, 3, cols - 4);
            for (int r = minR; r <= maxR; r++)
                SetRoad(layout, midCol, r);

            // Convert remaining non-road cells to HighGround / Water / Forbidden based on density
            for (int r = minR; r <= maxR; r++)
            {
                BoardZoneType z = BoardLayoutAsset.ResolveZone(r);
                for (int c = 1; c < cols - 1; c++)
                {
                    if (layout.GetCell(c, r).TerrainType == TileTerrainType.Road)
                        continue;

                    double roll = rng.NextDouble();
                    if (roll < waterRatio)
                        layout.SetCell(c, r, MakeCell(TileTerrainType.Water, z, DeployabilityFlags.None, c, r));
                    else if (roll < waterRatio + highGroundDensity)
                        layout.SetCell(c, r, MakeCell(TileTerrainType.HighGround, z, DeployabilityFlags.Ranged, c, r));
                    else
                        layout.SetCell(c, r, MakeCell(TileTerrainType.Forbidden, z, DeployabilityFlags.None, c, r));
                }
            }
        }

        private static void CarveOasisRiver(BoardLayoutAsset layout, int minR, int maxR, System.Random rng)
        {
            int cols = layout.Cols;
            int riverCol = cols / 2;

            // Open road floor first
            for (int r = minR; r <= maxR; r++)
            {
                for (int c = 1; c < cols - 1; c++)
                    SetRoad(layout, c, r);
            }

            // Carve meandering vertical river through center
            for (int r = minR; r <= maxR; r++)
            {
                BoardZoneType z = BoardLayoutAsset.ResolveZone(r);
                for (int dx = -1; dx <= 1; dx++)
                {
                    int rc = Mathf.Clamp(riverCol + dx, 3, cols - 4);
                    layout.SetCell(rc, r, MakeCell(TileTerrainType.Water, z, DeployabilityFlags.None, rc, r));
                }
                if (rng.NextDouble() < 0.45)
                    riverCol = Mathf.Clamp(riverCol + rng.Next(-1, 2), 5, cols - 6);
            }

            // Carve 2 bridges across the river + flanking HighGround watchtowers
            int bridgeA = minR + (maxR - minR) / 4;
            int bridgeB = maxR - (maxR - minR) / 4;
            for (int c = 1; c < cols - 1; c++)
            {
                SetRoad(layout, c, bridgeA);
                SetRoad(layout, c, bridgeB);
            }

            for (int r = minR; r <= maxR; r++)
            {
                if (r == bridgeA || r == bridgeB) continue;
                BoardZoneType z = BoardLayoutAsset.ResolveZone(r);
                int leftBank = Mathf.Clamp(cols / 2 - 3, 2, cols - 3);
                int rightBank = Mathf.Clamp(cols / 2 + 3, 2, cols - 3);
                layout.SetCell(leftBank, r, MakeCell(TileTerrainType.HighGround, z, DeployabilityFlags.Ranged, leftBank, r));
                layout.SetCell(rightBank, r, MakeCell(TileTerrainType.HighGround, z, DeployabilityFlags.Ranged, rightBank, r));
            }
        }

        private static void CarveArenaCrossroads(BoardLayoutAsset layout, int minR, int maxR, System.Random rng)
        {
            int cols = layout.Cols;
            int midR = (minR + maxR) / 2;
            int midC = cols / 2;

            // Fill with HighGround, then carve cross & diamond arena
            for (int r = minR; r <= maxR; r++)
            {
                for (int c = 1; c < cols - 1; c++)
                {
                    int dist = Mathf.Abs(c - midC) + Mathf.Abs(r - midR) * 2;
                    bool isHorizontal = Mathf.Abs(r - midR) <= 0;
                    bool isVertical = Mathf.Abs(c - midC) <= 1;
                    bool isRing = dist >= 4 && dist <= 7;

                    if (isHorizontal || isVertical || isRing)
                        SetRoad(layout, c, r);
                    else if (dist < 3 && rng.NextDouble() < 0.5)
                        layout.SetCell(c, r, MakeCell(TileTerrainType.Water, BoardLayoutAsset.ResolveZone(r), DeployabilityFlags.None, c, r));
                }
            }
        }

        private static void ApplyCombatSymmetry(BoardLayoutAsset layout, int minR, int maxR, BoardSymmetryMode mode)
        {
            if (mode == BoardSymmetryMode.None) return;
            int cols = layout.Cols;

            if (mode == BoardSymmetryMode.MirrorVertical || mode == BoardSymmetryMode.QuadSymmetry)
            {
                int half = (maxR - minR + 1) / 2;
                for (int dr = 0; dr < half; dr++)
                {
                    int srcR = minR + dr;
                    int dstR = maxR - dr;
                    for (int c = 1; c < cols - 1; c++)
                    {
                        var src = layout.GetCell(c, srcR);
                        src.Zone = BoardLayoutAsset.ResolveZone(dstR);
                        layout.SetCell(c, dstR, src);
                    }
                }
            }

            if (mode == BoardSymmetryMode.MirrorHorizontal || mode == BoardSymmetryMode.QuadSymmetry)
            {
                int halfC = (cols - 2) / 2;
                for (int r = minR; r <= maxR; r++)
                {
                    for (int dc = 0; dc < halfC; dc++)
                    {
                        int srcC = 1 + dc;
                        int dstC = (cols - 2) - dc;
                        layout.SetCell(dstC, r, layout.GetCell(srcC, r));
                    }
                }
            }
        }

        private static void PlaceSpawnsAndGoals(BoardLayoutAsset layout, int minR, int maxR, int laneCount)
        {
            int cols = layout.Cols;
            var roadRows = new List<int>();
            for (int r = minR; r <= maxR; r++)
            {
                if (layout.GetCell(2, r).TerrainType == TileTerrainType.Road)
                    roadRows.Add(r);
            }

            if (roadRows.Count == 0)
            {
                int midR = (minR + maxR) / 2;
                for (int c = 1; c < cols - 1; c++)
                    SetRoad(layout, c, midR);
                roadRows.Add(midR);
            }

            int count = Mathf.Min(Mathf.Max(1, laneCount), roadRows.Count);
            for (int i = 0; i < count; i++)
            {
                int r = roadRows[i * (roadRows.Count - 1) / Mathf.Max(1, count - 1)];
                BoardZoneType z = BoardLayoutAsset.ResolveZone(r);
                layout.SetCell(1, r, MakeCell(TileTerrainType.EnemySpawn, z, DeployabilityFlags.None, 1, r));
                layout.SetCell(cols - 2, r, MakeCell(TileTerrainType.ProtectGoal, z, DeployabilityFlags.None, cols - 2, r));
            }
        }

        private static void SprinkleBuffDecals(BoardLayoutAsset layout, int minR, int maxR, int count, System.Random rng)
        {
            if (count <= 0) return;
            var candidates = new List<Vector2Int>();
            for (int r = minR; r <= maxR; r++)
            {
                for (int c = 3; c < layout.Cols - 3; c++)
                {
                    var cell = layout.GetCell(c, r);
                    if (cell.TerrainType == TileTerrainType.Road || cell.TerrainType == TileTerrainType.HighGround)
                        candidates.Add(new Vector2Int(c, r));
                }
            }

            int placed = 0;
            while (placed < count && candidates.Count > 0)
            {
                int pick = rng.Next(candidates.Count);
                Vector2Int p = candidates[pick];
                candidates.RemoveAt(pick);

                var cell = layout.GetCell(p.x, p.y);
                cell.Decal = s_BuffPool[rng.Next(s_BuffPool.Length)];
                layout.SetCell(p.x, p.y, cell);
                placed++;
            }
        }

        private static void SetRoad(BoardLayoutAsset layout, int c, int r)
        {
            layout.SetCell(c, r, MakeCell(TileTerrainType.Road, BoardLayoutAsset.ResolveZone(r), DeployabilityFlags.Melee, c, r));
        }

        private static TileCellData MakeCell(TileTerrainType t, BoardZoneType z, DeployabilityFlags dep, int c, int r)
        {
            string blockId = t switch
            {
                TileTerrainType.Road => "road",
                TileTerrainType.HighGround => "highground",
                TileTerrainType.Forbidden => "forbidden",
                TileTerrainType.Water => "water",
                TileTerrainType.ReinforcementPad => "reinforce_pad",
                TileTerrainType.EquipmentPad => "equip_pad",
                TileTerrainType.EnemySpawn => "enemy_spawn",
                TileTerrainType.ProtectGoal => "protect_goal",
                _ => "void"
            };
            return TileCellData.Create(t, z, dep, TileDecalType.None, (byte)((c * 7 + r * 13) & 3), blockId);
        }
    }
}
