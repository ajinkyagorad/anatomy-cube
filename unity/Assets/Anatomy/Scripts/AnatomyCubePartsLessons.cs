using System;
using System.Collections.Generic;
using UnityEngine;

namespace Anatomy
{
    public partial class AnatomyCubeSection
    {
        // Only complete lessons are eligible. No numeric ID or landmark crosses
        // between the two atlases. Unsupported sequences keep the primary body.
        static readonly HashSet<string> PartsLessons = new HashSet<string>(StringComparer.Ordinal)
        {
            "hormone-insulin", "hormone-glucagon", "hormone-adrenaline", "hormone-melatonin",
            "care-flu", "care-coronary", "care-diabetes", "care-depression", "care-anxiety"
        };

        // DBCLS element keys in the pinned 4.0 table. Bind grouped surfaces
        // to the same cue. Use the anterior segment first for liver cutaways.
        static readonly (string target, string keys)[] PartsBindings =
        {
            ("Pancreas", "FJ1895"),
            ("Liver", "FJ2820 FJ2409 FJ2816 FJ2818 FJ2819 FJ2821 FJ2822 FJ2823 FJ2824"),
            ("Jejunum", "FJ2606 FJ2607 FJ2608 FJ2609 FJ2610 FJ2611 FJ2612 FJ2613 FJ2614 FJ2615 FJ2616 FJ2617 FJ2618 FJ2619 FJ2620 FJ2621 FJ2622 FJ2623 FJ2624 FJ2625 FJ2626 FJ2627 FJ2628"),
            ("Hepatic portal vein", "FJ1853"),
            ("Vastus lateralis muscle.r", "FJ1442"),
            ("Diaphragm", "FJ3131"),
            ("Trachea", "FJ2541"),
            ("Middle frontal gyrus.l", "FJ1787"),
            ("Middle frontal gyrus.r", "FJ1788"),
            ("Hypothalamus", "FJ1760 FJ1808"),
            ("Suprarenal gland", "FJ3129 FJ3130"),
            ("Right atrium", "FJ2439"), // atrial wall, not cavity
            ("Retina", "FJ1316 FJ1367"), // light-sensitive portions
            ("Pineal gland", "FJ1795"),
            ("Right coronary artery", "FJ2723") // trunk at the plaque site
        };

        AnatomyCubeStory m_PartsStory;
        Vector3[] m_PartsCentres;
        SystemData m_PartsLessonBank;
        SystemData m_PartsOutline, m_PartsReference;
        Dictionary<int, string> m_PartsTargets;
        public bool UsingPartsLesson { get; private set; }
        AnatomyCubeStory m_Story => UsingPartsLesson ? m_PartsStory : m_PrimaryStory;
        int StorySystemCount => UsingPartsLesson ? 1 : m_Systems.Count;
        SystemData StoryDetail(int s) => UsingPartsLesson ? m_PartsLessonBank : m_Systems[s];

        void BindPartsLessons(Dictionary<string, int> keys, Vector3[] min, Vector3[] max,
            Vector3[] centroid, byte[] system, Vector3[] fullMin, Vector3[] fullMax,
            Vector3[] fullCentre, byte[] fullSystem)
        {
            var names = new Dictionary<int, string>();
            foreach (var group in PartsBindings)
            {
                foreach (var key in group.keys.Split(' '))
                {
                    if (!keys.TryGetValue(key, out int id) || id >= centroid.Length ||
                        centroid[id] == Vector3.zero || names.ContainsKey(id))
                    {
                        Debug.LogWarning("[BP3D] Missing or conflicting lesson geometry " + key);
                        return;
                    }
                    names.Add(id, group.target);
                }
            }
            var labels = new Dictionary<int, string>();
            for (int id = 1; id < m_PartsNames.Length; ++id) labels.Add(id, m_PartsNames[id]);
            // Side colours and exploration need all 2,234 labels. Use the actual
            // lesson surfaces for animated bounds, including the hepatic segments.
            foreach (int id in names.Keys)
            {
                fullMin[id] = min[id];
                fullMax[id] = max[id];
                fullCentre[id] = centroid[id];
                fullSystem[id] = system[id];
            }
            m_PartsTargets = names;
            m_PartsStory = new AnatomyCubeStory();
            m_PartsStory.Bind(fullCentre.Length, fullMin, fullMax, fullCentre, fullSystem, labels);
            m_PartsStory.RegionPoint = RegionPoint;
            m_PartsStory.EyeInBody = () => Camera.main != null ? BodyT.InverseTransformPoint(Camera.main.transform.position) : new Vector3(0f,1.6f,1f);
            // Share only the material settings. Both reference meshes are DBCLS.
            m_PartsReference = new SystemData { Bytes = m_PartsShell.Bytes, Chunks = m_PartsShell.Chunks,
                Mat = m_Shells[0].Mat, Fast = m_Shells[0].Fast };
            m_PartsOutline.Mat = m_Shells[1].Mat;
            m_PartsOutline.Fast = m_Shells[1].Fast;
        }

        string AtlasTitle(AnatomyCubeStory.Scenario lesson)
        {
            if (View != PartsView) return lesson.Title;
            bool parts = m_StorySource == lesson ? UsingPartsLesson :
                m_PartsStory != null && PartsLessons.Contains(lesson.Id);
            return (parts ? "BP3D  •  " : "Original  •  ") + lesson.Title;
        }

        void BeginAtlasLesson(AnatomyCubeStory.Scenario source, AnatomyCubeStory.Scenario run)
        {
            tissueSites.Clear();
            m_OverlayVersion = -1;
            UsingPartsLesson = View == PartsView && m_PartsStory != null && FullDetailLesson &&
                PartsLessons.Contains(source.Id) && m_Scenarios.Contains(source) &&
                run.Beats.Length == 5 && (run.Context == null || run.Context.Length == 0);
            if (UsingPartsLesson)
            {
                m_PartsStory.Begin(run, m_PartsTargets);
                bool complete = m_PartsStory.Missing.Count == 0;
                for (int i = 0; i < run.Beats.Length; ++i)
                    complete &= m_PartsStory.BeatIds(i).Count > 0;
                if (complete)
                {
                    Shader.SetGlobalTexture("_AnatTex", m_PartsTex);
                    return;
                }
                m_PartsStory.End();
                UsingPartsLesson = false;
            }
            m_PrimaryStory.Begin(run, m_Names);
        }

        void EndAtlasLesson()
        {
            if (!UsingPartsLesson) return;
            UsingPartsLesson = false;
            Shader.SetGlobalTexture("_AnatTex", m_AnatTex);
            Shader.SetGlobalTexture("_StoryTex", m_PrimaryStory.Texture);
            tissueSites.Clear();
        }
    }
}
