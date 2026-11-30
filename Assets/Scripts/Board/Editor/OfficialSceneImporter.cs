using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace ArkChess.Board.Editor
{
    /// <summary>
    /// Reads extracted scene_manifest.json + OBJ meshes under Assets/Art/OfficialScenes/<stageId>/,
    /// generates URP Lit / URPWater materials, and builds ready-to-use Stage Prefabs under Assets/Prefabs/Scenes/.
    /// </summary>
    public static class OfficialSceneImporter
    {
        private const string ScenesRoot = "Assets/Art/OfficialScenes";
        private const string TexRoot = "Assets/Art/OfficialScenes/Textures";
        private const string MatRoot = "Assets/Art/OfficialScenes/Materials";
        private const string PrefabRoot = "Assets/Prefabs/Scenes";

        [MenuItem("ArkChess/Board/Import Official 3D Scenes")]
        public static List<OfficialStageEntry> ImportAllOfficialScenes()
        {
            EnsureFolder("Assets/Prefabs");
            EnsureFolder(PrefabRoot);
            EnsureFolder(MatRoot);
            AssetDatabase.Refresh();

            var entries = new List<OfficialStageEntry>();
            if (!Directory.Exists(ScenesRoot))
            {
                Debug.LogWarning($"[OfficialSceneImporter] Directory not found: {ScenesRoot}");
                return entries;
            }

            string[] stageDirs = Directory.GetDirectories(ScenesRoot);
            Array.Sort(stageDirs, StringComparer.OrdinalIgnoreCase);

            foreach (string dir in stageDirs)
            {
                string manifestPath = Path.Combine(dir, "scene_manifest.json");
                if (!File.Exists(manifestPath))
                    continue;

                var entry = ImportStage(dir, manifestPath);
                if (entry != null)
                    entries.Add(entry);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[OfficialSceneImporter] Imported {entries.Count} official Stronghold Protocol 3D scenes.");
            return entries;
        }

        private static OfficialStageEntry ImportStage(string stageDir, string manifestPath)
        {
            string stageId = Path.GetFileName(stageDir);
            string json = File.ReadAllText(manifestPath);

            var matMap = BuildStageMaterials(json);
            var chunks = ParseChunks(json);

            var root = new GameObject($"Scene_{stageId}");
            var groupNodes = new Dictionary<string, Transform>(StringComparer.OrdinalIgnoreCase);

            foreach (var chunk in chunks)
            {
                string grpName = string.IsNullOrEmpty(chunk.Group) ? "BASE" : chunk.Group;
                if (!groupNodes.TryGetValue(grpName, out Transform grpTr))
                {
                    var grpGo = new GameObject(grpName);
                    grpGo.transform.SetParent(root.transform, false);
                    grpTr = grpGo.transform;
                    groupNodes[grpName] = grpTr;
                }

                string objAssetPath = $"{ScenesRoot}/{stageId}/meshes/{chunk.MeshFile}";
                Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(objAssetPath);
                if (mesh == null)
                {
                    // Fallback: load all sub-assets from OBJ
                    foreach (var sub in AssetDatabase.LoadAllAssetsAtPath(objAssetPath))
                    {
                        if (sub is Mesh m)
                        {
                            mesh = m;
                            break;
                        }
                    }
                }

                if (mesh == null)
                    continue;

                var child = new GameObject(Path.GetFileNameWithoutExtension(chunk.MeshFile));
                child.transform.SetParent(grpTr, false);

                var mf = child.AddComponent<MeshFilter>();
                mf.sharedMesh = mesh;

                var mr = child.AddComponent<MeshRenderer>();
                if (matMap.TryGetValue(chunk.Material, out Material mat) && mat != null)
                    mr.sharedMaterial = mat;
                else
                    mr.sharedMaterial = AssetDatabase.GetBuiltinExtraResource<Material>("Default-Material.mat");
            }

            string prefabPath = $"{PrefabRoot}/Scene_{stageId}.prefab";
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            UnityEngine.Object.DestroyImmediate(root);

            return new OfficialStageEntry
            {
                StageId = stageId,
                DisplayName = ResolveDisplayName(stageId),
                Prefab = prefab,
                LightIntensity = 1.25f,
                LightColor = new Color(1f, 0.94f, 0.88f, 1f)
            };
        }

        private static string ResolveDisplayName(string stageId)
        {
            if (stageId.EndsWith("m01")) return "M01 沙地绿洲 I (Sand)";
            if (stageId.EndsWith("m02")) return "M02 沙地绿洲 II (Sand)";
            if (stageId.EndsWith("m03")) return "M03 沙地绿洲 III (Sand)";
            if (stageId.EndsWith("m04")) return "M04 沙地绿洲 IV (Sand)";
            if (stageId.EndsWith("m05")) return "M05 叙拉古地铁 (Syracuse)";
            if (stageId.EndsWith("m06")) return "M06 沙地绿洲 V (Sand)";
            if (stageId.EndsWith("m09")) return "M09 冰原荒野 I (Icewild)";
            if (stageId.EndsWith("m10")) return "M10 莱塔尼亚教堂 I (LTNY2)";
            if (stageId.EndsWith("m11")) return "M11 冰原荒野 II (Icewild)";
            if (stageId.EndsWith("m12")) return "M12 莱塔尼亚教堂 II (LTNY2)";
            return stageId;
        }

        private struct ChunkRecord
        {
            public string Group;
            public string Material;
            public string MeshFile;
        }

        private static List<ChunkRecord> ParseChunks(string json)
        {
            var list = new List<ChunkRecord>();
            int idx = json.IndexOf("\"chunks\"", StringComparison.Ordinal);
            if (idx < 0) return list;

            var rx = new Regex(
                "\"group\"\\s*:\\s*\"([^\"]*)\"[^\\}]*?\"material\"\\s*:\\s*\"([^\"]*)\"[^\\}]*?\"meshFile\"\\s*:\\s*\"([^\"]*)\"",
                RegexOptions.Singleline);

            foreach (Match m in rx.Matches(json, idx))
            {
                list.Add(new ChunkRecord
                {
                    Group = m.Groups[1].Value,
                    Material = m.Groups[2].Value,
                    MeshFile = m.Groups[3].Value
                });
            }
            return list;
        }

        private static Dictionary<string, Material> BuildStageMaterials(string json)
        {
            var result = new Dictionary<string, Material>(StringComparer.Ordinal);
            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
            Shader waterShader = Shader.Find("ArkChess/Board/URPWater");

            int matsStart = json.IndexOf("\"materials\"", StringComparison.Ordinal);
            int chunksStart = json.IndexOf("\"chunks\"", StringComparison.Ordinal);
            if (matsStart < 0 || chunksStart < 0 || chunksStart <= matsStart)
                return result;

            string matsSection = json.Substring(matsStart, chunksStart - matsStart);

            // Match each material block by "name": "..."
            var nameRx = new Regex("\"name\"\\s*:\\s*\"([^\"]+)\"");
            var matches = nameRx.Matches(matsSection);

            for (int i = 0; i < matches.Count; i++)
            {
                string matName = matches[i].Groups[1].Value;
                int blockStart = matches[i].Index;
                int blockEnd = (i + 1 < matches.Count) ? matches[i + 1].Index : matsSection.Length;
                string block = matsSection.Substring(blockStart, blockEnd - blockStart);

                string safeMat = Regex.Replace(matName, @"[^\w\-]", "_");
                string matPath = $"{MatRoot}/{safeMat}.mat";

                bool isWater = Regex.IsMatch(block, "\"isWater\"\\s*:\\s*true");
                float mode = MatchFloat(block, "mode", 0f);
                float cutoff = MatchFloat(block, "cutoff", 0.5f);
                float bumpScale = MatchFloat(block, "bumpScale", 1f);
                bool emissionOn = Regex.IsMatch(block, "\"emissionEnabled\"\\s*:\\s*true");

                string mainTexFile = MatchTexFile(block, "_MainTex");
                string bumpTexFile = MatchTexFile(block, "_BumpMap");
                string metalTexFile = MatchTexFile(block, "_MetallicGlossMap");
                string emisTexFile = MatchTexFile(block, "_EmissionMap");

                Shader targetShader = (isWater && waterShader != null) ? waterShader : urpLit;
                Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                if (mat == null)
                {
                    mat = new Material(targetShader);
                    AssetDatabase.CreateAsset(mat, matPath);
                }
                else if (mat.shader != targetShader)
                {
                    mat.shader = targetShader;
                }

                if (isWater && waterShader != null)
                {
                    mat.SetColor("_ShallowColor", new Color(0.16f, 0.56f, 0.62f, 0.58f));
                    mat.SetColor("_DeepColor", new Color(0.05f, 0.24f, 0.36f, 0.82f));
                    if (!string.IsNullOrEmpty(bumpTexFile))
                        mat.SetTexture("_BumpMap", LoadTex(bumpTexFile));
                    mat.SetFloat("_BumpScale", Mathf.Clamp(bumpScale, 0.2f, 1.5f));
                }
                else
                {
                    Texture2D mainTex = LoadTex(mainTexFile);
                    Texture2D bumpTex = LoadTex(bumpTexFile);
                    Texture2D metalTex = LoadTex(metalTexFile);
                    Texture2D emisTex = LoadTex(emisTexFile);

                    mat.SetColor("_BaseColor", Color.white);
                    mat.SetTexture("_BaseMap", mainTex);
                    mat.SetFloat("_WorkflowMode", 1f);
                    mat.SetFloat("_SmoothnessTextureChannel", 0f);
                    mat.SetFloat("_Smoothness", metalTex != null ? 0.55f : 0.15f);

                    if (bumpTex != null)
                    {
                        mat.SetTexture("_BumpMap", bumpTex);
                        mat.SetFloat("_BumpScale", bumpScale);
                        mat.EnableKeyword("_NORMALMAP");
                    }

                    if (metalTex != null)
                    {
                        mat.SetTexture("_MetallicGlossMap", metalTex);
                        mat.SetFloat("_Metallic", 1f);
                        mat.EnableKeyword("_METALLICSPECGLOSSMAP");
                    }
                    else
                    {
                        mat.SetFloat("_Metallic", 0f);
                    }

                    if (emissionOn && emisTex != null)
                    {
                        mat.SetTexture("_EmissionMap", emisTex);
                        mat.SetColor("_EmissionColor", Color.white);
                        mat.EnableKeyword("_EMISSION");
                    }

                    if (Mathf.Approximately(mode, 1f))
                    {
                        // Alpha Cutout (grass, fences, decals)
                        mat.SetFloat("_Surface", 0f);
                        mat.SetFloat("_AlphaClip", 1f);
                        mat.SetFloat("_Cutoff", cutoff);
                        mat.EnableKeyword("_ALPHATEST_ON");
                        mat.renderQueue = (int)RenderQueue.AlphaTest;
                    }
                    else if (mode >= 2f)
                    {
                        // Transparent
                        mat.SetFloat("_Surface", 1f);
                        mat.SetFloat("_Blend", 0f);
                        mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                        mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                        mat.SetFloat("_ZWrite", 0f);
                        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                        mat.renderQueue = (int)RenderQueue.Transparent;
                    }
                    else
                    {
                        mat.SetFloat("_Surface", 0f);
                        mat.SetFloat("_AlphaClip", 0f);
                        mat.renderQueue = (int)RenderQueue.Geometry;
                    }
                }

                EditorUtility.SetDirty(mat);
                result[matName] = mat;
            }

            return result;
        }

        private static Texture2D LoadTex(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return null;
            return AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexRoot}/{fileName}");
        }

        private static float MatchFloat(string block, string field, float fallback)
        {
            var m = Regex.Match(block, $"\"{field}\"\\s*:\\s*([-0-9.eE]+)");
            if (m.Success && float.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out float v))
                return v;
            return fallback;
        }

        private static string MatchTexFile(string block, string slotName)
        {
            var m = Regex.Match(block, $"\"{slotName}\"\\s*:\\s*\\{{[^\\}}]*?\"file\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.Singleline);
            return m.Success ? m.Groups[1].Value : null;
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
