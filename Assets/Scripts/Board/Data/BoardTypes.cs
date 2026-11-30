using System;
using UnityEngine;

namespace ArkChess.Board
{
    /// <summary>
    /// Logical functional zone on the 19x21 Stronghold Protocol board.
    /// Row mapping aligns with unpacked STAGE_ROWS specification.
    /// </summary>
    public enum BoardZoneType : byte
    {
        None = 0,
        BossOrBench = 1,     // Rows 0..6  (Boss arena / Bench / Divider)
        HandZone = 2,        // Row  7     (Reinforcements / Hand)
        EquipmentZone = 3,   // Row  8     (Equipment area, cols 12..19 side bar)
        BattleRoad = 4,      // Rows 9..13 (Main combat lanes)
        PreviewBar = 5,      // Rows 14..18 (Enemy wave preview / upper staging)
    }

    /// <summary>
    /// Physical terrain archetype for a grid cell. Determines mesh elevation,
    /// UV atlas tile mapping, and default deployability.
    /// </summary>
    public enum TileTerrainType : byte
    {
        Void = 0,
        Road = 1,
        HighGround = 2,
        Forbidden = 3,
        Water = 4,
        ReinforcementPad = 5,
        EquipmentPad = 6,
        EnemySpawn = 7,
        ProtectGoal = 8,
    }

    /// <summary>
    /// Overlay decal / buff icon sampled from the theme's common decal atlas
    /// (TX_autochessi_common_D / TX_AutochessSand_common_A).
    /// </summary>
    public enum TileDecalType : byte
    {
        None = 0,
        ForbiddenCross = 1,
        Heal = 2,
        DefenseUp = 3,
        AttackRangeUp = 4,
        Bleed = 5,
        Reflect = 6,
        DefenseDown = 7,
        Haste = 8,
        DeployUp = 9,
        DeployDown = 10,
    }

    [Flags]
    public enum DeployabilityFlags : byte
    {
        None = 0,
        Melee = 1 << 0,
        Ranged = 1 << 1,
        All = Melee | Ranged,
    }

    [Serializable]
    public struct TileCellData
    {
        /// <summary>
        /// Optional modular block unit ID from TileBlockCatalog (e.g. "road", "highground", "water", or custom prefab block).
        /// </summary>
        public string BlockId;
        public TileTerrainType TerrainType;
        public BoardZoneType Zone;
        public TileDecalType Decal;
        public DeployabilityFlags Deployability;

        /// <summary>
        /// Custom elevation override in Unity units (positive = closer to camera along -Z).
        /// When UseCustomElevation is false, elevation is derived from TerrainType + Theme defaults.
        /// </summary>
        public bool UseCustomElevation;
        public float CustomElevation;

        /// <summary>
        /// Deterministic UV variant index (0..3) to break visual repetition across adjacent tiles.
        /// </summary>
        public byte Variant;

        public static TileCellData Create(
            TileTerrainType terrain,
            BoardZoneType zone,
            DeployabilityFlags deployability = DeployabilityFlags.None,
            TileDecalType decal = TileDecalType.None,
            byte variant = 0,
            string blockId = null)
        {
            return new TileCellData
            {
                BlockId = blockId,
                TerrainType = terrain,
                Zone = zone,
                Deployability = deployability,
                Decal = decal,
                UseCustomElevation = false,
                CustomElevation = 0f,
                Variant = variant
            };
        }
    }

    [Serializable]
    public struct TerrainUvMapping
    {
        public TileTerrainType TerrainType;
        public Rect TopUvRect;
        public Rect SideUvRect;
    }

    [Serializable]
    public struct DecalUvMapping
    {
        public TileDecalType DecalType;
        public Rect UvRect;
    }
}
