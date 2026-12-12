using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// The CHOICE GRID on the thumbstick (rounds 16b-16d; owner: "look at Object Lab ... the robot atlas"; "show all of them in one";
    /// "when the panel is there the joystick shouldn't activate its menu"). As in Object Lab and Robot Atlas: no panel, small live 3D
    /// previews floating just above the thumbstick of the controller that changed something, the current one larger on a light plate
    /// and turning, its name underneath; it appears while the stick is pushed (or X / Y pressed) and fades 1.6 s after.
    ///   left stick, lens selected, menus hidden: one grid of STYLE, COLOUR, TISSUE and BODY (the skin), the row being stepped marked;
    ///   X: SHAPE alone, each shape as the lens's own outline (thick, white);
    ///   Y: LEARN - a sliding strip of EXPLORE and every HOW IT WORKS sequence; resting on one for 0.7 s plays it, EXPLORE ends it.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        const float PickerSecs = 1.6f, LearnSecs = 2.6f, CellPitch = 0.026f;
        public const int LearnRow = 5;
        const int PickerRowCount = 6;
        Transform m_Picker;
        readonly Transform[] m_PickerPlates = new Transform[PickerRowCount];
        readonly TextMeshPro[] m_RowLabels = new TextMeshPro[PickerRowCount];
        static readonly float[] RowY = new float[PickerRowCount];
        readonly Transform[][] m_PickerCells = new Transform[PickerRowCount][];
        readonly GameObject[] m_PickerRowsGo = new GameObject[PickerRowCount];
        TextMeshPro m_PickerLabel, m_StickHint;
        float m_PickerUntil, m_HintUntil;
        int m_PickerSide, m_PickerRow = 1, m_HintSide = 1;
        string m_HintText = "";
        public bool PickerShown => m_Picker != null && m_Picker.gameObject.activeSelf;
        public int PickerRow => m_PickerRow;
        public string StickHintText => m_StickHint != null && m_StickHint.gameObject.activeSelf ? m_HintText : "";

        static readonly string[] PickerRows = { "SHAPE", "STYLE", "COLOUR", "TISSUE", "BODY", "LEARN" };
        static readonly string[] SegmentShort = { "ANATOMY", "PARTS", "LEFT / RIGHT", "LAYERS" };
        static readonly string[] LensIcons = { "all-tissue", "bone", "muscle", "vessels", "nerves", "organs" };

        /// <summary>Show the grid on a controller's stick (0 left, 1 right) for one row (0 shape, 1 style, 2 colour, 3 tissue, 4 body, 5 learn).</summary>
        public void ShowPicker(int side, int row, float secs = PickerSecs)
        {
            m_PickerSide = side; m_PickerRow = row; m_PickerUntil = Time.unscaledTime + secs;
            m_HintUntil = 0f;   // one thing at a time on the stick
        }

        /// <summary>A short line over a controller's stick (0 left, 1 right) for a few seconds.</summary>
        public void StickHint(int side, string text, float secs = 1.6f)
        {
            if (PickerShown && side == m_PickerSide) return;
            m_HintText = text; m_HintUntil = Time.unscaledTime + secs; m_HintSide = side;
        }

        int PickerCount(int row) => row == 0 ? 6 : row == 1 ? StyleNames.Length : row == 2 ? SegmentNames.Length : row == 3 ? Lenses.Length : row == 4 ? SkinNames.Length : m_Scenarios.Count + 1;
        int PickerValue(int row) => row == 0 ? (int)LensShape : row == 1 ? Style : row == 2 ? Segment : row == 3 ? m_Lens : row == 4 ? Skin : m_LearnIdx;
        string PickerName(int row) => row == 0 ? ShapeName : row == 1 ? StyleNames[Style] : row == 2 ? SegmentShort[Segment] : row == 3 ? LensName : row == 4 ? SkinNames[Skin] : LearnName;

        // ---- LEARN (Y): a way into and out of HOW IT WORKS from the controller ----
        int m_LearnIdx; float m_LearnDwell = -1f; int m_LearnStickX; float m_LearnRepeat;
        public bool LearnOpen => PickerShown && m_PickerRow == LearnRow;
        string LearnName => m_LearnIdx == 0 ? "EXPLORE  <alpha=#99>(no sequence)" : m_Scenarios[m_LearnIdx - 1].Name
            + (m_StoryActive && m_StorySource == m_Scenarios[m_LearnIdx - 1] ? "  <alpha=#99>playing" : "  <alpha=#99>rest here to play");

        public void OpenLearn()
        {
            m_LearnIdx = m_StoryActive && m_StorySource != null ? m_Scenarios.IndexOf(m_StorySource) + 1 : 0;
            m_LearnDwell = -1f;
            ShowPicker(0, LearnRow, LearnSecs);
        }

        /// <summary>Left stick while the LEARN strip is open: flick to the next / previous; hold to run through it.</summary>
        void LearnStick(Vector2 stick, float dt)
        {
            int x = stick.x > 0.6f ? 1 : stick.x < -0.6f ? -1 : 0;
            if (stick.sqrMagnitude > 0.04f) ShowPicker(0, LearnRow, LearnSecs);
            if (x != m_LearnStickX) { if (x != 0) LearnStep(x); m_LearnStickX = x; m_LearnRepeat = 0.45f; return; }
            if (x == 0) return;
            m_LearnRepeat -= dt; if (m_LearnRepeat <= 0f) { LearnStep(x); m_LearnRepeat = 0.25f; }
        }

        public void LearnStep(int d)
        {
            int n = m_Scenarios.Count + 1;
            m_LearnIdx = ((m_LearnIdx + d) % n + n) % n; m_LearnDwell = 0.7f;
            StepFeedback(0); ShowPicker(0, LearnRow, LearnSecs);
        }

        /// <summary>Per frame: the strip's choice is applied once it has rested 0.7 s (so running past a sequence does not load it).</summary>
        void UpdateLearn(float dt)
        {
            if (m_LearnDwell < 0f) return;
            m_LearnDwell -= dt; if (m_LearnDwell > 0f) return;
            m_LearnDwell = -1f;
            if (m_LearnIdx == 0) { if (m_StoryActive) { StopStory(); Notify("EXPLORE: back to the lens", false); } }
            else if (!(m_StoryActive && m_StorySource == m_Scenarios[m_LearnIdx - 1])) StartStory(m_LearnIdx - 1);
            UiFeedback(true, StickAnchor(0).position, m_LeftCtl);
        }

        // ---- the shape outlines, thick and white (round 16d, owner: "too thin ... not white ... a dotted line ... one slab too big") ----
        readonly Mesh[] m_ThickWires = new Mesh[8];
        /// <summary>The lens outline of shape k as solid white bars (8 vertices each), scaled so every shape has the same size.</summary>
        Mesh ThickWire(int k)
        {
            int w = k == (int)Shape.Slice ? 5 + m_SliceAxis : k;
            if (m_ThickWires[w] != null) return m_ThickWires[w];
            var src = m_Wires[w]; var sv = src.vertices; var si = src.GetIndices(0);
            var b = src.bounds; float s = 0.92f / Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z)); Vector3 c = b.center;
            const float r = 0.045f;
            var v = new List<Vector3>(); var t = new List<int>();
            for (int i = 0; i + 1 < si.Length; i += 2)
            {
                Vector3 a = (sv[si[i]] - c) * s, e = (sv[si[i + 1]] - c) * s, d = (e - a).normalized;
                Vector3 u = Vector3.Cross(d, Mathf.Abs(d.y) > 0.9f ? Vector3.right : Vector3.up).normalized * r, q = Vector3.Cross(d, u).normalized * r;
                int o = v.Count;
                foreach (var p in new[] { a, e }) { v.Add(p + u + q); v.Add(p + u - q); v.Add(p - u - q); v.Add(p - u + q); }
                for (int f = 0; f < 4; f++) { int f1 = (f + 1) % 4; t.AddRange(new[] { o + f, o + 4 + f, o + f1, o + f1, o + 4 + f, o + 4 + f1 }); }
            }
            var m = new Mesh { name = "Thick lens wire " + w, indexFormat = v.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
            m.SetVertices(v); m.SetTriangles(t, 0); m.RecalculateBounds();
            return m_ThickWires[w] = m;
        }
        Mesh LensWireMesh(int k) => ThickWire(k);
        Material m_LensWireIconMat;
        Material LensWireIconMat => m_LensWireIconMat != null ? m_LensWireIconMat
            : (m_LensWireIconMat = new Material(Shader.Find("Sprites/Default")) { name = "Lens wire icon", color = Color.white });

        void BuildPicker()
        {
            BuildSwatchAssets();
            m_Picker = new GameObject("Choice grid").transform;
            // The stick's four rows stacked (STYLE, COLOUR, TISSUE, BODY); SHAPE and LEARN show on their own at the top.
            float yTop = 0f;
            for (int row = 1; row <= 4; row++) { int lines = (PickerCount(row) + 5) / 6; RowY[row] = yTop - (lines - 1) * CellPitch * 0.5f; yTop -= lines * CellPitch + 0.006f; }
            RowY[0] = RowY[LearnRow] = 0f;
            for (int row = 0; row < PickerRowCount; row++)
            {
                var rg = new GameObject("Row " + PickerRows[row]); rg.transform.SetParent(m_Picker, false); m_PickerRowsGo[row] = rg;
                rg.transform.localPosition = new Vector3(0f, RowY[row], 0f);
                var plateMat = new Material(Shader.Find("Sprites/Default")) { name = "Choice plate", color = new Color(1f, 1f, 1f, 0.5f) };
                var pq = GameObject.CreatePrimitive(PrimitiveType.Quad); Destroy(pq.GetComponent<Collider>());
                pq.name = "Choice plate"; pq.transform.SetParent(rg.transform, false); pq.transform.localScale = Vector3.one * 0.03f;
                var qr = pq.GetComponent<Renderer>(); qr.sharedMaterial = plateMat; qr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                m_PickerPlates[row] = pq.transform;
                var rl = HoloFactory.Label(rg.transform, PickerRows[row], new Vector3(-3.5f * CellPitch - 0.004f, 0f, 0f), 0.0052f, Color.white, TextAlignmentOptions.Right, new Vector2(0.05f, 0.012f));
                rl.rectTransform.pivot = new Vector2(1f, 0.5f); rl.textWrappingMode = TextWrappingModes.NoWrap; m_RowLabels[row] = rl;
                if (row == 0 || row == LearnRow) rl.gameObject.SetActive(false);
                int n = PickerCount(row), cols = Mathf.Min(n, 6), rows = (n + 5) / 6;
                m_PickerCells[row] = new Transform[n];
                for (int k = 0; k < n; k++)
                {
                    var cell = new GameObject("Cell " + k).transform; cell.SetParent(rg.transform, false);
                    cell.localPosition = row == LearnRow ? Vector3.zero : new Vector3((k % 6 - (cols - 1) * 0.5f) * CellPitch, ((rows - 1) * 0.5f - k / 6) * CellPitch, 0f);
                    var spin = new GameObject("Spin").transform; spin.SetParent(cell, false);
                    var go = new GameObject("Preview"); go.transform.SetParent(spin, false);
                    var mf = go.AddComponent<MeshFilter>(); var mr = go.AddComponent<MeshRenderer>(); mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    if (row == 1 || row == 2)
                    {
                        // The live style / colour bubble (its mesh spans the unit cube): centred on the cell.
                        mf.sharedMesh = m_SwatchMesh; mr.sharedMaterial = row == 1 ? m_StyleSwatch[k] : m_SegmentSwatch[k];
                        go.transform.localScale = Vector3.one * 0.019f; go.transform.localPosition = -Vector3.one * 0.0095f;
                    }
                    else if (row == 0)
                    {
                        // The lens's own outline, as thick white bars (round 16c / 16d).
                        mf.sharedMesh = ThickWire(k); mr.sharedMaterial = LensWireIconMat;
                        go.transform.localScale = Vector3.one * 0.018f;
                    }
                    else
                    {
                        string icon = row == 3 ? LensIcons[k] : row == 4 ? SkinIcons[k] : k == 0 ? "view-lens" : (string.IsNullOrEmpty(m_Scenarios[k - 1].Icon) ? "play" : m_Scenarios[k - 1].Icon);
                        mf.sharedMesh = AnatomyCubeIcons.Single(icon, 0.017f, AnatomyCubeMenu.PolyProvider, true);
                        mr.sharedMaterial = AnatomyCubeIcons.Material;
                    }
                    m_PickerCells[row][k] = cell;
                }
            }
            m_PickerLabel = HoloFactory.Label(m_Picker, "", Vector3.zero, 0.0072f, Color.white, TextAlignmentOptions.Center, new Vector2(0.22f, 0.016f));
            m_PickerLabel.textWrappingMode = TextWrappingModes.NoWrap; m_PickerLabel.richText = true;
            m_Picker.gameObject.SetActive(false);

            m_StickHint = HoloFactory.Label(null, "", Vector3.zero, 0.0062f, Color.white, TextAlignmentOptions.Center, new Vector2(0.2f, 0.04f));
            m_StickHint.name = "Stick hint"; m_StickHint.textWrappingMode = TextWrappingModes.Normal; m_StickHint.richText = true;
            m_StickHint.gameObject.SetActive(false);
        }

        Transform m_StickBoneL, m_StickBoneR;
        /// <summary>The thumbstick of a controller model (the grid sits on it, as in Robot Atlas and Object Lab), else the grip.</summary>
        Transform StickAnchor(int side)
        {
            ref Transform bone = ref side == 0 ? ref m_StickBoneL : ref m_StickBoneR;
            var model = m_Guide != null ? (side == 0 ? m_Guide.LeftModel : m_Guide.RightModel) : null;
            if ((bone == null || !bone.gameObject.activeInHierarchy) && model != null && model.gameObject.activeInHierarchy)
                bone = AnatomyControllerGuide.FindControl(model, side, 2);
            if (bone != null && bone.gameObject.activeInHierarchy) return bone;
            return side == 0 ? Hands.LeftAnchor : Hands.RightAnchor;
        }

        /// <summary>Round 16c (owner: "there's no sound and haptic feedback"): a click and a short tick in the hand for each step.</summary>
        void StepFeedback(int side)
        {
            var at = StickAnchor(side);
            UiFeedback(true, at != null ? at.position : m_Cube.position, side == 0 ? m_LeftCtl : m_RightCtl);
        }

        float m_LearnPhase;

        void UpdatePicker()
        {
            float dt = Time.unscaledDeltaTime;
            UpdateLearn(dt);
            if (!Ready || m_VideoMode) { HidePicker(); return; }
            var hands = Hands;
            var st = m_PickerSide == 0 ? hands.Left : hands.Right;
            bool show = Time.unscaledTime < m_PickerUntil && st.Tracked && st.Source == HandSource.Controller;
            var hs = m_HintSide == 0 ? hands.Left : hands.Right;
            bool hint = Time.unscaledTime < m_HintUntil && hs.Tracked && hs.Source == HandSource.Controller;
            if (!show && !hint) { HidePicker(); return; }
            if (m_Picker == null) BuildPicker();
            var cam = Camera.main; if (cam == null) return;
            Vector3 eye = cam.transform.position;
            if (m_Picker.gameObject.activeSelf != show) m_Picker.gameObject.SetActive(show);
            if (show)
            {
                int active = m_PickerRow; bool single = active == 0 || active == LearnRow;
                for (int r = 0; r < PickerRowCount; r++) { bool on = single ? r == active : r >= 1 && r <= 4; if (m_PickerRowsGo[r].activeSelf != on) m_PickerRowsGo[r].SetActive(on); }
                Place(m_Picker, StickAnchor(m_PickerSide), 0.05f + (single ? CellPitch * 0.5f : 0f), eye);
                if (!single) m_Picker.position += Vector3.up * (-RowY[4] + CellPitch * 0.5f);   // the grid's bottom row just over the stick
                if (active == LearnRow)
                {
                    // A sliding strip, as Robot Atlas: the choice in the middle, its neighbours smaller and fading out.
                    var cells = m_PickerCells[LearnRow]; int n = cells.Length;
                    float want = m_LearnIdx; if (Mathf.Abs(want - m_LearnPhase) > n * 0.5f) m_LearnPhase = want;
                    m_LearnPhase = Mathf.MoveTowards(m_LearnPhase, want, dt * 8f);
                    for (int k = 0; k < n; k++)
                    {
                        float rel = k - m_LearnPhase; var c = cells[k];
                        bool vis = Mathf.Abs(rel) < 3.5f; if (c.gameObject.activeSelf != vis) c.gameObject.SetActive(vis);
                        if (!vis) continue;
                        float center = 1f - Mathf.Clamp01(Mathf.Abs(rel));
                        c.localPosition = new Vector3(rel * 0.03f, 0f, Mathf.Abs(rel) * 0.004f);
                        c.localScale = Vector3.one * Mathf.Lerp(0.7f, 1.45f, center) * Mathf.Clamp01((3.5f - Mathf.Abs(rel)) * 1.5f);
                        c.GetChild(0).Rotate(0f, center * 50f * dt, 0f, Space.Self);
                    }
                    m_PickerPlates[LearnRow].localPosition = new Vector3(0f, 0f, 0.012f);
                }
                else
                {
                    if (active == 0) { var sm = m_PickerCells[0][(int)Shape.Slice].GetChild(0).GetChild(0).GetComponent<MeshFilter>(); var want = ThickWire((int)Shape.Slice); if (sm.sharedMesh != want) sm.sharedMesh = want; }
                    for (int row = single ? 0 : 1; row <= (single ? 0 : 4); row++)
                    {
                        int n = PickerCount(row), cur = PickerValue(row); bool live = row == active;
                        var cells = m_PickerCells[row];
                        for (int k = 0; k < n; k++)
                        {
                            var c = cells[k]; bool on = k == cur;
                            float want = on ? (live ? 1.45f : 1.1f) : (live ? 0.9f : 0.7f);
                            float sc = Mathf.Lerp(c.localScale.x, want, 1f - Mathf.Exp(-16f * dt)); c.localScale = Vector3.one * sc;
                            c.GetChild(0).Rotate(0f, (on && live ? 50f : 0f) * dt, 0f, Space.Self);
                            if (on) m_PickerPlates[row].localPosition = Vector3.Lerp(m_PickerPlates[row].localPosition, c.localPosition + new Vector3(0f, 0f, 0.012f), 1f - Mathf.Exp(-22f * dt));
                        }
                        m_PickerPlates[row].GetComponent<Renderer>().sharedMaterial.color = new Color(1f, 1f, 1f, live ? 0.5f : 0.16f);
                        var rl = m_RowLabels[row]; rl.color = new Color(1f, 1f, 1f, live ? 1f : 0.45f);
                        string rt = live ? "> " + PickerRows[row] : PickerRows[row];
                        if (rl.text != rt) rl.text = rt;
                    }
                }
                m_PickerLabel.transform.localPosition = new Vector3(0f, (single ? 0f : RowY[4]) - CellPitch * 0.5f - 0.011f, 0f);
                string text = $"<alpha=#99>{PickerRows[active]}<alpha=#FF>  {PickerName(active)}" + (active == 0 ? "" : active == LearnRow ? "" : "    <alpha=#77>< >  change   ^ v  row");
                if (m_PickerLabel.text != text) m_PickerLabel.text = text;
            }
            if (m_StickHint.gameObject.activeSelf != hint) m_StickHint.gameObject.SetActive(hint);
            if (hint)
            {
                if (m_StickHint.text != m_HintText) m_StickHint.text = m_HintText;
                Place(m_StickHint.transform, StickAnchor(m_HintSide), 0.045f, eye);
            }
        }

        void HidePicker()
        {
            if (m_Picker != null && m_Picker.gameObject.activeSelf) m_Picker.gameObject.SetActive(false);
            if (m_StickHint != null && m_StickHint.gameObject.activeSelf) m_StickHint.gameObject.SetActive(false);
        }

        /// <summary>Over the stick, a little beyond it, level and facing you (as Robot Atlas places its strip).</summary>
        static void Place(Transform t, Transform anchor, float up, Vector3 eye)
        {
            if (anchor == null) return;
            Vector3 facing = Vector3.ProjectOnPlane(anchor.position - eye, Vector3.up);
            if (facing.sqrMagnitude < 1e-4f) facing = Vector3.forward;
            facing.Normalize();
            t.SetPositionAndRotation(anchor.position + Vector3.up * up + facing * 0.025f, Quaternion.LookRotation(facing, Vector3.up));
        }

        /// <summary>What a stick does when it is not stepping the grid (the hint), left 0 / right 1.</summary>
        string StickWords(int side)
        {
            if (side == 0) return BoxSelected ? "< >  turn the body     ^ v  push / pull the box"
                                              : "< >  turn the body     ^ v  push / pull it" + (HandOpen || BigPanelShown ? "" : "\n<alpha=#AA>select the lens (trigger) to step its look here   Y: how it works");
            if (BoxSelected) return "< >  box size     ^ v  raise / lower the box";
            if (m_StoryActive) return "^ v  raise / lower the body";
            return "< >  lens size     ^ v  raise / lower the body";
        }
    }
}
