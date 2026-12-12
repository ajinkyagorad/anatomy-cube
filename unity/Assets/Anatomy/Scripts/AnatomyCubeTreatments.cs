using System.Collections.Generic;
using UnityEngine;

namespace Anatomy
{
    public partial class AnatomyCubeSection
    {
        public const int HandTreatments = 10;
        readonly List<int> m_Treatments = new List<int>();
        int m_TreatmentSlot;
        TreatmentCutaway m_TreatmentView;
        bool TreatmentPlaying => m_StoryActive && m_StorySource?.Category == "treatments";
        AnatomyCubeStory.Scenario SelectedTreatment => m_Scenarios[m_Treatments[m_TreatmentSlot]];

        void OpenTreatments()
        {
            if (BodyPartsOnly) return;
            if (m_Treatments.Count == 0) { Notify("Treatment lessons unavailable", false); return; }
            if (CellularActive) StopCellular();
            if (CellMapActive) CellMapClose();
            if (m_StoryActive && !TreatmentPlaying) StopStory();
            if (View == PartsView || m_PartsWanted) SetView(0);
            SetHandPage(HandTreatments);
        }

        void PlayTreatment(int slot)
        {
            if (slot < 0 || slot >= m_Treatments.Count) return;
            m_TreatmentSlot = slot;
            ToggleStory(m_Treatments[slot]);
        }

        void VisitTreatment(int cue)
        {
            if (!TreatmentPlaying) PlayTreatment(m_TreatmentSlot);
            if (TreatmentPlaying && cue < m_Story.StepCount) SeekStory(m_Story.StepStart(cue));
        }

        void BuildTreatmentLibrary()
        {
            if (BodyPartsOnly || m_HandMenu == null || m_Treatments.Count != 0) return;
            for (int i = 0; i < m_Scenarios.Count; ++i)
                if (m_Scenarios[i].Category == "treatments") m_Treatments.Add(i);
            if (m_Treatments.Count == 0) return;
            var menu = m_HandMenu;
            int saved = menu.AddPage;
            menu.AddPage = HandTreatments;
            float y = m_HandStoriesTop;
            menu.Heading("TREATMENTS    /    EDUCATION ONLY", y);
            y -= .031f;
            for (int i = 0; i < m_Treatments.Count; ++i)
            {
                int slot = i;
                var sc = m_Scenarios[m_Treatments[i]];
                var button = menu.Add(sc.Name, i % 2 == 0 ? -.079f : .079f, y, .153f,
                    () => PlayTreatment(slot), () => m_TreatmentSlot == slot, null, .033f, AnatomyCubeMenu.Kind.Demo, sc.Icon);
                button.Tip = sc.Title;
                if (i % 2 == 1 || i + 1 == m_Treatments.Count) y -= .037f;
            }
            menu.LiveLine(() => SelectedTreatment.Title, y, .010f, .022f);
            y -= .035f;
            menu.LiveLine(() => TreatmentPlaying ? m_Story.Caption : "Select a lesson. Follow the active anatomy in the body and use the five steps to seek.",
                y, .0083f, .045f).textWrappingMode = TMPro.TextWrappingModes.Normal;
            y -= .046f;
            string[] names = { "SYMPTOM", "CARE", "MEDICINE", "EFFECT", "LIMITS" };
            for (int i = 0; i < names.Length; ++i)
            {
                int cue = i;
                T(menu.Add("STEP " + (i + 1), (i - 2) * .063f, y, .060f, () => VisitTreatment(cue),
                    () => TreatmentPlaying && m_Story.StepAt(m_Story.Clock) == cue, () => names[cue],
                    .033f, AnatomyCubeMenu.Kind.Choice), "Jump to this part of the explanation.");
            }
            y -= .039f;
            T(menu.Slider(0, y, .305f, .013f, () => TreatmentPlaying ? StoryFraction : 0,
                f => { if (TreatmentPlaying) SeekFraction(f); }, StepMarks), "Seek through the narrated anatomy.");
            y -= .039f;
            var action = AnatomyCubeMenu.Kind.Action;
            T(menu.Add("BACK", -.126f, y, .058f, () => { if (TreatmentPlaying) PrevStep(); }, null, null, .033f, action), "Previous step.");
            T(menu.Add("PLAY", -.063f, y, .058f, () => { if (TreatmentPlaying) TogglePlay(); else PlayTreatment(m_TreatmentSlot); },
                null, () => TreatmentPlaying && !m_Paused && !m_Story.Ended ? "PAUSE" : "PLAY", .033f, action), "Play or pause.");
            T(menu.Add("NEXT", 0, y, .058f, () => { if (TreatmentPlaying) NextStep(); }, null, null, .033f, action), "Next step.");
            T(menu.Add("REPLAY", .063f, y, .058f, () => PlayTreatment(m_TreatmentSlot), null, null, .033f, action), "Replay.");
            T(menu.Add("STOP", .126f, y, .058f, StopStory, null, null, .033f, action), "Return to the reference view.");
            y -= .04f;
            T(menu.SwapButton(-.137f, y, .03f, ToggleVoice, () => VoiceOff, "speaker", "speaker-muted"), "Narration on or off.");
            T(menu.Slider(-.041f, y, .123f, .011f, () => SpeedFraction, SetSpeedFraction, () => s_SpeedMarks), "Playback speed.");
            menu.LiveLabel(() => m_HormoneSpeedLabels[m_SpeedIdx], .052f, y, .05f);
            T(menu.Add("ZOOM", .119f, y, .075f, CycleZoomMode, null, () => ZoomModeNames[StoryZoomMode],
                .031f, AnatomyCubeMenu.Kind.Choice), "Change anatomy framing.");
            AnatomyCubePanel_FitHand(HandTreatments, y - .022f);
            menu.BakeIcons(HandTreatments);
            menu.AddPage = saved;
            menu.SetPage(menu.CurrentPage);
        }
    }
}
