using System;
using System.Collections.Generic;
using UnityEngine;

namespace ArkChess.Board
{
    public enum OfficialBoardViewMode
    {
        All = 0,     // Show all groups for full inspection
        Normal = 1,  // BASE + HIDDEN_1 (left combat lane)
        Coop = 2,    // BASE + HIDDEN_1 + HIDDEN_2 (联防 dual lanes)
        Boss = 3,    // BASE + HIDDEN_3 (Boss arena view)
    }

    [Serializable]
    public sealed class OfficialStageEntry
    {
        public string StageId;
        public string DisplayName;
        public GameObject Prefab;
        public float LightIntensity = 1.1f;
        public Color LightColor = new Color(1f, 0.93f, 0.87f, 1f);
    }

    /// <summary>
    /// Manages official extracted act3autochess 3D stage prefabs (m01 Sand, m05 Syracuse,
    /// m09 Icewild, m10 LTNY2) and toggles HIDDEN_1 / HIDDEN_2 / HIDDEN_3 area visibility groups.
    /// </summary>
    public sealed class OfficialSceneController : MonoBehaviour
    {
        [Header("Stages")]
        public List<OfficialStageEntry> Stages = new List<OfficialStageEntry>();
        [Min(0)] public int ActiveStageIndex;
        public OfficialBoardViewMode ViewMode = OfficialBoardViewMode.All;

        [Header("Optional Scene Links")]
        public Light MainDirectionalLight;
        [Tooltip("Optional procedural BoardRenderer to disable while an official 3D scene is active.")]
        public BoardRenderer ProceduralBoardFallback;

        private GameObject m_ActiveInstance;

        public OfficialStageEntry ActiveStage =>
            Stages != null && Stages.Count > 0
                ? Stages[Mathf.Clamp(ActiveStageIndex, 0, Stages.Count - 1)]
                : null;

        private void Start()
        {
            if (Stages != null && Stages.Count > 0 && m_ActiveInstance == null)
                LoadStage(ActiveStageIndex);
        }

        public void LoadStage(int index)
        {
            if (Stages == null || Stages.Count == 0)
                return;

            ActiveStageIndex = Mathf.Clamp(index, 0, Stages.Count - 1);
            var entry = Stages[ActiveStageIndex];

            // Clean up all previous stage instances (including across Edit-Mode domain reloads)
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                GameObject child = transform.GetChild(i).gameObject;
                if (Application.isPlaying) Destroy(child);
                else DestroyImmediate(child);
            }
            m_ActiveInstance = null;

            if (entry != null && entry.Prefab != null)
            {
                m_ActiveInstance = Instantiate(entry.Prefab, transform);
                m_ActiveInstance.name = $"ActiveStage_{entry.StageId}";
                m_ActiveInstance.transform.localPosition = Vector3.zero;
                m_ActiveInstance.transform.localRotation = Quaternion.identity;
                m_ActiveInstance.transform.localScale = Vector3.one;

                if (MainDirectionalLight != null)
                {
                    MainDirectionalLight.intensity = entry.LightIntensity;
                    MainDirectionalLight.color = entry.LightColor;
                }

                if (ProceduralBoardFallback != null)
                    ProceduralBoardFallback.gameObject.SetActive(false);

                ApplyViewMode(ViewMode);
            }
        }

        public void CycleStage()
        {
            if (Stages == null || Stages.Count <= 1) return;
            LoadStage((ActiveStageIndex + 1) % Stages.Count);
        }

        public void ApplyViewMode(OfficialBoardViewMode mode)
        {
            ViewMode = mode;
            if (m_ActiveInstance == null) return;

            SetGroupActive("BASE", true);
            SetGroupActive("HIDDEN_1", mode == OfficialBoardViewMode.All || mode == OfficialBoardViewMode.Normal || mode == OfficialBoardViewMode.Coop);
            SetGroupActive("HIDDEN_2", mode == OfficialBoardViewMode.All || mode == OfficialBoardViewMode.Coop);
            SetGroupActive("HIDDEN_3", mode == OfficialBoardViewMode.All || mode == OfficialBoardViewMode.Boss);
        }

        private void SetGroupActive(string groupName, bool active)
        {
            Transform grp = m_ActiveInstance.transform.Find(groupName);
            if (grp != null)
                grp.gameObject.SetActive(active);
        }
    }
}
