using System.IO;
using UnityEditor;
using UnityEngine;

namespace ArkChess.Board.Editor
{
    /// <summary>
    /// Automatically configures import settings for unpacked Stronghold Protocol terrain PBR textures
    /// under Assets/Art/Terrain/ based on Arknights naming conventions:
    ///   _A / _D / _BG / _E -> sRGB Default (Albedo / Emission)
    ///   _N                 -> NormalMap (Linear)
    ///   _M                 -> Default Linear (Unity MetallicGlossMap: R=Metallic, A=Smoothness)
    /// </summary>
    public sealed class TerrainTexturePostprocessor : AssetPostprocessor
    {
        private const string TerrainRoot = "Assets/Art/Terrain/";

        private void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(TerrainRoot, System.StringComparison.OrdinalIgnoreCase))
                return;

            var importer = (TextureImporter)assetImporter;
            string fileName = Path.GetFileNameWithoutExtension(assetPath);

            importer.mipmapEnabled = true;
            importer.filterMode = FilterMode.Trilinear;
            importer.anisoLevel = 4;
            importer.maxTextureSize = 2048;

            if (assetPath.Contains("/Indicators/"))
            {
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = true;
                importer.alphaIsTransparency = true;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.maxTextureSize = 256;
                return;
            }

            if (fileName.EndsWith("_N", System.StringComparison.OrdinalIgnoreCase))
            {
                importer.textureType = TextureImporterType.NormalMap;
                importer.sRGBTexture = false;
                importer.wrapMode = TextureWrapMode.Repeat;
            }
            else if (fileName.EndsWith("_M", System.StringComparison.OrdinalIgnoreCase))
            {
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = false;
                importer.alphaSource = TextureImporterAlphaSource.FromInput;
                importer.alphaIsTransparency = false;
                importer.wrapMode = TextureWrapMode.Repeat;
            }
            else
            {
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = true;
                importer.alphaSource = TextureImporterAlphaSource.FromInput;
                importer.alphaIsTransparency = fileName.Contains("common")
                                               || fileName.Contains("Grass")
                                               || fileName.Contains("Transparent")
                                               || fileName.Contains("sand_A");
                importer.wrapMode = fileName.Contains("BG") || fileName.Contains("shuidi")
                    ? TextureWrapMode.Repeat
                    : TextureWrapMode.Clamp;
            }
        }
    }
}
