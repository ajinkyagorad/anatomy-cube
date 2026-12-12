using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// Anatomy Cube's panel: a floating sheet of the same transparent glass as the store app's
    /// dock. It does no input of its own: AnatomyCubeSection casts each controller's ray at it
    /// (a plane test against the button rectangles, no physics) and calls Click.
    ///
    /// Buttons come in kinds that look different, because in 0.2.2 "all the buttons look the
    /// same, I don't know where to focus" (owner, round 2):
    ///   Action  - rounded rectangle, bright edge: does something once
    ///   Toggle  - pill with a light on the left: on / off
    ///   Choice  - square-cornered segment of a row: pick one of several
    ///   Cycler  - wide centre with round arrow buttons: steps through a list
    ///   Tab     - flat, with a bar under the active one
    ///   Demo    - with a play mark: starts a phenomenon
    ///   Round   - a circle with an icon (the speaker / mute)
    /// </summary>
    public sealed class AnatomyCubeMenu : MonoBehaviour
    {
        /// <summary>
        /// Round 10 (owner, 1 Nov 2026: "make all menu panels a bit black white, translucent, transparent"): Anatomy Cube's
        /// own palette - neutral smoked glass, white rims and ink, no teal, no yellow. The store line keeps PanelGlass.
        /// </summary>
        public static class CubeGlass
        {
            public static readonly Color Fill = new Color(.05f, .05f, .05f), Tint = new Color(.015f, .015f, .015f), Edge = new Color(.88f, .88f, .88f);
            public const float BackdropAlpha = .42f;
            public static readonly Color RowOff = new Color(.20f, .20f, .20f), RowOn = new Color(.42f, .42f, .42f);
            public const float RowOffAlpha = .26f, RowOnAlpha = .70f, RowHoverAlpha = .80f;
            public static readonly Color ChipTint = new Color(.06f, .06f, .06f), ChipEdge = new Color(.92f, .92f, .92f);
            public static readonly Color Ink = Color.white, SubInk = new Color(.80f, .80f, .80f), Accent = new Color(1f, 1f, 1f, .92f);
        }

        public enum Kind { Action, Toggle, Choice, Cycler, Tab, Demo, Round, Handle, Slider, Sound }

        public sealed class Button
        {
            public string Text;
            public Kind Kind;
            public Func<string> Live;
            public Func<bool> On;
            public Action Click;
            public bool Drag;            // the handle: point and hold to move the panel
            public Rect Rect;            // panel-local metres
            public HoloPanel Chip;
            public TextMeshPro Label;
            public Renderer Led, Bar, Icon;
            public int Page = -1;        // -1: on every page
            // Slider (the timeline): value 0..1, Set from a pointed fraction, tick marks (steps).
            public Func<float> Value; public Action<float> Set; public Func<List<float>> Marks;
            public Renderer Fill, Knob; public readonly List<Renderer> MarkQuads = new List<Renderer>(); public readonly List<float> LastMarks = new List<float>();
            // Sound: the speaker icon with waves (on) or slashed (muted).
            public GameObject IconOn, IconOff;
            public Color? Tint;          // a category tint for the chip (conditions)
            public string Tip;           // what it does: shown along the ray after a 2 s hover (round 4)
            public Transform Spin;       // a lens-shape icon: a whole solid that turns while selected
            public bool Swap;            // IconOn while on, IconOff while off (play / pause)
            public bool Wrap;            // a turntable: no fill, the knob wraps, dragging past an end keeps going
            // Round 12 (owner: "the button should be ghostly when it is not active"): this button's vertices in its page's
            // baked icon mesh, and whether it is drawn ghosted now (-1: not yet decided).
            public int IconPage = int.MinValue, IconStart, IconCount, Ghost = -1;
            public bool NoGhost;         // opens a sheet (ROOM, MORE ...): not a switch, never ghosted
            public bool Hidden;          // not there now (an unused control slot): drawn off and never hit
        }

        /// <summary>A switch that is off: its label and icon fade back; actions (no on/off) never do.</summary>
        public const float GhostInk = 0.40f;
        static bool Ghostable(Button b) => b.On != null && !b.NoGhost && b.Kind != Kind.Round && b.Kind != Kind.Sound && b.Kind != Kind.Handle && b.Kind != Kind.Slider;
        readonly Dictionary<int, List<Color>> m_IconColors = new Dictionary<int, List<Color>>();
        readonly HashSet<int> m_IconDirty = new HashSet<int>();

        /// <summary>The lens polytopes (planes, vertices) for the shape icons.</summary>
        public static Func<int, (Vector4[], Vector3[])> PolyProvider;
        // Icons are collected per page and baked into ONE mesh per page (AnatomyCubeIcons).
        readonly Dictionary<int, (List<Vector3> v, List<Color> c, List<int> i)> m_IconParts = new Dictionary<int, (List<Vector3>, List<Color>, List<int>)>();
        readonly Dictionary<int, GameObject> m_IconMeshes = new Dictionary<int, GameObject>();

        public void Icon(string name, Vector3 pos, float size)
        {
            if (!m_IconParts.TryGetValue(AddPage, out var parts)) m_IconParts[AddPage] = parts = (new List<Vector3>(), new List<Color>(), new List<int>());
            AnatomyCubeIcons.Append(name, pos, size, parts.v, parts.c, parts.i, PolyProvider);
        }

        /// <summary>A button's own icon at a place of its choosing (e.g. over its label, on a tall chip): baked with the page's icons
        /// and ghosted with the button, like an icon given to Add.</summary>
        public void ButtonIcon(Button b, string name, Vector3 pos, float size)
        {
            int before = m_IconParts.TryGetValue(AddPage, out var pp) ? pp.v.Count : 0;
            Icon(name, pos, size);
            b.IconPage = AddPage; b.IconStart = before; b.IconCount = m_IconParts[AddPage].v.Count - before; b.Ghost = -1;
        }

        /// <summary>Bake the icons collected so far for a page into one mesh (call again to rebuild it).</summary>
        public void BakeIcons(int page)
        {
            if (!m_IconParts.TryGetValue(page, out var parts) || parts.v.Count == 0) return;
            if (m_IconMeshes.TryGetValue(page, out var old)) { m_Paged.RemoveAll(x => x.go == old); Destroy(old); }
            var go = new GameObject("Icons page " + page);
            go.transform.SetParent(transform, false);
            var m = new Mesh { name = "Panel icons " + page, indexFormat = parts.v.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
            m.SetVertices(parts.v); m.SetColors(parts.c); m.SetTriangles(parts.i, 0); m.RecalculateBounds(); m.UploadMeshData(false);   // colours rewritten when a switch ghosts
            m_IconColors[page] = new List<Color>(parts.c);
            foreach (var b in m_Buttons) if (b.IconPage == page) b.Ghost = -1;
            go.AddComponent<MeshFilter>().sharedMesh = m;
            var r = go.AddComponent<MeshRenderer>(); r.sharedMaterial = AnatomyCubeIcons.Material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false;
            m_IconMeshes[page] = go;
            if (page >= 0) m_Paged.Add((go, page));
            go.SetActive(page < 0 || page == CurrentPage);
            IconTriangles += parts.i.Count / 3;
        }
        public int IconTriangles { get; private set; }

        public float Width = 0.34f, Height = 0.62f;
        readonly List<Button> m_Buttons = new List<Button>();
        // Pages (tabs): everything created while AddPage is p belongs to page p; -1 = always.
        public int AddPage = -1;
        public int CurrentPage { get; private set; }
        readonly List<(GameObject go, int page)> m_Paged = new List<(GameObject, int)>();
        void Tag(GameObject go) { if (AddPage >= 0) m_Paged.Add((go, AddPage)); }

        public void SetPage(int page)
        {
            CurrentPage = page;
            foreach (var (go, p) in m_Paged) if (go != null) go.SetActive(p == page);
            // 0.2.63: a page may have its own width (the main panel's frame is as wide as the hand menu it carries; ABOUT keeps the
            // panel's full width). The glass is rebuilt at that width; rays and touch read Width.
            float w = PageWidth.TryGetValue(page, out float pw) ? pw : (m_BaseWidth > 0f ? m_BaseWidth : Width);
            if (Mathf.Abs(w - Width) > 1e-5f) { if (m_BaseWidth <= 0f) m_BaseWidth = Width; Width = w; RebuildGlass(); }
            FitGlass(PageHeight.TryGetValue(page, out float h) ? h : Height);
        }

        TextMeshPro m_Status;
        Button m_Hover;
        public Func<string> Status;
        static Material s_Flat;

        public static AnatomyCubeMenu Create(float width, float height)
        {
            var go = new GameObject("Cube panel");
            var m = go.AddComponent<AnatomyCubeMenu>();
            m.Width = width; m.Height = height;
            m.FitGlass(height);
            s_All.Add(m);
            return m;
        }

        // Round 8 (the minimal face): the glass fits each page, top-anchored, so a short page is a short panel.
        // Rays only stop on the glass that is there (GlassHeight), never on an invisible remainder.
        public readonly Dictionary<int, float> PageHeight = new Dictionary<int, float>();
        /// <summary>0.2.63: pages narrower than the panel's own Width (top-anchored, centred); others use the width it was made with.</summary>
        public readonly Dictionary<int, float> PageWidth = new Dictionary<int, float>();
        float m_BaseWidth;
        public float GlassHeight { get; private set; }
        GameObject m_Glass;

        /// <summary>No backdrop at all (the watch: its face is the button, not a square of glass).</summary>
        /// <summary>Round 11: in a bright VR room (terrace, studio, gallery) the smoked glass is denser, so white text stays readable.</summary>
        public static float BackdropAlpha = CubeGlass.BackdropAlpha;
        public void RefreshBackdrop() { if (m_Glass != null) { var r = m_Glass.GetComponent<HoloPanel>(); if (r != null) r.GlassMaterial.SetFloat(HoloTheme.FillAlphaId, BackdropAlpha); } }

        public void HideGlass() { if (m_Glass != null) m_Glass.SetActive(false); m_NoGlass = true; }

        // ---- panel styles (round 15, owner: "allow the user to have multiple colours ... including opaque ... keep the current
        // style ... without the edges, only the buttons visible in space") ----
        public sealed class PanelTheme
        {
            public string Name; public bool Glass = true;
            public Color Fill, Tint, Edge, RowOff, RowOn;
            public float Backdrop, BackdropEdge, ChipEdge = 1f, ChipFill = 1f;
        }
        public static readonly PanelTheme[] Themes =
        {
            new PanelTheme { Name = "GLASS", Fill = CubeGlass.Fill, Tint = CubeGlass.Tint, Edge = CubeGlass.Edge, RowOff = CubeGlass.RowOff, RowOn = CubeGlass.RowOn, Backdrop = CubeGlass.BackdropAlpha, BackdropEdge = .7f },
            new PanelTheme { Name = "AIR", Glass = false, Fill = CubeGlass.Fill, Tint = CubeGlass.Tint, Edge = CubeGlass.Edge, RowOff = new Color(.16f, .16f, .16f), RowOn = new Color(.45f, .45f, .45f), ChipEdge = .12f, ChipFill = 1.2f },
            new PanelTheme { Name = "OPAQUE", Fill = new Color(.07f, .07f, .08f), Tint = new Color(.02f, .02f, .025f), Edge = new Color(.6f, .6f, .62f), RowOff = new Color(.18f, .18f, .19f), RowOn = new Color(.40f, .40f, .42f), Backdrop = .94f, BackdropEdge = .35f, ChipEdge = .6f },
            new PanelTheme { Name = "BONE", Fill = new Color(.22f, .19f, .15f), Tint = new Color(.05f, .04f, .03f), Edge = new Color(.95f, .9f, .8f), RowOff = new Color(.30f, .26f, .20f), RowOn = new Color(.62f, .55f, .42f), Backdrop = .55f, BackdropEdge = .7f },
            new PanelTheme { Name = "VESSEL", Fill = new Color(.16f, .04f, .05f), Tint = new Color(.04f, .01f, .02f), Edge = new Color(.95f, .55f, .55f), RowOff = new Color(.30f, .08f, .10f), RowOn = new Color(.62f, .16f, .20f), Backdrop = .5f, BackdropEdge = .7f },
        };
        public static int ThemeIndex { get; private set; }
        public static PanelTheme Theme => Themes[ThemeIndex];
        static readonly List<AnatomyCubeMenu> s_All = new List<AnatomyCubeMenu>();

        /// <summary>Every panel restyled at once (the glass rebuilt, the buttons recoloured on their next refresh).</summary>
        public static void SetTheme(int k)
        {
            ThemeIndex = ((k % Themes.Length) + Themes.Length) % Themes.Length;
            s_All.RemoveAll(m => m == null);
            foreach (var m in s_All) m.RebuildGlass();
        }

        void RebuildGlass()
        {
            float h = GlassHeight > 0f ? GlassHeight : Height;
            if (m_Glass != null) Destroy(m_Glass);
            m_Glass = null; GlassHeight = -1f;
            FitGlass(h);
        }
        bool m_NoGlass;

        public void FitGlass(float h)
        {
            h = Mathf.Clamp(h, 0.05f, Height);
            if (m_Glass != null && Mathf.Abs(h - GlassHeight) < 1e-4f) return;
            if (m_Glass != null) Destroy(m_Glass);
            GlassHeight = h;
            var th = Theme;
            var bg = HoloFactory.Panel(transform, "Cube panel glass", new Vector3(0f, (Height - h) / 2f, 0f), new Vector2(Width, h),
                new HoloPalette(th.Fill, th.Tint, th.Edge, Color.white));
            bg.GlassMaterial.SetFloat(HoloTheme.FillAlphaId, th.Glass ? th.Backdrop : 0f);
            bg.GlassMaterial.SetFloat(HoloTheme.EdgeIntensityId, th.Glass ? th.BackdropEdge : 0f);
            bg.GlassMaterial.SetFloat("_ScanIntensity", 0f); bg.GlassMaterial.SetFloat("_Grain", 0f);
            bg.GlassMaterial.SetFloat("_SheenIntensity", .035f); bg.GlassMaterial.SetFloat("_SheenSpeed", 0f);
            // Drawn before every chip, label and icon on it (round 8): left to the distance sort, the big backdrop's centre
            // is nearer the eye than the panel's far edge, so it drew OVER the far buttons and dimmed their text.
            bg.GlassMaterial.renderQueue = 2990;
            m_Glass = bg.gameObject;
            if (m_NoGlass || !th.Glass) m_Glass.SetActive(false);   // AIR: no backdrop at all (rays still stop on the panel's area)
        }

        /// <summary>A flat, unlit quad (LEDs, bars, the meter, icons).</summary>
        public Renderer Quad(string name, Vector3 pos, Vector2 size, Color c, Transform parent = null)
        {
            if (s_Flat == null) s_Flat = new Material(Shader.Find("Sprites/Default")) { name = "Cube panel flat" };
            var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            q.name = name; Destroy(q.GetComponent<Collider>());
            q.transform.SetParent(parent != null ? parent : transform, false);
            q.transform.localPosition = pos; q.transform.localScale = new Vector3(size.x, size.y, 1f);
            var r = q.GetComponent<Renderer>();
            r.sharedMaterial = s_Flat; r.material.color = c;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (parent == null) Tag(q);
            return r;
        }

        public Button Add(string text, float x, float y, float w, Action click, Func<bool> on = null, Func<string> live = null,
                          float h = 0.032f, Kind kind = Kind.Action, string icon = null)
        {
            var b = new Button { Text = text, Click = click, On = on, Live = live, Kind = kind, Rect = new Rect(x - w / 2, y - h / 2, w, h) };
            float radius = kind == Kind.Toggle || kind == Kind.Round || kind == Kind.Handle ? 1f
                         : kind == Kind.Choice || kind == Kind.Tab ? 0.06f : 0.3f;
            b.Chip = HoloFactory.Panel(transform, "Button " + text, new Vector3(x, y, -0.003f), new Vector2(w, h),
                new HoloPalette(CubeGlass.RowOff, CubeGlass.ChipTint, CubeGlass.ChipEdge, Color.white), radius, CubeGlass.RowOffAlpha);
            var mat = b.Chip.GlassMaterial;
            mat.SetFloat("_ScanIntensity", 0f); mat.SetFloat("_Grain", 0f); mat.SetFloat("_SheenIntensity", 0f);
            Tag(b.Chip.gameObject);
            float textX = x, textW = w - 0.006f;
            if (icon != null)
            {
                // The icon sits at the left of the button, the text beside it (both always shown).
                float isz = Mathf.Min(h * 0.78f, 0.024f);
                float led = kind == Kind.Toggle ? 0.013f : 0f;   // a toggle's light sits left of the icon
                var at = new Vector3(x - w / 2 + isz * 0.5f + 0.004f + led, y, -0.009f);
                if (AnatomyCubeIcons.IsSolid(icon))
                {
                    // Round 4 (owner: "the box is not a cube ... it looks like 2.5D, not really 3D"):
                    // the lens shapes are whole solids in front of the glass, at full depth, turning
                    // about their own middle while selected. Their own small mesh, so they can turn.
                    var go = IconObject(icon, new Vector3(at.x, at.y, -0.0045f), isz, true);
                    b.Spin = go.transform;
                }
                else
                {
                    int before = m_IconParts.TryGetValue(AddPage, out var pp) ? pp.v.Count : 0;
                    Icon(icon, at, isz);
                    b.IconPage = AddPage; b.IconStart = before; b.IconCount = m_IconParts[AddPage].v.Count - before;
                }
                textX += isz * 0.5f + 0.002f + led * 0.5f; textW -= isz + 0.004f + led;
            }
            if (kind == Kind.Toggle && icon == null)
            {
                b.Led = Quad("Led " + text, new Vector3(x - w / 2 + 0.011f, y, -0.0065f), new Vector2(0.007f, 0.007f), Color.gray);
                textX += 0.006f; textW -= 0.014f;
            }
            else if (kind == Kind.Toggle)
            {
                b.Led = Quad("Led " + text, new Vector3(x - w / 2 + 0.008f, y, -0.0065f), new Vector2(0.007f, 0.007f), Color.gray);
            }
            if (kind == Kind.Tab) b.Bar = Quad("Tab bar " + text, new Vector3(x, y - h / 2 + 0.0025f, -0.0065f), new Vector2(w * 0.7f, 0.0025f), Color.clear);
            if (kind == Kind.Demo && icon == null) text = "> " + text;
            if (kind != Kind.Round || text.Length <= 2)   // the speaker draws an icon instead of text
            {
                b.Label = HoloFactory.Label(transform, text, new Vector3(textX, y, -0.006f), kind == Kind.Handle ? 0.0095f : 0.0105f, CubeGlass.Ink,
                    TextAlignmentOptions.Center, new Vector2(textW, h));
                b.Label.enableAutoSizing = true; b.Label.fontSizeMin = 4f; b.Label.fontSizeMax = kind == Kind.Handle ? 9.5f : 10.5f;
                b.Label.textWrappingMode = TextWrappingModes.NoWrap; b.Label.overflowMode = TextOverflowModes.Truncate;
                Tag(b.Label.gameObject);
            }
            b.Page = AddPage;
            m_Buttons.Add(b);
            return b;
        }

        /// <summary>The timeline: a bar you point at or drag, with a tick at each narrated step.</summary>
        public Button Slider(float x, float y, float w, float h, Func<float> value, Action<float> set, Func<List<float>> marks)
        {
            var b = new Button { Text = "timeline", Kind = Kind.Slider, Rect = new Rect(x - w / 2, y - h, w, h * 2f), Value = value, Set = set, Marks = marks, Page = AddPage };
            Quad("Timeline back", new Vector3(x, y, -0.004f), new Vector2(w, h * 0.45f), new Color(1f, 1f, 1f, 0.18f));
            b.Fill = Quad("Timeline fill", new Vector3(x, y, -0.005f), new Vector2(w, h * 0.45f), CubeGlass.Accent);
            b.Knob = Quad("Timeline knob", new Vector3(x, y, -0.006f), new Vector2(h * 0.55f, h * 1.1f), Color.white);
            m_Buttons.Add(b);
            return b;
        }

        /// <summary>
        /// Sound on / off: a standard speaker (cone and waves when on; slashed, no waves when muted),
        /// with the words SOUND ON / SOUND OFF, green or red.
        /// </summary>
        public Button Sound(float x, float y, float w, float h, Action click, Func<bool> muted)
        {
            var b = Add("SOUND", x, y, w, click, muted, () => muted() ? "SOUND OFF" : "SOUND ON", h, Kind.Sound);
            float isz = h * 0.8f;
            Vector3 at = new Vector3(x - w / 2 + isz * 0.55f + 0.003f, y, -0.009f);
            b.IconOn = IconObject("speaker", at, isz); b.IconOff = IconObject("speaker-muted", at, isz);
            if (b.Label != null) { b.Label.transform.localPosition += new Vector3(isz * 0.5f, 0f, 0f); b.Label.rectTransform.sizeDelta -= new Vector2(isz * 100f, 0f); }
            return b;
        }

        /// <summary>A round button whose icon follows its state: e.g. PLAY while stopped or paused, PAUSE while playing.</summary>
        public Button SwapButton(float x, float y, float d, Action click, Func<bool> on, string offIcon, string onIcon)
        {
            var b = Add("", x, y, d, click, on, null, d, Kind.Round);
            var at = new Vector3(x, y, -0.009f);
            b.IconOff = IconObject(offIcon, at, d * 0.78f); b.IconOn = IconObject(onIcon, at, d * 0.78f);
            b.Swap = true;
            return b;
        }

        GameObject IconObject(string name, Vector3 at, float size, bool centred = false)
        {
            var go = new GameObject("Icon " + name);
            go.transform.SetParent(transform, false); go.transform.localPosition = at;
            go.AddComponent<MeshFilter>().sharedMesh = AnatomyCubeIcons.Single(name, size, PolyProvider, centred, out float radius);
            if (centred) go.transform.localPosition = at - Vector3.forward * radius;
            var r = go.AddComponent<MeshRenderer>(); r.sharedMaterial = AnatomyCubeIcons.Material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Tag(go);
            return go;
        }

        /// <summary>A live style preview on a button: a small mesh drawn with that style's real material.</summary>
        public void Swatch(Button b, Mesh mesh, Material mat, float size)
        {
            var go = new GameObject("Swatch " + b.Text);
            go.transform.SetParent(transform, false);
            go.transform.localScale = Vector3.one * size;
            go.transform.localPosition = new Vector3(b.Rect.xMin + 0.003f, b.Rect.center.y - size * 0.5f, -0.012f - size);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>(); r.sharedMaterial = mat; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Tag(go);
            // The label starts clear of the swatch (round 4: STRUCTURE and LEFT/RIGHT ran under it).
            const float gap = 0.004f;
            if (b.Label != null) { b.Label.transform.localPosition += new Vector3((size + gap) * 0.5f, 0f, 0f); b.Label.rectTransform.sizeDelta -= new Vector2((size + gap) * 100f, 0f); }
        }

        /// <summary>The pointed fraction along a slider (for dragging the timeline).</summary>
        public float SliderFraction(Ray ray, Button b)
        {
            var plane = new Plane(transform.forward, transform.position);
            if (!plane.Raycast(ray, out float d)) return b.Value != null ? b.Value() : 0f;
            Vector3 local = transform.InverseTransformPoint(ray.GetPoint(d));
            float f = (local.x - b.Rect.xMin) / Mathf.Max(b.Rect.width, 1e-4f);
            return b.Wrap ? f : Mathf.Clamp01(f);
        }

        /// <summary>A round button with a speaker icon; a red slash shows when muted.</summary>
        public Button Speaker(float x, float y, float d, Action click, Func<bool> muted)
        {
            var b = Add("MUTE", x, y, d, click, muted, null, d, Kind.Round);
            var icon = new GameObject("Speaker icon"); icon.transform.SetParent(transform, false);
            icon.transform.localPosition = new Vector3(x, y, -0.0065f);
            Tag(icon);
            Quad("Speaker body", new Vector3(-0.004f, 0f, 0f), new Vector2(0.004f, 0.006f), Color.white, icon.transform);
            // The cone: a quad turned 45 degrees reads as a horn once the body covers its back half.
            var cone = Quad("Speaker cone", new Vector3(-0.0012f, 0f, 0.0001f), new Vector2(0.0072f, 0.0072f), Color.white, icon.transform);
            cone.transform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            for (int k = 0; k < 2; k++)
                Quad("Speaker wave", new Vector3(0.0048f + k * 0.0032f, 0f, 0f), new Vector2(0.0012f, 0.006f + k * 0.004f), Color.white, icon.transform);
            var slash = Quad("Mute slash", new Vector3(0f, 0f, -0.0003f), new Vector2(0.0018f, d * 0.8f), new Color(1f, .35f, .3f), icon.transform);
            slash.transform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            b.Icon = slash;
            return b;
        }

        public TextMeshPro Heading(string text, float y, float x = 0f, float w = 0f, TextAlignmentOptions align = TextAlignmentOptions.Center)
        {
            var l = HoloFactory.Label(transform, text, new Vector3(x, y, -0.006f), 0.0085f, CubeGlass.SubInk,
                align, new Vector2(w > 0f ? w : Width - 0.02f, 0.02f));
            l.textWrappingMode = TextWrappingModes.NoWrap; l.overflowMode = TextOverflowModes.Truncate;
            l.enableAutoSizing = true; l.fontSizeMin = 4f; l.fontSizeMax = 8.5f;
            Tag(l.gameObject);
            return l;
        }

        /// <summary>A live text line (the mode indicator, the active part): re-read every frame.</summary>
        public TextMeshPro LiveLine(Func<string> text, float y, float size = 0.0095f, float h = 0.03f, Color? color = null)
        {
            var l = HoloFactory.Label(transform, "", new Vector3(0f, y, -0.006f), size, color ?? CubeGlass.Ink,
                TextAlignmentOptions.Center, new Vector2(Width - 0.02f, h));
            l.enableAutoSizing = true; l.fontSizeMin = 4f; l.fontSizeMax = size * 1000f; l.richText = true;
            l.overflowMode = TextOverflowModes.Truncate;
            Tag(l.gameObject);
            m_Live.Add((l, text));
            return l;
        }
        readonly List<(TextMeshPro label, Func<string> text)> m_Live = new List<(TextMeshPro, Func<string>)>();

        /// <summary>A small live label at a place of its own (the speed over its slider).</summary>
        public TextMeshPro LiveLabel(Func<string> text, float x, float y, float w, float size = 0.0068f, Color? color = null)
        {
            var l = HoloFactory.Label(transform, "", new Vector3(x, y, -0.006f), size, color ?? CubeGlass.SubInk,
                TextAlignmentOptions.Center, new Vector2(w, size * 2.2f));
            l.enableAutoSizing = true; l.fontSizeMin = 4f; l.fontSizeMax = size * 1000f; l.richText = true;
            l.textWrappingMode = TextWrappingModes.NoWrap; l.overflowMode = TextOverflowModes.Truncate;
            Tag(l.gameObject);
            m_Live.Add((l, text));
            return l;
        }

        public void StatusLine(float y)
        {
            m_Status = HoloFactory.Label(transform, "", new Vector3(0f, y, -0.006f), 0.0085f, CubeGlass.SubInk,
                TextAlignmentOptions.Center, new Vector2(Width - 0.02f, 0.026f));
            m_Status.enableAutoSizing = true; m_Status.fontSizeMin = 4f; m_Status.fontSizeMax = 8.5f;
            m_Status.overflowMode = TextOverflowModes.Truncate; m_Status.richText = true;
        }

        public void HelpLine(string text, float y, float h = 0.05f)
        {
            var help = HoloFactory.Label(transform, text, new Vector3(0f, y, -0.006f), 0.0075f, CubeGlass.SubInk,
                TextAlignmentOptions.Center, new Vector2(Width - 0.02f, h));
            help.enableAutoSizing = true; help.fontSizeMin = 4f; help.fontSizeMax = 7.5f;
            help.overflowMode = TextOverflowModes.Truncate;
            Tag(help.gameObject);
        }

        // ---- the performance budget meter --------------------------------------------------

        Renderer m_MeterFill;
        TextMeshPro m_MeterText;
        float m_MeterW, m_MeterY;
        public Func<(float used, string text, bool limited)> Meter;

        /// <summary>A bar: green below 70 % of the triangle budget, yellow to 95 %, red above or when the lens is being held smaller than asked.</summary>
        public void MeterBar(float y)
        {
            m_MeterW = Width - 0.03f; m_MeterY = y;
            Quad("Meter back", new Vector3(0f, y, -0.004f), new Vector2(m_MeterW, 0.009f), new Color(1f, 1f, 1f, 0.12f));
            m_MeterFill = Quad("Meter fill", new Vector3(0f, y, -0.005f), new Vector2(m_MeterW, 0.009f), Color.green);
            Quad("Meter 70%", new Vector3(-m_MeterW / 2 + m_MeterW * 0.7f, y, -0.0055f), new Vector2(0.0012f, 0.013f), new Color(1f, 1f, 1f, .5f));
            Quad("Meter 95%", new Vector3(-m_MeterW / 2 + m_MeterW * 0.95f, y, -0.0055f), new Vector2(0.0012f, 0.013f), new Color(1f, 1f, 1f, .5f));
            m_MeterText = HoloFactory.Label(transform, "", new Vector3(0f, y - 0.013f, -0.006f), 0.0075f, Color.white,
                TextAlignmentOptions.Center, new Vector2(Width - 0.02f, 0.014f));
            m_MeterText.enableAutoSizing = true; m_MeterText.fontSizeMin = 4f; m_MeterText.fontSizeMax = 7.5f; m_MeterText.richText = true;
            m_MeterText.overflowMode = TextOverflowModes.Truncate;
        }

        public static Color Zone(float used, bool limited) =>
            limited || used >= 0.95f ? new Color(1f, .3f, .25f) : used >= 0.7f ? new Color(1f, .82f, .25f) : new Color(.3f, .95f, .45f);

        // ---- raycast and refresh ------------------------------------------------------------

        /// <summary>Ray against the panel plane, then the button rectangles.</summary>
        public bool Raycast(Ray ray, out Button hit, out float distance, out bool onPanel)
        {
            hit = null; distance = 0f; onPanel = false;
            if (!isActiveAndEnabled) return false;
            var plane = new Plane(transform.forward, transform.position);
            if (!plane.Raycast(ray, out distance) || distance < 0f) return false;
            Vector3 local = transform.InverseTransformPoint(ray.GetPoint(distance));
            if (Mathf.Abs(local.x) > Width / 2 || local.y > Height / 2 || local.y < Height / 2 - GlassHeight) return false;
            onPanel = true;
            foreach (var b in m_Buttons)
                if (!b.Hidden && (b.Page < 0 || b.Page == CurrentPage) && b.Rect.Contains(new Vector2(local.x, local.y))) { hit = b; break; }
            return true;
        }

        /// <summary>
        /// Round 15 (owner: "have the panel buttons touchable by the hand ... I press on the buttons, nothing happens"): where a
        /// fingertip is relative to this panel - its distance IN FRONT of the glass (the side facing the viewer, metres, negative
        /// behind) and the button under it, if any.
        /// </summary>
        public Button TouchProbe(Vector3 tipWorld, Vector3 eye, out float front, out Vector2 local)
        {
            front = float.MaxValue; local = default;
            if (!isActiveAndEnabled) return null;
            Vector3 toward = (eye - transform.position); float side = Vector3.Dot(toward, transform.forward) < 0f ? -1f : 1f;
            front = side * Vector3.Dot(tipWorld - transform.position, transform.forward);
            Vector3 l = transform.InverseTransformPoint(tipWorld); local = new Vector2(l.x, l.y);
            if (Mathf.Abs(l.x) > Width / 2 || l.y > Height / 2 || l.y < Height / 2 - GlassHeight) { front = float.MaxValue; return null; }
            Button best = null; float bestD = 0.003f;   // inside a button, or within 3 mm of its edge (the nearest)
            foreach (var b in m_Buttons)
            {
                if (b.Hidden || !(b.Page < 0 || b.Page == CurrentPage)) continue;
                if (b.Rect.Contains(local)) return b;
                float dx = Mathf.Max(b.Rect.xMin - local.x, 0f, local.x - b.Rect.xMax), dy = Mathf.Max(b.Rect.yMin - local.y, 0f, local.y - b.Rect.yMax);
                float d = Mathf.Sqrt(dx * dx + dy * dy); if (d < bestD) { bestD = d; best = b; }
            }
            return best;
        }

        public void SetHover(Button b) => m_Hover = b;

        /// <summary>A dark framed box (the ASK AI question field).</summary>
        public void Box(float x, float y, float w, float h, Color edge)
        {
            Quad("Box fill", new Vector3(x, y, -0.0035f), new Vector2(w, h), new Color(0.02f, 0.03f, 0.05f, 0.85f));
            Quad("Box top", new Vector3(x, y + h / 2, -0.0036f), new Vector2(w, 0.0012f), edge);
            Quad("Box bottom", new Vector3(x, y - h / 2, -0.0036f), new Vector2(w, 0.0012f), edge);
            Quad("Box left", new Vector3(x - w / 2, y, -0.0036f), new Vector2(0.0012f, h), edge);
            Quad("Box right", new Vector3(x + w / 2, y, -0.0036f), new Vector2(0.0012f, h), edge);
        }

        /// <summary>The buttons, for tooltips and tests.</summary>
        public IReadOnlyList<Button> Buttons => m_Buttons;

        /// <summary>Stopwatch ticks every panel spent in LateUpdate since the section last read it (MEASURE).</summary>
        public static long LateTicks;

        void LateUpdate()
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try { Refresh(); } finally { LateTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0; }
        }

        void Refresh()
        {
            foreach (var b in m_Buttons)
            {
                if (b.Page >= 0 && b.Page != CurrentPage) continue;
                bool on = b.On != null && b.On();
                if (b.Chip == null)
                {
                    if (b.Kind == Kind.Slider && b.Value != null)
                    {
                        float v = b.Wrap ? Mathf.Repeat(b.Value(), 1f) : Mathf.Clamp01(b.Value());
                        float w = b.Rect.width, x0 = b.Rect.xMin, y0 = b.Rect.center.y;
                        b.Fill.transform.localScale = new Vector3(b.Wrap ? 0f : Mathf.Max(0.0005f, w * v), b.Fill.transform.localScale.y, 1f);
                        b.Fill.transform.localPosition = new Vector3(x0 + w * v / 2, y0, -0.005f);
                        b.Knob.transform.localPosition = new Vector3(x0 + w * v, y0, -0.006f);
                        var marks = b.Marks != null ? b.Marks() : null;
                        int n = marks?.Count ?? 0;
                        // Two lessons may have the same number of cues and different timings.
                        bool changed = n != b.LastMarks.Count;
                        for (int k = 0; !changed && k < n; k++) changed = b.LastMarks[k] != marks[k];
                        if (changed)
                        {
                            b.LastMarks.Clear();
                            if (n > 0) b.LastMarks.AddRange(marks);
                            int saved = AddPage; AddPage = b.Page;
                            while (b.MarkQuads.Count < n) b.MarkQuads.Add(Quad("Timeline step", Vector3.zero, new Vector2(0.0012f, b.Rect.height * 0.5f), new Color(1f, 1f, 1f, .55f)));
                            AddPage = saved;
                            for (int k = 0; k < b.MarkQuads.Count; k++)
                            {
                                bool show = k < n; b.MarkQuads[k].transform.localScale = show ? new Vector3(0.0012f, b.Rect.height * 0.5f, 1f) : Vector3.zero;
                                if (show) b.MarkQuads[k].transform.localPosition = new Vector3(x0 + w * marks[k], y0, -0.0055f);
                            }
                        }
                    }
                    continue;
                }
                var mat = b.Chip.GlassMaterial;
                bool hover = b == m_Hover;
                // Toggles and the speaker say on/off with their light or icon; choices and tabs fill.
                bool fillOn = on && b.Kind != Kind.Toggle && b.Kind != Kind.Round;
                var th = Theme;
                mat.SetFloat(HoloTheme.FillAlphaId, Mathf.Min(1f, th.ChipFill * (hover ? CubeGlass.RowHoverAlpha : fillOn ? CubeGlass.RowOnAlpha : CubeGlass.RowOffAlpha)));
                float edge = b.Kind == Kind.Action || b.Kind == Kind.Demo || b.Kind == Kind.Round ? 0.95f : b.Kind == Kind.Cycler ? 0.6f : 0.28f;
                mat.SetFloat(HoloTheme.EdgeIntensityId, th.ChipEdge * (hover ? 1.6f : fillOn ? 1.0f : edge));
                mat.SetColor(HoloTheme.BaseColorId, fillOn ? th.RowOn : th.RowOff);
                if (b.Led != null) b.Led.material.color = on ? Color.white : new Color(.3f, .3f, .3f);
                if (b.Bar != null) b.Bar.material.color = on ? CubeGlass.Accent : Color.clear;
                if (b.Icon != null) b.Icon.gameObject.SetActive(on);
                if (b.Spin != null)
                    b.Spin.localRotation = on || hover ? Quaternion.Euler(0f, Time.unscaledTime * 50f % 360f, 0f) : Quaternion.identity;
                if (b.Swap)
                {
                    if (b.IconOn != null && b.IconOn.activeSelf != on) b.IconOn.SetActive(on);
                    if (b.IconOff != null && b.IconOff.activeSelf == on) b.IconOff.SetActive(!on);
                }
                if (b.Kind == Kind.Sound)
                {
                    if (b.IconOn != null) b.IconOn.SetActive(!on);
                    if (b.IconOff != null) b.IconOff.SetActive(on);
                    mat.SetColor(HoloTheme.BaseColorId, on ? new Color(.16f, .16f, .16f) : new Color(.42f, .42f, .42f));
                    mat.SetFloat(HoloTheme.FillAlphaId, hover ? CubeGlass.RowHoverAlpha : CubeGlass.RowOnAlpha);
                }
                if (b.Tint.HasValue && !fillOn && !hover) mat.SetColor(HoloTheme.BaseColorId, b.Tint.Value);
                if (b.Live != null && b.Label != null) { string t = b.Live(); if (b.Label.text != t) b.Label.text = t; }
                int ghost = Ghostable(b) && !on && !hover ? 1 : 0;
                if (ghost != b.Ghost)
                {
                    b.Ghost = ghost;
                    if (b.Label != null) b.Label.alpha = ghost == 1 ? GhostInk : 1f;
                    if (b.IconCount > 0 && m_IconParts.TryGetValue(b.IconPage, out var parts) && m_IconColors.TryGetValue(b.IconPage, out var cols))
                    {
                        for (int k = b.IconStart; k < b.IconStart + b.IconCount && k < cols.Count; k++)
                        {
                            var c0 = parts.c[k]; cols[k] = ghost == 1 ? new Color(c0.r * GhostInk, c0.g * GhostInk, c0.b * GhostInk, c0.a) : c0;
                        }
                        m_IconDirty.Add(b.IconPage);
                    }
                }
            }
            foreach (int pg in m_IconDirty)
                if (m_IconMeshes.TryGetValue(pg, out var go) && go != null && m_IconColors.TryGetValue(pg, out var cl))
                { var mf = go.GetComponent<MeshFilter>(); if (mf != null && mf.sharedMesh != null) { mf.sharedMesh.SetColors(cl); mf.sharedMesh.UploadMeshData(false); } }
            m_IconDirty.Clear();
            if (m_Status != null && Status != null) { string s = Status(); if (m_Status.text != s) m_Status.text = s; }
            foreach (var (label, text) in m_Live) { string t = text(); if (label.text != t) label.text = t; }
            if (m_MeterFill != null && Meter != null)
            {
                var (used, text, limited) = Meter();
                float u = Mathf.Clamp01(used);
                m_MeterFill.material.color = Zone(used, limited);
                m_MeterFill.transform.localScale = new Vector3(Mathf.Max(0.001f, m_MeterW * u), 0.009f, 1f);
                m_MeterFill.transform.localPosition = new Vector3(-m_MeterW / 2 + m_MeterW * u / 2, m_MeterY, -0.005f);
                if (m_MeterText.text != text) m_MeterText.text = text;
            }
        }
    }
}
