using UnityEngine;

namespace ArkChess.Board
{
    public enum BoardMapArchetype
    {
        StrongholdStandard = 0, // Classic 19x21 Stronghold zoning with procedural combat zone
        MultiLaneFortress = 1,  // 2-3 winding roads with flanking ranged high-ground islands
        OasisRiverSplit = 2,    // Vertical meandering water river with bridge chokepoints
        ArenaCrossroads = 3,    // Symmetrical central nexus with 4-way approaches
    }

    public enum BoardSymmetryMode
    {
        None = 0,
        MirrorVertical = 1,     // Top-bottom mirror across combat band
        MirrorHorizontal = 2,   // Left-right mirror
        QuadSymmetry = 3,       // Both axes mirrored
    }

    /// <summary>
    /// Rule-based recipe for procedurally generating playable, complex ArkChess boards.
    /// </summary>
    [CreateAssetMenu(fileName = "BoardRecipe_Default", menuName = "ArkChess/Board/Generator Recipe")]
    public sealed class BoardGeneratorRecipe : ScriptableObject
    {
        [Header("Archetype & Symmetry")]
        public BoardMapArchetype Archetype = BoardMapArchetype.MultiLaneFortress;
        public BoardSymmetryMode Symmetry = BoardSymmetryMode.MirrorVertical;
        public int DefaultSeed = 1024;

        [Header("Dimensions")]
        [Min(5)] public int Cols = BoardLayoutAsset.DefaultCols;
        [Min(5)] public int Rows = BoardLayoutAsset.DefaultRows;
        [Tooltip("Preserves Stronghold Protocol Row 7 (Reinforcements/Hand) & Row 8 (Equipment) service bands.")]
        public bool KeepStrongholdServiceRows = true;

        [Header("Terrain Density")]
        [Range(1, 3)] public int CombatLaneCount = 2;
        [Range(0f, 1f)] public float HighGroundDensity = 0.42f;
        [Range(0f, 0.35f)] public float WaterRatio = 0.14f;
        [Range(0, 12)] public int BuffDecalCount = 6;
    }
}
