using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace ArkChess.Board.Editor
{
    /// <summary>
    /// One-click Editor generator for Stronghold Protocol board materials, dual theme assets
    /// (Industrial Initial + Desert Oasis), default 19x21 layout asset, and BoardDemo.unity scene.
    /// </summary>
    public static class BoardSetupEditor
    {
        private const string DataDir = "Assets/Data/Board";
        private const string MaterialDir = "Assets/Art/Terrain/Materials";
        private const string IndustrialTexDir = "Assets/Art/Terrain/Industrial";
        private const string SandTexDir = "Assets/Art/Terrain/Sand";
        private const string IndicatorTexDir = "Assets/Art/Terrain/Indicators";
        private const string DemoScenePath = "Assets/Scenes/BoardDemo.unity";

        [MenuItem("ArkChess/Board/Generate Board Assets & Demo Scene")]
        public static void GenerateAllAndDemoScene()
        {
            EnsureFolder("Assets/Data");
            EnsureFolder(DataDir);
            EnsureFolder(MaterialDir);

            AssetDatabase.Refresh();

            // 1. Create or update default 19x21 layout
            var layout = LoadOrCreateAsset<BoardLayoutAsset>($"{DataDir}/BoardLayout_Stronghold19x21.asset");
            layout.PopulateStrongholdDefaultLayout();
            EditorUtility.SetDirty(layout);

            // 2. Build Industrial Initial theme + URP materials
            var industrialTheme = BuildIndustrialTheme();

            // 3. Build Desert Oasis Sand theme + URP materials
            var sandTheme = BuildSandTheme();

            // 4. Build Indicator Unlit Transparent material
            Material indicatorMat = BuildIndicatorMaterial();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            // 5. Create BoardDemo.unity scene
            CreateDemoScene(layout, industrialTheme, sandTheme, indicatorMat);

            Debug.Log("[ArkChess.Board] Generated dual-theme URP materials, 19x21 layout, and BoardDemo.unity successfully.");
        }

        [MenuItem("ArkChess/Board/Rebuild Selected Board")]
        public static void RebuildSelectedBoard()
        {
            if (Selection.activeGameObject == null) return;
            var board = Selection.activeGameObject.GetComponentInParent<BoardRenderer>();
            if (board != null)
            {
                board.RebuildBoard();
                EditorUtility.SetDirty(board);
            }
        }

        private static BoardThemeAsset BuildIndustrialTheme()
        {
            var theme = LoadOrCreateAsset<BoardThemeAsset>($"{DataDir}/BoardTheme_Industrial.asset");
            theme.ApplyIndustrialDefaults();

            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
            Shader waterShader = Shader.Find("ArkChess/Board/URPWater");

            // Main Terrain PBR
            Material mainMat = LoadOrCreateMaterial($"{MaterialDir}/MT_Board_Industrial_Main.mat", urpLit);
            ConfigureUrpLitOpaque(
                mainMat,
                LoadTex($"{IndustrialTexDir}/TX_autochessi_D.png"),
                LoadTex($"{IndustrialTexDir}/TX_autochessi_N.png"),
                LoadTex($"{IndustrialTexDir}/TX_autochessi_M.png"),
                LoadTex($"{IndustrialTexDir}/TX_autochessi_E.png"),
                smoothness: 0.65f,
                emissionIntensity: 1.2f);

            // Background Slab
            Material bgMat = LoadOrCreateMaterial($"{MaterialDir}/MT_Board_Industrial_BG.mat", urpLit);
            ConfigureUrpLitOpaque(
                bgMat,
                LoadTex($"{IndustrialTexDir}/TX_autochessi_BG.png"),
                null,
                null,
                null,
                smoothness: 0.12f);

            // Common Decal Atlas (Transparent)
            Material decalMat = LoadOrCreateMaterial($"{MaterialDir}/MT_Board_Industrial_Decal.mat", urpLit);
            ConfigureUrpLitTransparent(
                decalMat,
                LoadTex($"{IndustrialTexDir}/TX_autochessi_common_D.png"),
                LoadTex($"{IndustrialTexDir}/TX_autochessi_common_E.png"));

            // Water Surface (cool dark industrial coolant)
            Material waterSurfMat = LoadOrCreateMaterial($"{MaterialDir}/MT_Board_Industrial_WaterSurface.mat", waterShader != null ? waterShader : urpLit);
            if (waterShader != null)
            {
                waterSurfMat.SetColor("_ShallowColor", new Color(0.10f, 0.36f, 0.44f, 0.58f));
                waterSurfMat.SetColor("_DeepColor", new Color(0.04f, 0.14f, 0.22f, 0.82f));
                waterSurfMat.SetTexture("_BumpMap", LoadTex($"{SandTexDir}/TX_AutochessSand_shuidi_N.png"));
                waterSurfMat.SetFloat("_Speed", 0.25f);
                EditorUtility.SetDirty(waterSurfMat);
            }

            theme.MainTerrainMaterial = mainMat;
            theme.BackgroundMaterial = bgMat;
            theme.DecalMaterial = decalMat;
            theme.WaterBedMaterial = bgMat;
            theme.WaterSurfaceMaterial = waterSurfMat;
            EditorUtility.SetDirty(theme);
            return theme;
        }

        private static BoardThemeAsset BuildSandTheme()
        {
            var theme = LoadOrCreateAsset<BoardThemeAsset>($"{DataDir}/BoardTheme_Sand.asset");
            theme.ApplySandDefaults();

            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
            Shader waterShader = Shader.Find("ArkChess/Board/URPWater");

            // Main Terrain PBR
            Material mainMat = LoadOrCreateMaterial($"{MaterialDir}/MT_Board_Sand_Main.mat", urpLit);
            ConfigureUrpLitOpaque(
                mainMat,
                LoadTex($"{SandTexDir}/TX_AutochessSand_A.png"),
                LoadTex($"{SandTexDir}/TX_AutochessSand_N.png"),
                LoadTex($"{SandTexDir}/TX_AutochessSand_M.png"),
                null,
                smoothness: 0.45f);

            // Background Slab
            Material bgMat = LoadOrCreateMaterial($"{MaterialDir}/MT_Board_Sand_BG.mat", urpLit);
            ConfigureUrpLitOpaque(
                bgMat,
                LoadTex($"{SandTexDir}/TX_AutochessSand_background_A.png"),
                LoadTex($"{SandTexDir}/TX_AutochessSand_background_N.png"),
                null,
                null,
                smoothness: 0.10f);

            // Common Decal Atlas (Transparent)
            Material decalMat = LoadOrCreateMaterial($"{MaterialDir}/MT_Board_Sand_Decal.mat", urpLit);
            ConfigureUrpLitTransparent(
                decalMat,
                LoadTex($"{SandTexDir}/TX_AutochessSand_common_A.png"),
                null);

            // Riverbed (shuidi)
            Material waterBedMat = LoadOrCreateMaterial($"{MaterialDir}/MT_Board_Sand_WaterBed.mat", urpLit);
            ConfigureUrpLitOpaque(
                waterBedMat,
                LoadTex($"{SandTexDir}/TX_AutochessSand_shuidi_A.png"),
                LoadTex($"{SandTexDir}/TX_AutochessSand_shuidi_N.png"),
                null,
                null,
                smoothness: 0.25f);

            // Oasis Water Surface (matching MT_AutochessSand_water params)
            Material waterSurfMat = LoadOrCreateMaterial($"{MaterialDir}/MT_Board_Sand_WaterSurface.mat", waterShader != null ? waterShader : urpLit);
            if (waterShader != null)
            {
                waterSurfMat.SetColor("_ShallowColor", new Color(0.18f, 0.62f, 0.64f, 0.60f));
                waterSurfMat.SetColor("_DeepColor", new Color(0.06f, 0.28f, 0.38f, 0.84f));
                waterSurfMat.SetTexture("_BumpMap", LoadTex($"{SandTexDir}/TX_AutochessSand_shuidi_N.png"));
                waterSurfMat.SetFloat("_NormalTiling", 0.562f);
                waterSurfMat.SetFloat("_BumpScale", 0.55f);
                waterSurfMat.SetFloat("_Speed", 0.38f);
                waterSurfMat.SetFloat("_CausticsStrength", 0.38f);
                EditorUtility.SetDirty(waterSurfMat);
            }

            theme.MainTerrainMaterial = mainMat;
            theme.BackgroundMaterial = bgMat;
            theme.DecalMaterial = decalMat;
            theme.WaterBedMaterial = waterBedMat;
            theme.WaterSurfaceMaterial = waterSurfMat;
            EditorUtility.SetDirty(theme);
            return theme;
        }

        private static Material BuildIndicatorMaterial()
        {
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
            Material mat = LoadOrCreateMaterial($"{MaterialDir}/MT_Board_TileIndicator.mat", unlit);
            mat.SetTexture("_BaseMap", LoadTex($"{IndicatorTexDir}/tile.png"));
            mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_Surface", 1f); // Transparent
            mat.SetFloat("_Blend", 0f);   // Alpha
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)RenderQueue.Transparent + 10;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void CreateDemoScene(
            BoardLayoutAsset layout,
            BoardThemeAsset industrialTheme,
            BoardThemeAsset sandTheme,
            Material indicatorMat)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // Perspective camera tilted slightly upward from -Y/-Z to showcase 3D tile elevation skirts (Arknights 2.5D angle)
            var camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = 42f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.08f, 0.09f, 0.11f, 1f);
            camGo.transform.position = new Vector3(0f, -8.5f, -19.5f);
            camGo.transform.LookAt(new Vector3(0f, -0.5f, 0f), Vector3.up);

            // Directional Light facing +Z (onto the XY board) with a slight side angle for normal maps & skirts
            var lightGo = new GameObject("Directional Light");
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.4f;
            light.color = new Color(1f, 0.97f, 0.92f, 1f);
            light.shadows = LightShadows.Soft;
            lightGo.transform.rotation = Quaternion.Euler(28f, -22f, 0f);

            // Stronghold Protocol Board
            var boardGo = new GameObject("StrongholdBoard");
            var boardRenderer = boardGo.AddComponent<BoardRenderer>();
            boardRenderer.Layout = layout;
            boardRenderer.Themes = new List<BoardThemeAsset> { industrialTheme, sandTheme };
            boardRenderer.ActiveThemeIndex = 0;
            boardRenderer.RebuildBoard();

            var interaction = boardGo.AddComponent<BoardInteractionController>();
            interaction.Board = boardRenderer;
            interaction.TargetCamera = cam;
            interaction.IndicatorMaterial = indicatorMat;

            EditorSceneManager.SaveScene(scene, DemoScenePath);
        }

        private static void ConfigureUrpLitOpaque(
            Material mat,
            Texture2D albedo,
            Texture2D normal,
            Texture2D metallicGloss,
            Texture2D emission,
            float smoothness,
            float emissionIntensity = 1f)
        {
            mat.SetFloat("_Surface", 0f);
            mat.SetFloat("_WorkflowMode", 1f); // Metallic
            mat.SetColor("_BaseColor", Color.white);
            mat.SetTexture("_BaseMap", albedo);
            mat.SetFloat("_Smoothness", smoothness);
            mat.SetFloat("_SmoothnessTextureChannel", 0f); // Metallic Alpha

            if (normal != null)
            {
                mat.SetTexture("_BumpMap", normal);
                mat.SetFloat("_BumpScale", 1f);
                mat.EnableKeyword("_NORMALMAP");
            }

            if (metallicGloss != null)
            {
                mat.SetTexture("_MetallicGlossMap", metallicGloss);
                mat.SetFloat("_Metallic", 1f);
                mat.EnableKeyword("_METALLICSPECGLOSSMAP");
            }
            else
            {
                mat.SetFloat("_Metallic", 0f);
            }

            if (emission != null)
            {
                mat.SetTexture("_EmissionMap", emission);
                mat.SetColor("_EmissionColor", Color.white * emissionIntensity);
                mat.EnableKeyword("_EMISSION");
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }

            mat.renderQueue = (int)RenderQueue.Geometry;
            EditorUtility.SetDirty(mat);
        }

        private static void ConfigureUrpLitTransparent(Material mat, Texture2D albedo, Texture2D emission)
        {
            mat.SetFloat("_Surface", 1f); // Transparent
            mat.SetFloat("_Blend", 0f);   // Alpha
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0f);
            mat.SetColor("_BaseColor", Color.white);
            mat.SetTexture("_BaseMap", albedo);
            mat.SetFloat("_Smoothness", 0.2f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");

            if (emission != null)
            {
                mat.SetTexture("_EmissionMap", emission);
                mat.SetColor("_EmissionColor", Color.white * 0.8f);
                mat.EnableKeyword("_EMISSION");
            }

            mat.renderQueue = (int)RenderQueue.Transparent;
            EditorUtility.SetDirty(mat);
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

        private static Material LoadOrCreateMaterial(string path, Shader shader)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (shader != null && mat.shader != shader)
            {
                mat.shader = shader;
            }
            return mat;
        }

        private static Texture2D LoadTex(string path) => AssetDatabase.LoadAssetAtPath<Texture2D>(path);

        private static void EnsureFolder(string folderPath)
        {
            if (AssetDatabase.IsValidFolder(folderPath))
                return;
            int idx = folderPath.LastIndexOf('/');
            string parent = folderPath.Substring(0, idx);
            string name = folderPath.Substring(idx + 1);
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, name);
        }
    }
}
