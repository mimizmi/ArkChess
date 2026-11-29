using System.Collections.Generic;
using UnityEngine;

namespace SpineDots
{
    /// <summary>
    /// Maps integer MaterialIds (used by unmanaged ECS components) to Unity Material instances.
    /// Automatically wraps Spine atlas materials with the SpineDots URP shader for OverlayColor/hit-flash support.
    /// </summary>
    public static class SpineMaterialRegistry
    {
        public const string DotsShaderName = "SpineDots/URP/Skeleton";

        private static readonly List<Material> s_Materials = new List<Material>();
        private static readonly Dictionary<Material, int> s_SourceToId = new Dictionary<Material, int>();
        private static readonly List<Material> s_OwnedMaterials = new List<Material>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Clear();
        }

        public static void Clear()
        {
            for (int i = 0; i < s_OwnedMaterials.Count; i++)
            {
                if (s_OwnedMaterials[i] != null)
                {
                    if (Application.isPlaying)
                        Object.Destroy(s_OwnedMaterials[i]);
                    else
                        Object.DestroyImmediate(s_OwnedMaterials[i]);
                }
            }
            s_OwnedMaterials.Clear();
            s_Materials.Clear();
            s_SourceToId.Clear();
        }

        /// <summary>
        /// Registers a source Spine material (typically from AtlasAssetBase.PrimaryMaterial) and returns a stable MaterialId.
        /// If the SpineDots URP shader is available, creates a compatible cloned material using that shader.
        /// </summary>
        public static int RegisterMaterial(Material sourceMaterial, bool wrapWithDotsShader = true)
        {
            if (sourceMaterial == null)
                return -1;

            if (s_SourceToId.TryGetValue(sourceMaterial, out int existingId))
            {
                if (existingId >= 0 && existingId < s_Materials.Count && s_Materials[existingId] != null)
                    return existingId;
            }

            Material runtimeMat = sourceMaterial;
            if (wrapWithDotsShader)
            {
                Shader dotsShader = Shader.Find(DotsShaderName);
                if (dotsShader != null && sourceMaterial.shader != dotsShader)
                {
                    runtimeMat = new Material(dotsShader)
                    {
                        name = sourceMaterial.name + "_SpineDots",
                        hideFlags = HideFlags.DontSave,
                        enableInstancing = true
                    };

                    if (sourceMaterial.HasProperty("_MainTex"))
                        runtimeMat.SetTexture("_MainTex", sourceMaterial.GetTexture("_MainTex"));

                    bool straightAlpha = sourceMaterial.IsKeywordEnabled("_STRAIGHT_ALPHA_INPUT")
                        || (sourceMaterial.HasProperty("_StraightAlphaInput") && sourceMaterial.GetFloat("_StraightAlphaInput") > 0.5f);

                    if (straightAlpha)
                    {
                        runtimeMat.EnableKeyword("_STRAIGHT_ALPHA_INPUT");
                        runtimeMat.SetFloat("_StraightAlphaInput", 1f);
                    }
                    else
                    {
                        runtimeMat.DisableKeyword("_STRAIGHT_ALPHA_INPUT");
                        runtimeMat.SetFloat("_StraightAlphaInput", 0f);
                    }

                    s_OwnedMaterials.Add(runtimeMat);
                }
            }

            int id = s_Materials.Count;
            s_Materials.Add(runtimeMat);
            s_SourceToId[sourceMaterial] = id;
            return id;
        }

        public static Material GetMaterial(int materialId)
        {
            if (materialId < 0 || materialId >= s_Materials.Count)
                return null;
            return s_Materials[materialId];
        }

        public static int Count => s_Materials.Count;
    }
}
