using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace ArkChess.Board.Editor
{
    /// <summary>
    /// Configures import settings for extracted official Arknights 3D scene textures and OBJ meshes
    /// under Assets/Art/OfficialScenes/.
    /// </summary>
    public sealed class OfficialSceneAssetPostprocessor : AssetPostprocessor
    {
        private const string ScenesRoot = "Assets/Art/OfficialScenes/";

        private void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(ScenesRoot, StringComparison.OrdinalIgnoreCase))
                return;

            var importer = (TextureImporter)assetImporter;
            string name = Path.GetFileNameWithoutExtension(assetPath);

            importer.mipmapEnabled = true;
            importer.filterMode = FilterMode.Trilinear;
            importer.anisoLevel = 4;
            importer.maxTextureSize = 2048;
            importer.wrapMode = TextureWrapMode.Repeat;

            if (name.EndsWith("_N", StringComparison.OrdinalIgnoreCase) ||
                name.IndexOf("Normal", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                importer.textureType = TextureImporterType.NormalMap;
                importer.sRGBTexture = false;
            }
            else if (name.EndsWith("_M", StringComparison.OrdinalIgnoreCase))
            {
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = false;
                importer.alphaSource = TextureImporterAlphaSource.FromInput;
                importer.alphaIsTransparency = false;
            }
            else
            {
                importer.textureType = TextureImporterType.Default;
                importer.sRGBTexture = true;
                importer.alphaSource = TextureImporterAlphaSource.FromInput;
                importer.alphaIsTransparency = true;
            }
        }

        private void OnPreprocessModel()
        {
            if (!assetPath.StartsWith(ScenesRoot, StringComparison.OrdinalIgnoreCase))
                return;

            var importer = (ModelImporter)assetImporter;
            importer.globalScale = 1f;
            importer.useFileScale = false;
            importer.importBlendShapes = false;
            importer.importCameras = false;
            importer.importLights = false;
            importer.importAnimation = false;
            importer.animationType = ModelImporterAnimationType.None;
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.importNormals = ModelImporterNormals.Import;
            importer.importTangents = ModelImporterTangents.CalculateMikk;
        }
    }
}
