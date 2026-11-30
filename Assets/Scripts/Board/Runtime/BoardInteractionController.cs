using System;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace ArkChess.Board
{
    /// <summary>
    /// Handles mouse raycast picking, hover/selection reticle rendering (using unpacked tile.png),
    /// and runtime theme switching (press T or click HUD button) on the XY+Z board.
    /// </summary>
    public sealed class BoardInteractionController : MonoBehaviour
    {
        [Header("References")]
        public BoardRenderer Board;
        public Camera TargetCamera;
        public Material IndicatorMaterial;

        [Header("Colors")]
        public Color HoverColor = new Color(0.25f, 0.95f, 1f, 0.9f);
        public Color SelectedColor = new Color(1f, 0.85f, 0.2f, 1f);
        public Color ForbiddenColor = new Color(1f, 0.3f, 0.25f, 0.85f);

        [Header("Debug HUD")]
        public bool ShowDebugHud = true;

        public Vector2Int HoveredCell { get; private set; } = new Vector2Int(-1, -1);
        public Vector2Int SelectedCell { get; private set; } = new Vector2Int(-1, -1);

        public event Action<int, int, TileCellData> OnCellClicked;

        private GameObject m_HoverQuad;
        private MeshRenderer m_HoverRenderer;
        private GameObject m_SelectQuad;
        private MeshRenderer m_SelectRenderer;
        private MaterialPropertyBlock m_Mpb;
        private static readonly int s_BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int s_ColorId = Shader.PropertyToID("_Color");

        private void Awake()
        {
            if (Board == null)
                Board = GetComponent<BoardRenderer>();
            if (TargetCamera == null)
                TargetCamera = Camera.main;

            m_Mpb = new MaterialPropertyBlock();
            CreateIndicatorQuads();
        }

        private void Update()
        {
            if (Board == null || Board.Layout == null || Board.ActiveTheme == null)
                return;

            if (TargetCamera == null)
                TargetCamera = Camera.main;
            if (TargetCamera == null)
                return;

            if (WasThemeTogglePressed())
                Board.CycleTheme();

            UpdateHoverAndClick();
        }

        private void UpdateHoverAndClick()
        {
            Vector2 pointerPos = GetPointerScreenPosition();
            Ray ray = TargetCamera.ScreenPointToRay(pointerPos);

            var converter = Board.GetCoordConverter();
            float defaultElev = Board.ActiveTheme.RoadElevation;

            if (converter.RaycastGrid(ray, defaultElev, out int col, out int row, out _))
            {
                // Refine once using the cell's actual elevation so elevated high-ground tiles pick accurately
                TileCellData roughCell = Board.Layout.GetCell(col, row);
                float actualElev = Board.ActiveTheme.GetElevation(roughCell);
                if (Mathf.Abs(actualElev - defaultElev) > 0.01f &&
                    converter.RaycastGrid(ray, actualElev, out int refinedCol, out int refinedRow, out _))
                {
                    col = refinedCol;
                    row = refinedRow;
                }

                HoveredCell = new Vector2Int(col, row);
                TileCellData cell = Board.Layout.GetCell(col, row);
                Vector3 center = Board.GetCellWorldTopCenter(col, row);
                center.z -= 0.03f;

                Color tint = cell.Deployability == DeployabilityFlags.None ? ForbiddenColor : HoverColor;
                SetQuadState(m_HoverQuad, m_HoverRenderer, true, center, Board.Layout.CellSize * 0.96f, tint);

                if (WasPrimaryClickPressed())
                {
                    SelectedCell = HoveredCell;
                    Vector3 selPos = center;
                    selPos.z -= 0.01f;
                    SetQuadState(m_SelectQuad, m_SelectRenderer, true, selPos, Board.Layout.CellSize * 1.02f, SelectedColor);
                    OnCellClicked?.Invoke(col, row, cell);
                }
            }
            else
            {
                HoveredCell = new Vector2Int(-1, -1);
                if (m_HoverQuad != null)
                    m_HoverQuad.SetActive(false);
            }
        }

        private void CreateIndicatorQuads()
        {
            m_HoverQuad = BuildIndicatorQuad("Indicator_Hover", out m_HoverRenderer);
            m_SelectQuad = BuildIndicatorQuad("Indicator_Selected", out m_SelectRenderer);
            m_HoverQuad.SetActive(false);
            m_SelectQuad.SetActive(false);
        }

        private GameObject BuildIndicatorQuad(string goName, out MeshRenderer renderer)
        {
            var go = new GameObject(goName);
            go.transform.SetParent(transform, false);

            var mf = go.AddComponent<MeshFilter>();
            var mesh = new Mesh { name = goName };
            mesh.SetVertices(new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3( 0.5f, -0.5f, 0f),
                new Vector3( 0.5f,  0.5f, 0f),
                new Vector3(-0.5f,  0.5f, 0f),
            });
            mesh.SetNormals(new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back });
            mesh.SetUVs(0, new[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(1f, 1f),
                new Vector2(0f, 1f),
            });
            mesh.SetTriangles(new[] { 0, 3, 2, 0, 2, 1 }, 0);
            mesh.RecalculateBounds();
            mf.sharedMesh = mesh;

            renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = IndicatorMaterial;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return go;
        }

        private void SetQuadState(GameObject quad, MeshRenderer renderer, bool active, Vector3 worldPos, float scale, Color color)
        {
            if (quad == null || renderer == null) return;
            quad.SetActive(active);
            if (!active) return;

            quad.transform.position = worldPos;
            quad.transform.localScale = new Vector3(scale, scale, 1f);

            m_Mpb.Clear();
            m_Mpb.SetColor(s_BaseColorId, color);
            m_Mpb.SetColor(s_ColorId, color);
            renderer.SetPropertyBlock(m_Mpb);
        }

        private static Vector2 GetPointerScreenPosition()
        {
#if ENABLE_INPUT_SYSTEM
            if (Mouse.current != null)
                return Mouse.current.position.ReadValue();
#endif
            return Input.mousePosition;
        }

        private static bool WasPrimaryClickPressed()
        {
#if ENABLE_INPUT_SYSTEM
            if (Mouse.current != null)
                return Mouse.current.leftButton.wasPressedThisFrame;
#endif
            return Input.GetMouseButtonDown(0);
        }

        private static bool WasThemeTogglePressed()
        {
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null)
                return Keyboard.current.tKey.wasPressedThisFrame;
#endif
            return Input.GetKeyDown(KeyCode.T);
        }

        private void OnGUI()
        {
            if (!ShowDebugHud || Board == null || Board.Layout == null || Board.ActiveTheme == null)
                return;

            GUILayout.BeginArea(new Rect(12, 12, 340, 175), GUI.skin.box);
            GUILayout.Label($"<b>ArkChess Board ({Board.Layout.Cols}x{Board.Layout.Rows})</b>");
            GUILayout.Label($"Theme: {Board.ActiveTheme.DisplayName}");

            GUILayout.BeginHorizontal();
            for (int i = 0; i < Board.Themes.Count; i++)
            {
                var t = Board.Themes[i];
                if (t == null) continue;
                string label = i == Board.ActiveThemeIndex ? $"[{t.ThemeId}]" : t.ThemeId;
                if (GUILayout.Button(label))
                    Board.SetTheme(i);
            }
            GUILayout.EndHorizontal();

            if (HoveredCell.x >= 0)
            {
                var cell = Board.Layout.GetCell(HoveredCell.x, HoveredCell.y);
                Vector3 wp = Board.GetCellWorldTopCenter(HoveredCell.x, HoveredCell.y);
                float spineOrder = BoardCoordConverter.GetSpineSortingOrder(wp.y);
                GUILayout.Label($"Hover: ({HoveredCell.x}, {HoveredCell.y}) | {cell.Zone} | {cell.TerrainType}");
                GUILayout.Label($"Decal: {cell.Decal} | Deploy: {cell.Deployability}");
                GUILayout.Label($"World: ({wp.x:F2}, {wp.y:F2}, {wp.z:F2}) | SpineOrder: {spineOrder:F1}");
            }
            else
            {
                GUILayout.Label("Hover a tile (press T to switch theme)");
            }

            GUILayout.EndArea();
        }
    }
}
