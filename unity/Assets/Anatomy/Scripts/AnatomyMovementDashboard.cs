using System;
using TMPro;
using UnityEngine;

namespace Anatomy
{
    public partial class AnatomyWristMenu
    {
        static string LearningModeTitle(AnatomyLearningMode mode) => mode switch
        {
            AnatomyLearningMode.FetalBrain => "Fetal brain",
            _ => "Human anatomy"
        };

        TextMeshPro LiveDashboardLine(string initial, float x, float y, float width, float height = 0.022f,
                                      float minFont = 5.5f, float maxFont = 8.5f,
                                      TextAlignmentOptions align = TextAlignmentOptions.Center,
                                      bool wrap = false)
        {
            var label = HoloFactory.Label(m_Panel.transform, initial, new Vector3(x, y, -0.006f), 0.0085f,
                PanelInk, align, new Vector2(width, height));
            label.gameObject.AddComponent<AnatomyLiveLabel>();
            label.enableAutoSizing = true;
            label.fontSizeMin = minFont;
            label.fontSizeMax = maxFont;
            label.enableWordWrapping = wrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
            return label;
        }

        void BuildBiomechanicsDashboard()
        {
            EnsureRoot();
            m_DashboardRefresh.Clear();
            m_PanelHeight = DashboardHeight;
            m_Panel = HoloFactory.Panel(m_Root, "Anatomy glass dock", Vector3.zero,
                new Vector2(DashboardWidth, DashboardHeight), NeutralPanelPalette);
            m_Panel.Padding = 0.012f;
            BlockThroughShots(new Vector2(DashboardWidth, DashboardHeight));

            if (!m_Viewer.BiomechanicsActive && !m_Viewer.RegionLoading)
                m_Viewer.OpenBiomechanicsJoint(m_Viewer.ActiveBiomechanicsJoint);

            // Row 1 (y = +0.294): Back, Pinch-grab header, Help
            var backTop = DashboardButton("BACK", -0.158f, 0.294f, 0.056f, () =>
            {
                m_Viewer.CloseBiomechanicsMode();
                ShowSources();
            });
            FitDashboardRowLabel(backTop);

            var titleRow = DashboardButton("ANATOMY — CORPUS ATLAS XR  |  JOINT ACTION", 0f, 0.294f, 0.24f, () => { });
            FitDashboardRowLabel(titleRow);
            titleRow.PinchGrab = true;
            titleRow.Drag = StartPanelMove;
            titleRow.Released = FinishPanelMove;
            m_Title = titleRow.Label;
            m_Title.gameObject.AddComponent<AnatomyLiveLabel>();
            string lastNavStatus = null;
            m_DashboardRefresh.Add(() =>
            {
                string status = m_Viewer.NavigationStatus;
                if (status == lastNavStatus) return;
                lastNavStatus = status;
                m_Title.text = string.IsNullOrEmpty(status) ? "ANATOMY — CORPUS ATLAS XR  |  JOINT ACTION" : status;
            });

            var help = DashboardButton("HELP", 0.158f, 0.294f, 0.048f, ShowControls);
            FitDashboardRowLabel(help);

            // Row 2 (y = +0.250): 4 Real Z-Anatomy Joint Selectors
            var joints = new[]
            {
                BiomechanicsJointId.Elbow,
                BiomechanicsJointId.Knee,
                BiomechanicsJointId.Shoulder,
                BiomechanicsJointId.Jaw
            };
            var jointLabels = new[] { "ELBOW", "KNEE", "SHOULDER", "JAW" };
            for (int i = 0; i < joints.Length; i++)
            {
                var jId = joints[i];
                var row = DashboardButton(jointLabels[i], -0.15f + i * 0.10f, 0.250f, 0.091f,
                    () => m_Viewer.OpenBiomechanicsJoint(jId),
                    () => m_Viewer.BiomechanicsActive && m_Viewer.ActiveBiomechanicsJoint == jId);
                FitDashboardRowLabel(row, 6.0f, 8.8f);
            }

            // Row 3 (y = +0.214): Joint Pivot Axis & Range Readout
            var jointHeader = LiveDashboardLine("", 0f, 0.214f, 0.39f, 0.020f, 6.0f, 8.5f);

            // Row 4 (y = +0.178): Agonist vs Antagonist Action Triggers
            var initialSpec = m_Viewer.CurrentBiomechanicsSpec;
            var agoBtn = DashboardButton("AGONIST: " + initialSpec.PrimaryActionName.ToUpperInvariant(), -0.100f, 0.178f, 0.192f,
                () => m_Viewer.TriggerBiomechanicsAction(true),
                () => m_Viewer.BiomechanicsActive && m_Viewer.BiomechanicsPhase >= 0.65f,
                requiresLoaded: true);
            FitDashboardRowLabel(agoBtn, 5.8f, 8.4f);
            agoBtn.Label.gameObject.AddComponent<AnatomyLiveLabel>();

            var antBtn = DashboardButton("ANTAGONIST: " + initialSpec.SecondaryActionName.ToUpperInvariant(), 0.100f, 0.178f, 0.192f,
                () => m_Viewer.TriggerBiomechanicsAction(false),
                () => m_Viewer.BiomechanicsActive && m_Viewer.BiomechanicsPhase <= 0.35f,
                requiresLoaded: true);
            FitDashboardRowLabel(antBtn, 5.8f, 8.4f);
            antBtn.Label.gameObject.AddComponent<AnatomyLiveLabel>();

            // Row 5 (y = +0.132): Joint Action Phase / Angle Slider + Play Cycle
            DashboardSlider("Action Angle", -0.052f, 0.132f, 0.284f,
                () => m_Viewer.BiomechanicsPhase,
                v => m_Viewer.SetBiomechanicsPhase(v, stopPlayback: true),
                () => { },
                () => m_Viewer.BiomechanicsPhase,
                () => $"{m_Viewer.BiomechanicsDegrees:0}° ({Mathf.RoundToInt(m_Viewer.BiomechanicsPhase * 100f)}%)");

            var playBtn = DashboardButton("PLAY CYCLE", 0.148f, 0.132f, 0.092f,
                m_Viewer.ToggleBiomechanicsPlay,
                () => m_Viewer.BiomechanicsPlaying,
                requiresLoaded: true);
            FitDashboardRowLabel(playBtn, 5.5f, 8.0f);
            playBtn.Label.gameObject.AddComponent<AnatomyLiveLabel>();

            // Row 6 (y = +0.088): 4-Step Interactive Explanatory Sequence Pills
            string[] stepPills = { "1. PIVOT", "2. ORIG/INS", "3. AGONIST", "4. ANTAG" };
            for (int i = 0; i < stepPills.Length; i++)
            {
                int stepIdx = i;
                var row = DashboardButton(stepPills[i], -0.15f + i * 0.10f, 0.088f, 0.091f,
                    () => m_Viewer.SetBiomechanicsLessonStep(stepIdx),
                    () => m_Viewer.BiomechanicsLessonStep == stepIdx,
                    requiresLoaded: true);
                FitDashboardRowLabel(row, 5.5f, 8.0f);
            }

            // Row 7 (y = +0.050 down to -0.158): Origin-Insertion & Biomechanical Readout Card
            var stepTitleLine = LiveDashboardLine("", 0f, 0.052f, 0.39f, 0.020f, 6.0f, 8.4f);
            var agoLine = LiveDashboardLine("", 0f, 0.024f, 0.39f, 0.020f, 5.5f, 7.8f);
            var antLine = LiveDashboardLine("", 0f, -0.004f, 0.39f, 0.020f, 5.5f, 7.8f);
            var origLine = LiveDashboardLine("", 0f, -0.032f, 0.39f, 0.020f, 5.5f, 7.8f);
            var insLine = LiveDashboardLine("", 0f, -0.060f, 0.39f, 0.020f, 5.5f, 7.8f);
            var lessonBodyLine = LiveDashboardLine("", 0f, -0.118f, 0.39f, 0.068f, 5.2f, 7.4f,
                TextAlignmentOptions.Center, wrap: true);

            // Row 8 (y = -0.196): Direct 3D Centroid Focus Buttons for Origin, Insertion, Agonist, Antagonist
            string[] focusLabels = { "FOCUS ORIGIN", "FOCUS INSERT", "FOCUS AGONIST", "FOCUS ANTAG" };
            for (int i = 0; i < focusLabels.Length; i++)
            {
                int roleIdx = i;
                var row = DashboardButton(focusLabels[i], -0.15f + i * 0.10f, -0.196f, 0.091f,
                    () => m_Viewer.FocusBiomechanicsRole(roleIdx),
                    requiresLoaded: true);
                FitDashboardRowLabel(row, 5.0f, 7.4f);
            }

            // Row 9 (y = -0.242): 3D Vectors, Insertions Layer, Articular Capsule Layer, See-Through
            var vecBtn = DashboardButton("VECTORS", -0.15f, -0.242f, 0.091f,
                m_Viewer.ToggleBiomechanicsVectors,
                () => m_Viewer.BiomechanicsVectorsVisible,
                requiresLoaded: true);
            FitDashboardRowLabel(vecBtn, 5.5f, 8.0f);

            var insLayerBtn = DashboardButton("INSERTIONS", -0.05f, -0.242f, 0.091f,
                () => { int l = SourceLayer(2); if (l >= 0) m_Viewer.ToggleLayer(l); },
                () => { int l = SourceLayer(2); return l >= 0 && m_Viewer.LayerState(l) == AnatomyLayerState.Active; },
                requiresLoaded: true);
            FitDashboardRowLabel(insLayerBtn, 5.5f, 8.0f);

            var capLayerBtn = DashboardButton("CAPSULE", 0.05f, -0.242f, 0.091f,
                () => { int l = SourceLayer(3); if (l >= 0) m_Viewer.ToggleLayer(l); },
                () => { int l = SourceLayer(3); return l >= 0 && m_Viewer.LayerState(l) == AnatomyLayerState.Active; },
                requiresLoaded: true);
            FitDashboardRowLabel(capLayerBtn, 5.5f, 8.0f);

            var seeThruBtn = DashboardButton("SEE-THRU", 0.15f, -0.242f, 0.091f,
                () => m_Viewer.SetSurfaceOpacity(m_Viewer.Surface == SurfaceMode.Opaque ? 0.42f : 1.0f),
                () => m_Viewer.Surface == SurfaceMode.SeeThrough,
                requiresLoaded: true);
            FitDashboardRowLabel(seeThruBtn, 5.5f, 8.0f);

            // Row 10 (y = -0.287): Prev Step, Next Step, Clear Pin, Atlas View
            var prevStep = DashboardButton("PREV STEP", -0.15f, -0.287f, 0.091f,
                () => m_Viewer.StepBiomechanicsLesson(-1), requiresLoaded: true);
            FitDashboardRowLabel(prevStep, 5.5f, 8.0f);

            var nextStep = DashboardButton("NEXT STEP", -0.05f, -0.287f, 0.091f,
                () => m_Viewer.StepBiomechanicsLesson(1), requiresLoaded: true);
            FitDashboardRowLabel(nextStep, 5.5f, 8.0f);

            var restoreAll = DashboardButton("RESTORE ALL", 0.05f, -0.287f, 0.091f,
                () => m_Viewer.RestoreAllAnatomy(),
                requiresLoaded: true);
            FitDashboardRowLabel(restoreAll, 5.5f, 8.0f);

            var exitBtn = DashboardButton("ATLAS VIEW", 0.15f, -0.287f, 0.091f, () =>
            {
                m_Viewer.CloseBiomechanicsMode();
                ShowSources();
            });
            FitDashboardRowLabel(exitBtn, 5.5f, 8.0f);

            m_DashboardRefresh.Add(() =>
            {
                var spec = m_Viewer.CurrentBiomechanicsSpec;
                int step = Mathf.Clamp(m_Viewer.BiomechanicsLessonStep, 0, spec.StepTitles.Length - 1);
                int agoPct = Mathf.RoundToInt(m_Viewer.BiomechanicsAgonistActivation * 100f);
                int antPct = Mathf.RoundToInt(m_Viewer.BiomechanicsAntagonistActivation * 100f);

                string hdr = $"{spec.Title} · {spec.JointClass} ({spec.MinDegrees:0}°–{spec.MaxDegrees:0}°)";
                if (jointHeader.text != hdr) jointHeader.text = hdr;

                string agoActionLabel = "AGONIST: " + spec.PrimaryActionName.ToUpperInvariant();
                if (agoBtn.Label.text != agoActionLabel) { agoBtn.Text = agoActionLabel; agoBtn.Label.text = agoActionLabel; }

                string antActionLabel = "ANTAGONIST: " + spec.SecondaryActionName.ToUpperInvariant();
                if (antBtn.Label.text != antActionLabel) { antBtn.Text = antActionLabel; antBtn.Label.text = antActionLabel; }

                string playLabel = m_Viewer.BiomechanicsPlaying ? "PAUSE" : "PLAY CYCLE";
                if (playBtn.Label.text != playLabel) playBtn.Label.text = playLabel;

                if (stepTitleLine.text != spec.StepTitles[step])
                    stepTitleLine.text = spec.StepTitles[step];

                string agoText = $"AGONIST ({agoPct}% {(agoPct >= 50 ? "Contracting" : "Lengthening")}): {spec.AgonistGroupTitle}";
                if (agoLine.text != agoText) agoLine.text = agoText;

                string antText = $"ANTAGONIST ({antPct}% {(antPct >= 50 ? "Contracting" : "Lengthening")}): {spec.AntagonistGroupTitle}";
                if (antLine.text != antText) antLine.text = antText;

                string origText = $"ORIGIN (.or Gold): {spec.OriginSummary}";
                if (origLine.text != origText) origLine.text = origText;

                string insText = $"INSERTION (.er Silver): {spec.InsertionSummary}";
                if (insLine.text != insText) insLine.text = insText;

                if (lessonBodyLine.text != spec.StepDescriptions[step])
                    lessonBodyLine.text = spec.StepDescriptions[step];
            });

            ApplyPanelTheme();
            ApplyVisibility();
        }
    }
}
