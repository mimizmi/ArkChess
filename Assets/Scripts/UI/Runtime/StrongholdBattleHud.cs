using System.Collections.Generic;
using ArkChess.Board;
using UnityEngine;
using UnityEngine.UIElements;

namespace ArkChess.UI
{
    /// <summary>
    /// UI Toolkit runtime controller matching the authentic Stronghold Protocol HUD layout:
    ///   - Top-Center 2-tier match bar + horizontal circular bond badges
    ///   - Top-Right digital countdown + segmented bar + ready toggle + camera lock pill
    ///   - Left 4 vertical equipment/tactic slots
    ///   - Bottom-Center ready status banner + Bottom-Right collapsible Shop Card Drawer
    ///   - Collapsible Dev Drawer for switching 10 official stages, procedural maps &amp; camera views
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class StrongholdBattleHud : MonoBehaviour
    {
        [Header("Scene Links")]
        public OfficialSceneController SceneController;
        public BoardRenderer ProceduralBoard;
        public BoardCameraController CameraController;
        public BoardGeneratorRecipe DefaultGeneratorRecipe;

        [Header("Official Sprites")]
        public List<Sprite> BondSprites = new List<Sprite>();
        public List<Sprite> ItemSprites = new List<Sprite>();

        private static readonly string[] s_RomanLevels = { "I", "II", "III", "IV", "V", "VI" };

        private UIDocument m_Document;
        private Label m_StageTitleLabel;
        private Label m_RoundNumLabel;
        private Label m_CountdownLabel;
        private VisualElement m_CountdownBarFill;
        private Label m_HpLabel;
        private Label m_FundsLabel;
        private Label m_ShopLevelLabel;
        private VisualElement m_ShopDrawer;
        private VisualElement m_DevDrawer;
        private VisualElement m_ReadyBannerPill;
        private Label m_ReadyBannerText;
        private Button m_ReadyBtn;
        private Button m_ViewModeBtn;
        private Button m_CamLockBtn;
        private Label m_CamSpanLabel;

        private float m_Countdown = 53f;
        private int m_Funds = 12;
        private int m_ShopLevel = 5;
        private int m_SeedCounter = 1001;
        private bool m_IsReady = true;
        private bool m_ShopFrozen;
        private bool m_ShopExpanded;
        private bool m_DevExpanded;
        private bool m_ShowingProcedural;

        private void OnEnable()
        {
            m_Document = GetComponent<UIDocument>();
            if (m_Document == null || m_Document.rootVisualElement == null)
                return;

            BindElements(m_Document.rootVisualElement);
            RefreshHudLabels();
        }

        private void BindElements(VisualElement root)
        {
            m_StageTitleLabel = root.Q<Label>("stage-title-label");
            m_RoundNumLabel = root.Q<Label>("round-num-label");
            m_CountdownLabel = root.Q<Label>("countdown-label");
            m_CountdownBarFill = root.Q<VisualElement>("countdown-bar-fill");
            m_HpLabel = root.Q<Label>("hp-label");
            m_FundsLabel = root.Q<Label>("funds-label");
            m_ShopLevelLabel = root.Q<Label>("shop-level-label");
            m_ShopDrawer = root.Q<VisualElement>("shop-drawer");
            m_DevDrawer = root.Q<VisualElement>("dev-drawer");
            m_ReadyBannerPill = root.Q<VisualElement>("ready-banner-pill");
            m_ReadyBannerText = root.Q<Label>("ready-banner-text");
            m_ReadyBtn = root.Q<Button>("btn-ready");
            m_ViewModeBtn = root.Q<Button>("btn-view-mode");
            m_CamLockBtn = root.Q<Button>("btn-cam-lock");
            m_CamSpanLabel = root.Q<Label>("cam-span-label");

            BindButton(root, "btn-toggle-dev", OnToggleDevDrawer);
            BindButton(root, "btn-ready", OnToggleReady);
            BindButton(root, "btn-prev-stage", OnPrevStage);
            BindButton(root, "btn-next-stage", OnNextStage);
            BindButton(root, "btn-toggle-procedural", OnToggleProcedural);
            BindButton(root, "btn-view-mode", OnCycleViewMode);
            BindButton(root, "btn-gen-random", OnGenerateRandomMap);
            BindButton(root, "btn-cam-lock", OnToggleCameraLock);
            BindButton(root, "btn-cam-quarter", () => { CameraController?.FocusQuarter(BoardCameraQuarter.TopLeftCombat); RefreshHudLabels(); });
            BindButton(root, "btn-cam-full", () => { CameraController?.FocusQuarter(BoardCameraQuarter.FullBoard); RefreshHudLabels(); });
            BindButton(root, "btn-min-dec", () => AdjustZoomTiles(minDelta: -1f, maxDelta: 0f));
            BindButton(root, "btn-min-inc", () => AdjustZoomTiles(minDelta: +1f, maxDelta: 0f));
            BindButton(root, "btn-max-dec", () => AdjustZoomTiles(minDelta: 0f, maxDelta: -1f));
            BindButton(root, "btn-max-inc", () => AdjustZoomTiles(minDelta: 0f, maxDelta: +1f));
            BindButton(root, "btn-shop-upgrade", OnUpgradeShop);
            BindButton(root, "btn-shop-refresh", OnRefreshShop);
            BindButton(root, "btn-shop-freeze", OnToggleFreeze);
            BindButton(root, "btn-shop-toggle", OnToggleShop);

            for (int i = 0; i < 7; i++)
            {
                var iconEl = root.Q<VisualElement>($"bond-icon-{i}");
                if (iconEl != null && BondSprites != null && i < BondSprites.Count && BondSprites[i] != null)
                    iconEl.style.backgroundImage = new StyleBackground(BondSprites[i]);
            }

            for (int i = 0; i < 4; i++)
            {
                var itemEl = root.Q<VisualElement>($"item-icon-{i}");
                if (itemEl != null && ItemSprites != null && i < ItemSprites.Count && ItemSprites[i] != null)
                    itemEl.style.backgroundImage = new StyleBackground(ItemSprites[i]);
            }
        }

        private static void BindButton(VisualElement root, string name, System.Action callback)
        {
            var btn = root.Q<Button>(name);
            if (btn != null)
                btn.clicked += callback;
        }

        private void Update()
        {
            m_Countdown -= Time.deltaTime;
            if (m_Countdown <= 0f)
                m_Countdown = 60f;

            SetCountdown(m_Countdown, 60f);

            if (m_CamLockBtn != null && CameraController != null)
                m_CamLockBtn.text = CameraController.IsLocked ? "🔒 锁定(Y)" : "🔓 自由(Y)";

            if (m_CamSpanLabel != null && CameraController != null && m_DevExpanded)
            {
                Vector2 vis = CameraController.GetCurrentVisibleTiles();
                m_CamSpanLabel.text = $"视野: {vis.x:F1}×{vis.y:F1} 格 | 最窄:{CameraController.MinVisibleTiles.x:F0} 最宽:{CameraController.MaxVisibleTiles.x:F0}";
            }
        }

        private void AdjustZoomTiles(float minDelta, float maxDelta)
        {
            if (CameraController == null)
                CameraController = FindFirstObjectByType<BoardCameraController>();
            if (CameraController == null) return;

            CameraController.MinVisibleTiles.x = Mathf.Clamp(CameraController.MinVisibleTiles.x + minDelta, 6f, CameraController.MaxVisibleTiles.x);
            CameraController.MaxVisibleTiles.x = Mathf.Clamp(CameraController.MaxVisibleTiles.x + maxDelta, CameraController.MinVisibleTiles.x, 30f);
        }

        public void SetCountdown(float seconds, float maxSeconds)
        {
            if (m_CountdownLabel != null)
                m_CountdownLabel.text = Mathf.CeilToInt(seconds).ToString("00");
            if (m_CountdownBarFill != null)
                m_CountdownBarFill.style.height = Length.Percent(Mathf.Clamp01(seconds / Mathf.Max(0.01f, maxSeconds)) * 100f);
        }

        public void SetFunds(int funds)
        {
            m_Funds = Mathf.Max(0, funds);
            if (m_FundsLabel != null)
                m_FundsLabel.text = m_Funds.ToString();
        }

        public void SetShopLevel(int level)
        {
            m_ShopLevel = Mathf.Clamp(level, 1, 6);
            if (m_ShopLevelLabel != null)
                m_ShopLevelLabel.text = s_RomanLevels[m_ShopLevel - 1];
        }

        private void OnToggleDevDrawer()
        {
            m_DevExpanded = !m_DevExpanded;
            if (m_DevDrawer != null)
                m_DevDrawer.EnableInClassList("is-hidden", !m_DevExpanded);
        }

        private void OnToggleReady()
        {
            m_IsReady = !m_IsReady;
            if (m_ReadyBtn != null)
            {
                m_ReadyBtn.text = m_IsReady ? "✕ 取消准备" : "✓ 准备";
                m_ReadyBtn.EnableInClassList("ready-btn--not-ready", !m_IsReady);
            }
            if (m_ReadyBannerPill != null)
                m_ReadyBannerPill.EnableInClassList("is-hidden", !m_IsReady || m_ShopExpanded);
        }

        private void OnToggleCameraLock()
        {
            if (CameraController == null)
                CameraController = FindFirstObjectByType<BoardCameraController>();
            CameraController?.ToggleLock();
            RefreshHudLabels();
        }

        private void OnPrevStage()
        {
            if (SceneController == null || SceneController.Stages.Count == 0) return;
            ShowOfficialMode(true);
            int next = (SceneController.ActiveStageIndex - 1 + SceneController.Stages.Count) % SceneController.Stages.Count;
            SceneController.LoadStage(next);
            RefreshHudLabels();
        }

        private void OnNextStage()
        {
            if (SceneController == null || SceneController.Stages.Count == 0) return;
            ShowOfficialMode(true);
            SceneController.CycleStage();
            RefreshHudLabels();
        }

        private void OnCycleViewMode()
        {
            if (SceneController == null) return;
            int next = ((int)SceneController.ViewMode + 1) % 4;
            SceneController.ApplyViewMode((OfficialBoardViewMode)next);
            RefreshHudLabels();
        }

        private void OnToggleProcedural()
        {
            if (ProceduralBoard == null) return;
            ShowOfficialMode(m_ShowingProcedural);
            RefreshHudLabels();
        }

        public void OnGenerateRandomMap()
        {
            if (ProceduralBoard == null || ProceduralBoard.Layout == null) return;
            ShowOfficialMode(false);
            m_SeedCounter++;
            if (DefaultGeneratorRecipe != null)
                BoardProceduralGenerator.Generate(ProceduralBoard.Layout, DefaultGeneratorRecipe, m_SeedCounter);
            else
                BoardProceduralGenerator.GenerateDefault(ProceduralBoard.Layout, BoardMapArchetype.MultiLaneFortress, m_SeedCounter);

            ProceduralBoard.RebuildBoard();
            RefreshHudLabels();
        }

        private void ShowOfficialMode(bool official)
        {
            m_ShowingProcedural = !official;
            if (ProceduralBoard != null)
                ProceduralBoard.gameObject.SetActive(!official);
            if (SceneController != null)
                SceneController.gameObject.SetActive(official);
        }

        private void OnToggleShop()
        {
            m_ShopExpanded = !m_ShopExpanded;
            if (m_ShopDrawer != null)
                m_ShopDrawer.EnableInClassList("is-hidden", !m_ShopExpanded);
            if (m_ReadyBannerPill != null)
                m_ReadyBannerPill.EnableInClassList("is-hidden", m_ShopExpanded || !m_IsReady);
        }

        private void OnRefreshShop()
        {
            if (m_Funds >= 2)
                SetFunds(m_Funds - 2);
        }

        private void OnToggleFreeze()
        {
            m_ShopFrozen = !m_ShopFrozen;
        }

        private void OnUpgradeShop()
        {
            if (m_ShopLevel < 6 && m_Funds >= 4)
            {
                SetFunds(m_Funds - 4);
                SetShopLevel(m_ShopLevel + 1);
            }
        }

        public void RefreshHudLabels()
        {
            if (m_StageTitleLabel != null)
            {
                if (m_ShowingProcedural && ProceduralBoard != null && ProceduralBoard.ActiveTheme != null)
                    m_StageTitleLabel.text = $"方块地图 (Seed #{m_SeedCounter}) · {ProceduralBoard.ActiveTheme.ThemeId}";
                else if (SceneController != null && SceneController.ActiveStage != null)
                    m_StageTitleLabel.text = SceneController.ActiveStage.DisplayName;
                else
                    m_StageTitleLabel.text = "卫戍协议 Stronghold Protocol";
            }

            if (m_ViewModeBtn != null && SceneController != null)
            {
                m_ViewModeBtn.text = SceneController.ViewMode switch
                {
                    OfficialBoardViewMode.Normal => "视角: 普通 (H1)",
                    OfficialBoardViewMode.Coop => "视角: 联防 (H1+H2)",
                    OfficialBoardViewMode.Boss => "视角: 首领 (H3)",
                    _ => "视角: 全览 (ALL)"
                };
            }

            if (m_RoundNumLabel != null) m_RoundNumLabel.text = "12";
            if (m_HpLabel != null) m_HpLabel.text = "30";
            SetFunds(m_Funds);
            SetShopLevel(m_ShopLevel);
        }
    }
}
