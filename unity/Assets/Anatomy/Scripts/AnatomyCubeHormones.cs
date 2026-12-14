using System.Collections.Generic;
using UnityEngine;

namespace Anatomy
{
    // One shared page on the wrist and main panel. The existing player owns the
    // audio clock, geometry, scrubbing and zoom, including the governor.
    public partial class AnatomyCubeSection
    {
        public const int HandHormones = 8;
        bool m_HormoneReady;
        readonly List<int> m_Hormones = new List<int>();
        int m_HormoneSelection;
        bool HormonePlaying => m_StoryActive && m_StorySource?.Category == "hormones";
        AnatomyCubeStory.Scenario HormoneSelection => m_Scenarios[m_Hormones[m_HormoneSelection]];

        void OpenHormones()
        {
            if (BodyPartsOnly) return;
            if (!m_HormoneReady) { Notify("Loading the hormone library...", false); return; }
            if (CellularActive) StopCellular();
            if (CellMapActive) CellMapClose();
            if (m_StoryActive && !HormonePlaying) StopStory();
            SetHandPage(HandHormones);
        }

        void PlayHormone(int slot)
        {
            if (!m_HormoneReady || slot < 0 || slot >= m_Hormones.Count) return;
            m_HormoneSelection = slot;
            ToggleStory(m_Hormones[slot]);
        }

        void VisitHormoneStep(int step)
        {
            if (!HormonePlaying) PlayHormone(m_HormoneSelection);
            if (HormonePlaying && step < m_Story.StepCount) SeekStory(m_Story.StepStart(step));
        }

        // Links are to complete existing films. They teach the related cellular
        // process, which need not depict every step of the endocrine signal.
        static (string label, string id) HormoneFilm(string lesson)
        {
            switch (lesson)
            {
                case "hormone-insulin": return ("Insulin secretion", "insulin-secretion-beta-cell");
                case "hormone-glucagon": case "hormone-cortisol":
                    return ("Making glucose in the liver", "gluconeogenesis");
                case "hormone-vasopressin": return ("Water through aquaporin 2", AquaporinPilot);
                case "hormone-aldosterone": return ("Sodium and potassium pump in muscle", "sodium-potassium-pump-muscle");
                case "hormone-adrenaline": return ("Muscle glycogen breakdown", "glycogen-breakdown-muscle");
                case "hormone-epo": return ("Haemoglobin binding oxygen", HaemoglobinPilot);
                case "hormone-testosterone": return ("Cholesterol synthesis in liver", "cholesterol-biosynthesis-liver");
                default: return ("Browse all cellular films", null);
            }
        }

        static (string label, string id) SecondFilm(string lesson)
        {
            switch (lesson)
            {
                case "hormone-insulin": return ("Muscle glucose uptake", "glut4-translocation-muscle");
                case "hormone-glucagon": return ("Liver glycogen storage", "glycogen-synthesis-liver");
                case "hormone-epo": return ("Making haem", "heme-biosynthesis");
                case "hormone-adrenaline": return ("Heart contraction", "cardiac-excitation-contraction");
                default: return ("Body map", null);
            }
        }

        void OpenHormoneFilm(string id)
        {
            if (id != null && !CellIsListed(id)) { Notify("Film unavailable", true); return; }
            if (id != null && CellLocked(id)) { CellLockedPress(id); return; }
            StopStory();
            SetHandPage(HandCellular);
            if (id == null) CellMapOpen();
            else CellChoose(id);
        }

        static string HormoneIcon(AnatomyCubeStory.Scenario lesson)
        {
            switch (lesson.Id)
            {
                case "hormone-insulin": case "hormone-glucagon": return "pancreas";
                case "hormone-adrenaline": case "hormone-cortisol": return "adrenals";
                case "hormone-vasopressin": case "hormone-aldosterone": return "kidneys";
                case "hormone-calcium": return "parathyroid";
                case "hormone-thyroid": return "thyroid";
                case "hormone-growth": return "pituitary";
                case "hormone-epo": return "red-cells";
                default: return lesson.Icon;
            }
        }

        void BuildHormoneLibrary()
        {
            if (BodyPartsOnly || m_HandMenu == null || m_HormoneReady) return;
            for (int i = 0; i < m_Scenarios.Count; i++)
                if (m_Scenarios[i].Category == "hormones") m_Hormones.Add(i);
            if (m_Hormones.Count == 0) return;
            m_HormoneReady = true;
            var menu = m_HandMenu;
            int saved = menu.AddPage;
            menu.AddPage = HandHormones;
            float y = m_HandStoriesTop;
            var action = AnatomyCubeMenu.Kind.Action;
            var choice = AnatomyCubeMenu.Kind.Choice;
            menu.Heading("HORMONES   /   " + m_Hormones.Count + " NARRATED LESSONS", y);
            y -= .024f;
            for (int i = 0; i < m_Hormones.Count; ++i)
            {
                int slot = i;
                var sc = m_Scenarios[m_Hormones[i]];
                var label = sc.Name == "EPO" ? "ERYTHROPOIETIN" : sc.Name == "PTH" ? "PARATHYROID" : sc.Name;
                var b = menu.Add(label, (i%3-1)*.106f, y, .102f, () => PlayHormone(slot),
                    () => HormonePlaying && m_HormoneSelection == slot, null, .029f, AnatomyCubeMenu.Kind.Demo, HormoneIcon(sc));
                b.Tip = sc.Title + ". Play from the beginning.";
                if (i%3==2 || i+1==m_Hormones.Count) y -= .031f;
            }
            y -= .006f;
            menu.LiveLine(() => AtlasTitle(HormoneSelection), y, 0.010f, 0.024f);
            y -= 0.030f;
            menu.LiveLine(() => HormonePlaying ? m_Story.Caption : "Select a lesson or jump directly to an organ.",
                y, 0.008f, 0.032f, AnatomyCubeMenu.CubeGlass.SubInk).textWrappingMode = TMPro.TextWrappingModes.Normal;
            y -= 0.009f;
            y -= 0.023f;
            menu.LiveLine(() => "<color=#99CCFF>SENSE</color>      <color=#FFBD57>SIGNAL</color>      <color=#4CE3CD>RESPONSE</color>      <color=#CAADFF>REGULATION</color>",
                y, 0.0072f, 0.017f);
            y -= 0.029f;
            for (int i = 0; i < 5; i++)
            {
                int step = i;
                T(menu.Add("STEP " + (i + 1), (i - 2) * 0.063f, y, 0.060f, () => VisitHormoneStep(step),
                    () => HormonePlaying && m_Story.StepAt(m_Story.Clock) == step,
                    () => step < HormoneSelection.Beats.Length ? HormoneSelection.Beats[step].State : "",
                    0.032f, choice), "Jump to this organ in the explanation.");
            }
            y -= 0.039f;
            y = BuildLessonControls(y, () => HormonePlaying, () => PlayHormone(m_HormoneSelection));
            menu.Heading("CELLULAR LIBRARY   /   VIEW", y);
            y -= 0.026f;
            T(menu.Add("RELATED", 0f, y, 0.306f, () => {
                var film = HormoneFilm(HormoneSelection.Id);
                if (film.id == null) { StopStory(); SetHandPage(HandCellular); }
                else OpenHormoneFilm(film.id);
            }, null, () => HormoneFilm(HormoneSelection.Id).label, 0.034f, action), "Open the related film or browse the cellular library.");
            y -= 0.039f;
            T(menu.Add("MORE", -0.079f, y, 0.153f, () => OpenHormoneFilm(SecondFilm(HormoneSelection.Id).id),
                null, () => SecondFilm(HormoneSelection.Id).label, 0.033f, action), "Open the companion film or cellular body map.");
            T(menu.Add("BODY MAP", .079f, y, .153f, () => OpenHormoneFilm(null), null, null, .033f, action), "Open the cellular library on the body.");
            AnatomyCubePanel_FitHand(HandHormones, y - 0.021f);
            menu.BakeIcons(HandHormones);
            menu.AddPage = saved;
            menu.SetPage(menu.CurrentPage);
        }

        // Both in-body libraries use the same positions and icon vocabulary as Devices and Cellular.
        float BuildLessonControls(float y, System.Func<bool> playing, System.Action start)
        {
            var menu=m_HandMenu;
            var round=AnatomyCubeMenu.Kind.Round;
            T(menu.Slider(0, y, HandW-.04f, .018f, () => playing()?StoryFraction:0,
                f=>{ if(playing()) SeekFraction(f); }, StepMarks), "Drag to seek between the step marks.");
            y-=.038f;
            T(menu.Add("PREVIOUS",-.15f,y,.03f,()=>{if(playing()) PrevStep();},null,null,.03f,round,"prev"), "Previous step.");
            T(menu.SwapButton(-.115f,y,.03f,()=>{if(playing()) TogglePlay();else start();},
                ()=>playing() && !m_Paused && !m_Story.Ended,"play","pause"),"Play or pause.");
            T(menu.Add("NEXT",-.08f,y,.03f,()=>{if(playing()) NextStep();},null,null,.03f,round,"next"),"Next step.");
            T(menu.Add("STOP",-.033f,y,.05f,StopStory,null,null,.029f),"Stop the lesson.");
            T(menu.SwapButton(.012f,y,.03f,ToggleVoice,()=>VoiceOff,"speaker","speaker-muted"),"Mute narration.");
            T(menu.Slider(.07f,y-.005f,.064f,.0065f,()=>SpeedFraction,SetSpeedFraction,()=>s_SpeedMarks),"Playback speed.");
            menu.LiveLabel(()=>"SPEED "+m_HormoneSpeedLabels[m_SpeedIdx],.07f,y+.008f,.066f);
            T(menu.Add("REPLAY",.15f,y,.03f,start,null,null,.03f,round,"replay"),"Replay from the beginning.");
            y-=.037f;
            T(menu.Add("NAMES",-.119f,y,.082f,()=>StoryPointers=!StoryPointers,()=>StoryPointers,null,.029f,AnatomyCubeMenu.Kind.Toggle),"Show names.");
            ZoomIcons(menu,-.042f,.135f,y);
            y-=.038f;
            T(menu.Add("SEE-THROUGH",-.102f,y,.112f,()=>m_LessonSeeLevel=(m_LessonSeeLevel+1)%SeeLevelNames.Length,
                null,()=>m_LessonSeeLevel==0?"SOLID":"SEE "+SeeLevelNames[m_LessonSeeLevel],.029f,AnatomyCubeMenu.Kind.Cycler),"Start solid. Cycle to see through surrounding tissue or hollow the active structure.");
            T(menu.Add("ZOOM",.061f,y,.194f,CycleZoomMode,null,()=>ZoomModeNames[StoryZoomMode],.029f,AnatomyCubeMenu.Kind.Choice),"Cycle automatic framing, body and detail boxes.");
            return StyleBubbles(menu,y-.037f)-.017f;
        }

        readonly string[] m_HormoneSpeedLabels = System.Array.ConvertAll(Speeds, x => x.ToString("0.##") + "x");
    }
}
