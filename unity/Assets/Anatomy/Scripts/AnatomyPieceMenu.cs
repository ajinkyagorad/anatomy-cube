using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.XR;

namespace Anatomy
{
    /// <summary>One stable inspection card for the most recently inspected detached part.</summary>
    public class AnatomyPieceMenu : MonoBehaviour
    {
        const float Width = .16f, Pad = .007f, RowH = .021f, Label = .007f;
        AnatomyViewer m_Viewer;
        XrHands m_Hands;
        ExtractedPiece m_Piece;
        HoloPanel m_Panel;
        readonly List<WristRow> m_Rows = new List<WristRow>();
        WristRow m_Hover;
        float m_PokeReadyAt;

        public static AnatomyPieceMenu Attach(ExtractedPiece piece, AnatomyViewer viewer)
        {
            if (piece == null || viewer == null) return null;
            var menu = new GameObject("PieceMenu").AddComponent<AnatomyPieceMenu>();
            menu.m_Piece = piece;
            menu.m_Viewer = viewer;
            menu.m_Hands = viewer.GetComponent<XrHands>();
            viewer.InspectedPiece = piece;
            menu.Build();
            piece.Menu = menu;
            return menu;
        }

        void Build()
        {
            string name = AnatomyLibrary.Ascii(m_Piece.DisplayName, int.MaxValue);
            var title = HoloFactory.Label(transform, name, Vector3.zero, .009f, Color.white,
                TextAlignmentOptions.TopLeft, new Vector2(Width - 2 * Pad, 1f));
            title.richText = false;
            title.enableWordWrapping = true;
            title.overflowMode = TextOverflowModes.Overflow;
            float titleHeight = Mathf.Max(.014f, title.GetPreferredValues(name, (Width - 2 * Pad) / .01f, 1000f).y * .01f);
            int count = Mathf.Max(1, m_Piece.MemberIds?.Length ?? 1);
            string system = m_Piece.HasManySystems ? "Multiple anatomical systems" : m_Piece.System ?? "Anatomical structure";
            int colon = system.IndexOf(':');
            if (colon >= 0) system = system.Substring(colon + 1).Trim();
            var mesh = m_Piece.GetComponent<MeshFilter>()?.sharedMesh;
            int triangles = mesh != null ? (int)mesh.GetIndexCount(0) / 3 : 0;
            string fasciaTag = AnatomyViewer.IsCoveringFasciaName(m_Piece.DisplayName) ? " | Covering fascia" : "";
            string metadata = AnatomyLibrary.Ascii(system, int.MaxValue) + fasciaTag +
                $"\n{count} structure{(count == 1 ? "" : "s")} | {triangles:N0} triangles";
            var meta = HoloFactory.Label(transform, metadata, Vector3.zero, .006f,
                new Color(.8f,.9f,1f), TextAlignmentOptions.TopLeft,
                new Vector2(Width - 2 * Pad, 1f));
            meta.richText = false;
            meta.overflowMode = TextOverflowModes.Overflow;
            float metaHeight = Mathf.Max(.02f, meta.GetPreferredValues(metadata, (Width - 2 * Pad) / .01f, 1000f).y * .01f);
            float height = 2 * Pad + titleHeight + .003f + metaHeight + .006f + RowH;
            m_Panel = HoloFactory.Panel(transform, "Part details", Vector3.zero,
                new Vector2(Width, height), HoloPalette.Ice);
            title.transform.SetParent(m_Panel.transform, false);
            meta.transform.SetParent(m_Panel.transform, false);
            title.transform.localPosition = new Vector3(-Width * .5f + Pad, height * .5f - Pad, -.006f);
            meta.transform.localPosition = new Vector3(-Width * .5f + Pad, height * .5f - Pad - titleHeight - .003f, -.006f);
            // The card is beside the geometry. Its plate blocks accidental extraction
            // through text; row colliders protrude farther toward the user than the plate.
            var plate = m_Panel.gameObject.AddComponent<BoxCollider>();
            plate.size = new Vector3(Width, height, .003f);
            m_Panel.gameObject.AddComponent<WristRowTag>();
            float y = -height * .5f + Pad + RowH * .5f;
            float gap = .002f;
            float w = (Width - 2 * Pad - 3 * gap) / 4f;
            float x0 = -1.5f * (w + gap);
            AddRow("LOCK", x0, y, w, ToggleLock, () => m_Piece.Locked);
            AddRow("RETURN", x0 + (w + gap), y, w, PutBack, null);
            AddRow("FASCIA", x0 + 2 * (w + gap), y, w, m_Viewer.ToggleCoveringFascia, () => m_Viewer.CoveringFasciaVisible);
            AddRow("CLOSE", x0 + 3 * (w + gap), y, w, () => m_Viewer.InspectedPiece = null, null);
        }

        void AddRow(string text, float x, float y, float width, System.Action action, System.Func<bool> state)
        {
            var size = new Vector2(width, RowH-.002f);
            var chip = m_Panel.Chip(text, new Vector2(x,y), size, .3f);
            var label = HoloFactory.Label(chip.transform, text, new Vector3(0,0,-.006f),
                Label, Color.white, TextAlignmentOptions.Center, size);
            label.enableAutoSizing = true;
            label.fontSizeMin = 4f; label.fontSizeMax = 6.5f;
            var row = new WristRow { Chip=chip, Label=label, Text=text, Size=size, Activate=action, IsOn=state, Toggle=state!=null };
            var box = chip.gameObject.AddComponent<BoxCollider>();
            box.size = new Vector3(width, RowH, .025f);
            chip.gameObject.AddComponent<WristRowTag>().Row = row;
            m_Rows.Add(row);
        }

        void LateUpdate()
        {
            if (m_Piece == null) { Destroy(gameObject); return; }
            if (m_Hands != null && m_Hands.HasInputFocus && m_Viewer.Pick.Piece == m_Piece)
                m_Viewer.InspectedPiece = m_Piece;
            bool visible = m_Hands != null && m_Hands.HasInputFocus && m_Viewer.InspectedPiece == m_Piece;
            m_Panel.gameObject.SetActive(visible);
            if (!visible) { m_Hover=null; foreach(var row in m_Rows) row.Poked=false; return; }
            var renderer = m_Piece.GetComponent<Renderer>();
            Bounds bounds = renderer != null ? renderer.bounds : new Bounds(m_Piece.transform.position, Vector3.one*.04f);
            var head = HeadRig.FindHeadCamera();
            Vector3 right = head != null ? head.transform.right : Vector3.right;
            float projectedExtent = Vector3.Dot(new Vector3(Mathf.Abs(right.x),Mathf.Abs(right.y),Mathf.Abs(right.z)), bounds.extents);
            transform.position = bounds.center + right * (projectedExtent + Width*.5f + .015f);
            transform.localScale = Vector3.one;
            if (head != null) transform.rotation = Quaternion.LookRotation(transform.position-head.transform.position, Vector3.up);
            Refresh();
        }

        void Update()
        {
            if (m_Piece == null || m_Hands == null || !m_Hands.HasInputFocus || !m_Hands.Armed ||
                m_Viewer.InspectedPiece != m_Piece || !m_Panel.gameObject.activeSelf) return;
            var tag = m_Viewer.Pick.Row;
            m_Hover = tag != null && m_Rows.Contains(tag.Row) ? tag.Row : null;
            foreach (var row in m_Rows)
            {
                Vector3 local = row.Chip.transform.InverseTransformPoint(m_Hands.InteractionPokeWorld);
                bool inside = m_Hands.Interaction.Tracked && !m_Hands.Right.InputSuppressed &&
                    Mathf.Abs(local.x) <= row.Size.x*.5f && Mathf.Abs(local.y) <= RowH*.5f && local.z < 0 && local.z >= -.018f;
                bool poke = inside && !row.Poked && Time.unscaledTime >= m_PokeReadyAt;
                row.Poked = inside;
                if (!poke) continue;
                m_PokeReadyAt = Time.unscaledTime + .65f;
                Activate(row); return;
            }
            if (m_Hover != null && (m_Hands.InteractionTriggerPressed ||
                (m_Hands.InteractionGripPressed && !m_Hands.Left.GripHeld))) Activate(m_Hover);
        }
        void Activate(WristRow row)
        {
            row.Activate?.Invoke();
            m_Hands.SeatPulse(m_Hands.InteractionNode);
            AnatomySounds.Click();
        }
        void Refresh()
        {
            foreach(var row in m_Rows)
            {
                bool on = row.IsOn?.Invoke() ?? false;
                bool hover = row == m_Hover;
                var mat = row.Chip.GlassMaterial;
                mat.SetFloat(HoloTheme.FillAlphaId, hover ? .6f : on ? .48f : .23f);
                mat.SetFloat(HoloTheme.EdgeIntensityId, hover ? 2.5f : 1f);
                if (row.Text == "LOCK") row.Label.text = on ? "UNLOCK" : "LOCK";
                if (row.Text == "FASCIA") row.Label.text = on ? "FASCIA" : "NO FASCIA";
            }
        }
        void ToggleLock() { if (m_Piece != null) m_Piece.Locked = !m_Piece.Locked; }
        void PutBack() { if (m_Piece != null) m_Viewer.ReturnPiece(m_Piece); }
    }
}
