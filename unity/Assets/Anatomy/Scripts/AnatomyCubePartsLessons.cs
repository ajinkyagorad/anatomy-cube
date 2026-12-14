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

        string ActiveAtlas => CellularActive ? "Cellular film  /  authored anatomy" :
            (BodyPartsOnly || (m_StoryActive ? UsingPartsLesson : View == PartsView))
                ? "BodyParts3D  /  DBCLS" : "Z-Anatomy  /  7 Aug 2026";

        string AtlasTitle(AnatomyCubeStory.Scenario lesson)
        {
            if (View != PartsView) return "Z-Anatomy  •  " + lesson.Title;
            bool parts = m_StorySource == lesson ? UsingPartsLesson :
                m_PartsStory != null && PartsLessons.Contains(lesson.Id);
            return (parts ? "BodyParts3D  •  " : "Z-Anatomy  •  ") + lesson.Title;
        }

        void BeginAtlasLesson(AnatomyCubeStory.Scenario source, AnatomyCubeStory.Scenario run)
        {
            tissueTarget=0;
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
            m_PrimaryStory.Begin(BloodRoute(run), m_Names);
        }

        // Spread the route across the already retimed release and renal cues.
        // The extra beats have no voice, do not advance the seek marks and use
        // vessels in the primary atlas. A renal branch is one destination of
        // systemic flow. No line through empty space connects gland and kidney.
        static AnatomyCubeStory.Scenario BloodRoute(AnatomyCubeStory.Scenario source)
        {
            if (source.Id=="care-knee")
            {
                var joint=(AnatomyCubeStory.Scenario)source.MemberwiseCloneScenario();
                joint.Context=new[]{"Femur.r","Tibia.r","Fibula.r","Patella.r"};
                return joint;
            }
            bool insulin=source.Id=="hormone-insulin";
            if((!insulin && source.Id!="hormone-vasopressin") || source.Beats.Length!=5) return source;
            var run=(AnatomyCubeStory.Scenario)source.MemberwiseCloneScenario();
            var parts=new List<AnatomyCubeStory.Beat>(source.Beats);
            // The liver chapter now contains a full sinusoid and hepatocyte
            // sequence. Wait for hepatic outflow before starting systemic transit.
            float Mark(int step,int line)=>EndocrineClock.Mark(source,step,line);
            void Pulse(int j, string label, AnatomyCubeStory.Flow dir, params string[] names)
            {
                float start,end; int first,count;
                if(insulin && j<2){start=Mark(2,1);end=Mark(2,2);first=0;count=2;}
                else if(insulin && j<4){start=Mark(3,0);end=Mark(3,1);first=2;count=2;}
                else if(insulin){start=Mark(3,1);end=Mark(3,2);first=4;count=8;}
                else if(j<3){start=Mark(1,4);end=Mark(2,0);first=0;count=3;}
                else if(j<8){start=Mark(2,0);end=Mark(2,1);first=3;count=5;}
                else {start=Mark(2,1);end=Mark(2,1)+.46f*(Mark(2,2)-Mark(2,1));first=8;count=2;}
                float dwell=(end-start)/count;
                var c=j<5?new Color(.17f,.72f,.98f):new Color(1f,.42f,.23f);
                parts.Add(new AnatomyCubeStory.Beat { Match=names, Start=start+dwell*(j-first),
                    End=Mathf.Min(end,start+dwell*(j-first+1.08f)), Tail=.22f, Color=c,Color2=c, Circulation=true,
                    Callout=label, Effect=AnatomyCubeStory.Effect.Flow, Direction=dir,
                    Width=.32f, Speed=1f/Mathf.Max(.12f,dwell) });
            }
            var down=AnatomyCubeStory.Flow.Down;
            var up=AnatomyCubeStory.Flow.Up;
            if (insulin)
            {
                Pulse(0,"Pancreatic drainage",AnatomyCubeStory.Flow.Chain,"Splenic vein");
                Pulse(1,"Portal inflow",up,"Hepatic portal vein");
                Pulse(2,"Hepatic outflow",up,"Hepatic veins","Inferior vena cava (abdominal part)","Inferior vena cava (thoracic part)");
            }
            else
            {
                Pulse(0,"Pituitary venous drainage",down,"Cavernous sinus","Inferior petrosal sinus");
                Pulse(1,"Jugular veins",down,"Internal jugular vein");
                Pulse(2,"Venous return",down,"Right brachiocephalic vein","Left brachiocephalic vein","Superior vena cava");
            }
            Pulse(3,"Right heart",down,"Right atrium","Right ventricle");
            Pulse(4,"To the lungs",up,"Pulmonary trunk","Left pulmonary artery","Right pulmonary artery");
            Pulse(5,"From the lungs",down,"Right superior pulmonary vein","Left superior pulmonary vein","Right inferior pulmonary vein","Left inferior pulmonary vein");
            Pulse(6,"Left heart",down,"Left atrium","Left ventricle");
            Pulse(7,"Systemic circulation",up,"Ascending aorta","Aortic arch");
            Pulse(8,"Descending aorta",down,"Thoracic aorta","Abdominal aorta");
            if (insulin)
            {
                Pulse(9,"Iliac supply",down,"Common iliac artery.r","External iliac artery.r");
                Pulse(10,"Thigh supply",down,"Femoral artery.r");
                Pulse(11,"Muscle supply",down,"Deep femoral artery.r");
            }
            else Pulse(9,"Renal branch",AnatomyCubeStory.Flow.Chain,"Right renal artery","Left renal artery");
            run.Beats=parts.ToArray();
            return run;
        }

        void EndAtlasLesson()
        {
            if (!UsingPartsLesson) return;
            UsingPartsLesson = false;
            Shader.SetGlobalTexture("_AnatTex", m_AnatTex);
            Shader.SetGlobalTexture("_StoryTex", m_PrimaryStory.Texture);
            tissueTarget=0;
        }
    }
}
