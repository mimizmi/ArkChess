using Spine.Unity;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEngine;

namespace SpineDots
{
    /// <summary>
    /// Authoring MonoBehaviour for placing Spine 4.3 characters in Unity DOTS SubScenes.
    /// </summary>
    public class SpineSkeletonAuthoring : MonoBehaviour
    {
        public SkeletonDataAsset SkeletonDataAsset;
        public Material MaterialOverride;
        public string InitialAnimation = "Idle";
        public bool Loop = true;
        public float TimeScale = 1f;
        public bool FlipX = false;
        public Color TintColor = Color.white;
        public Color OverlayColor = new Color(1f, 1f, 1f, 0f);
        public float ZSpacing = -0.0001f;
        public float SortingOrder = 0f;
        public SpineRenderTier RenderTier = SpineRenderTier.FullDynamic;
        public float CullingRadius = 6f;

        private class Baker : Baker<SpineSkeletonAuthoring>
        {
            public override void Bake(SpineSkeletonAuthoring authoring)
            {
                if (authoring.SkeletonDataAsset == null)
                    return;

                DependsOn(authoring.SkeletonDataAsset);
                if (authoring.MaterialOverride != null)
                    DependsOn(authoring.MaterialOverride);

                var blob = SpineBlobBuilder.Build(authoring.SkeletonDataAsset, Allocator.Persistent);
                if (!blob.IsCreated)
                    return;

                AddBlobAsset(ref blob, out _);

                Material mat = authoring.MaterialOverride != null
                    ? authoring.MaterialOverride
                    : SpineBlobBuilder.GetPrimaryMaterial(authoring.SkeletonDataAsset);
                int matId = SpineMaterialRegistry.RegisterMaterial(mat);

                int animIdx = -1;
                if (!string.IsNullOrEmpty(authoring.InitialAnimation))
                    animIdx = blob.Value.FindAnimationIndex(SpineHash.Compute(authoring.InitialAnimation));
                if (animIdx < 0 && blob.Value.Animations.Length > 0)
                    animIdx = 0;

                Entity entity = GetEntity(TransformUsageFlags.Dynamic);

                AddComponent(entity, new SpineSkeletonRef
                {
                    Blob = blob,
                    MaterialId = matId
                });

                AddComponent(entity, SpineAnimationState.CreateDefault(animIdx, authoring.Loop, authoring.TimeScale));

                AddComponent(entity, new SpineVisualState
                {
                    TintColor = new float4(authoring.TintColor.r, authoring.TintColor.g, authoring.TintColor.b, authoring.TintColor.a),
                    OverlayColor = new float4(authoring.OverlayColor.r, authoring.OverlayColor.g, authoring.OverlayColor.b, authoring.OverlayColor.a),
                    FlipX = (byte)(authoring.FlipX ? 1 : 0),
                    FlipY = 0,
                    RenderTier = authoring.RenderTier,
                    CurrentScaleX = authoring.FlipX ? -1f : 1f,
                    FlipSpeed = 12f,
                    CullingRadius = authoring.CullingRadius,
                    ZSpacing = authoring.ZSpacing,
                    SortingOrder = authoring.SortingOrder
                });

                AddBuffer<SpineAnimationQueueElement>(entity);
                AddBuffer<SpineEventBufferElement>(entity);
            }
        }
    }

    /// <summary>
    /// Helper for spawning Spine 4.3 DOTS entities directly at runtime (e.g. Tower Defense waves &amp; operators).
    /// </summary>
    public static class SpineEntityFactory
    {
        public static Entity Spawn(
            EntityManager em,
            SkeletonDataAsset asset,
            float3 position,
            string initialAnimation = "Idle",
            bool loop = true,
            float scale = 1f,
            bool flipX = false,
            float sortingOrder = 0f,
            Material materialOverride = null,
            SpineRenderTier renderTier = SpineRenderTier.FullDynamic,
            float cullingRadius = 6f)
        {
            var blob = SpineBlobBuilder.GetOrBuildRuntime(asset, out Material primaryMat);
            if (!blob.IsCreated)
                return Entity.Null;

            Material mat = materialOverride != null ? materialOverride : primaryMat;
            int matId = SpineMaterialRegistry.RegisterMaterial(mat);

            int animIdx = !string.IsNullOrEmpty(initialAnimation)
                ? blob.Value.FindAnimationIndex(SpineHash.Compute(initialAnimation))
                : 0;
            if (animIdx < 0 && blob.Value.Animations.Length > 0)
                animIdx = 0;

            Entity entity = em.CreateEntity(
                typeof(LocalTransform),
                typeof(LocalToWorld),
                typeof(SpineSkeletonRef),
                typeof(SpineAnimationState),
                typeof(SpineVisualState),
                typeof(SpineAnimationQueueElement),
                typeof(SpineEventBufferElement));

            em.SetComponentData(entity, LocalTransform.FromPositionRotationScale(position, quaternion.identity, scale));
            em.SetComponentData(entity, new LocalToWorld { Value = float4x4.TRS(position, quaternion.identity, new float3(scale)) });
            em.SetComponentData(entity, new SpineSkeletonRef { Blob = blob, MaterialId = matId });
            em.SetComponentData(entity, SpineAnimationState.CreateDefault(animIdx, loop, 1f));

            var visual = SpineVisualState.Default;
            visual.FlipX = (byte)(flipX ? 1 : 0);
            visual.CurrentScaleX = flipX ? -1f : 1f;
            visual.SortingOrder = sortingOrder;
            visual.RenderTier = renderTier;
            visual.CullingRadius = cullingRadius;
            em.SetComponentData(entity, visual);

            return entity;
        }
    }
}
