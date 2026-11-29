using System.Collections.Generic;
using Spine.Unity;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace SpineDots
{
    /// <summary>
    /// Verification &amp; benchmark driver for SpineDots.
    /// Drop onto any GameObject in Battle.unity (or any scene) and enter Play Mode to test
    /// char_2027_wang and char_4217_makoto_v2 with animation transitions, Action Events,
    /// FlipX, hit-flash OverlayColor, and batch stress testing.
    /// </summary>
    public class SpineDotsDemoSpawner : MonoBehaviour
    {
        [Header("SkeletonDataAssets (auto-loaded from Resources if empty)")]
        public SkeletonDataAsset WangAsset;
        public SkeletonDataAsset MakotoAsset;

        [Header("Demo Settings")]
        public float MixDuration = 0.25f;
        public float SpawnScale = 1f;

        private EntityManager m_Em;
        private readonly List<Entity> m_WangEntities = new List<Entity>();
        private readonly List<Entity> m_MakotoEntities = new List<Entity>();
        private readonly Queue<string> m_EventLog = new Queue<string>();

        private bool m_FlipX;
        private float m_FlashTimer;
        private string[] m_WangAnims = System.Array.Empty<string>();
        private string[] m_MakotoAnims = System.Array.Empty<string>();
        private int m_WangAnimCursor;
        private int m_MakotoAnimCursor;

        private void Start()
        {
            if (World.DefaultGameObjectInjectionWorld == null)
            {
                Debug.LogError("[SpineDotsDemo] Default ECS World is not initialized.");
                return;
            }
            m_Em = World.DefaultGameObjectInjectionWorld.EntityManager;

            if (WangAsset == null)
                WangAsset = Resources.Load<SkeletonDataAsset>("Spine/Character/char_2027_wang/front/char_2027_wang_SkeletonData");
            if (MakotoAsset == null)
                MakotoAsset = Resources.Load<SkeletonDataAsset>("Spine/Character/char_4217_makoto/front/char_4217_makoto_v2_SkeletonData");

            SpawnPair(new float3(-2.5f, -1.5f, 0f), new float3(2.5f, -1.5f, 0f));

            if (m_WangEntities.Count > 0)
                m_WangAnims = ExtractAnimNames(m_WangEntities[0]);
            if (m_MakotoEntities.Count > 0)
                m_MakotoAnims = ExtractAnimNames(m_MakotoEntities[0]);
        }

        private void SpawnPair(float3 wangPos, float3 makotoPos)
        {
            if (WangAsset != null)
            {
                Entity e = SpineEntityFactory.Spawn(m_Em, WangAsset, wangPos, "Idle", true, SpawnScale, m_FlipX, sortingOrder: wangPos.y * -10f);
                if (e != Entity.Null) m_WangEntities.Add(e);
            }
            if (MakotoAsset != null)
            {
                Entity e = SpineEntityFactory.Spawn(m_Em, MakotoAsset, makotoPos, "Idle", true, SpawnScale, m_FlipX, sortingOrder: makotoPos.y * -10f);
                if (e != Entity.Null) m_MakotoEntities.Add(e);
            }
        }

        private void SpawnStressGrid(int countPerChar)
        {
            int cols = 10;
            float spacingX = 1.6f;
            float spacingY = 1.8f;
            for (int i = 0; i < countPerChar; i++)
            {
                int row = i / cols;
                int col = i % cols;
                float x = (col - cols * 0.5f) * spacingX;
                float y = (row - 2) * spacingY;
                if (WangAsset != null)
                {
                    var e = SpineEntityFactory.Spawn(m_Em, WangAsset, new float3(x - 0.3f, y, 0f), "Idle", true, SpawnScale * 0.6f, m_FlipX, sortingOrder: -y);
                    if (e != Entity.Null) m_WangEntities.Add(e);
                }
                if (MakotoAsset != null)
                {
                    var e = SpineEntityFactory.Spawn(m_Em, MakotoAsset, new float3(x + 0.3f, y - 0.4f, 0f), "Idle", true, SpawnScale * 0.6f, m_FlipX, sortingOrder: -(y - 0.4f));
                    if (e != Entity.Null) m_MakotoEntities.Add(e);
                }
            }
        }

        private string[] ExtractAnimNames(Entity e)
        {
            if (!m_Em.Exists(e)) return System.Array.Empty<string>();
            var skel = m_Em.GetComponentData<SpineSkeletonRef>(e);
            if (!skel.Blob.IsCreated) return System.Array.Empty<string>();
            ref var anims = ref skel.Blob.Value.Animations;
            var names = new string[anims.Length];
            for (int i = 0; i < anims.Length; i++)
                names[i] = anims[i].Name.ToString();
            return names;
        }

        private void Update()
        {
            if (World.DefaultGameObjectInjectionWorld == null)
                return;

            // Poll Action Events fired on the primary Wang & Makoto entities
            PollEvents(m_WangEntities, "Wang");
            PollEvents(m_MakotoEntities, "Makoto");

            // Update hit-flash overlay fade
            if (m_FlashTimer > 0f)
            {
                m_FlashTimer = math.max(0f, m_FlashTimer - Time.deltaTime * 3.5f);
                ApplyOverlayAll(new float4(1f, 1f, 1f, m_FlashTimer));
            }
        }

        private void PollEvents(List<Entity> list, string tag)
        {
            if (list.Count == 0) return;
            Entity e = list[0];
            if (!m_Em.Exists(e)) return;

            var buf = m_Em.GetBuffer<SpineEventBufferElement>(e, true);
            for (int i = 0; i < buf.Length; i++)
            {
                var ev = buf[i];
                string msg = $"[{Time.frameCount}] {tag} -> {ev.Name} (t={ev.Time:F2})";
                m_EventLog.Enqueue(msg);
                while (m_EventLog.Count > 10)
                    m_EventLog.Dequeue();
                Debug.Log("[SpineDots Event] " + msg);
            }
        }

        private void PlayOnList(List<Entity> list, string animName, bool loop, bool queueIdleAfter = false)
        {
            int hash = SpineHash.Compute(animName);
            for (int i = 0; i < list.Count; i++)
            {
                Entity e = list[i];
                if (!m_Em.Exists(e)) continue;
                var skel = m_Em.GetComponentData<SpineSkeletonRef>(e);
                if (!skel.Blob.IsCreated) continue;

                ref var blob = ref skel.Blob.Value;
                int idx = blob.FindAnimationIndex(hash);
                if (idx < 0) continue;

                var state = m_Em.GetComponentData<SpineAnimationState>(e);
                state.SetAnimation(ref blob, idx, loop, MixDuration);
                m_Em.SetComponentData(e, state);

                var queue = m_Em.GetBuffer<SpineAnimationQueueElement>(e);
                queue.Clear();
                if (queueIdleAfter)
                {
                    int idleIdx = blob.FindAnimationIndex(SpineHash.Compute("Idle"));
                    if (idleIdx >= 0)
                    {
                        queue.Add(new SpineAnimationQueueElement
                        {
                            AnimIndex = idleIdx,
                            Loop = 1,
                            Delay = 0f,
                            MixDuration = MixDuration
                        });
                    }
                }
            }
        }

        private void ApplyFlipAll(bool flipX)
        {
            void SetList(List<Entity> list)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    if (!m_Em.Exists(list[i])) continue;
                    var vis = m_Em.GetComponentData<SpineVisualState>(list[i]);
                    vis.FlipX = (byte)(flipX ? 1 : 0);
                    m_Em.SetComponentData(list[i], vis);
                }
            }
            SetList(m_WangEntities);
            SetList(m_MakotoEntities);
        }

        private void ApplyOverlayAll(float4 overlay)
        {
            void SetList(List<Entity> list)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    if (!m_Em.Exists(list[i])) continue;
                    var vis = m_Em.GetComponentData<SpineVisualState>(list[i]);
                    vis.OverlayColor = overlay;
                    m_Em.SetComponentData(list[i], vis);
                }
            }
            SetList(m_WangEntities);
            SetList(m_MakotoEntities);
        }

        private void OnGUI()
        {
            GUILayout.BeginArea(new Rect(12, 12, 340, 520), GUI.skin.box);
            GUILayout.Label($"<b>Spine 4.3 DOTS Runtime Verification</b>");
            GUILayout.Label($"Active Entities: {m_WangEntities.Count + m_MakotoEntities.Count} (Wang: {m_WangEntities.Count}, Makoto: {m_MakotoEntities.Count})");
            GUILayout.Label($"Mix Duration: {MixDuration:F2}s");
            MixDuration = GUILayout.HorizontalSlider(MixDuration, 0f, 1f);

            GUILayout.Space(6);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Wang: Attack -> Idle"))
                PlayOnList(m_WangEntities, "Attack_1_A", false, true);
            if (GUILayout.Button("Makoto: Attack -> Idle"))
                PlayOnList(m_MakotoEntities, "Attack_A", false, true);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Next Wang Anim") && m_WangAnims.Length > 0)
            {
                m_WangAnimCursor = (m_WangAnimCursor + 1) % m_WangAnims.Length;
                PlayOnList(m_WangEntities, m_WangAnims[m_WangAnimCursor], true);
            }
            if (GUILayout.Button("Next Makoto Anim") && m_MakotoAnims.Length > 0)
            {
                m_MakotoAnimCursor = (m_MakotoAnimCursor + 1) % m_MakotoAnims.Length;
                PlayOnList(m_MakotoEntities, m_MakotoAnims[m_MakotoAnimCursor], true);
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button($"Toggle FlipX ({m_FlipX})"))
            {
                m_FlipX = !m_FlipX;
                ApplyFlipAll(m_FlipX);
            }
            if (GUILayout.Button("Trigger Hit Flash"))
            {
                m_FlashTimer = 1f;
                ApplyOverlayAll(new float4(1f, 1f, 1f, 1f));
            }
            GUILayout.EndHorizontal();

            if (GUILayout.Button("Stress Test: +50 Units (25 Wang + 25 Makoto)"))
                SpawnStressGrid(25);

            GUILayout.Space(8);
            GUILayout.Label("<b>Recent Action Events:</b>");
            foreach (string line in m_EventLog)
                GUILayout.Label(line);

            GUILayout.EndArea();
        }
    }
}
