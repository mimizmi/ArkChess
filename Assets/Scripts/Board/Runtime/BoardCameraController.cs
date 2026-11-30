using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace ArkChess.Board
{
    public enum BoardCameraQuarter
    {
        TopLeftCombat = 0,     // Default player 1/4 view (left combat + hand/bench)
        TopRightCoop = 1,      // Co-op right 1/4 view
        BottomLeftBoss = 2,    // Lower-left Boss/Bench 1/4 view
        BottomRightEquip = 3,  // Lower-right Equipment/Bench 1/4 view
        FullBoard = 4,         // Full 19x21 overview
    }

    public enum CameraZoomFitMode
    {
        FitWidth = 0,   // Guarantee exact column count (e.g., 13 cols wide at tightest zoom)
        FitHeight = 1,  // Guarantee exact row count (e.g., 10 rows tall)
        FitBoth = 2,    // Ensure both width & height are at least the configured minimum
    }

    /// <summary>
    /// League of Legends-style tactical camera for the XY+Z ArkChess board:
    ///   - Starts focused on a 1/4 board quarter (configurable)
    ///   - Mouse wheel smooth zoom with configurable MinVisibleTiles &amp; MaxVisibleTiles
    ///   - Screen-edge panning, middle/right-mouse drag panning, and WASD/Arrow panning
    ///   - Strict XY bounds clamping within board limits
    ///   - Toggle Camera Lock (Y key or HUD button) &amp; Hold-Space temporary recenter
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public sealed class BoardCameraController : MonoBehaviour
    {
        [Header("Board Reference")]
        public BoardRenderer Board;
        public Vector2 BoardSizeFallback = new Vector2(21f, 19f);

        [Header("Tilt & Initial Quarter Framing")]
        [Tooltip("Vertical Y offset behind the focus point to create Arknights 2.5D perspective tilt.")]
        public float TiltYOffsetRatio = 0.42f;
        public BoardCameraQuarter StartQuarter = BoardCameraQuarter.TopLeftCombat;

        [Header("Zoom Constraints (Configurable in Board Tiles)")]
        [Tooltip("Tightest zoom visible tile span (cols, rows).")]
        public Vector2 MinVisibleTiles = new Vector2(13f, 10f);
        [Tooltip("Widest zoom visible tile span (cols, rows).")]
        public Vector2 MaxVisibleTiles = new Vector2(21f, 19f);
        [Tooltip("How MinVisibleTiles is enforced across different screen aspect ratios.")]
        public CameraZoomFitMode MinZoomFitMode = CameraZoomFitMode.FitWidth;
        [Tooltip("When enabled, widest zoom is also clamped so it never exceeds the actual board size.")]
        public bool ClampMaxToBoardBounds = true;
        [Tooltip("Extra margin around map edges (0 = viewport never exceeds map boundary).")]
        public float BoundsPadding = 0.25f;
        public float ZoomSpeed = 1.8f;
        public float ZoomSmoothTime = 10f;

        [Header("LoL-Style Panning")]
        public bool EnableEdgePan = true;
        [Range(4f, 64f)] public float EdgePanMarginPx = 18f;
        public float PanSpeed = 14f;
        public float DragPanSensitivity = 0.025f;
        public float MoveSmoothTime = 14f;

        [Header("Camera Lock")]
        public bool IsLocked = true;
        public Vector2 LockedAnchorXY = new Vector2(-4.5f, 1.5f);

        private Camera m_Cam;
        private Vector2 m_TargetFocusXY;
        private Vector2 m_CurrentFocusXY;
        private float m_TargetDistance;
        private float m_CurrentDistance;
        private bool m_IsDragging;
        private Vector2 m_LastPointerPos;

        public bool IsTemporarilyCentered { get; private set; }
        public float CurrentZoomNormalized
        {
            get
            {
                ComputeZoomDistanceLimits(out float minD, out float maxD);
                return Mathf.Approximately(minD, maxD) ? 0f : Mathf.InverseLerp(minD, maxD, m_CurrentDistance);
            }
        }

        private void Awake()
        {
            m_Cam = GetComponent<Camera>();
            if (Board == null)
                Board = FindFirstObjectByType<BoardRenderer>(FindObjectsInactive.Include);

            FocusQuarter(StartQuarter, instant: true);
        }

        private void LateUpdate()
        {
            HandleHotkeys();
            HandleZoomInput();

            bool holdSpace = IsSpaceHeld();
            IsTemporarilyCentered = holdSpace;

            if (IsLocked || holdSpace)
            {
                m_TargetFocusXY = ClampFocusToBounds(LockedAnchorXY);
            }
            else
            {
                HandlePanInput();
            }

            m_TargetFocusXY = ClampFocusToBounds(m_TargetFocusXY);

            float moveT = 1f - Mathf.Exp(-MoveSmoothTime * Time.unscaledDeltaTime);
            float zoomT = 1f - Mathf.Exp(-ZoomSmoothTime * Time.unscaledDeltaTime);

            m_CurrentFocusXY = Vector2.Lerp(m_CurrentFocusXY, m_TargetFocusXY, moveT);
            m_CurrentDistance = Mathf.Lerp(m_CurrentDistance, m_TargetDistance, zoomT);

            ApplyCameraTransform();
        }

        public void ToggleLock()
        {
            IsLocked = !IsLocked;
            if (IsLocked)
                m_TargetFocusXY = ClampFocusToBounds(LockedAnchorXY);
        }

        public void SetLocked(bool locked)
        {
            IsLocked = locked;
            if (IsLocked)
                m_TargetFocusXY = ClampFocusToBounds(LockedAnchorXY);
        }

        public void SetLockedAnchor(Vector2 worldXY, bool snapImmediately = false)
        {
            LockedAnchorXY = ClampFocusToBounds(worldXY);
            if (IsLocked || snapImmediately)
                m_TargetFocusXY = LockedAnchorXY;
            if (snapImmediately)
            {
                m_CurrentFocusXY = LockedAnchorXY;
                ApplyCameraTransform();
            }
        }

        public void FocusQuarter(BoardCameraQuarter quarter, bool instant = false)
        {
            Vector2 size = GetBoardSize();
            float qx = size.x * 0.24f;
            float qy = size.y * 0.22f;

            Vector2 anchor = quarter switch
            {
                BoardCameraQuarter.TopLeftCombat => new Vector2(-qx, qy * 0.65f),
                BoardCameraQuarter.TopRightCoop => new Vector2(qx, qy * 0.65f),
                BoardCameraQuarter.BottomLeftBoss => new Vector2(-qx, -qy),
                BoardCameraQuarter.BottomRightEquip => new Vector2(qx, -qy),
                _ => Vector2.zero
            };

            ComputeZoomDistanceLimits(out float minDist, out float maxDist);
            float dist = quarter == BoardCameraQuarter.FullBoard ? maxDist : minDist;
            m_TargetDistance = Mathf.Clamp(dist, minDist, maxDist);
            LockedAnchorXY = ClampFocusToBounds(anchor);
            m_TargetFocusXY = LockedAnchorXY;

            if (instant)
            {
                m_CurrentFocusXY = m_TargetFocusXY;
                m_CurrentDistance = m_TargetDistance;
                ApplyCameraTransform();
            }
        }

        private void HandleHotkeys()
        {
            if (WasKeyPressedThisFrame(KeyCode.Y))
                ToggleLock();
            else if (WasKeyPressedThisFrame(KeyCode.Alpha1))
                FocusQuarter(BoardCameraQuarter.TopLeftCombat);
            else if (WasKeyPressedThisFrame(KeyCode.Alpha2))
                FocusQuarter(BoardCameraQuarter.TopRightCoop);
            else if (WasKeyPressedThisFrame(KeyCode.Alpha3))
                FocusQuarter(BoardCameraQuarter.BottomLeftBoss);
            else if (WasKeyPressedThisFrame(KeyCode.Alpha4))
                FocusQuarter(BoardCameraQuarter.FullBoard);
        }

        private void HandleZoomInput()
        {
            ComputeZoomDistanceLimits(out float minDist, out float maxDist);
            float scroll = GetMouseScrollY();
            if (Mathf.Abs(scroll) > 0.001f)
                m_TargetDistance -= scroll * ZoomSpeed;

            m_TargetDistance = Mathf.Clamp(m_TargetDistance, minDist, maxDist);
        }

        private void HandlePanInput()
        {
            float dt = Time.unscaledDeltaTime;
            float zoomScale = Mathf.Lerp(0.65f, 1.45f, CurrentZoomNormalized);
            Vector2 delta = Vector2.zero;

            // 1. Keyboard WASD / Arrows
            Vector2 keyAxis = GetKeyboardPanAxis();
            if (keyAxis.sqrMagnitude > 0.001f)
                delta += keyAxis.normalized * (PanSpeed * zoomScale * dt);

            // 2. Middle or Right mouse drag pan
            Vector2 pointer = GetPointerPos();
            bool dragHeld = IsDragButtonHeld();
            if (dragHeld)
            {
                if (!m_IsDragging)
                {
                    m_IsDragging = true;
                    m_LastPointerPos = pointer;
                }
                else
                {
                    Vector2 screenDelta = pointer - m_LastPointerPos;
                    m_LastPointerPos = pointer;
                    delta -= screenDelta * (DragPanSensitivity * zoomScale);
                }
            }
            else
            {
                m_IsDragging = false;

                // 3. LoL-style screen edge panning (only when pointer is inside the game viewport)
                if (EnableEdgePan && pointer.x >= 0f && pointer.x <= Screen.width && pointer.y >= 0f && pointer.y <= Screen.height)
                {
                    Vector2 edgeDir = Vector2.zero;
                    if (pointer.x <= EdgePanMarginPx) edgeDir.x = -1f;
                    else if (pointer.x >= Screen.width - EdgePanMarginPx) edgeDir.x = 1f;

                    if (pointer.y <= EdgePanMarginPx) edgeDir.y = -1f;
                    else if (pointer.y >= Screen.height - EdgePanMarginPx) edgeDir.y = 1f;

                    if (edgeDir.sqrMagnitude > 0.001f)
                        delta += edgeDir.normalized * (PanSpeed * zoomScale * dt);
                }
            }

            m_TargetFocusXY += delta;
        }

        private void ApplyCameraTransform()
        {
            Vector3 focus = new Vector3(m_CurrentFocusXY.x, m_CurrentFocusXY.y, 0f);
            float yOffset = -m_CurrentDistance * TiltYOffsetRatio;
            transform.position = new Vector3(focus.x, focus.y + yOffset, -m_CurrentDistance);
            transform.LookAt(focus, Vector3.up);
        }

        /// <summary>
        /// Returns the current visible board span (cols, rows) at the active camera distance.
        /// </summary>
        public Vector2 GetCurrentVisibleTiles()
        {
            GetProjectionFactors(out float widthFactor, out float heightFactor);
            return new Vector2(m_CurrentDistance * widthFactor, m_CurrentDistance * heightFactor);
        }

        /// <summary>
        /// Computes exact min/max camera Z distances from configurable MinVisibleTiles &amp; MaxVisibleTiles.
        /// </summary>
        private void ComputeZoomDistanceLimits(out float minDist, out float maxDist)
        {
            GetProjectionFactors(out float widthFactor, out float heightFactor);
            Vector2 size = GetBoardSize();

            float targetMaxW = Mathf.Max(4f, MaxVisibleTiles.x);
            float targetMaxH = Mathf.Max(4f, MaxVisibleTiles.y);
            if (ClampMaxToBoardBounds)
            {
                targetMaxW = Mathf.Min(targetMaxW, size.x + BoundsPadding * 2f);
                targetMaxH = Mathf.Min(targetMaxH, size.y + BoundsPadding * 2f);
            }

            // Widest allowed view: neither horizontal nor vertical span exceeds max limit
            float dMaxW = targetMaxW / widthFactor;
            float dMaxH = targetMaxH / heightFactor;
            maxDist = Mathf.Max(2f, Mathf.Min(dMaxW, dMaxH));

            // Tightest allowed view based on MinZoomFitMode
            float dMinW = Mathf.Max(4f, MinVisibleTiles.x) / widthFactor;
            float dMinH = Mathf.Max(4f, MinVisibleTiles.y) / heightFactor;
            float rawMin = MinZoomFitMode switch
            {
                CameraZoomFitMode.FitWidth => dMinW,
                CameraZoomFitMode.FitHeight => dMinH,
                _ => Mathf.Max(dMinW, dMinH)
            };
            minDist = Mathf.Clamp(rawMin, 2f, maxDist);
        }

        private void GetProjectionFactors(out float widthFactor, out float heightFactor)
        {
            if (m_Cam == null)
                m_Cam = GetComponent<Camera>();

            float fov = m_Cam != null ? m_Cam.fieldOfView : 42f;
            float aspect = (m_Cam != null && m_Cam.aspect > 0.01f) ? m_Cam.aspect : (16f / 9f);
            float tanHalfFov = Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad);
            float r = TiltYOffsetRatio;
            float hyp = Mathf.Sqrt(1f + r * r);

            // Visible board-plane span per unit of Z distance:
            //   VisibleCols = d * 2 * sqrt(1 + r^2) * tan(fov/2) * aspect
            //   VisibleRows = d * 2 * (1 + r^2) * tan(fov/2)
            widthFactor = Mathf.Max(0.01f, 2f * hyp * tanHalfFov * aspect);
            heightFactor = Mathf.Max(0.01f, 2f * (1f + r * r) * tanHalfFov);
        }

        private Vector2 ClampFocusToBounds(Vector2 focus)
        {
            GetProjectionFactors(out float widthFactor, out float heightFactor);
            Vector2 size = GetBoardSize();

            float halfW = size.x * 0.5f + BoundsPadding;
            float halfH = size.y * 0.5f + BoundsPadding;

            float visHalfW = m_TargetDistance * widthFactor * 0.5f;
            float visHalfH = m_TargetDistance * heightFactor * 0.5f;

            float maxX = Mathf.Max(0f, halfW - visHalfW);
            float maxY = Mathf.Max(0f, halfH - visHalfH);

            return new Vector2(
                Mathf.Clamp(focus.x, -maxX, maxX),
                Mathf.Clamp(focus.y, -maxY, maxY));
        }

        private Vector2 GetBoardSize()
        {
            if (Board != null && Board.Layout != null)
                return new Vector2(Board.Layout.Cols * Board.Layout.CellSize, Board.Layout.Rows * Board.Layout.CellSize);
            return BoardSizeFallback;
        }

        // ── Input Abstraction (New Input System + Legacy Fallback) ────────────────

        private static float GetMouseScrollY()
        {
#if ENABLE_INPUT_SYSTEM
            if (Mouse.current != null)
                return Mouse.current.scroll.ReadValue().y * 0.01f;
#endif
            return Input.mouseScrollDelta.y;
        }

        private static Vector2 GetPointerPos()
        {
#if ENABLE_INPUT_SYSTEM
            if (Mouse.current != null)
                return Mouse.current.position.ReadValue();
#endif
            return Input.mousePosition;
        }

        private static bool IsDragButtonHeld()
        {
#if ENABLE_INPUT_SYSTEM
            if (Mouse.current != null)
                return Mouse.current.middleButton.isPressed || Mouse.current.rightButton.isPressed;
#endif
            return Input.GetMouseButton(2) || Input.GetMouseButton(1);
        }

        private static bool IsSpaceHeld()
        {
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null)
                return Keyboard.current.spaceKey.isPressed;
#endif
            return Input.GetKey(KeyCode.Space);
        }

        private static Vector2 GetKeyboardPanAxis()
        {
            float x = 0f, y = 0f;
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null)
            {
                if (Keyboard.current.aKey.isPressed || Keyboard.current.leftArrowKey.isPressed) x -= 1f;
                if (Keyboard.current.dKey.isPressed || Keyboard.current.rightArrowKey.isPressed) x += 1f;
                if (Keyboard.current.sKey.isPressed || Keyboard.current.downArrowKey.isPressed) y -= 1f;
                if (Keyboard.current.wKey.isPressed || Keyboard.current.upArrowKey.isPressed) y += 1f;
                return new Vector2(x, y);
            }
#endif
            if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) x -= 1f;
            if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) x += 1f;
            if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) y -= 1f;
            if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) y += 1f;
            return new Vector2(x, y);
        }

        private static bool WasKeyPressedThisFrame(KeyCode code)
        {
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null)
            {
                return code switch
                {
                    KeyCode.Y => Keyboard.current.yKey.wasPressedThisFrame,
                    KeyCode.Alpha1 => Keyboard.current.digit1Key.wasPressedThisFrame,
                    KeyCode.Alpha2 => Keyboard.current.digit2Key.wasPressedThisFrame,
                    KeyCode.Alpha3 => Keyboard.current.digit3Key.wasPressedThisFrame,
                    KeyCode.Alpha4 => Keyboard.current.digit4Key.wasPressedThisFrame,
                    _ => false
                };
            }
#endif
            return Input.GetKeyDown(code);
        }
    }
}
