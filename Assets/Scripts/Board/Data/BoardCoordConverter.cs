using UnityEngine;

namespace ArkChess.Board
{
    /// <summary>
    /// Coordinate converter between logical grid coordinates (col, row) and Unity world space.
    /// Follows Arknights native battle scene &amp; SpineDots convention:
    ///   +X = column (left to right)
    ///   +Y = row    (bottom to top)
    ///   -Z = elevation (higher tiles sit closer to camera; water/pits sit deeper at +Z)
    /// </summary>
    public readonly struct BoardCoordConverter
    {
        public readonly int Cols;
        public readonly int Rows;
        public readonly float CellSize;
        public readonly Vector3 Origin;

        public BoardCoordConverter(int cols, int rows, float cellSize, Vector3 boardCenter)
        {
            Cols = Mathf.Max(1, cols);
            Rows = Mathf.Max(1, rows);
            CellSize = Mathf.Max(0.01f, cellSize);
            Origin = new Vector3(
                boardCenter.x - Cols * CellSize * 0.5f,
                boardCenter.y - Rows * CellSize * 0.5f,
                boardCenter.z);
        }

        public bool IsInBounds(int col, int row) => col >= 0 && col < Cols && row >= 0 && row < Rows;

        /// <summary>
        /// Returns the center of cell (col, row) in world space.
        /// Positive elevation moves toward -Z (closer to the camera).
        /// </summary>
        public Vector3 GridToWorldCenter(int col, int row, float elevation = 0f)
        {
            return new Vector3(
                Origin.x + (col + 0.5f) * CellSize,
                Origin.y + (row + 0.5f) * CellSize,
                Origin.z - elevation);
        }

        /// <summary>
        /// Returns the bottom-left corner of cell (col, row) in world space.
        /// </summary>
        public Vector3 GridToWorldMin(int col, int row, float elevation = 0f)
        {
            return new Vector3(
                Origin.x + col * CellSize,
                Origin.y + row * CellSize,
                Origin.z - elevation);
        }

        /// <summary>
        /// Converts a world-space point on the XY board plane to logical grid (col, row).
        /// Returns true if the cell is within board bounds.
        /// </summary>
        public bool WorldToGrid(Vector3 worldPos, out int col, out int row)
        {
            col = Mathf.FloorToInt((worldPos.x - Origin.x) / CellSize);
            row = Mathf.FloorToInt((worldPos.y - Origin.y) / CellSize);
            return IsInBounds(col, row);
        }

        /// <summary>
        /// Intersects a world-space ray with the XY plane at Z = Origin.z - planeElevation.
        /// </summary>
        public bool RaycastGrid(Ray ray, float planeElevation, out int col, out int row, out Vector3 hitPoint)
        {
            float targetZ = Origin.z - planeElevation;
            if (Mathf.Abs(ray.direction.z) < 1e-5f)
            {
                col = -1;
                row = -1;
                hitPoint = Vector3.zero;
                return false;
            }

            float t = (targetZ - ray.origin.z) / ray.direction.z;
            if (t < 0f)
            {
                col = -1;
                row = -1;
                hitPoint = Vector3.zero;
                return false;
            }

            hitPoint = ray.origin + ray.direction * t;
            return WorldToGrid(hitPoint, out col, out row);
        }

        /// <summary>
        /// Returns the SpineDots-compatible sortingOrder for a unit standing at the given world Y.
        /// Matches SpineDotsDemoSpawner (sortingOrder = worldY * -10f).
        /// </summary>
        public static float GetSpineSortingOrder(float worldY, float subOffset = 0f)
        {
            return worldY * -10f + subOffset;
        }
    }
}
