using System.Collections.Generic;
using System.IO;
using ArkChess.Board;
using ArkChess.Board.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace ArkChess.UI.Editor
{
    /// <summary>
    /// Sets up UI Toolkit PanelSettings, Block Catalog, Procedural Recipe, Official 3D Scenes,
    /// and integrates the pure UI Toolkit StrongholdBattleHUD into Assets/Scenes/BoardDemo.unity.
    /// </summary>
    public static class StrongholdUiBuilderEditor
    {
        private const string UiDir = "Assets/UI";
        private const string DataDir = "Assets/Data/Board";
        private const string IconArt = "Assets/Art/UI/Stronghold/Icons";
        private const string PanelSettingsPath = UiDir + "/StrongholdPanelSettings.asset";
        private const string HudUxmlPath = UiDir + "/StrongholdBattleHud.uxml";
        private const string LegacyUguiPrefabPath = "Assets/Prefabs/UI/StrongholdBattleHUD.prefab";
        private const string DemoScenePath = "Assets/Scenes/BoardDemo.unity";

        [MenuItem("ArkChess/UI/Build Official 3D Scenes & UI Toolkit HUD")]
        public static void BuildOfficialScenesAndHud()
        {
            EnsureFolder(UiDir);
            EnsureFolder("Assets/Data");
            EnsureFolder(DataDir);

            // Remove legacy uGUI prefab if present
            if (File.Exists(LegacyUguiPrefabPath))
                AssetDatabase.DeleteAsset(LegacyUguiPrefabPath);

            // 1. Create/update PanelSettings (1920x1080 ScaleWithScreenSize)
            PanelSettings panelSettings = EnsurePanelSettings();

            // 2. Create/update default TileBlockCatalog, Red/Blue Gate 3D Prefabs & BoardGeneratorRecipe
            TileBlockCatalog catalog = LoadOrCreateAsset<TileBlockCatalog>($"{DataDir}/TileBlockCatalog_Default.asset");
            if (catalog.Blocks == null || catalog.Blocks.Count == 0)
            {
                catalog.PopulateDefaultBlocks();
                EditorUtility.SetDirty(catalog);
            }
            GatePrefabBuilder.BuildGatePrefabsAndBindCatalog();

            BoardGeneratorRecipe recipe = LoadOrCreateAsset<BoardGeneratorRecipe>($"{DataDir}/BoardRecipe_Default.asset");
            EditorUtility.SetDirty(recipe);

            // 3. Import all extracted official 3D stages (m01, m05, m09, m10)
            var stages = OfficialSceneImporter.ImportAllOfficialScenes();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            // 4. Open or create BoardDemo.unity
            if (!File.Exists(DemoScenePath))
                BoardSetupEditor.GenerateAllAndDemoScene();

            var scene = EditorSceneManager.OpenScene(DemoScenePath, OpenSceneMode.Single);

            // Clean up any legacy uGUI Canvas / EventSystem / old UIDocument HUDs
            foreach (var oldHud in Object.FindObjectsByType<StrongholdBattleHud>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                Object.DestroyImmediate(oldHud.gameObject);
            foreach (var oldDoc in Object.FindObjectsByType<UIDocument>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                Object.DestroyImmediate(oldDoc.gameObject);
            foreach (var canvas in Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                Object.DestroyImmediate(canvas.gameObject);

            var mainLight = Object.FindFirstObjectByType<Light>();
            var mainCam = Object.FindFirstObjectByType<Camera>();
            var procBoard = Object.FindFirstObjectByType<BoardRenderer>(FindObjectsInactive.Include);
            if (procBoard != null)
            {
                procBoard.BlockCatalog = catalog;
                EditorUtility.SetDirty(procBoard);
            }

            BoardCameraController camCtrl = null;
            if (mainCam != null)
            {
                camCtrl = mainCam.GetComponent<BoardCameraController>();
                if (camCtrl == null)
                    camCtrl = mainCam.gameObject.AddComponent<BoardCameraController>();
                camCtrl.Board = procBoard;
                camCtrl.StartQuarter = BoardCameraQuarter.TopLeftCombat;
                camCtrl.IsLocked = true;
                camCtrl.FocusQuarter(BoardCameraQuarter.TopLeftCombat, instant: true);
                EditorUtility.SetDirty(camCtrl);
            }

            var interaction = Object.FindFirstObjectByType<BoardInteractionController>(FindObjectsInactive.Include);
            if (interaction != null)
                interaction.ShowDebugHud = false;

            // Create or update OfficialSceneRoot
            var sceneCtrl = Object.FindFirstObjectByType<OfficialSceneController>(FindObjectsInactive.Include);
            if (sceneCtrl == null)
            {
                var officialGo = new GameObject("OfficialSceneRoot");
                sceneCtrl = officialGo.AddComponent<OfficialSceneController>();
            }
            sceneCtrl.Stages = stages;
            sceneCtrl.ActiveStageIndex = 0;
            sceneCtrl.ViewMode = OfficialBoardViewMode.All;
            sceneCtrl.MainDirectionalLight = mainLight;
            sceneCtrl.ProceduralBoardFallback = procBoard;
            if (stages.Count > 0)
                sceneCtrl.LoadStage(0);

            // Create pure UI Toolkit HUD GameObject (UIDocument + StrongholdBattleHud)
            panelSettings = AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelSettingsPath);
            var uxmlAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(HudUxmlPath);

            var hudGo = new GameObject("StrongholdBattleHUD");
            var uiDoc = hudGo.AddComponent<UIDocument>();
            uiDoc.panelSettings = panelSettings;
            uiDoc.visualTreeAsset = uxmlAsset;
            uiDoc.sortingOrder = 10f;

            // Explicitly serialize m_PanelSettings & sourceAsset so Edit-Mode save never drops PanelSettings
            var docSo = new SerializedObject(uiDoc);
            docSo.FindProperty("m_PanelSettings").objectReferenceValue = panelSettings;
            docSo.FindProperty("sourceAsset").objectReferenceValue = uxmlAsset;
            docSo.FindProperty("m_SortingOrder").floatValue = 10f;
            docSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(uiDoc);

            var hudCtrl = hudGo.AddComponent<StrongholdBattleHud>();
            hudCtrl.SceneController = sceneCtrl;
            hudCtrl.ProceduralBoard = procBoard;
            hudCtrl.CameraController = camCtrl;
            hudCtrl.DefaultGeneratorRecipe = recipe;
            hudCtrl.BondSprites = FindSpritesInFolder($"{IconArt}/bondicon", 7);
            hudCtrl.ItemSprites = FindSpritesInFolder($"{IconArt}/shopitemicon", 4);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, DemoScenePath);
            AssetDatabase.SaveAssets();

            Debug.Log($"[StrongholdUiBuilder] Switched Battle HUD to UI Toolkit ({HudUxmlPath}) and wired {stages.Count} official scenes + BlockCatalog + GeneratorRecipe.");
        }

        private static PanelSettings EnsurePanelSettings()
        {
            var ps = AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelSettingsPath);
            if (ps == null)
            {
                ps = ScriptableObject.CreateInstance<PanelSettings>();
                AssetDatabase.CreateAsset(ps, PanelSettingsPath);
            }

            ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            ps.referenceResolution = new Vector2Int(1920, 1080);
            ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            ps.match = 0.5f;
            ps.sortingOrder = 10f;

            // Assign default Runtime Theme Style Sheet if available
            if (ps.themeStyleSheet == null)
            {
                string[] guids = AssetDatabase.FindAssets("t:ThemeStyleSheet");
                if (guids.Length > 0)
                    ps.themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(AssetDatabase.GUIDToAssetPath(guids[0]));
            }

            EditorUtility.SetDirty(ps);
            return ps;
        }

        private static T LoadOrCreateAsset<T>(string path) where T : ScriptableObject
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset == null)
            {
                asset = ScriptableObject.CreateInstance<T>();
                AssetDatabase.CreateAsset(asset, path);
            }
            return asset;
        }

        private static List<Sprite> FindSpritesInFolder(string folder, int maxCount)
        {
            var list = new List<Sprite>();
            if (!Directory.Exists(folder)) return list;
            string[] files = Directory.GetFiles(folder, "*.png");
            System.Array.Sort(files, System.StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < files.Length && list.Count < maxCount; i++)
            {
                var sp = AssetDatabase.LoadAssetAtPath<Sprite>(files[i].Replace('\\', '/'));
                if (sp != null) list.Add(sp);
            }
            return list;
        }

        private static void EnsureFolder(string folderPath)
        {
            if (AssetDatabase.IsValidFolder(folderPath)) return;
            int idx = folderPath.LastIndexOf('/');
            EnsureFolder(folderPath.Substring(0, idx));
            AssetDatabase.CreateFolder(folderPath.Substring(0, idx), folderPath.Substring(idx + 1));
        }
    }
}
