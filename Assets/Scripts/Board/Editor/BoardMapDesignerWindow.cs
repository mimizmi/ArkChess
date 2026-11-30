using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace ArkChess.Board.Editor
{
    /// <summary>
    /// Full-featured UI Toolkit EditorWindow for block-unit map authoring and procedural generation:
    ///   - New (custom Cols x Rows), Load (project dropdown + file picker), Save (dirty tracking), Save As
    ///   - Live 3D Preview (auto-activates BoardRenderer, switches Industrial/Sand themes, frames 1/4 or Full view)
    ///   - Interactive 2D Grid + SceneView 3D Brush (Paint, Select, BoxFill, ReplaceAll, Eyedropper)
    ///   - Real-time BFS Spawn -> Goal connectivity check &amp; terrain counts
    ///   - Seeded Procedural Generator with 4 archetypes &amp; symmetry modes
    /// </summary>
    public sealed class BoardMapDesignerWindow : EditorWindow
    {
        private enum ToolMode
        {
            Paint = 0,
            Select = 1,
            BoxFill = 2,
            ReplaceAll = 3,
            Eyedropper = 4,
        }

        private const string DefaultMapsDir = "Assets/Data/Board";

        private BoardLayoutAsset m_Layout;
        private TileBlockCatalog m_Catalog;
        private BoardRenderer m_LiveBoard;
        private BoardGeneratorRecipe m_Recipe;

        private ToolMode m_Tool = ToolMode.Paint;
        private int m_ActiveBlockIndex;
        private bool m_SceneBrushEnabled = true;
        private bool m_IsDirty;
        private Vector2Int m_SelectedCell = new Vector2Int(-1, -1);
        private Vector2Int m_BoxStart = new Vector2Int(-1, -1);
        private bool m_IsDragging2D;

        // File bar UI refs
        private DropdownField m_SavedMapsDropdown;
        private IntegerField m_NewColsField;
        private IntegerField m_NewRowsField;
        private ObjectField m_LayoutField;
        private Button m_SaveBtn;
        private Label m_ValidationLabel;

        // Main UI refs
        private VisualElement m_PaletteContainer;
        private VisualElement m_GridContainer;
        private Label m_StatusLabel;
        private Label m_SelectedCellLabel;
        private EnumField m_CellTerrainField;
        private EnumField m_CellDecalField;
        private EnumFlagsField m_CellDeployField;
        private Toggle m_CellCustomElevToggle;
        private FloatField m_CellCustomElevField;

        // Procedural generator controls
        private EnumField m_ArchetypeField;
        private EnumField m_SymmetryField;
        private IntegerField m_SeedField;
        private SliderInt m_LanesField;
        private Slider m_HgDensityField;
        private Slider m_WaterRatioField;
        private SliderInt m_BuffCountField;
        private Toggle m_KeepServiceToggle;

        private readonly Dictionary<Vector2Int, VisualElement> m_CellViews = new Dictionary<Vector2Int, VisualElement>();
        private readonly List<string> m_DiscoveredLayoutPaths = new List<string>();

        [MenuItem("ArkChess/Board/Map Designer (Block Editor & Generator)")]
        public static void OpenWindow()
        {
            var win = GetWindow<BoardMapDesignerWindow>("ArkChess Map Designer");
            win.minSize = new Vector2(1120f, 680f);
        }

        private void OnEnable()
        {
            AutoBindDefaultAssets();
            SceneView.duringSceneGui += OnSceneGUI;
        }

        private void OnDisable()
        {
            SceneView.duringSceneGui -= OnSceneGUI;
        }

        private void AutoBindDefaultAssets()
        {
            if (m_LiveBoard == null)
                m_LiveBoard = Object.FindFirstObjectByType<BoardRenderer>(FindObjectsInactive.Include);
            if (m_Layout == null)
                m_Layout = m_LiveBoard != null && m_LiveBoard.Layout != null
                    ? m_LiveBoard.Layout
                    : AssetDatabase.LoadAssetAtPath<BoardLayoutAsset>($"{DefaultMapsDir}/BoardLayout_Stronghold19x21.asset");
            if (m_Catalog == null)
                m_Catalog = AssetDatabase.LoadAssetAtPath<TileBlockCatalog>($"{DefaultMapsDir}/TileBlockCatalog_Default.asset");
            if (m_Recipe == null)
                m_Recipe = AssetDatabase.LoadAssetAtPath<BoardGeneratorRecipe>($"{DefaultMapsDir}/BoardRecipe_Default.asset");
        }

        public void CreateGUI()
        {
            AutoBindDefaultAssets();

            var root = rootVisualElement;
            root.style.flexDirection = FlexDirection.Column;
            root.style.paddingLeft = 8;
            root.style.paddingRight = 8;
            root.style.paddingTop = 6;
            root.style.paddingBottom = 8;

            // ── ROW 1: FILE WORKFLOW (New / Load / Save / Save As / 3D Preview) ──
            var fileBar = new VisualElement();
            fileBar.style.flexDirection = FlexDirection.Row;
            fileBar.style.alignItems = Align.Center;
            fileBar.style.flexWrap = Wrap.Wrap;
            fileBar.style.marginBottom = 6;
            fileBar.style.paddingBottom = 6;
            fileBar.style.borderBottomWidth = 1;
            fileBar.style.borderBottomColor = new Color(1f, 1f, 1f, 0.14f);

            m_NewColsField = new IntegerField("宽") { value = m_Layout != null ? m_Layout.Cols : 21 };
            m_NewColsField.style.width = 66;
            m_NewColsField.labelElement.style.minWidth = 20;
            fileBar.Add(m_NewColsField);

            m_NewRowsField = new IntegerField("高") { value = m_Layout != null ? m_Layout.Rows : 19 };
            m_NewRowsField.style.width = 66;
            m_NewRowsField.labelElement.style.minWidth = 20;
            fileBar.Add(m_NewRowsField);

            var newBtn = new Button(CreateNewMap) { text = "新建地图" };
            newBtn.style.backgroundColor = new Color(0.18f, 0.45f, 0.28f, 1f);
            newBtn.style.color = Color.white;
            fileBar.Add(newBtn);

            m_SaveBtn = new Button(SaveCurrentMap) { text = "保存" };
            m_SaveBtn.style.backgroundColor = new Color(0.18f, 0.42f, 0.65f, 1f);
            m_SaveBtn.style.color = Color.white;
            fileBar.Add(m_SaveBtn);

            fileBar.Add(new Button(SaveMapAs) { text = "另存为..." });
            fileBar.Add(new Button(BrowseAndLoadMap) { text = "读取..." });

            m_SavedMapsDropdown = new DropdownField("已存地图");
            m_SavedMapsDropdown.style.width = 230;
            m_SavedMapsDropdown.labelElement.style.minWidth = 56;
            m_SavedMapsDropdown.RegisterValueChangedCallback(evt =>
            {
                int idx = m_SavedMapsDropdown.index;
                if (idx >= 0 && idx < m_DiscoveredLayoutPaths.Count)
                {
                    var loaded = AssetDatabase.LoadAssetAtPath<BoardLayoutAsset>(m_DiscoveredLayoutPaths[idx]);
                    if (loaded != null && loaded != m_Layout)
                        LoadLayoutAsset(loaded);
                }
            });
            fileBar.Add(m_SavedMapsDropdown);

            // Preview controls on right side of fileBar
            var previewBtn = new Button(() => PreviewIn3D(focusQuarter: false)) { text = "3D 全盘预览" };
            previewBtn.style.marginLeft = 10;
            previewBtn.style.backgroundColor = new Color(0.55f, 0.36f, 0.14f, 1f);
            previewBtn.style.color = Color.white;
            fileBar.Add(previewBtn);

            fileBar.Add(new Button(() => PreviewIn3D(focusQuarter: true)) { text = "1/4 视角预览" });
            fileBar.Add(new Button(CyclePreviewTheme) { text = "切换主题" });

            root.Add(fileBar);

            // ── ROW 2: TOOL & ASSET BAR ──────────────────────────────────────────
            var toolBar = new VisualElement();
            toolBar.style.flexDirection = FlexDirection.Row;
            toolBar.style.alignItems = Align.Center;
            toolBar.style.marginBottom = 6;

            m_LayoutField = new ObjectField("当前 Layout") { objectType = typeof(BoardLayoutAsset), value = m_Layout };
            m_LayoutField.style.width = 240;
            m_LayoutField.labelElement.style.minWidth = 72;
            m_LayoutField.RegisterValueChangedCallback(evt =>
            {
                if (evt.newValue is BoardLayoutAsset asset && asset != m_Layout)
                    LoadLayoutAsset(asset);
            });
            toolBar.Add(m_LayoutField);

            var catalogField = new ObjectField("Blocks") { objectType = typeof(TileBlockCatalog), value = m_Catalog };
            catalogField.style.width = 210;
            catalogField.labelElement.style.minWidth = 46;
            catalogField.RegisterValueChangedCallback(evt =>
            {
                m_Catalog = evt.newValue as TileBlockCatalog;
                RebuildPalette();
                Rebuild2DGrid();
            });
            toolBar.Add(catalogField);

            var toolField = new EnumField("工具", m_Tool);
            toolField.style.width = 165;
            toolField.labelElement.style.minWidth = 34;
            toolField.RegisterValueChangedCallback(evt =>
            {
                m_Tool = (ToolMode)evt.newValue;
                m_BoxStart = new Vector2Int(-1, -1);
                UpdateStatus();
            });
            toolBar.Add(toolField);

            var sceneBrushToggle = new Toggle("SceneView 刷子") { value = m_SceneBrushEnabled };
            sceneBrushToggle.style.marginLeft = 8;
            sceneBrushToggle.RegisterValueChangedCallback(evt => m_SceneBrushEnabled = evt.newValue);
            toolBar.Add(sceneBrushToggle);

            m_ValidationLabel = new Label();
            m_ValidationLabel.style.marginLeft = 12;
            m_ValidationLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            toolBar.Add(m_ValidationLabel);

            root.Add(toolBar);

            // ── MAIN 3-COLUMN SPLIT ──────────────────────────────────────────────
            var body = new VisualElement();
            body.style.flexDirection = FlexDirection.Row;
            body.style.flexGrow = 1;

            // Left: Block Palette
            var leftCol = new ScrollView();
            leftCol.style.width = 220;
            leftCol.style.marginRight = 8;
            leftCol.style.borderRightWidth = 1;
            leftCol.style.borderRightColor = new Color(1f, 1f, 1f, 0.12f);
            leftCol.style.paddingRight = 6;

            var palTitle = new Label("方块单元调色板 (Block Units)");
            palTitle.style.unityFontStyleAndWeight = FontStyle.Bold;
            palTitle.style.marginBottom = 6;
            leftCol.Add(palTitle);

            m_PaletteContainer = new VisualElement();
            leftCol.Add(m_PaletteContainer);
            body.Add(leftCol);

            // Center: 2D Interactive Grid
            var centerCol = new VisualElement();
            centerCol.style.flexGrow = 1;
            centerCol.style.marginRight = 8;

            m_StatusLabel = new Label("点击或拖拽 2D 网格 / 3D SceneView 进行方块替换");
            m_StatusLabel.style.marginBottom = 6;
            m_StatusLabel.style.color = new Color(0.55f, 0.88f, 1f, 1f);
            centerCol.Add(m_StatusLabel);

            var gridScroll = new ScrollView(ScrollViewMode.VerticalAndHorizontal);
            gridScroll.style.flexGrow = 1;
            gridScroll.style.backgroundColor = new Color(0.11f, 0.12f, 0.14f, 1f);
            gridScroll.style.paddingLeft = 6;
            gridScroll.style.paddingTop = 6;
            m_GridContainer = new VisualElement();
            m_GridContainer.RegisterCallback<PointerUpEvent>(_ => m_IsDragging2D = false);
            gridScroll.Add(m_GridContainer);
            centerCol.Add(gridScroll);
            body.Add(centerCol);

            // Right: Selected Cell Inspector + Procedural Generator
            var rightCol = new ScrollView();
            rightCol.style.width = 280;
            rightCol.style.borderLeftWidth = 1;
            rightCol.style.borderLeftColor = new Color(1f, 1f, 1f, 0.12f);
            rightCol.style.paddingLeft = 8;

            BuildCellInspectorSection(rightCol);
            BuildGeneratorSection(rightCol);
            body.Add(rightCol);

            root.Add(body);

            RefreshSavedMapsDropdown();
            RebuildPalette();
            Rebuild2DGrid();
            RefreshValidationStats();
            UpdateSaveButtonVisual();
            UpdateStatus();
        }

        // ── FILE OPERATIONS (NEW / LOAD / SAVE / SAVE AS / PREVIEW) ──────────────

        private void CreateNewMap()
        {
            int cols = Mathf.Clamp(m_NewColsField != null ? m_NewColsField.value : 21, 5, 64);
            int rows = Mathf.Clamp(m_NewRowsField != null ? m_NewRowsField.value : 19, 5, 64);

            EnsureFolder(DefaultMapsDir);
            string savePath = EditorUtility.SaveFilePanelInProject(
                "新建地图布局",
                $"BoardLayout_Custom_{cols}x{rows}",
                "asset",
                "选择新地图资产的保存位置",
                DefaultMapsDir);

            if (string.IsNullOrEmpty(savePath))
                return;

            var asset = CreateInstance<BoardLayoutAsset>();
            asset.Cols = cols;
            asset.Rows = rows;
            asset.CellSize = 1f;
            asset.BackgroundMargin = 1.25f;

            if (cols == BoardLayoutAsset.DefaultCols && rows == BoardLayoutAsset.DefaultRows)
            {
                asset.PopulateStrongholdDefaultLayout();
            }
            else
            {
                asset.EnsureAllocated();
                for (int r = 0; r < rows; r++)
                {
                    BoardZoneType z = BoardLayoutAsset.ResolveZone(r);
                    for (int c = 0; c < cols; c++)
                    {
                        bool border = r == 0 || r == rows - 1 || c == 0 || c == cols - 1;
                        asset.SetCell(c, r, border
                            ? TileCellData.Create(TileTerrainType.Forbidden, z, DeployabilityFlags.None, blockId: "forbidden")
                            : TileCellData.Create(TileTerrainType.Road, z, DeployabilityFlags.Melee, blockId: "road"));
                    }
                }
            }

            AssetDatabase.CreateAsset(asset, savePath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            LoadLayoutAsset(asset);
            RefreshSavedMapsDropdown();
            PreviewIn3D(focusQuarter: false);
            UpdateStatus($"已新建并加载地图: {Path.GetFileName(savePath)} ({cols}×{rows})");
        }

        private void SaveCurrentMap()
        {
            if (m_Layout == null) return;
            EditorUtility.SetDirty(m_Layout);
            AssetDatabase.SaveAssets();
            m_IsDirty = false;
            UpdateSaveButtonVisual();
            UpdateStatus($"已保存: {AssetDatabase.GetAssetPath(m_Layout)}");
        }

        private void SaveMapAs()
        {
            if (m_Layout == null) return;
            EnsureFolder(DefaultMapsDir);
            string savePath = EditorUtility.SaveFilePanelInProject(
                "地图另存为",
                $"{m_Layout.name}_Copy",
                "asset",
                "选择另存为路径",
                DefaultMapsDir);

            if (string.IsNullOrEmpty(savePath))
                return;

            var clone = Instantiate(m_Layout);
            AssetDatabase.CreateAsset(clone, savePath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            LoadLayoutAsset(clone);
            RefreshSavedMapsDropdown();
            UpdateStatus($"已另存为: {Path.GetFileName(savePath)}");
        }

        private void BrowseAndLoadMap()
        {
            string absPath = EditorUtility.OpenFilePanel("读取地图资产 (BoardLayoutAsset)", DefaultMapsDir, "asset");
            if (string.IsNullOrEmpty(absPath)) return;

            string projRoot = Path.GetFullPath(Application.dataPath + "/..").Replace('\\', '/');
            string normPath = Path.GetFullPath(absPath).Replace('\\', '/');
            if (!normPath.StartsWith(projRoot, System.StringComparison.OrdinalIgnoreCase))
            {
                EditorUtility.DisplayDialog("无法读取", "请选择当前 Unity 项目 Assets 目录内的 BoardLayoutAsset 文件。", "确定");
                return;
            }

            string relPath = normPath.Substring(projRoot.Length + 1);
            var asset = AssetDatabase.LoadAssetAtPath<BoardLayoutAsset>(relPath);
            if (asset == null)
            {
                EditorUtility.DisplayDialog("读取失败", $"所选资产不是有效的 BoardLayoutAsset:\n{relPath}", "确定");
                return;
            }

            LoadLayoutAsset(asset);
            RefreshSavedMapsDropdown();
            UpdateStatus($"已读取地图: {asset.name} ({asset.Cols}×{asset.Rows})");
        }

        private void LoadLayoutAsset(BoardLayoutAsset asset)
        {
            m_Layout = asset;
            m_IsDirty = false;
            m_SelectedCell = new Vector2Int(-1, -1);
            if (m_LayoutField != null) m_LayoutField.SetValueWithoutNotify(asset);
            if (m_NewColsField != null && asset != null) m_NewColsField.SetValueWithoutNotify(asset.Cols);
            if (m_NewRowsField != null && asset != null) m_NewRowsField.SetValueWithoutNotify(asset.Rows);

            Rebuild2DGrid();
            SyncLiveBoard();
            RefreshValidationStats();
            UpdateSaveButtonVisual();
        }

        private void RefreshSavedMapsDropdown()
        {
            if (m_SavedMapsDropdown == null) return;
            m_DiscoveredLayoutPaths.Clear();
            var labels = new List<string>();

            string[] guids = AssetDatabase.FindAssets("t:BoardLayoutAsset");
            int selectedIdx = -1;
            string currentPath = m_Layout != null ? AssetDatabase.GetAssetPath(m_Layout) : "";

            foreach (string g in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(g);
                m_DiscoveredLayoutPaths.Add(path);
                labels.Add(Path.GetFileNameWithoutExtension(path));
                if (string.Equals(path, currentPath, System.StringComparison.OrdinalIgnoreCase))
                    selectedIdx = labels.Count - 1;
            }

            m_SavedMapsDropdown.choices = labels;
            if (selectedIdx >= 0)
                m_SavedMapsDropdown.SetValueWithoutNotify(labels[selectedIdx]);
        }

        private void PreviewIn3D(bool focusQuarter)
        {
            // Activate procedural BoardRenderer and hide OfficialSceneController so the custom block map is immediately visible
            var official = Object.FindFirstObjectByType<OfficialSceneController>(FindObjectsInactive.Include);
            if (official != null)
                official.gameObject.SetActive(false);

            if (m_LiveBoard == null)
                m_LiveBoard = Object.FindFirstObjectByType<BoardRenderer>(FindObjectsInactive.Include);

            if (m_LiveBoard != null)
            {
                m_LiveBoard.gameObject.SetActive(true);
                SyncLiveBoard();

                // Frame SceneView & Main Camera nicely
                Vector3 focus = focusQuarter ? new Vector3(-4.5f, 1.5f, 0f) : Vector3.zero;
                float dist = focusQuarter ? 11.5f : 22f;

                var sv = SceneView.lastActiveSceneView;
                if (sv != null)
                {
                    sv.LookAt(focus, Quaternion.Euler(-22f, 0f, 0f), dist);
                    sv.Repaint();
                }

                var camCtrl = Object.FindFirstObjectByType<BoardCameraController>(FindObjectsInactive.Include);
                if (camCtrl != null)
                {
                    camCtrl.FocusQuarter(focusQuarter ? BoardCameraQuarter.TopLeftCombat : BoardCameraQuarter.FullBoard, instant: true);
                }

                UpdateStatus(focusQuarter ? "已切换到 3D 1/4 视角实时预览" : "已切换到 3D 19×21 全盘实时预览");
            }
            else
            {
                UpdateStatus("当前场景未找到 BoardRenderer，请先打开 BoardDemo.unity");
            }
        }

        private void CyclePreviewTheme()
        {
            if (m_LiveBoard == null)
                m_LiveBoard = Object.FindFirstObjectByType<BoardRenderer>(FindObjectsInactive.Include);
            if (m_LiveBoard == null) return;

            m_LiveBoard.gameObject.SetActive(true);
            m_LiveBoard.CycleTheme();
            SceneView.RepaintAll();
            string themeName = m_LiveBoard.ActiveTheme != null ? m_LiveBoard.ActiveTheme.DisplayName : "";
            UpdateStatus($"已切换 3D 预览主题: {themeName}");
        }

        private void MarkLayoutDirty()
        {
            if (m_Layout == null) return;
            EditorUtility.SetDirty(m_Layout);
            m_IsDirty = true;
            UpdateSaveButtonVisual();
            RefreshValidationStats();
        }

        private void UpdateSaveButtonVisual()
        {
            if (m_SaveBtn != null)
                m_SaveBtn.text = m_IsDirty ? "保存 *" : "保存";
        }

        private void RefreshValidationStats()
        {
            if (m_ValidationLabel == null || m_Layout == null) return;

            int roads = 0, hg = 0, water = 0, spawns = 0, goals = 0;
            var spawnCells = new List<Vector2Int>();
            var goalSet = new HashSet<Vector2Int>();

            for (int r = 0; r < m_Layout.Rows; r++)
            {
                for (int c = 0; c < m_Layout.Cols; c++)
                {
                    var t = m_Layout.GetCell(c, r).TerrainType;
                    if (t == TileTerrainType.Road) roads++;
                    else if (t == TileTerrainType.HighGround) hg++;
                    else if (t == TileTerrainType.Water) water++;
                    else if (t == TileTerrainType.EnemySpawn) { spawns++; spawnCells.Add(new Vector2Int(c, r)); }
                    else if (t == TileTerrainType.ProtectGoal) { goals++; goalSet.Add(new Vector2Int(c, r)); }
                }
            }

            bool connected = CheckConnectivityBfs(spawnCells, goalSet);
            string connText = (spawns == 0 || goals == 0)
                ? "⚠ 缺少红/蓝门"
                : (connected ? "✓ 红→蓝连通" : "✗ 路径断路");

            m_ValidationLabel.text = $"{connText} | 路:{roads} 高台:{hg} 水:{water} 红:{spawns} 蓝:{goals}";
            m_ValidationLabel.style.color = connected
                ? new Color(0.35f, 0.92f, 0.55f, 1f)
                : new Color(1f, 0.45f, 0.35f, 1f);
        }

        private bool CheckConnectivityBfs(List<Vector2Int> spawns, HashSet<Vector2Int> goals)
        {
            if (spawns.Count == 0 || goals.Count == 0) return false;
            var visited = new HashSet<Vector2Int>();
            var q = new Queue<Vector2Int>();
            foreach (var s in spawns)
            {
                visited.Add(s);
                q.Enqueue(s);
            }

            Vector2Int[] dirs = { Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right };
            while (q.Count > 0)
            {
                var cur = q.Dequeue();
                if (goals.Contains(cur)) return true;

                foreach (var d in dirs)
                {
                    var nxt = cur + d;
                    if (!m_Layout.IsInBounds(nxt.x, nxt.y) || visited.Contains(nxt))
                        continue;
                    var t = m_Layout.GetCell(nxt.x, nxt.y).TerrainType;
                    if (t == TileTerrainType.Road || t == TileTerrainType.ProtectGoal || t == TileTerrainType.EnemySpawn)
                    {
                        visited.Add(nxt);
                        q.Enqueue(nxt);
                    }
                }
            }
            return false;
        }

        // ── RIGHT PANEL SECTIONS ─────────────────────────────────────────────────

        private void BuildCellInspectorSection(VisualElement parent)
        {
            var title = new Label("选中方块属性 (Cell Inspector)");
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.marginBottom = 4;
            parent.Add(title);

            m_SelectedCellLabel = new Label("未选中格子");
            m_SelectedCellLabel.style.marginBottom = 6;
            parent.Add(m_SelectedCellLabel);

            m_CellTerrainField = new EnumField("地形", TileTerrainType.Road);
            m_CellTerrainField.RegisterValueChangedCallback(evt => ModifySelectedCell(c => c.TerrainType = (TileTerrainType)evt.newValue));
            parent.Add(m_CellTerrainField);

            m_CellDecalField = new EnumField("贴花", TileDecalType.None);
            m_CellDecalField.RegisterValueChangedCallback(evt => ModifySelectedCell(c => c.Decal = (TileDecalType)evt.newValue));
            parent.Add(m_CellDecalField);

            m_CellDeployField = new EnumFlagsField("可部署", DeployabilityFlags.Melee);
            m_CellDeployField.RegisterValueChangedCallback(evt => ModifySelectedCell(c => c.Deployability = (DeployabilityFlags)evt.newValue));
            parent.Add(m_CellDeployField);

            m_CellCustomElevToggle = new Toggle("自定义高度");
            m_CellCustomElevToggle.RegisterValueChangedCallback(evt => ModifySelectedCell(c => c.UseCustomElevation = evt.newValue));
            parent.Add(m_CellCustomElevToggle);

            m_CellCustomElevField = new FloatField("高度值");
            m_CellCustomElevField.RegisterValueChangedCallback(evt => ModifySelectedCell(c => c.CustomElevation = evt.newValue));
            parent.Add(m_CellCustomElevField);

            var sep = new VisualElement();
            sep.style.height = 1;
            sep.style.backgroundColor = new Color(1f, 1f, 1f, 0.15f);
            sep.style.marginTop = 12;
            sep.style.marginBottom = 12;
            parent.Add(sep);
        }

        private void BuildGeneratorSection(VisualElement parent)
        {
            var title = new Label("程序化地图生成 (Procedural Generator)");
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.marginBottom = 6;
            parent.Add(title);

            m_ArchetypeField = new EnumField("地形原型", m_Recipe != null ? m_Recipe.Archetype : BoardMapArchetype.MultiLaneFortress);
            parent.Add(m_ArchetypeField);

            m_SymmetryField = new EnumField("对称模式", m_Recipe != null ? m_Recipe.Symmetry : BoardSymmetryMode.MirrorVertical);
            parent.Add(m_SymmetryField);

            var seedRow = new VisualElement();
            seedRow.style.flexDirection = FlexDirection.Row;
            m_SeedField = new IntegerField("Seed") { value = m_Recipe != null ? m_Recipe.DefaultSeed : 1024 };
            m_SeedField.style.flexGrow = 1;
            seedRow.Add(m_SeedField);
            var rndBtn = new Button(() =>
            {
                m_SeedField.value = Random.Range(1, 999999);
                RunProceduralGenerate();
            }) { text = "随机" };
            seedRow.Add(rndBtn);
            parent.Add(seedRow);

            m_LanesField = new SliderInt("路线数", 1, 3) { value = m_Recipe != null ? m_Recipe.CombatLaneCount : 2, showInputField = true };
            parent.Add(m_LanesField);

            m_HgDensityField = new Slider("高台密度", 0f, 1f) { value = m_Recipe != null ? m_Recipe.HighGroundDensity : 0.42f, showInputField = true };
            parent.Add(m_HgDensityField);

            m_WaterRatioField = new Slider("水域比例", 0f, 0.35f) { value = m_Recipe != null ? m_Recipe.WaterRatio : 0.14f, showInputField = true };
            parent.Add(m_WaterRatioField);

            m_BuffCountField = new SliderInt("Buff 格数量", 0, 12) { value = m_Recipe != null ? m_Recipe.BuffDecalCount : 6, showInputField = true };
            parent.Add(m_BuffCountField);

            m_KeepServiceToggle = new Toggle("保留卫戍手牌/装备行 (Row 7-8)") { value = m_Recipe == null || m_Recipe.KeepStrongholdServiceRows };
            parent.Add(m_KeepServiceToggle);

            var genBtn = new Button(RunProceduralGenerate) { text = "生成程序化地图" };
            genBtn.style.height = 32;
            genBtn.style.marginTop = 8;
            genBtn.style.backgroundColor = new Color(0.18f, 0.45f, 0.65f, 1f);
            genBtn.style.color = Color.white;
            genBtn.style.unityFontStyleAndWeight = FontStyle.Bold;
            parent.Add(genBtn);

            var resetBtn = new Button(() =>
            {
                if (m_Layout == null) return;
                Undo.RecordObject(m_Layout, "Reset Default Stronghold Layout");
                m_Layout.PopulateStrongholdDefaultLayout();
                MarkLayoutDirty();
                Rebuild2DGrid();
                SyncLiveBoard();
            }) { text = "恢复默认 19×21 卫戍布局" };
            resetBtn.style.marginTop = 6;
            parent.Add(resetBtn);
        }

        private void RunProceduralGenerate()
        {
            if (m_Layout == null) return;

            var recipe = m_Recipe != null ? m_Recipe : CreateInstance<BoardGeneratorRecipe>();
            recipe.Archetype = (BoardMapArchetype)m_ArchetypeField.value;
            recipe.Symmetry = (BoardSymmetryMode)m_SymmetryField.value;
            recipe.DefaultSeed = m_SeedField.value;
            recipe.CombatLaneCount = m_LanesField.value;
            recipe.HighGroundDensity = m_HgDensityField.value;
            recipe.WaterRatio = m_WaterRatioField.value;
            recipe.BuffDecalCount = m_BuffCountField.value;
            recipe.KeepStrongholdServiceRows = m_KeepServiceToggle.value;
            recipe.Cols = m_Layout.Cols;
            recipe.Rows = m_Layout.Rows;

            Undo.RecordObject(m_Layout, "Generate Procedural Board");
            BoardProceduralGenerator.Generate(m_Layout, recipe, m_SeedField.value);
            MarkLayoutDirty();
            if (m_Recipe != null) EditorUtility.SetDirty(m_Recipe);
            else DestroyImmediate(recipe);

            Rebuild2DGrid();
            SyncLiveBoard();
            UpdateStatus($"已按 Seed #{m_SeedField.value} 生成 {m_ArchetypeField.value} 地图（记得点「保存」）");
        }

        // ── PALETTE & 2D GRID ────────────────────────────────────────────────────

        private void RebuildPalette()
        {
            if (m_PaletteContainer == null) return;
            m_PaletteContainer.Clear();
            if (m_Catalog == null || m_Catalog.Blocks == null) return;

            for (int i = 0; i < m_Catalog.Blocks.Count; i++)
            {
                int idx = i;
                var b = m_Catalog.Blocks[i];
                var btn = new Button(() =>
                {
                    m_ActiveBlockIndex = idx;
                    if (m_Tool == ToolMode.Select) m_Tool = ToolMode.Paint;
                    RebuildPalette();
                    UpdateStatus();
                });
                btn.style.flexDirection = FlexDirection.Row;
                btn.style.alignItems = Align.Center;
                btn.style.justifyContent = Justify.FlexStart;
                btn.style.height = 30;
                btn.style.marginBottom = 3;
                SetBorder(btn, idx == m_ActiveBlockIndex ? 2f : 1f, idx == m_ActiveBlockIndex
                    ? new Color(0.3f, 0.9f, 1f, 1f)
                    : new Color(1f, 1f, 1f, 0.15f));

                var swatch = new VisualElement();
                swatch.style.width = 16;
                swatch.style.height = 16;
                swatch.style.marginRight = 8;
                swatch.style.backgroundColor = b.PreviewColor;
                SetBorderRadius(swatch, 2f);
                btn.Add(swatch);

                var lbl = new Label($"[{b.ShortCode}] {b.DisplayName}");
                lbl.style.fontSize = 12;
                btn.Add(lbl);
                m_PaletteContainer.Add(btn);
            }
        }

        private void Rebuild2DGrid()
        {
            if (m_GridContainer == null) return;
            m_GridContainer.Clear();
            m_CellViews.Clear();
            if (m_Layout == null) return;

            m_Layout.EnsureAllocated();

            for (int r = m_Layout.Rows - 1; r >= 0; r--)
            {
                var rowEl = new VisualElement();
                rowEl.style.flexDirection = FlexDirection.Row;

                var rowIdxLabel = new Label(r.ToString("00"));
                rowIdxLabel.style.width = 22;
                rowIdxLabel.style.fontSize = 10;
                rowIdxLabel.style.unityTextAlign = TextAnchor.MiddleRight;
                rowIdxLabel.style.marginRight = 4;
                rowIdxLabel.style.color = new Color(0.65f, 0.7f, 0.78f, 1f);
                rowEl.Add(rowIdxLabel);

                for (int c = 0; c < m_Layout.Cols; c++)
                {
                    int col = c;
                    int row = r;
                    var cellEl = new VisualElement();
                    cellEl.style.width = 26;
                    cellEl.style.height = 24;
                    cellEl.style.marginRight = 2;
                    cellEl.style.marginBottom = 2;
                    cellEl.style.justifyContent = Justify.Center;
                    cellEl.style.alignItems = Align.Center;
                    SetBorderRadius(cellEl, 2f);

                    var codeLbl = new Label();
                    codeLbl.style.fontSize = 9;
                    codeLbl.style.color = Color.white;
                    codeLbl.pickingMode = PickingMode.Ignore;
                    cellEl.Add(codeLbl);

                    cellEl.RegisterCallback<PointerDownEvent>(evt =>
                    {
                        if (evt.button == 0)
                        {
                            m_IsDragging2D = true;
                            ApplyToolAt(col, row, isDrag: false);
                        }
                        else if (evt.button == 1)
                        {
                            PickBlockFromCell(col, row);
                        }
                    });
                    cellEl.RegisterCallback<PointerEnterEvent>(_ =>
                    {
                        if (m_IsDragging2D && m_Tool == ToolMode.Paint)
                            ApplyToolAt(col, row, isDrag: true);
                    });

                    m_CellViews[new Vector2Int(col, row)] = cellEl;
                    RefreshCellView(col, row);
                    rowEl.Add(cellEl);
                }

                m_GridContainer.Add(rowEl);
            }
        }

        private void RefreshCellView(int col, int row)
        {
            if (m_Layout == null || !m_CellViews.TryGetValue(new Vector2Int(col, row), out var cellEl))
                return;

            TileCellData cell = m_Layout.GetCell(col, row);
            TileBlockDefinition def = ResolveBlock(cell);
            Color bg = def != null ? def.PreviewColor : new Color(0.3f, 0.3f, 0.3f, 1f);

            cellEl.style.backgroundColor = bg;
            bool isSelected = m_SelectedCell.x == col && m_SelectedCell.y == row;
            SetBorder(cellEl, isSelected ? 2f : 1f, isSelected ? Color.yellow : new Color(0f, 0f, 0f, 0.35f));

            var lbl = cellEl.Q<Label>();
            if (lbl != null)
                lbl.text = cell.Decal != TileDecalType.None ? "*" : (def != null ? def.ShortCode : "");
        }

        private void ApplyToolAt(int col, int row, bool isDrag)
        {
            if (m_Layout == null || !m_Layout.IsInBounds(col, row))
                return;

            TileBlockDefinition activeBlock = GetActiveBlock();
            switch (m_Tool)
            {
                case ToolMode.Select:
                    SelectCell(col, row);
                    break;

                case ToolMode.Eyedropper:
                    PickBlockFromCell(col, row);
                    break;

                case ToolMode.Paint:
                    if (activeBlock == null) return;
                    Undo.RecordObject(m_Layout, "Paint Board Tile");
                    m_Layout.SetCell(col, row, activeBlock.ToCellData(BoardLayoutAsset.ResolveZone(row), (byte)((col * 7 + row * 13) & 3)));
                    MarkLayoutDirty();
                    SelectCell(col, row);
                    RefreshCellView(col, row);
                    SyncLiveBoard();
                    break;

                case ToolMode.BoxFill:
                    if (isDrag || activeBlock == null) return;
                    if (m_BoxStart.x < 0)
                    {
                        m_BoxStart = new Vector2Int(col, row);
                        UpdateStatus($"矩形填充起点 ({col}, {row}) — 再点终点完成填充");
                    }
                    else
                    {
                        Undo.RecordObject(m_Layout, "Box Fill Board Tiles");
                        int c0 = Mathf.Min(m_BoxStart.x, col);
                        int c1 = Mathf.Max(m_BoxStart.x, col);
                        int r0 = Mathf.Min(m_BoxStart.y, row);
                        int r1 = Mathf.Max(m_BoxStart.y, row);
                        for (int r = r0; r <= r1; r++)
                        {
                            for (int c = c0; c <= c1; c++)
                            {
                                m_Layout.SetCell(c, r, activeBlock.ToCellData(BoardLayoutAsset.ResolveZone(r), (byte)((c * 7 + r * 13) & 3)));
                                RefreshCellView(c, r);
                            }
                        }
                        MarkLayoutDirty();
                        m_BoxStart = new Vector2Int(-1, -1);
                        SyncLiveBoard();
                        UpdateStatus($"已填充矩形 ({c0},{r0}) -> ({c1},{r1})");
                    }
                    break;

                case ToolMode.ReplaceAll:
                    if (isDrag || activeBlock == null) return;
                    TileTerrainType targetType = m_Layout.GetCell(col, row).TerrainType;
                    Undo.RecordObject(m_Layout, "Batch Replace Board Tiles");
                    int count = 0;
                    for (int r = 0; r < m_Layout.Rows; r++)
                    {
                        for (int c = 0; c < m_Layout.Cols; c++)
                        {
                            if (m_Layout.GetCell(c, r).TerrainType == targetType)
                            {
                                m_Layout.SetCell(c, r, activeBlock.ToCellData(BoardLayoutAsset.ResolveZone(r), (byte)((c * 7 + r * 13) & 3)));
                                RefreshCellView(c, r);
                                count++;
                            }
                        }
                    }
                    MarkLayoutDirty();
                    SyncLiveBoard();
                    UpdateStatus($"已批量替换 {count} 个 {targetType} -> {activeBlock.DisplayName}");
                    break;
            }
        }

        private void SelectCell(int col, int row)
        {
            Vector2Int prev = m_SelectedCell;
            m_SelectedCell = new Vector2Int(col, row);
            if (prev.x >= 0) RefreshCellView(prev.x, prev.y);
            RefreshCellView(col, row);

            TileCellData cell = m_Layout.GetCell(col, row);
            m_SelectedCellLabel.text = $"格子 ({col}, {row}) | {cell.Zone}";
            m_CellTerrainField.SetValueWithoutNotify(cell.TerrainType);
            m_CellDecalField.SetValueWithoutNotify(cell.Decal);
            m_CellDeployField.SetValueWithoutNotify(cell.Deployability);
            m_CellCustomElevToggle.SetValueWithoutNotify(cell.UseCustomElevation);
            m_CellCustomElevField.SetValueWithoutNotify(cell.CustomElevation);
        }

        private void ModifySelectedCell(System.Action<TileCellData> mutator)
        {
            if (m_Layout == null || !m_Layout.IsInBounds(m_SelectedCell.x, m_SelectedCell.y))
                return;

            Undo.RecordObject(m_Layout, "Edit Board Cell");
            var cell = m_Layout.GetCell(m_SelectedCell.x, m_SelectedCell.y);
            mutator(cell);
            m_Layout.SetCell(m_SelectedCell.x, m_SelectedCell.y, cell);
            MarkLayoutDirty();
            RefreshCellView(m_SelectedCell.x, m_SelectedCell.y);
            SyncLiveBoard();
        }

        private void PickBlockFromCell(int col, int row)
        {
            if (m_Layout == null || m_Catalog == null || !m_Layout.IsInBounds(col, row))
                return;

            TileCellData cell = m_Layout.GetCell(col, row);
            TileBlockDefinition found = ResolveBlock(cell);
            if (found != null)
            {
                int idx = m_Catalog.Blocks.IndexOf(found);
                if (idx >= 0)
                {
                    m_ActiveBlockIndex = idx;
                    RebuildPalette();
                    UpdateStatus($"吸管已拾取: {found.DisplayName}");
                }
            }
        }

        private void OnSceneGUI(SceneView sceneView)
        {
            if (!m_SceneBrushEnabled || m_Layout == null)
                return;

            if (m_LiveBoard == null)
                m_LiveBoard = Object.FindFirstObjectByType<BoardRenderer>(FindObjectsInactive.Include);
            if (m_LiveBoard == null || !m_LiveBoard.gameObject.activeInHierarchy)
                return;

            Event e = Event.current;
            if (e.alt) return;

            Ray ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
            var converter = m_LiveBoard.GetCoordConverter();
            float planeElev = m_LiveBoard.ActiveTheme != null ? m_LiveBoard.ActiveTheme.RoadElevation : 0.2f;

            if (!converter.RaycastGrid(ray, planeElev, out int col, out int row, out _))
                return;

            Vector3 center = m_LiveBoard.GetCellWorldTopCenter(col, row);
            float half = m_Layout.CellSize * 0.5f;
            Handles.color = new Color(0.25f, 0.95f, 1f, 0.9f);
            Handles.DrawWireCube(center, new Vector3(half * 2f, half * 2f, 0.08f));
            sceneView.Repaint();

            int controlId = GUIUtility.GetControlID(FocusType.Passive);
            if (e.type == EventType.Layout)
                HandleUtility.AddDefaultControl(controlId);

            if ((e.type == EventType.MouseDown || (e.type == EventType.MouseDrag && m_Tool == ToolMode.Paint)) && e.button == 0)
            {
                ApplyToolAt(col, row, isDrag: e.type == EventType.MouseDrag);
                e.Use();
            }
        }

        private TileBlockDefinition GetActiveBlock()
        {
            if (m_Catalog == null || m_Catalog.Blocks == null || m_Catalog.Blocks.Count == 0)
                return null;
            return m_Catalog.Blocks[Mathf.Clamp(m_ActiveBlockIndex, 0, m_Catalog.Blocks.Count - 1)];
        }

        private TileBlockDefinition ResolveBlock(in TileCellData cell)
        {
            if (m_Catalog == null) return null;
            return m_Catalog.FindById(cell.BlockId) ?? m_Catalog.FindFallback(cell.TerrainType, cell.Decal);
        }

        private void SyncLiveBoard()
        {
            if (m_LiveBoard == null)
                m_LiveBoard = Object.FindFirstObjectByType<BoardRenderer>(FindObjectsInactive.Include);
            if (m_LiveBoard == null) return;

            m_LiveBoard.Layout = m_Layout;
            m_LiveBoard.BlockCatalog = m_Catalog;
            m_LiveBoard.RebuildBoard();
            SceneView.RepaintAll();
        }

        private void UpdateStatus(string customMsg = null)
        {
            if (m_StatusLabel == null) return;
            if (!string.IsNullOrEmpty(customMsg))
            {
                m_StatusLabel.text = customMsg;
                return;
            }
            var b = GetActiveBlock();
            string blockName = b != null ? b.DisplayName : "(无)";
            m_StatusLabel.text = $"工具: {m_Tool} | 当前方块: {blockName} | 左键编辑 / 右键吸管";
        }

        private static void EnsureFolder(string folderPath)
        {
            if (AssetDatabase.IsValidFolder(folderPath)) return;
            int idx = folderPath.LastIndexOf('/');
            EnsureFolder(folderPath.Substring(0, idx));
            AssetDatabase.CreateFolder(folderPath.Substring(0, idx), folderPath.Substring(idx + 1));
        }

        private static void SetBorder(VisualElement el, float width, Color color)
        {
            el.style.borderTopWidth = width;
            el.style.borderBottomWidth = width;
            el.style.borderLeftWidth = width;
            el.style.borderRightWidth = width;
            el.style.borderTopColor = color;
            el.style.borderBottomColor = color;
            el.style.borderLeftColor = color;
            el.style.borderRightColor = color;
        }

        private static void SetBorderRadius(VisualElement el, float radius)
        {
            el.style.borderTopLeftRadius = radius;
            el.style.borderTopRightRadius = radius;
            el.style.borderBottomLeftRadius = radius;
            el.style.borderBottomRightRadius = radius;
        }
    }
}
