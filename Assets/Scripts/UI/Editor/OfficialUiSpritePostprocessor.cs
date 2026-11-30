using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace ArkChess.UI.Editor
{
    /// <summary>
    /// Automatically imports PNGs under Assets/Art/UI/Stronghold/ as Unity Sprites
    /// and applies official 9-slice borders, pivots, and PPU from ui_sprites_meta.json.
    /// </summary>
    public sealed class OfficialUiSpritePostprocessor : AssetPostprocessor
    {
        private const string UiRoot = "Assets/Art/UI/Stronghold/";
        private const string MetaPath = "Assets/Art/UI/Stronghold/ui_sprites_meta.json";

        private static Dictionary<string, SpriteMetaEntry> s_MetaCache;

        private struct SpriteMetaEntry
        {
            public Vector4 Border;
            public Vector2 Pivot;
            public float Ppu;
        }

        private void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(UiRoot, StringComparison.OrdinalIgnoreCase))
                return;

            var importer = (TextureImporter)assetImporter;
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.sRGBTexture = true;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.filterMode = FilterMode.Bilinear;
            importer.wrapMode = TextureWrapMode.Clamp;

            EnsureMetaLoaded();
            string spriteName = Path.GetFileNameWithoutExtension(assetPath);
            if (s_MetaCache != null && s_MetaCache.TryGetValue(spriteName, out var entry))
            {
                importer.spritePixelsPerUnit = entry.Ppu > 0f ? entry.Ppu : 100f;
                importer.spriteBorder = entry.Border;
                importer.spritePivot = entry.Pivot;
            }
            else
            {
                importer.spritePixelsPerUnit = 100f;
            }
        }

        private static void EnsureMetaLoaded()
        {
            if (s_MetaCache != null)
                return;

            s_MetaCache = new Dictionary<string, SpriteMetaEntry>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(MetaPath))
                return;

            // Lightweight parse of flat dictionary entries in ui_sprites_meta.json
            string json = File.ReadAllText(MetaPath);
            int idx = 0;
            while (idx < json.Length)
            {
                int keyStart = json.IndexOf('"', idx);
                if (keyStart < 0) break;
                int keyEnd = json.IndexOf('"', keyStart + 1);
                if (keyEnd < 0) break;
                string key = json.Substring(keyStart + 1, keyEnd - keyStart - 1);

                int objStart = json.IndexOf('{', keyEnd);
                if (objStart < 0) break;
                int objEnd = json.IndexOf('}', objStart);
                if (objEnd < 0) break;

                if (key != "border" && key != "pivot" && key != "ppu")
                {
                    string body = json.Substring(objStart, objEnd - objStart + 1);
                    if (body.Contains("\"border\""))
                    {
                        var entry = new SpriteMetaEntry
                        {
                            Border = ParseVec4(body, "\"border\""),
                            Pivot = ParseVec2(body, "\"pivot\""),
                            Ppu = ParseFloat(body, "\"ppu\"", 100f)
                        };
                        s_MetaCache[key] = entry;
                    }
                }

                idx = objEnd + 1;
            }
        }

        private static Vector4 ParseVec4(string body, string field)
        {
            float[] vals = ParseArray(body, field, 4);
            return new Vector4(vals[0], vals[1], vals[2], vals[3]);
        }

        private static Vector2 ParseVec2(string body, string field)
        {
            float[] vals = ParseArray(body, field, 2);
            return new Vector2(vals[0], vals[1]);
        }

        private static float[] ParseArray(string body, string field, int count)
        {
            float[] res = new float[count];
            int f = body.IndexOf(field, StringComparison.Ordinal);
            if (f < 0) return res;
            int lb = body.IndexOf('[', f);
            int rb = body.IndexOf(']', lb + 1);
            if (lb < 0 || rb < 0) return res;
            string[] parts = body.Substring(lb + 1, rb - lb - 1).Split(',');
            for (int i = 0; i < Mathf.Min(count, parts.Length); i++)
                float.TryParse(parts[i].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out res[i]);
            return res;
        }

        private static float ParseFloat(string body, string field, float fallback)
        {
            int f = body.IndexOf(field, StringComparison.Ordinal);
            if (f < 0) return fallback;
            int colon = body.IndexOf(':', f);
            if (colon < 0) return fallback;
            int end = colon + 1;
            while (end < body.Length && body[end] != ',' && body[end] != '}')
                end++;
            return float.TryParse(body.Substring(colon + 1, end - colon - 1).Trim(),
                System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v)
                ? v
                : fallback;
        }
    }
}
