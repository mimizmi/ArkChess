using System.Collections.Generic;
using UnityEngine;

namespace ArkChess.Board
{
    /// <summary>
    /// Visual theme asset for the 3D Stronghold Protocol board.
    /// Encapsulates URP materials, elevation profile, water settings, and exact UV atlas rectangles
    /// measured from unpacked Arknights terrain3d atlases.
    /// </summary>
    [CreateAssetMenu(fileName = "BoardTheme_Industrial", menuName = "ArkChess/Board/Board Theme Asset")]
    public sealed class BoardThemeAsset : ScriptableObject
    {
        [Header("Identity")]
        public string ThemeId = "industrial";
        public string DisplayName = "Industrial Initial (Rhodes)";

        [Header("URP Materials")]
        public Material MainTerrainMaterial;
        public Material BackgroundMaterial;
        public Material DecalMaterial;
        public Material WaterBedMaterial;
        public Material WaterSurfaceMaterial;

        [Header("Elevation Profile (positive rises toward -Z)")]
        [Tooltip("Base road top elevation (unpacked tile top ~0.20).")]
        public float RoadElevation = 0.20f;
        public float HighGroundElevation = 0.55f;
        public float ForbiddenElevation = 0.45f;
        public float PadElevation = 0.24f;
        [Tooltip("Water bed depth below ground (unpacked shuidi z = -0.86).")]
        public float WaterBedElevation = -0.86f;
        public float WaterSurfaceElevation = -0.25f;
        public float BackgroundElevation = -0.95f;
        [Tooltip("Bottom skirt depth for tile side walls.")]
        public float BaseSkirtElevation = -0.90f;
        [Tooltip("Small -Z offset for decals to prevent Z-fighting with tile tops.")]
        public float DecalZOffset = 0.015f;

        [Header("Background Tiling")]
        public Vector2 BackgroundUvScale = new Vector2(1f, 1f);

        [Header("Water Bed Tiling")]
        public float WaterBedTilesPerUv = 4f;

        [Header("Atlas UV Mappings")]
        public List<TerrainUvMapping> TerrainUvs = new List<TerrainUvMapping>();
        public List<DecalUvMapping> DecalUvs = new List<DecalUvMapping>();

        public float GetElevation(in TileCellData cell)
        {
            if (cell.UseCustomElevation)
                return cell.CustomElevation;

            return cell.TerrainType switch
            {
                TileTerrainType.HighGround => HighGroundElevation,
                TileTerrainType.Forbidden => ForbiddenElevation,
                TileTerrainType.ReinforcementPad => PadElevation,
                TileTerrainType.EquipmentPad => PadElevation,
                TileTerrainType.Water => WaterBedElevation,
                TileTerrainType.Void => BackgroundElevation,
                _ => RoadElevation
            };
        }

        public bool TryGetTerrainUv(TileTerrainType terrainType, out Rect topRect, out Rect sideRect)
        {
            if (TerrainUvs != null)
            {
                for (int i = 0; i < TerrainUvs.Count; i++)
                {
                    if (TerrainUvs[i].TerrainType == terrainType)
                    {
                        topRect = TerrainUvs[i].TopUvRect;
                        sideRect = TerrainUvs[i].SideUvRect;
                        return true;
                    }
                }
            }

            topRect = new Rect(0f, 0f, 1f, 1f);
            sideRect = topRect;
            return false;
        }

        public bool TryGetDecalUv(TileDecalType decalType, out Rect uvRect)
        {
            if (decalType != TileDecalType.None && DecalUvs != null)
            {
                for (int i = 0; i < DecalUvs.Count; i++)
                {
                    if (DecalUvs[i].DecalType == decalType)
                    {
                        uvRect = DecalUvs[i].UvRect;
                        return true;
                    }
                }
            }

            uvRect = default;
            return false;
        }

        /// <summary>
        /// Applies pixel-measured UV atlas rectangles for TX_autochessi_D.png &amp; TX_autochessi_common_D.png.
        /// </summary>
        [ContextMenu("Apply Industrial Initial UV Defaults")]
        public void ApplyIndustrialDefaults()
        {
            ThemeId = "industrial";
            DisplayName = "Industrial Initial (map_autochess_res)";
            RoadElevation = 0.20f;
            HighGroundElevation = 0.55f;
            ForbiddenElevation = 0.45f;
            PadElevation = 0.24f;
            WaterBedElevation = -0.86f;
            WaterSurfaceElevation = -0.25f;
            BackgroundElevation = -0.95f;
            BaseSkirtElevation = -0.90f;
            BackgroundUvScale = new Vector2(1f, 1f);

            Rect metalSide = new Rect(0.504f, 0.658f, 0.211f, 0.108f);
            Rect yellowSide = new Rect(0.004f, 0.004f, 0.122f, 0.182f);

            TerrainUvs = new List<TerrainUvMapping>
            {
                new TerrainUvMapping
                {
                    TerrainType = TileTerrainType.Road,
                    TopUvRect = new Rect(0.126f, 0.626f, 0.122f, 0.122f),
                    SideUvRect = metalSide
                },
                new TerrainUvMapping
                {
                    TerrainType = TileTerrainType.HighGround,
                    TopUvRect = new Rect(0.376f, 0.876f, 0.122f, 0.122f),
                    SideUvRect = metalSide
                },
                new TerrainUvMapping
                {
                    TerrainType = TileTerrainType.Forbidden,
                    TopUvRect = new Rect(0.532f, 0.506f, 0.148f, 0.146f),
                    SideUvRect = metalSide
                },
                new TerrainUvMapping
                {
                    TerrainType = TileTerrainType.ReinforcementPad,
                    TopUvRect = new Rect(0.002f, 0.252f, 0.246f, 0.246f),
                    SideUvRect = yellowSide
                },
                new TerrainUvMapping
                {
                    TerrainType = TileTerrainType.EquipmentPad,
                    TopUvRect = new Rect(0.252f, 0.252f, 0.246f, 0.246f),
                    SideUvRect = yellowSide
                },
                new TerrainUvMapping
                {
                    TerrainType = TileTerrainType.EnemySpawn,
                    TopUvRect = new Rect(0.376f, 0.626f, 0.122f, 0.122f),
                    SideUvRect = metalSide
                },
                new TerrainUvMapping
                {
                    TerrainType = TileTerrainType.ProtectGoal,
                    TopUvRect = new Rect(0.394f, 0.004f, 0.120f, 0.120f),
                    SideUvRect = yellowSide
                },
            };

            DecalUvs = new List<DecalUvMapping>
            {
                new DecalUvMapping { DecalType = TileDecalType.ForbiddenCross, UvRect = new Rect(0.002f, 0.752f, 0.246f, 0.246f) },
                new DecalUvMapping { DecalType = TileDecalType.Heal,           UvRect = new Rect(0.252f, 0.752f, 0.246f, 0.246f) },
                new DecalUvMapping { DecalType = TileDecalType.DefenseUp,      UvRect = new Rect(0.502f, 0.752f, 0.246f, 0.246f) },
                new DecalUvMapping { DecalType = TileDecalType.AttackRangeUp,  UvRect = new Rect(0.002f, 0.502f, 0.246f, 0.246f) },
                new DecalUvMapping { DecalType = TileDecalType.Bleed,          UvRect = new Rect(0.252f, 0.502f, 0.246f, 0.246f) },
                new DecalUvMapping { DecalType = TileDecalType.Reflect,        UvRect = new Rect(0.502f, 0.502f, 0.246f, 0.246f) },
                new DecalUvMapping { DecalType = TileDecalType.DefenseDown,    UvRect = new Rect(0.752f, 0.502f, 0.246f, 0.246f) },
                new DecalUvMapping { DecalType = TileDecalType.Haste,          UvRect = new Rect(0.002f, 0.252f, 0.246f, 0.246f) },
                new DecalUvMapping { DecalType = TileDecalType.DeployUp,       UvRect = new Rect(0.502f, 0.002f, 0.246f, 0.246f) },
                new DecalUvMapping { DecalType = TileDecalType.DeployDown,     UvRect = new Rect(0.752f, 0.002f, 0.246f, 0.246f) },
            };
        }

        /// <summary>
        /// Applies pixel-measured UV atlas rectangles for TX_AutochessSand_A.png &amp; TX_AutochessSand_common_A.png.
        /// </summary>
        [ContextMenu("Apply Desert Oasis Sand UV Defaults")]
        public void ApplySandDefaults()
        {
            ThemeId = "sand";
            DisplayName = "Desert Oasis (map_autochesssand_res)";
            RoadElevation = 0.20f;
            HighGroundElevation = 0.55f;
            ForbiddenElevation = 0.45f;
            PadElevation = 0.24f;
            WaterBedElevation = -0.86f;
            WaterSurfaceElevation = -0.25f;
            BackgroundElevation = -0.95f;
            BaseSkirtElevation = -0.90f;
            BackgroundUvScale = new Vector2(4f, 4f);

            Rect sandSide = new Rect(0.550f, 0.752f, 0.315f, 0.066f);
            Rect stoneSide = new Rect(0.568f, 0.876f, 0.226f, 0.120f);

            TerrainUvs = new List<TerrainUvMapping>
            {
                new TerrainUvMapping
                {
                    TerrainType = TileTerrainType.Road,
                    TopUvRect = new Rect(0.004f, 0.646f, 0.070f, 0.070f),
                    SideUvRect = sandSide
                },
                new TerrainUvMapping
                {
                    TerrainType = TileTerrainType.HighGround,
                    TopUvRect = new Rect(0.033f, 0.882f, 0.090f, 0.090f),
                    SideUvRect = sandSide
                },
                new TerrainUvMapping
                {
                    TerrainType = TileTerrainType.Forbidden,
                    TopUvRect = new Rect(0.568f, 0.876f, 0.226f, 0.120f),
                    SideUvRect = stoneSide
                },
                new TerrainUvMapping
                {
                    TerrainType = TileTerrainType.ReinforcementPad,
                    TopUvRect = new Rect(0.758f, 0.252f, 0.120f, 0.116f),
                    SideUvRect = sandSide
                },
                new TerrainUvMapping
                {
                    TerrainType = TileTerrainType.EquipmentPad,
                    TopUvRect = new Rect(0.884f, 0.382f, 0.058f, 0.058f),
                    SideUvRect = sandSide
                },
                new TerrainUvMapping
                {
                    TerrainType = TileTerrainType.EnemySpawn,
                    TopUvRect = new Rect(0.415f, 0.008f, 0.087f, 0.087f),
                    SideUvRect = stoneSide
                },
                new TerrainUvMapping
                {
                    TerrainType = TileTerrainType.ProtectGoal,
                    TopUvRect = new Rect(0.216f, 0.106f, 0.094f, 0.096f),
                    SideUvRect = sandSide
                },
            };

            DecalUvs = new List<DecalUvMapping>
            {
                new DecalUvMapping { DecalType = TileDecalType.ForbiddenCross, UvRect = new Rect(0.002f, 0.752f, 0.246f, 0.246f) },
                new DecalUvMapping { DecalType = TileDecalType.Heal,           UvRect = new Rect(0.252f, 0.752f, 0.246f, 0.246f) },
                new DecalUvMapping { DecalType = TileDecalType.DefenseUp,      UvRect = new Rect(0.502f, 0.752f, 0.246f, 0.246f) },
                new DecalUvMapping { DecalType = TileDecalType.DeployUp,       UvRect = new Rect(0.002f, 0.502f, 0.246f, 0.246f) },
                new DecalUvMapping { DecalType = TileDecalType.DeployDown,     UvRect = new Rect(0.252f, 0.502f, 0.246f, 0.246f) },
                new DecalUvMapping { DecalType = TileDecalType.Bleed,          UvRect = new Rect(0.515f, 0.498f, 0.246f, 0.246f) },
                new DecalUvMapping { DecalType = TileDecalType.Reflect,        UvRect = new Rect(0.002f, 0.252f, 0.246f, 0.246f) },
                new DecalUvMapping { DecalType = TileDecalType.DefenseDown,    UvRect = new Rect(0.252f, 0.252f, 0.246f, 0.246f) },
                new DecalUvMapping { DecalType = TileDecalType.AttackRangeUp,  UvRect = new Rect(0.742f, 0.002f, 0.254f, 0.254f) },
                new DecalUvMapping { DecalType = TileDecalType.Haste,          UvRect = new Rect(0.742f, 0.002f, 0.254f, 0.254f) },
            };
        }
    }
}
