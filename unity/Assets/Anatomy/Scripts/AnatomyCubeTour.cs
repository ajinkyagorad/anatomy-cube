using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.Rendering;

namespace Anatomy
{
    /// <summary>
    /// Onboarding (round 4, owner: "an onboarding guide for the new person ... with a narration, and that
    /// narration can guide with a holographic hand of its own ... to show the different views").
    ///
    /// Narrated stops (tour.json + voice/tour/k.ogg, rendered in the app's voice by
    /// DataPipeline/cube/tour/render_tour.py). At each stop a glowing hand flies to what is being
    /// explained and taps it with a ripple. A small card shows the sentence with NEXT and SKIP TOUR; each
    /// stop also moves on by itself when its sentence ends. Runs once, after the first-launch notice,
    /// and again from TOUR on the ? HELP page.
    /// Round 12 (owner: "there is no tour for this newer one ... I don't know what button does what ... first you need to be
    /// selecting the cube"): tour v2 walks the lens, then the controller (trigger selects, grip carries, the sticks, the face
    /// buttons - at the controller itself, whose labels say the same), then the wrist MENU and each hand-menu tab, opened on
    /// that tab. Targets: body, lens, rtrigger, rgrip, rstick, abxy, wrist, hand:&lt;tab text&gt;.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        [Serializable] sealed class TourLine { public string target; public string say; public string only; }
        [Serializable] sealed class TourDto { public string schema; public TourLine[] lines; public float[] seconds; }

        const string TourKey = "anatomycube.tour.v4";   // v3: separate controller / hand stops (round 13); v4: one EXPLORE tab, the corrected controls (round 16d)
        TourDto m_Tour; AudioClip[] m_TourClips;
        public bool TourActive { get; private set; }
        /// <summary>
        /// Round 13 (owner: "depending on what is selected, if it's hand active or controller active, the introductory tour should be
        /// different"): the stops played this time, as indices into tour.json - lines marked "only": "controller" or "hand" are kept
        /// for that input alone, chosen from what is tracked when the tour starts.
        /// </summary>
        readonly List<int> m_TourIdx = new List<int>();
        public bool TourForHands { get; private set; }
        float m_TourSwitchFor;   // how long the other input has been in use (1.5 s before the tour switches)
        public int TourLength => m_TourIdx.Count;
        string TourTargetAt(int k) => m_Tour.lines[m_TourIdx[k]].target;

        /// <summary>
        /// Round 15 (owner: "I'm using hands, yet it opens the tour for the controllers"): hands count as in use when EITHER hand
        /// is tracked as a hand (a controller left lying on the table still reports itself; before, the right side decided alone).
        /// </summary>
        bool HandsInUse()
        {
            var hs = Hands; if (hs == null) return false;
            return (hs.Left.Tracked && hs.Left.Source == HandSource.Hand) || (hs.Right.Tracked && hs.Right.Source == HandSource.Hand);
        }

        void BuildTourOrder()
        {
            m_TourIdx.Clear();
            for (int i = 0; i < m_Tour.lines.Length; i++)
            {
                string only = m_Tour.lines[i].only;
                if (string.IsNullOrEmpty(only) || only == (TourForHands ? "hand" : "controller")) m_TourIdx.Add(i);
            }
        }

        /// <summary>The input changed mid-tour: the other version, at the matching stop (the first one not before this one).</summary>
        void SwitchTourVariant(bool hands)
        {
            int li = TourStep >= 0 && TourStep < m_TourIdx.Count ? m_TourIdx[TourStep] : 0;
            TourForHands = hands; BuildTourOrder();
            int k = m_TourIdx.FindIndex(x => x >= li); if (k < 0) k = m_TourIdx.Count - 1;
            Notify(hands ? "tour: now showing the HAND gestures" : "tour: now showing the CONTROLLER buttons", false);
            GoTourStep(k);
        }
        public int TourStep { get; private set; } = -1;
        float m_TourClock, m_TourStepLen; bool m_TourPending;
        GameObject m_TourHand; LineRenderer m_TourRipple; AnatomyCubeMenu m_TourCard;
        Vector3 m_HandFrom, m_HandTo;

        IEnumerator LoadTour()
        {
            string root = Path.Combine(Application.streamingAssetsPath, "anatomy-cube");
            string json = null;
            yield return ReadStreaming(Path.Combine(root, "tour.json"), t => json = t);
            if (json == null) yield break;
            try { m_Tour = JsonUtility.FromJson<TourDto>(json); } catch (Exception) { m_Tour = null; }
            if (m_Tour?.lines == null) { m_Tour = null; yield break; }
            m_TourClips = new AudioClip[m_Tour.lines.Length];
            for (int k = 0; k < m_Tour.lines.Length; k++)
            {
                string p = Path.Combine(root, "voice", "tour", k + ".ogg"); if (!p.Contains("://")) p = "file://" + p;
                using var rq = UnityWebRequestMultimedia.GetAudioClip(p, AudioType.OGGVORBIS);
                yield return rq.SendWebRequest();
                if (rq.result == UnityWebRequest.Result.Success) m_TourClips[k] = DownloadHandlerAudioClip.GetContent(rq);
            }
        }

        /// <summary>First launch: the tour waits until the notice (ABOUT page) has been left.</summary>
        void QueueFirstTour()
        {
            bool seen = false;
            try { seen = PlayerPrefs.GetInt(TourKey, 0) == 1; } catch (Exception) { }
            m_TourPending = !seen && !HasArg("-cubeSelfTest") && !HasArg("-cubeVideo") && !HasArg("-cubeStore");
        }

        public void StartTour()
        {
            if (m_Tour == null) { Notify("the tour is not in this build", true); return; }
            StopStory();
            TourForHands = HandsInUse();
            BuildTourOrder();
            BuildTourParts();
            TourActive = true; m_TourPending = false;
            try { PlayerPrefs.SetInt(TourKey, 1); PlayerPrefs.Save(); } catch (Exception) { }
            m_HandTo = Camera.main != null ? Camera.main.transform.position + Camera.main.transform.forward * 0.5f : BodyCentre;
            GoTourStep(0);
        }

        public void EndTour()
        {
            TourActive = false; TourStep = -1;
            if (m_TourHand != null) m_TourHand.SetActive(false);
            if (m_TourRipple != null) m_TourRipple.enabled = false;
            if (m_TourCard != null) m_TourCard.gameObject.SetActive(false);
            if (m_Voice != null) m_Voice.Stop();
            if (m_Menu != null) m_Menu.SetPage(0);
            if (m_HandMenu != null) SetHandPage(HandLens);
        }

        public void NextTourStep() { if (TourActive) GoTourStep(TourStep + 1); }

        void GoTourStep(int k)
        {
            if (k >= m_TourIdx.Count) { EndTour(); Notify("tour finished: ? HELP > TOUR plays it again", false); return; }
            TourStep = k; m_TourClock = 0f;
            int li = m_TourIdx[k]; var line = m_Tour.lines[li];
            int page = line.target == "tab0" ? 0 : line.target == "tab1" ? 1 : line.target == "tab2" ? 2 : line.target == "tab3" ? AskPage : -1;
            if (page >= 0 && m_Menu != null) m_Menu.SetPage(page);
            if (line.target == "wrist") HandOpen = false;   // the MENU pane shows while the hand menu is closed
            if (line.target.StartsWith("hand:") && m_HandMenu != null)
            {
                HandOpen = true;   // the hand menu, open on the tab being explained
                string tab = line.target.Substring(5);
                SetHandPage(tab == "LENS" || tab == "EXPLORE" || tab == "BODY" ? HandLens : tab == "HOW IT WORKS" ? HandStories : HandHelp);
            }
            m_HandFrom = m_TourHand.transform.position == Vector3.zero ? m_HandTo : m_TourHand.transform.position;
            m_HandTo = TourTarget(line.target);
            var clip = m_TourClips != null && li < m_TourClips.Length ? m_TourClips[li] : null;
            m_TourStepLen = (clip != null ? clip.length : AnatomyCubeStory.ReadingTime(line.say)) + 1.0f;
            if (clip != null && m_Voice != null && !m_Muted && !VoiceOff) { m_Voice.Stop(); m_Voice.clip = clip; m_Voice.pitch = 1f; m_Voice.Play(); }
        }

        /// <summary>Where the hand goes for a stop (world).</summary>
        Vector3 TourTarget(string t)
        {
            switch (t)
            {
                case "body": return BodyT.TransformPoint(new Vector3(0f, 1.45f, 0.15f));
                case "lens": return m_Cube.position + Vector3.up * (LensHalf.y * m_Size + 0.03f);
                case "watch":
                    if (m_Watch != null && m_Watch.gameObject.activeInHierarchy) return m_Watch.transform.position;
                    var hands = Hands; if (hands != null && hands.LeftAnchor != null && hands.Left.Tracked) return hands.LeftAnchor.position + Vector3.up * 0.05f;
                    goto default;
                case "rtrigger": case "rgrip": case "rstick": case "abxy": case "rhand":
                {
                    // The right controller (grip pose): the trigger in front, the grip below, the stick and A / B on top.
                    var hs = Hands;
                    if (hs != null && hs.RightAnchor != null && hs.Right.Tracked)
                    {
                        var a = hs.RightAnchor;
                        Vector3 off = t == "rhand" ? Vector3.zero : t == "rtrigger" ? new Vector3(0f, -0.01f, 0.05f) : t == "rgrip" ? new Vector3(0.02f, -0.03f, 0f) : new Vector3(0f, 0.025f, 0.01f);
                        return a.TransformPoint(off);
                    }
                    var c = Camera.main; if (c == null) goto default;
                    return c.transform.position + c.transform.forward * 0.45f + c.transform.right * 0.18f - Vector3.up * 0.22f;
                }
                case "wrist": goto case "watch";
                case "tab0": case "tab1": case "tab2": case "tab3":
                    string name = t == "tab0" ? "EXPLORE" : t == "tab1" ? "BODY" : t == "tab2" ? "HOW IT WORKS" : "ASK AI";
                    foreach (var b in m_Menu.Buttons)
                        if (b.Kind == AnatomyCubeMenu.Kind.Tab && b.Text == name) return m_Menu.transform.TransformPoint(new Vector3(b.Rect.center.x, b.Rect.center.y, -0.02f));
                    goto default;
                default:
                    if (t.StartsWith("hand:") && m_HandMenu != null && m_HandMenu.gameObject.activeInHierarchy)
                    {
                        string tab = t.Substring(5);
                        foreach (var b in m_HandMenu.Buttons)
                            if (b.Text == tab && b.Page < 0) return m_HandMenu.transform.TransformPoint(new Vector3(b.Rect.center.x, b.Rect.center.y, -0.02f));
                        return m_HandMenu.transform.position;
                    }
                    var cm = Camera.main;
                    return cm != null ? cm.transform.position + cm.transform.forward * 0.5f - Vector3.up * 0.1f : BodyCentre;
            }
        }

        bool m_QuestHand;

        /// <summary>
        /// Round 12 (owner: "the hand could rather be the Meta Quest hand instead of that stick model"): Meta's own right hand
        /// mesh (Meta XR SDK, Resources/TourHand), the index finger out and the others curled, as pale glass. The child is placed
        /// so the index fingertip sits at the parent's origin and points along its +Z, so the tour aims it like a pointer.
        /// </summary>
        bool BuildQuestHand(Transform parent)
        {
            var src = Resources.Load<GameObject>("TourHand/OculusHand_R");
            if (src == null) { Debug.LogWarning("[CubeTour] Quest hand model missing: the icon hand is used"); return false; }
            var hand = Instantiate(src, parent, false); hand.name = "Quest hand";
            var bones = new Dictionary<string, Transform>();
            foreach (var t in hand.GetComponentsInChildren<Transform>(true)) bones[t.name.ToLowerInvariant()] = t;
            Debug.Log("[CubeTour] hand bones: " + string.Join(",", bones.Keys));
            // Meta's open rest pose, as the Quest system hands look (a finger curl about guessed bone axes mangled the skin).
            var sh = Shader.Find("Anatomy/GhostHand");
            if (sh == null) { Debug.LogWarning("[CubeTour] GhostHand shader missing: the icon hand is used"); Destroy(hand); return false; }
            var mat = new Material(sh) { name = "Tour hand glass" };   // pale see-through, brighter at the silhouette (round 15)
            foreach (var r in hand.GetComponentsInChildren<Renderer>(true)) { r.sharedMaterial = mat; r.shadowCastingMode = ShadowCastingMode.Off; }
            foreach (var sr in hand.GetComponentsInChildren<SkinnedMeshRenderer>(true)) sr.updateWhenOffscreen = true;
            // The index fingertip and the wrist: point the finger along +Z with the fingertip at the origin.
            Transform tip = null, wrist = null;
            foreach (var kv in bones) { if (kv.Key.Contains("index") && (kv.Key.Contains("tip") || kv.Key.EndsWith("3"))) { if (tip == null || kv.Key.Contains("tip")) tip = kv.Value; } if (kv.Key.Contains("wrist")) wrist = kv.Value; }
            if (tip == null || wrist == null) { Debug.LogWarning("[CubeTour] hand bones not found; pose skipped"); return true; }
            // Real size: wrist to index fingertip about 19 cm, whatever units the model came in.
            float len = Vector3.Distance(tip.position, wrist.position);
            if (len > 1e-4f) hand.transform.localScale *= 0.19f / len;
            Vector3 dirLocal = parent.InverseTransformDirection(tip.position - wrist.position);
            hand.transform.localRotation = Quaternion.FromToRotation(dirLocal.normalized, Vector3.forward) * hand.transform.localRotation;
            hand.transform.localPosition -= parent.InverseTransformPoint(tip.position);
            m_QuestHand = true;
            return true;
        }

        void BuildTourParts()
        {
            if (m_TourHand != null) { m_TourHand.SetActive(true); m_TourCard.gameObject.SetActive(true); return; }
            m_TourHand = new GameObject("Tour hand");
            var rippleMat = new Material(Shader.Find("Sprites/Default")) { name = "Tour ripple", color = new Color(0.9f, 0.95f, 1f, 0.8f), renderQueue = 3100 };
            if (!BuildQuestHand(m_TourHand.transform))   // round 15: Meta's hand, verified in renders (falls back to the icon)
            {
                // Fallback: the hand icon, as glowing see-through cyan.
                m_TourHand.AddComponent<MeshFilter>().sharedMesh = AnatomyCubeIcons.Single("hand", 0.11f, AnatomyCubeMenu.PolyProvider);
                var r = m_TourHand.AddComponent<MeshRenderer>(); r.shadowCastingMode = ShadowCastingMode.Off;
                r.sharedMaterial = new Material(Shader.Find("Sprites/Default")) { name = "Tour hand", color = new Color(0.45f, 0.95f, 1f, 0.75f), renderQueue = 3100 };
            }
            var go = new GameObject("Tour ripple");
            m_TourRipple = go.AddComponent<LineRenderer>();
            m_TourRipple.useWorldSpace = true; m_TourRipple.loop = true; m_TourRipple.positionCount = 32; m_TourRipple.widthMultiplier = 0.003f;
            m_TourRipple.sharedMaterial = rippleMat; m_TourRipple.shadowCastingMode = ShadowCastingMode.Off;
            // The card: the sentence, NEXT, SKIP TOUR.
            m_TourCard = AnatomyCubeMenu.Create(0.3f, 0.105f);
            m_TourCard.gameObject.name = "Tour card";
            var line = m_TourCard.LiveLine(() => TourActive && TourStep >= 0 ? $"<size=70%><alpha=#99>TOUR  {TourStep + 1} / {m_TourIdx.Count}</size><alpha=#FF>\n{m_Tour.lines[m_TourIdx[TourStep]].say}" : "",
                0.012f, 0.0082f, 0.07f, Color.white);
            line.textWrappingMode = TextWrappingModes.Normal;
            T(m_TourCard.Add("NEXT  >", 0.09f, -0.036f, 0.1f, NextTourStep, null, null, 0.026f), "Next stop of the tour.");
            T(m_TourCard.Add("SKIP TOUR", -0.08f, -0.036f, 0.12f, EndTour, null, null, 0.026f), "End the tour now. ? HELP > TOUR plays it again.");
        }

        /// <summary>Per frame: fly the hand to the stop, tap with a ripple, keep the card in view, move on when the sentence ends.</summary>
        void UpdateTour(float dt)
        {
            if (m_TourPending && Ready && m_Tour != null && m_Menu != null && m_Menu.CurrentPage != AboutPage) StartTour();
            if (!TourActive || m_TourHand == null) return;
            bool handsNow = HandsInUse();
            if (handsNow != TourForHands) { m_TourSwitchFor += dt; if (m_TourSwitchFor > 1.5f) { m_TourSwitchFor = 0f; SwitchTourVariant(handsNow); return; } }
            else m_TourSwitchFor = 0f;
            m_TourClock += dt;
            var cam = Camera.main; Vector3 eye = cam != null ? cam.transform.position : new Vector3(0f, 1.6f, 0f);
            // Round 12 (owner: "it doesn't follow the controller ... it just goes to the previous position"): what moves (the
            // controller, the wrist, the hand menu, the lens) is followed every frame, smoothly.
            string tgt = TourTargetAt(TourStep);
            if (tgt != "body") m_HandTo = Vector3.Lerp(m_HandTo, TourTarget(tgt), 1f - Mathf.Exp(-dt * 10f));
            float fly = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(m_TourClock / 0.9f));
            Vector3 toEye = (eye - m_HandTo).normalized;
            // Round 15 (owner: "these hands, when they are trying to indicate something, just occlude the view"): the hand rests
            // BESIDE what it shows - to its right as you see it, a little below and nearer - and points in from the side, so the
            // line from your eyes to the target stays clear.
            Vector3 sideways = Vector3.Cross(Vector3.up, -toEye); if (sideways.sqrMagnitude < 1e-4f) sideways = Vector3.right; sideways.Normalize();
            Vector3 rest = m_QuestHand ? m_HandTo + sideways * 0.10f + toEye * 0.03f - Vector3.up * 0.03f
                                       : m_HandTo + toEye * 0.07f + Vector3.up * 0.02f;
            // Tap twice once there: the hand pushes in toward the target and back.
            float tap = m_TourClock > 1f ? Mathf.Max(0f, Mathf.Sin((m_TourClock - 1f) * 7f)) * (m_TourClock < 2.8f ? 1f : 0f) : 0f;
            Vector3 tapDir = m_QuestHand ? (m_HandTo - rest).normalized : -toEye;
            Vector3 p = Vector3.Lerp(m_HandFrom, rest, fly) + tapDir * 0.035f * tap + Vector3.up * 0.01f * Mathf.Sin(m_TourClock * 2f);
            m_TourHand.transform.position = p;
            m_TourHand.transform.rotation = m_QuestHand ? Quaternion.LookRotation(m_HandTo - p, Vector3.up)   // the fingertip points at the target, from the side
                                                        : Quaternion.LookRotation(-toEye, Vector3.up) * Quaternion.Euler(0f, 180f, -20f);
            // The ripple where it taps.
            m_TourRipple.enabled = m_TourClock > 1f && m_TourClock < 3.2f;
            if (m_TourRipple.enabled)
            {
                float rr = 0.015f + 0.05f * Mathf.Repeat((m_TourClock - 1f) * 1.2f, 1f);
                Vector3 a = Vector3.Cross(toEye, Vector3.up).normalized, b = Vector3.Cross(toEye, a);
                for (int i = 0; i < 32; i++) { float t = Mathf.PI * 2f * i / 32; m_TourRipple.SetPosition(i, m_HandTo + (a * Mathf.Cos(t) + b * Mathf.Sin(t)) * rr); }
            }
            // The card: toward the hand but never closer than 0.55 m to the eyes, and below the line of sight (round 12, owner:
            // "if the controller is very close to the user, the panel also comes close ... it just obstructs everything").
            Vector3 look = cam != null ? cam.transform.forward : Vector3.forward;
            Vector3 dir = Vector3.Slerp(Vector3.ProjectOnPlane(look, Vector3.up).normalized, Vector3.ProjectOnPlane(p - eye, Vector3.up).normalized, 0.5f);
            if (dir.sqrMagnitude < 1e-4f) dir = Vector3.forward;
            var cp = eye + dir.normalized * Mathf.Clamp(Vector3.Distance(eye, p), 0.55f, 0.7f) - Vector3.up * 0.22f;
            m_TourCard.transform.position = Vector3.Lerp(m_TourCard.transform.position == Vector3.zero ? cp : m_TourCard.transform.position, cp, 1f - Mathf.Exp(-dt * 4f));
            m_TourCard.transform.rotation = Quaternion.LookRotation(m_TourCard.transform.position - eye, Vector3.up);
            if (m_TourClock > m_TourStepLen && !(m_Voice != null && m_Voice.isPlaying)) NextTourStep();
        }
    }
}
