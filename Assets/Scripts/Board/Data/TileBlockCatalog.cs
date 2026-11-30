using System;
using System.Collections.Generic;
using UnityEngine;

namespace ArkChess.Board
{
    public enum TileBlockCategory : byte
    {
        Terrain = 0,
        Functional = 1,
        SpecialBuff = 2,
        Utility = 3,
    }

    /// <summary>
    /// Atomic modular block unit definition for painting, replacing, or procedurally generating board cells.
    /// Can represent either a theme-atlas procedural tile or a custom 3D GameObject Prefab.
    /// </summary>
    [Serializable]
    public sealed class TileBlockDefinition
    {
        public string BlockId = "road";
        public string DisplayName = "地面道路";
        public string ShortCode = "RD";
        public TileBlockCategory Category = TileBlockCategory.Terrain;

        [Header("Gameplay & Terrain Defaults")]
        public TileTerrainType TerrainType = TileTerrainType.Road;
        public DeployabilityFlags DefaultDeployability = DeployabilityFlags.Melee;
        public TileDecalType DefaultDecal = TileDecalType.None;
        public bool UseCustomElevation;
        public float CustomElevation;

        [Header("Visuals")]
        public Color PreviewColor = new Color(0.55f, 0.58f, 0.62f, 1f);
        [Tooltip("Optional custom 3D prefab instantiated on this cell instead of (or atop) the procedural mesh.")]
        public GameObject CustomPrefab;
        [Tooltip("When CustomPrefab is assigned, hide the underlying procedural tile mesh if true.")]
        public bool ReplaceProceduralMesh;

        public TileCellData ToCellData(BoardZoneType zone, byte variant = 0)
        {
            return new TileCellData
            {
                BlockId = BlockId,
                TerrainType = TerrainType,
                Zone = zone,
                Decal = DefaultDecal,
                Deployability = DefaultDeployability,
                UseCustomElevation = UseCustomElevation,
                CustomElevation = CustomElevation,
                Variant = variant
            };
        }
    }

    /// <summary>
    /// Reusable catalog of modular block units for the Map Designer palette and Procedural Generator.
    /// </summary>
    [CreateAssetMenu(fileName = "TileBlockCatalog_Default", menuName = "ArkChess/Board/Tile Block Catalog")]
    public sealed class TileBlockCatalog : ScriptableObject
    {
        public List<TileBlockDefinition> Blocks = new List<TileBlockDefinition>();

        public TileBlockDefinition FindById(string blockId)
        {
            if (string.IsNullOrEmpty(blockId) || Blocks == null) return null;
            for (int i = 0; i < Blocks.Count; i++)
            {
                if (string.Equals(Blocks[i].BlockId, blockId, StringComparison.OrdinalIgnoreCase))
                    return Blocks[i];
            }
            return null;
        }

        public TileBlockDefinition FindFallback(TileTerrainType terrain, TileDecalType decal = TileDecalType.None)
        {
            if (Blocks == null) return null;
            if (decal != TileDecalType.None)
            {
                for (int i = 0; i < Blocks.Count; i++)
                {
                    if (Blocks[i].TerrainType == terrain && Blocks[i].DefaultDecal == decal)
                        return Blocks[i];
                }
            }
            for (int i = 0; i < Blocks.Count; i++)
            {
                if (Blocks[i].TerrainType == terrain && Blocks[i].DefaultDecal == TileDecalType.None)
                    return Blocks[i];
            }
            return Blocks.Count > 0 ? Blocks[0] : null;
        }

        [ContextMenu("Populate Default Stronghold Block Units")]
        public void PopulateDefaultBlocks()
        {
            Blocks = new List<TileBlockDefinition>
            {
                new TileBlockDefinition
                {
                    BlockId = "road", DisplayName = "地面道路 (近战)", ShortCode = "RD",
                    Category = TileBlockCategory.Terrain, TerrainType = TileTerrainType.Road,
                    DefaultDeployability = DeployabilityFlags.Melee,
                    PreviewColor = new Color(0.56f, 0.59f, 0.63f, 1f)
                },
                new TileBlockDefinition
                {
                    BlockId = "highground", DisplayName = "高台 (远程)", ShortCode = "HG",
                    Category = TileBlockCategory.Terrain, TerrainType = TileTerrainType.HighGround,
                    DefaultDeployability = DeployabilityFlags.Ranged,
                    PreviewColor = new Color(0.28f, 0.34f, 0.44f, 1f)
                },
                new TileBlockDefinition
                {
                    BlockId = "forbidden", DisplayName = "不可部署墙体", ShortCode = "XX",
                    Category = TileBlockCategory.Terrain, TerrainType = TileTerrainType.Forbidden,
                    DefaultDeployability = DeployabilityFlags.None,
                    PreviewColor = new Color(0.22f, 0.22f, 0.24f, 1f)
                },
                new TileBlockDefinition
                {
                    BlockId = "water", DisplayName = "水域 / 河道", ShortCode = "WT",
                    Category = TileBlockCategory.Terrain, TerrainType = TileTerrainType.Water,
                    DefaultDeployability = DeployabilityFlags.None,
                    PreviewColor = new Color(0.16f, 0.55f, 0.68f, 1f)
                },
                new TileBlockDefinition
                {
                    BlockId = "void", DisplayName = "空洞 / 清除", ShortCode = "--",
                    Category = TileBlockCategory.Utility, TerrainType = TileTerrainType.Void,
                    DefaultDeployability = DeployabilityFlags.None,
                    PreviewColor = new Color(0.10f, 0.11f, 0.13f, 1f)
                },
                new TileBlockDefinition
                {
                    BlockId = "enemy_spawn", DisplayName = "红门 (出怪口)", ShortCode = "SP",
                    Category = TileBlockCategory.Functional, TerrainType = TileTerrainType.EnemySpawn,
                    DefaultDeployability = DeployabilityFlags.None,
                    PreviewColor = new Color(0.84f, 0.24f, 0.22f, 1f)
                },
                new TileBlockDefinition
                {
                    BlockId = "protect_goal", DisplayName = "蓝门 (保护目标)", ShortCode = "GL",
                    Category = TileBlockCategory.Functional, TerrainType = TileTerrainType.ProtectGoal,
                    DefaultDeployability = DeployabilityFlags.None,
                    PreviewColor = new Color(0.20f, 0.54f, 0.92f, 1f)
                },
                new TileBlockDefinition
                {
                    BlockId = "reinforce_pad", DisplayName = "增援 / 手牌席", ShortCode = "RF",
                    Category = TileBlockCategory.Functional, TerrainType = TileTerrainType.ReinforcementPad,
                    DefaultDeployability = DeployabilityFlags.All,
                    PreviewColor = new Color(0.82f, 0.66f, 0.20f, 1f)
                },
                new TileBlockDefinition
                {
                    BlockId = "equip_pad", DisplayName = "装备席", ShortCode = "EQ",
                    Category = TileBlockCategory.Functional, TerrainType = TileTerrainType.EquipmentPad,
                    DefaultDeployability = DeployabilityFlags.None,
                    PreviewColor = new Color(0.32f, 0.72f, 0.42f, 1f)
                },
                new TileBlockDefinition
                {
                    BlockId = "buff_heal", DisplayName = "治疗格 (+)", ShortCode = "+H",
                    Category = TileBlockCategory.SpecialBuff, TerrainType = TileTerrainType.Road,
                    DefaultDeployability = DeployabilityFlags.Melee, DefaultDecal = TileDecalType.Heal,
                    PreviewColor = new Color(0.24f, 0.78f, 0.90f, 1f)
                },
                new TileBlockDefinition
                {
                    BlockId = "buff_def", DisplayName = "防御增益格", ShortCode = "DF",
                    Category = TileBlockCategory.SpecialBuff, TerrainType = TileTerrainType.Road,
                    DefaultDeployability = DeployabilityFlags.Melee, DefaultDecal = TileDecalType.DefenseUp,
                    PreviewColor = new Color(0.92f, 0.72f, 0.22f, 1f)
                },
                new TileBlockDefinition
                {
                    BlockId = "buff_atk", DisplayName = "高台攻距增益", ShortCode = "AT",
                    Category = TileBlockCategory.SpecialBuff, TerrainType = TileTerrainType.HighGround,
                    DefaultDeployability = DeployabilityFlags.Ranged, DefaultDecal = TileDecalType.AttackRangeUp,
                    PreviewColor = new Color(0.90f, 0.46f, 0.18f, 1f)
                },
                new TileBlockDefinition
                {
                    BlockId = "buff_haste", DisplayName = "加速格 (>>)", ShortCode = ">>",
                    Category = TileBlockCategory.SpecialBuff, TerrainType = TileTerrainType.Road,
                    DefaultDeployability = DeployabilityFlags.Melee, DefaultDecal = TileDecalType.Haste,
                    PreviewColor = new Color(0.86f, 0.80f, 0.24f, 1f)
                },
            };
        }
    }
}
