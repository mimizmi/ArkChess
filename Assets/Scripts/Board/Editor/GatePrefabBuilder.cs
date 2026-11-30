using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace ArkChess.Board.Editor
{
    /// <summary>
    /// Generates authentic Arknights-style Red Gate (EnemySpawn) &amp; Blue Gate (ProtectGoal)
    /// 3D hollow wireframe glass cubes with a floating centered triangle-exclamation (!) SDF icon,
    /// matching the in-game Stronghold Protocol visual style.
    /// </summary>
    public static class GatePrefabBuilder
    {
        private const string PrefabDir = "Assets/Prefabs/Board";
        private const string MatDir = "Assets/Art/Terrain/Materials";
        public const string RedGatePrefabPath = PrefabDir + "/Gate_Red_EnemySpawn.prefab";
        public const string BlueGatePrefabPath = PrefabDir + "/Gate_Blue_ProtectGoal.prefab";

        [MenuItem("ArkChess/Board/Build Red & Blue Gate 3D Prefabs")]
        public static void BuildGatePrefabsAndBindCatalog()
        {
            EnsureFolder("Assets/Prefabs");
            EnsureFolder(PrefabDir);
            EnsureFolder("Assets/Art/Terrain");
            EnsureFolder(MatDir);

            Shader cubeShader = Shader.Find("ArkChess/Board/GateHologram");
            Shader iconShader = Shader.Find("ArkChess/Board/GateWarningIcon");
            if (cubeShader == null || iconShader == null)
            {
                Debug.LogError("[GatePrefabBuilder] Gate shaders not found. Recompile first.");
                return;
            }

            // Red Gate (EnemySpawn): crimson wireframe + subtle red glass fill + red warning triangle
            Material redCubeMat = CreateOrUpdateCubeMat(
                $"{MatDir}/MT_Gate_Red_Holo.mat", cubeShader,
                edgeColor: new Color(0.95f, 0.22f, 0.18f, 0.95f),
                fillColor: new Color(0.85f, 0.12f, 0.10f, 0.12f));
            Material redIconMat = CreateOrUpdateIconMat(
                $"{MatDir}/MT_Gate_Red_Icon.mat", iconShader,
                new Color(1.0f, 0.28f, 0.22f, 0.95f));

            // Blue Gate (ProtectGoal): cyan-blue wireframe + subtle blue glass fill + cyan warning triangle
            Material blueCubeMat = CreateOrUpdateCubeMat(
                $"{MatDir}/MT_Gate_Blue_Holo.mat", cubeShader,
                edgeColor: new Color(0.28f, 0.84f, 1.0f, 0.95f),
                fillColor: new Color(0.15f, 0.62f, 0.95f, 0.14f));
            Material blueIconMat = CreateOrUpdateIconMat(
                $"{MatDir}/MT_Gate_Blue_Icon.mat", iconShader,
                new Color(0.45f, 0.92f, 1.0f, 0.96f));

            GameObject redPrefab = BuildGatePrefab("Gate_Red_EnemySpawn", RedGatePrefabPath, redCubeMat, redIconMat);
            GameObject bluePrefab = BuildGatePrefab("Gate_Blue_ProtectGoal", BlueGatePrefabPath, blueCubeMat, blueIconMat);

            var catalog = AssetDatabase.LoadAssetAtPath<TileBlockCatalog>("Assets/Data/Board/TileBlockCatalog_Default.asset");
            if (catalog != null)
            {
                var sp = catalog.FindById("enemy_spawn");
                if (sp != null)
                {
                    sp.CustomPrefab = redPrefab;
                    sp.ReplaceProceduralMesh = false;
                }

                var gl = catalog.FindById("protect_goal");
                if (gl != null)
                {
                    gl.CustomPrefab = bluePrefab;
                    gl.ReplaceProceduralMesh = false;
                }

                EditorUtility.SetDirty(catalog);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[GatePrefabBuilder] Rebuilt authentic hollow-wireframe Red/Blue Gate 3D cubes with triangle (!) icon.");
        }

        private static GameObject BuildGatePrefab(string name, string prefabPath, Material cubeMat, Material iconMat)
        {
            var root = new GameObject(name);

            // 1. Hollow wireframe glass cube (0.94 x 0.94 x 0.88 rising along -Z)
            var cubeGo = new GameObject("WireframeCube");
            cubeGo.transform.SetParent(root.transform, false);
            var cubeMf = cubeGo.AddComponent<MeshFilter>();
            cubeMf.sharedMesh = CreateWireframeCubeAsset($"{PrefabDir}/{name}_CubeMesh.asset", 0.94f, 0.88f);
            var cubeMr = cubeGo.AddComponent<MeshRenderer>();
            cubeMr.sharedMaterial = cubeMat;
            cubeMr.shadowCastingMode = ShadowCastingMode.Off;
            cubeMr.receiveShadows = false;

            // 2. Centered floating triangle-exclamation (!) icon tilted slightly toward the tilted 2.5D camera
            var iconGo = new GameObject("WarningTriangleIcon");
            iconGo.transform.SetParent(root.transform, false);
            iconGo.transform.localPosition = new Vector3(0f, 0f, -0.46f);
            iconGo.transform.localRotation = Quaternion.Euler(22f, 0f, 0f);
            var iconMf = iconGo.AddComponent<MeshFilter>();
            iconMf.sharedMesh = CreateIconQuadAsset($"{PrefabDir}/{name}_IconMesh.asset", 0.56f);
            var iconMr = iconGo.AddComponent<MeshRenderer>();
            iconMr.sharedMaterial = iconMat;
            iconMr.shadowCastingMode = ShadowCastingMode.Off;
            iconMr.receiveShadows = false;

            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            Object.DestroyImmediate(root);
            return prefab;
        }

        private static Mesh CreateWireframeCubeAsset(string assetPath, float width, float height)
        {
            float h = width * 0.5f;
            float z0 = -0.01f;
            float z1 = -height;

            var mesh = new Mesh { name = System.IO.Path.GetFileNameWithoutExtension(assetPath) };
            var verts = new[]
            {
                // Top face (z = z1)
                new Vector3(-h, -h, z1), new Vector3( h, -h, z1), new Vector3( h,  h, z1), new Vector3(-h,  h, z1),
                // Bottom rim face (z = z0)
                new Vector3(-h,  h, z0), new Vector3( h,  h, z0), new Vector3( h, -h, z0), new Vector3(-h, -h, z0),
                // South wall
                new Vector3(-h, -h, z0), new Vector3( h, -h, z0), new Vector3( h, -h, z1), new Vector3(-h, -h, z1),
                // North wall
                new Vector3( h,  h, z0), new Vector3(-h,  h, z0), new Vector3(-h,  h, z1), new Vector3( h,  h, z1),
                // West wall
                new Vector3(-h,  h, z0), new Vector3(-h, -h, z0), new Vector3(-h, -h, z1), new Vector3(-h,  h, z1),
                // East wall
                new Vector3( h, -h, z0), new Vector3( h,  h, z0), new Vector3( h,  h, z1), new Vector3( h, -h, z1),
            };

            var uvs = new Vector2[24];
            var tris = new int[36];
            for (int f = 0; f < 6; f++)
            {
                int v = f * 4;
                uvs[v + 0] = new Vector2(0f, 0f);
                uvs[v + 1] = new Vector2(1f, 0f);
                uvs[v + 2] = new Vector2(1f, 1f);
                uvs[v + 3] = new Vector2(0f, 1f);

                int t = f * 6;
                tris[t + 0] = v + 0; tris[t + 1] = v + 3; tris[t + 2] = v + 2;
                tris[t + 3] = v + 0; tris[t + 4] = v + 2; tris[t + 5] = v + 1;
            }

            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return SaveOrUpdateMesh(assetPath, mesh);
        }

        private static Mesh CreateIconQuadAsset(string assetPath, float size)
        {
            float h = size * 0.5f;
            var mesh = new Mesh { name = System.IO.Path.GetFileNameWithoutExtension(assetPath) };
            mesh.SetVertices(new[]
            {
                new Vector3(-h, -h, 0f),
                new Vector3( h, -h, 0f),
                new Vector3( h,  h, 0f),
                new Vector3(-h,  h, 0f),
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
            return SaveOrUpdateMesh(assetPath, mesh);
        }

        private static Mesh SaveOrUpdateMesh(string assetPath, Mesh mesh)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
            if (existing != null)
            {
                EditorUtility.CopySerialized(mesh, existing);
                EditorUtility.SetDirty(existing);
                Object.DestroyImmediate(mesh);
                return existing;
            }
            AssetDatabase.CreateAsset(mesh, assetPath);
            return mesh;
        }

        private static Material CreateOrUpdateCubeMat(string path, Shader shader, Color edgeColor, Color fillColor)
        {
            var mat = LoadOrCreateMat(path, shader);
            mat.SetColor("_EdgeColor", edgeColor);
            mat.SetColor("_FillColor", fillColor);
            mat.SetFloat("_EdgeWidth", 0.045f);
            mat.SetFloat("_CornerBoost", 0.30f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateOrUpdateIconMat(string path, Shader shader, Color color)
        {
            var mat = LoadOrCreateMat(path, shader);
            mat.SetColor("_Color", color);
            mat.SetFloat("_OutlineWidth", 0.055f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material LoadOrCreateMat(string path, Shader shader)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (mat.shader != shader)
            {
                mat.shader = shader;
            }
            return mat;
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
