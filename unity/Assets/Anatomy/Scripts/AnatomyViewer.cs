using System.Collections.Generic;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.ARFoundation;

namespace Anatomy
{
    /// <summary>
    /// The anatomy module: nine combined system meshes, per-structure colour, hover
    /// labelling, explode and grab.
    ///
    /// Loading is staged deliberately. Skeletal comes up first because it is the
    /// smallest system that still reads as a body, so there is something to look at
    /// within a couple of seconds; the rest stream in behind it. Muscular is 2.04 M of
    /// the set's 3.65 M faces on its own and is left off by default — it can be
    /// switched on, but it should be a decision rather than a surprise.
    ///
    /// Labels are on-hover only. 2,904 permanent labels is not a UI, it is a wall of
    /// text, which is why the ray resolves exactly one structure at a time.
    /// </summary>
    public partial class AnatomyViewer : MonoBehaviour
    {
        [Header("Placement")]
        // A 1.1 m body at 0.85 m subtends 65 degrees and runs from 19 degrees above the
        // eye line to 43 degrees below it - the legs could only be seen by looking at
        // the floor, and the whole figure never fit in one view. A standing figure has
        // to be stood back from. At 1.6 m a 1.3 m body subtends 44 degrees and spans
        // 11 up to 32 down, which is about as well as a full human fits.
        [Tooltip("Metres in front of the user the body is placed.")]
        public float Reach = 0.55f;

        [Tooltip("Height of the body's centre relative to the user's eyes.")]
        public float EyeDrop = 0.06f;

        /// <summary>Default tabletop height. Sustained FPS requires headset measurement.</summary>
        public const float DefaultBodyHeight = 0.20f;
        public const float MinBodyHeight = 0.12f;
        public const float MaxBodyHeight = 2.4f;

        [Tooltip("Metres tall the whole body is scaled to. 20 cm is the shipping default: " +
                 "larger views increase mobile rendering cost.")]
        public float BodyHeight = 0.32f;

        public bool AdvancedEnabled => AnatomyEdition.Desktop || RegionalDetail;
        public bool SingleSystemMode => false; // The loaded region contains all available systems.
        int m_ActiveSystem;
        public int ActiveSystem => m_ActiveSystem;
        public bool GeometryReady
        {
            get
            {
                foreach (var slot in m_Slots)
                    if (slot.UserVisible && !slot.FilteredWholesale &&
                        (slot.GeometryPending || slot.AppliedGeometryRevision != slot.GeometryRevision)) return false;
                return true;
            }
        }
        public int VisibleSystemCount
        {
            get { int n = MovementRendererCount; foreach (var slot in m_Slots) if (slot.Renderer.enabled) n++; return n; }
        }
        public int VisibleTriangleCount
        {
            get { int n = MovementTriangleCount; foreach (var slot in m_Slots) if (slot.Renderer.enabled)
                n += slot.DisplayMesh != null ? (int)slot.DisplayMesh.GetIndexCount(0) / 3 : slot.Mesh.FaceCount; return n; }
        }
        public int ExtractedCount => m_Extracted.Count;

        public void ReturnAllPieces()
        {
            m_Grab?.AbandonAll();
            // ReturnPiece owns all detached state, including ghosts and menus.
            while (m_Extracted.Count > 0)
            {
                var piece = m_Extracted[m_Extracted.Count - 1];
                if (piece == null) m_Extracted.RemoveAt(m_Extracted.Count - 1);
                else ReturnPiece(piece);
            }
            m_HighResLive.Clear();
            SelectedPiece = null;
            InspectedPiece = null;
            InvalidatePick();
        }

        /// <summary>Which set of files the body is loaded from.</summary>
        public enum DataTier
        {
            /// <summary>
            /// Nine pre-combined GLBs, 1,214,255 faces and 3,813 structures.
            /// The preserved Quest atlas; only the selected system is rendered.
            /// Sustained application FPS must be measured on the headset.
            /// </summary>
            Combined,

            /// <summary>
            /// The raw scan: 2,904 files combined on the device, 3.65 M faces. Minutes to
            /// load and too heavy to draw, but it is the source of truth and the only
            /// place the full detail exists - kept so a question about the data can be
            /// asked of the data rather than of a decimation of it.
            /// </summary>
            Individual,

            /// <summary>
            /// The nine combined GLBs again, but at full resolution: 6.46 M faces,
            /// no decimation, modifiers applied. Same file shape as Combined, seven
            /// times the geometry - a desktop-GPU tier that no standalone headset
            /// should attempt. Desktop players select it automatically in
            /// ResolveTier; the APK never sees it.
            /// </summary>
            CombinedFull,
        }

        [Header("Data")]
        [Tooltip("Which tier the body is loaded from. Combined is the shipping path.")]
        public DataTier Tier = DataTier.Combined;

        [Tooltip("Systems loaded but switched off at startup, by manifest prefix.")]
        // Loaded, not skipped. Which layers are useful is a matter of what you are
        // looking for, so the data all arrives and the wrist panel shows every layer
        // with its state - hiding one here costs a tap to undo and it is visibly off,
        // whereas not loading it is invisible and the panel cannot get it back.
        //
        // These two by default because they are what makes an opened body illegible.
        // "9: Regions" is a set of closed shells around the whole figure - effectively a
        // skin - drawn over everything else, and "2: Muscular insertions" is 705 small
        // patches speckled across the bones. Nine translucent layers already stack
        // toward white; those two contribute the most veil for the least anatomy, and
        // the app should open on something readable.
        // Insertions and regions are the veil: 960 shells, lots of overdraw,
        // almost no anatomy you came here to see. Loaded, shown as off.
        // Three systems on at start keeps Quest near 72 Hz. The rest are
        // loaded and shown as off — SYSTEMS ALL brings them back.
        public string[] HiddenAtStart = { "2:", "3:", "6:", "7:", "8:", "9:" };

        [Header("Systems")]
        [Tooltip("Systems loaded at startup, by manifest prefix. Empty loads all nine.")]
        // All nine. This used to skip muscular, muscular insertions, lymphoid and
        // regions — 1,788 of the 2,904 structures — which is why the body had no
        // muscles. Perf is a real concern (muscular alone is 2.04 M of 3.65 M faces),
        // but the answer is to load it, show the frame rate, and let the wrist menu
        // switch systems off, rather than to silently ship an incomplete body.
        public string[] AutoLoad = { };

        [Header("Interaction")]
        [Tooltip("How far layers separate at full explode, as a fraction of body height. " +
                 "A fixed metre distance blew a 30 cm figure across the room.")]
        public float ExplodeFraction = 1.80f;

        [Tooltip("Metres the right-hand ray reaches. AnatomyGrab reads this too, so " +
                 "hovering and grabbing can never disagree about what is in range.")]
        public float GrabRange = 3f;

        /// <summary>
        /// Everything the viewer knows about one loaded system, in one object.
        ///
        /// This was seven parallel Lists indexed by the same int - meshes, renderers,
        /// materials, home positions, home rotations, state textures, palette textures -
        /// appended at three different points in AddSystem, two of them before an await
        /// that spans tens of seconds while a 2 M-face collider cooks. Inside that window
        /// the state and palette lists were one longer than the material list, and the
        /// GameObject was already a child of the root while no list mentioned it at all.
        /// Every loop that walked one collection while reading state out of another was
        /// walking a different length, and which ones disagreed depended entirely on
        /// which frame you looked. "Sometimes it works, sometimes it gets shuffled" is
        /// what that looks like from inside the headset.
        ///
        /// One object per system means an index cannot mean two different things,
        /// because there is only one list left to index.
        /// </summary>
        sealed class SystemSlot
        {
            public SystemMesh Mesh;
            public Transform Root;
            public MeshRenderer Renderer;
            public MeshCollider Collider;
            public MeshFilter Filter;
            public Mesh DisplayMesh;
            public bool DevelopmentCanonical;
            public Vector3[] ExplosionOffsets;
            public Bounds ExplosionBounds, CommittedBounds;
            public float AppliedBurstAmount;
            public int[] SourceTriangles;
            public int[] PickIds;
            public int[] PickTriangles;
            public Vector2[] PickWeights;
            public int GeometryRevision;
            public int AppliedGeometryRevision = -1;
            public bool GeometryPending;
            public Material Material;
            public Texture2D StateTex;
            public Texture2D PaletteTex;

            /// <summary>The resting pose, in the body root's local space.</summary>
            public Vector3 HomePosition;
            public Quaternion HomeRotation = Quaternion.identity;
            public Vector3 HomeScale = Vector3.one;

            /// <summary>The alpha the layer was built with, so a dim can be undone exactly.</summary>
            public float HomeAlpha = 0.62f;

            /// <summary>
            /// True once the user has deliberately dragged this layer somewhere.
            ///
            /// The difference between "this system is where the layout put it" and "this
            /// system is where the user put it" used to be inferred by comparing the live
            /// transform against the last known layout offset, which is only a reliable
            /// test while nothing else is moving anything - and the explode moves
            /// everything, every frame. Stating it as a flag means the layout pass never
            /// has to guess.
            /// </summary>
            public bool PoseIsUserSet;

            /// <summary>
            /// The wrist panel's own on/off for this layer, kept separate from whatever
            /// an isolation is currently hiding. Folding the two into one renderer flag
            /// meant clearing an isolation switched a layer back on that the user had
            /// deliberately switched off.
            /// </summary>
            public bool UserVisible = true;
            public AnatomyLayerState Presentation = AnatomyLayerState.Active;
            public Mesh PickMesh;

            /// <summary>Structure has been pulled out and exists as its own object.</summary>
            public bool[] Extracted;

            /// <summary>Structure is filtered out by a functional-system isolation.</summary>
            public bool[] FilteredOut;

            /// <summary>
            /// The whole layer contributes nothing to the active functional isolation, so
            /// it is switched off outright rather than discarded a fragment at a time.
            /// Muscular is 2.04 M of the set's 3.65 M faces; hiding it per structure in
            /// the shader still pays for every one of those vertices.
            /// </summary>
            public bool FilteredWholesale;

            /// <summary>Functional system each structure belongs to, parallel to Structures.</summary>
            public int[] Functional;

            /// <summary>Name parked above this layer while the grip fan is open.</summary>
            public TextMeshPro ExplodeLabel;

            public int Count => Mesh?.Structures.Count ?? 0;
        }

        readonly List<SystemSlot> m_Slots = new List<SystemSlot>();

        Transform m_Root;
        XrHands m_Hands;
        AnatomyGrab m_Grab;
        TextMeshPro m_Label;
        TextMeshPro m_Status;

        // Placement waits on a real tracked pose rather than on a clock. See
        // HeadPoseGate for why a head camera existing is not the same thing.
        readonly HeadPoseGate m_Pose = new HeadPoseGate();
        bool m_Anchored;
        AnatomyLoadBoard m_Board;

        /// <summary>Systems that failed, loaded partially, or baked nothing.</summary>
        int m_Problems;

        Vector3 m_LayoutOffset;        // the as-built resting position, shared by every system
        float m_Explode;
        float m_PrevExplode;
        float m_ExplodeLabelAt = -100f;

        /// <summary>
        /// Shot tool: hold the fan open at this 0..1 amount. Negative leaves the grip
        /// in charge. Batch mode has no grip, so without this the layer names that
        /// appear on a real squeeze can never be photographed.
        /// </summary>
        [HideInInspector] public float ForcedExplode = -1f;
        int m_HoverSystem = -1, m_HoverStructure = -1;
        int m_IsolatedSystem = -1, m_IsolatedStructure = -1;
        int m_HighlightSystem = -1, m_HighlightStructure = -1;

        static readonly int AlphaId = Shader.PropertyToID("_Alpha");
        static readonly int HighlightIdProp = Shader.PropertyToID("_HighlightId");
        static readonly int SelectedIdProp = Shader.PropertyToID("_SelectedId");
        static readonly int IsolateIdProp = Shader.PropertyToID("_IsolateId");
        static readonly int StateTexProp = Shader.PropertyToID("_StateTex");
        static readonly int StateCountProp = Shader.PropertyToID("_StateCount");
        static readonly int PaletteTexProp = Shader.PropertyToID("_PaletteTex");
        static readonly int UsePaletteProp = Shader.PropertyToID("_UsePalette");
        static readonly int SolidId = Shader.PropertyToID("_Solid");
        static readonly int GrowId = Shader.PropertyToID("_Grow");
        static readonly int ClipOnId = Shader.PropertyToID("_ClipOn");
        static readonly int ClipPlaneId = Shader.PropertyToID("_ClipPlane");
        static readonly int ZWriteId = Shader.PropertyToID("_ZWrite");
        static readonly int SrcBlendId = Shader.PropertyToID("_SrcBlend");
        static readonly int DstBlendId = Shader.PropertyToID("_DstBlend");

        /// <summary>
        /// Every piece currently out of the body. The single registry: AnatomyGrab used
        /// to keep a second list of the same objects, cleared only by its own ForgetAll,
        /// so a reset that went through the viewer destroyed the objects and left the
        /// grab holding references to them.
        /// </summary>
        readonly List<ExtractedPiece> m_Extracted = new List<ExtractedPiece>();
        readonly List<ExtractedPiece> m_HighResLive = new List<ExtractedPiece>();
        const int HighResLimit = 2;

        /// <summary>How many systems have finished loading and are fully usable.</summary>
        public int SystemCount => m_Slots.Count;

        public SystemMesh SystemAt(int index) =>
            index >= 0 && index < m_Slots.Count ? m_Slots[index].Mesh : null;

        /// <summary>
        /// Systems as loaded, in the order they were added. PerfHud reads this.
        ///
        /// A view over the slots rather than a second list kept alongside them. The whole
        /// reason the slots exist is that parallel lists indexed by the same int drift
        /// apart, and quietly re-adding one to preserve a caller's convenience would put
        /// the bug straight back.
        /// </summary>
        public IReadOnlyList<SystemMesh> Systems => m_SystemView ??= new SystemView(this);
        SystemView m_SystemView;

        sealed class SystemView : IReadOnlyList<SystemMesh>
        {
            readonly AnatomyViewer m_Owner;
            public SystemView(AnatomyViewer owner) => m_Owner = owner;

            public int Count => m_Owner.m_Slots.Count;
            public SystemMesh this[int i] => m_Owner.m_Slots[i].Mesh;

            public IEnumerator<SystemMesh> GetEnumerator()
            {
                foreach (var slot in m_Owner.m_Slots) yield return slot.Mesh;
            }

            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() =>
                GetEnumerator();
        }

        /// <summary>Root the whole body hangs from; grabbing moves children of this.</summary>
        public Transform Body => m_Root;

        /// <summary>Hover labels on or off. Wired to the wrist menu.</summary>
        public bool LabelsEnabled { get; set; } = true;

        public bool IsSystemVisible(int index) =>
            index >= 0 && index < m_Slots.Count && m_Slots[index].UserVisible;

        public void SetSystemVisible(int index, bool visible)
        {
            SetLayerState(index, visible ? AnatomyLayerState.Active : AnatomyLayerState.Hidden);
        }

        /// <summary>
        /// The one place a system's renderer and collider are switched.
        ///
        /// Two independent reasons can hide a layer - the wrist toggle and a functional
        /// isolation - and they used to write the same renderer flag directly from two
        /// call sites, so whichever ran last won and clearing an isolation turned layers
        /// back on that the user had switched off by hand. Both reasons are now state on
        /// the slot and this method is the only thing that reads them.
        ///
        /// The collider follows the renderer exactly. A layer you cannot see but can
        /// still hit is a layer that silently eats every ray aimed past it, which is one
        /// of the two ways this module made grabbing feel random.
        /// </summary>
        void PushVisibility(SystemSlot slot)
        {
#if ANATOMY_USB_AUTOMATION
            UsbRevokeOpaqueNoDiscard("visibility_change");
#endif
            bool on = slot.UserVisible && !slot.FilteredWholesale;
            if (SingleSystemMode)
                on &= m_Slots.IndexOf(slot) == m_ActiveSystem;

            if (slot.Renderer != null) slot.Renderer.enabled = on;
            if (slot.Collider != null)
                slot.Collider.enabled = on && !slot.DevelopmentCanonical && !m_DevelopmentPreview && !m_DevelopmentBakePending && !m_ExplosionPreviewActive && !ContextLayer(slot) && slot.AppliedGeometryRevision == slot.GeometryRevision;
            RefreshWireframeOverlay(slot, on);
        }

        void PushSurface(SystemSlot slot)
        {
#if ANATOMY_USB_AUTOMATION
            UsbRevokeOpaqueNoDiscard("surface_change");
#endif
            if (slot.Material == null) return;
            bool context = ContextLayer(slot);
            // SurfaceMode owns opacity. ColorMode selects the palette and only the
            // explicit Hologram mode asks for see-through rendering.
            bool solid = Surface == SurfaceMode.Opaque && !context;
            bool focusedSystem = m_IsolatedSystem >= 0 && m_Slots.IndexOf(slot) == m_IsolatedSystem;
            slot.Material.SetFloat(SolidId, solid ? 1f : 0f);
            slot.Material.SetFloat(ZWriteId, solid && !focusedSystem ? 1f : 0f);
            // Alpha blending also allows the solid mode's surrounding skin/tubes
            // to fade smoothly. Its whole bones, muscles and organs remain opaque.
            slot.Material.SetFloat(SrcBlendId, solid && !focusedSystem ? 1f : 5f);
            slot.Material.SetFloat(DstBlendId, solid && !focusedSystem ? 0f : 10f);
            slot.Material.SetFloat("_Context", context ? 1f : 0f);
            slot.Material.SetFloat("_Cull",solid?2f:0f);
            slot.Material.SetFloat("_SoftEdges", RegionalDetail ? 1f : 0f);
            slot.Material.renderQueue = solid && !focusedSystem ? 2000 : focusedSystem ? 3002 : 3000;
            slot.Material.SetFloat("_RimStrength", RegionNavigation || slot.Mesh.SystemName.StartsWith("9:") ? .04f : solid ? .18f : .35f);
            slot.Material.SetFloat(AlphaId, solid ? 1f : SurfaceOpacity);
            slot.Material.SetFloat("_ContextAlpha", SurfaceOpacity * .30f);
        }

        /// <summary>Anatomy colour, every system on, default size. Leaves placement.</summary>
        public void RestoreDefaults()
        {
            ResetAll();
            AnatomyEnvironment.Set(RoomMode.Passthrough);
            Recenter();
        }

        /// <summary>0 off, 1 a live plane the user can grab and slide.</summary>
        public int ClipMode { get; private set; }
        ClipHandle m_Clip;

        public void CycleClip()
        {
            if (!AdvancedEnabled) return;
            ClipMode = ClipMode > 0 ? 0 : 1;
            EnsureClip();
            ApplyClip();
            m_Hands?.SeatPulse(XRNode.LeftHand);
        }

        public string ClipLabel => ClipMode > 0 ? "CLIP ON" : "CLIP OFF";

        void EnsureClip()
        {
            if (ClipMode <= 0)
            {
                if (m_Clip != null) m_Clip.gameObject.SetActive(false);
                return;
            }

            if (m_Clip == null)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
                go.name = "ClipPlane";
                Object.Destroy(go.GetComponent<MeshCollider>());
                var rend = go.GetComponent<MeshRenderer>();
                var mat = new Material(Shader.Find("Anatomy/Structure")) { name = "ClipPlane" };
                mat.SetFloat(AlphaId, 0.10f);
                mat.SetFloat(HighlightIdProp, -1f);
                mat.SetFloat(IsolateIdProp, -1f);
                mat.SetFloat(StateCountProp, 1f);
                rend.sharedMaterial = mat;
                rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                m_Clip = go.AddComponent<ClipHandle>();
            }

            m_Clip.gameObject.SetActive(true);
        }

        void ApplyClip()
        {
            bool on = ClipMode > 0 && m_Hands != null && m_Hands.Interaction.Tracked &&
                      m_Hands.InteractionAim != null;
            Vector3 n = Vector3.up;
            Vector3 p = m_Root != null ? m_Root.position : Vector3.zero;
            if (on)
            {
                var aim = m_Hands.InteractionAim;
                p = aim.position;
                n = aim.forward;
                if (m_Clip != null)
                {
                    float s = Mathf.Max(BodyHeight * 0.55f, 0.10f);
                    m_Clip.transform.position = p + n * 0.04f;
                    m_Clip.transform.rotation = Quaternion.LookRotation(n, Vector3.up);
                    m_Clip.transform.localScale = new Vector3(s, s, 1f);
                }
            }
            var plane = new Vector4(n.x, n.y, n.z, -Vector3.Dot(n, p));
            foreach (var slot in m_Slots)
            {
                if (slot.Material == null) continue;
                slot.Material.SetFloat(ClipOnId, on ? 1f : 0f);
                slot.Material.SetVector(ClipPlaneId, plane);
            }
        }

        public GameObject ExtractFromBody(int sysIndex, int structureId)
        {
            if (RegionLoading) return null;
            if (RegionNavigation)
            {
                if (sysIndex >= 0 && sysIndex < m_Slots.Count && structureId >= 0 &&
                    structureId < m_Slots[sysIndex].Mesh.Structures.Count)
                {
                    string key=AnatomyUiMeshes.GuideRegion(m_Slots[sysIndex].Mesh.Structures[structureId].file);
                    if(AnatomyRegionClip.For(key)!=null)SelectOnGuide(key);else OpenRegion(key);
                }
                return null;
            }
            if (ExtractByRegion) return ExtractRegionAll(sysIndex, structureId);
            return ExtractStructure(sysIndex, structureId);
        }

        /// <summary>
        /// The whole region across every loaded layer: bone, muscle, vessels, skin.
        /// One sci-cube, later peeled by organ type or by a smaller part.
        /// </summary>
        public GameObject ExtractRegionAll(int sysIndex, int structureId)
        {
            if (SingleSystemMode) return ExtractStructure(sysIndex, structureId);
            if (sysIndex < 0 || sysIndex >= m_Slots.Count) return null;
            var seedSlot = m_Slots[sysIndex];
            if (structureId < 0 || structureId >= seedSlot.Count) return null;
            if (structureId >= seedSlot.Mesh.StructureBounds.Count) return null;

            string region = RegionOf(seedSlot, structureId);
            bool limb = AnatomyLibrary.IsLimbRegion(region);

            // First pass: the named volume (left hand, chest, …). Encapsulate
            // its bounds so a vessel whose name is coarser still counts as
            // *inside* the hand if its centroid sits in that box.
            var volume = new Bounds();
            bool haveVolume = false;
            for (int s = 0; s < m_Slots.Count; s++)
            {
                var slot = m_Slots[s];
                var sys = slot.Mesh;
                if (sys?.Mesh == null) continue;
                if (!slot.UserVisible || slot.FilteredWholesale) continue;
                if (!IncludeInRegion(sys.SystemName, limb)) continue;
                for (int i = 0; i < sys.Structures.Count; i++)
                {
                    if (slot.Extracted != null && i < slot.Extracted.Length && slot.Extracted[i])
                        continue;
                    if (AnatomyLibrary.IsLeftoverGroup(sys.Structures[i].name)) continue;
                    if (i >= sys.StructureBounds.Count) continue;
                    if (RegionOf(slot, i) != region) continue;
                    if (!haveVolume) { volume = sys.StructureBounds[i]; haveVolume = true; }
                    else volume.Encapsulate(sys.StructureBounds[i]);
                }
            }
            if (limb && haveVolume) volume.Expand(0.018f);

            var memSys = new List<int>();
            var memId = new List<int>();
            var files = new List<string>();

            for (int s = 0; s < m_Slots.Count; s++)
            {
                var slot = m_Slots[s];
                var sys = slot.Mesh;
                if (sys?.Mesh == null) continue;
                if (!slot.UserVisible || slot.FilteredWholesale) continue;
                if (!IncludeInRegion(sys.SystemName, limb)) continue;
                for (int i = 0; i < sys.Structures.Count; i++)
                {
                    if (slot.Extracted != null && i < slot.Extracted.Length && slot.Extracted[i])
                        continue;
                    if (AnatomyLibrary.IsLeftoverGroup(sys.Structures[i].name)) continue;
                    if (i >= sys.StructureBounds.Count) continue;
                    string r = RegionOf(slot, i);
                    if (r == region)
                    {
                        memSys.Add(s); memId.Add(i); files.Add(sys.Structures[i].file);
                        continue;
                    }
                    if (!limb || !haveVolume) continue;
                    if (AnatomyLibrary.IsTrunkRegion(r)) continue;
                    Vector3 c = sys.Structures[i].HasAtlasCentroid
                        ? sys.Structures[i].AtlasCentroid
                        : sys.StructureBounds[i].center;
                    if (!volume.Contains(c)) continue;
                    memSys.Add(s); memId.Add(i); files.Add(sys.Structures[i].file);
                }
            }
            if (memId.Count == 0) return null;

            var go = BuildCrossPiece(memSys, memId, files, sysIndex, structureId,
                                     AnatomyTree.Title(region, null, null, AnatomyTree.LevelRegion),
                                     region, kindKey: "");
            if (go != null)
            {
                var piece = go.GetComponent<ExtractedPiece>();
                if (piece != null) piece.TreeLevel = AnatomyTree.LevelRegion;
            }
            return go;
        }

        string RegionOf(SystemSlot slot, int id)
        {
            if (slot?.Mesh == null || id < 0 || id >= slot.Mesh.Structures.Count)
                return "";
            Vector3 c = id < slot.Mesh.StructureBounds.Count
                ? slot.Mesh.StructureBounds[id].center : Vector3.zero;
            return AnatomyLibrary.RegionOf(slot.Mesh.Structures[id], c);
        }

        static bool IncludeInRegion(string systemName, bool limb)
        {
            if (string.IsNullOrEmpty(systemName)) return false;
            // Insertions are noise. Skin wraps the limb and steals every pick.
            if (systemName.StartsWith("2:", System.StringComparison.Ordinal)) return false;
            if (systemName.StartsWith("9:", System.StringComparison.Ordinal)) return false;
            // A hand extract must not swallow heart / gut just because a long
            // AABB reached the thorax.
            if (limb && systemName.StartsWith("8:", System.StringComparison.Ordinal))
                return false;
            return true;
        }

        /// <summary>Drop the cached ray so the next reader sees this frame's new cubes.</summary>
        public void InvalidatePick() => m_PickFrame = -1;

        GameObject BuildCrossPiece(List<int> memSys, List<int> memId, List<string> files,
                                   int seedSys, int seedId, string title,
                                   string regionKey, string kindKey)
        {
            var wanted = new Dictionary<int, HashSet<int>>();
            for (int n = 0; n < memId.Count; n++)
            {
                int s = memSys[n];
                if (!wanted.TryGetValue(s, out var set))
                {
                    set = new HashSet<int>();
                    wanted[s] = set;
                }
                set.Add(memId[n]);
            }

            var remap = new Dictionary<long, int>();
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var cols = new List<Color>();
            var ids = new List<Vector2>();
            var tris = new List<int>();
            var triMem = new List<int>();
            var triSys = new List<int>();

            foreach (var kv in wanted)
            {
                int s = kv.Key;
                if (s < 0 || s >= m_Slots.Count) continue;
                var sys = m_Slots[s].Mesh;
                var src = sys?.Mesh;
                if (src == null || sys.TriangleToStructure == null) continue;
                var srcTris = src.triangles;
                var srcVerts = src.vertices;
                var srcNorms = src.normals;
                var srcColors = src.colors;
                var set = kv.Value;

                for (int t = 0; t < sys.TriangleToStructure.Length; t++)
                {
                    int owner = sys.TriangleToStructure[t];
                    if (!set.Contains(owner)) continue;
                    var tint = AnatomyLibrary.StructureColor(sys.Structures[owner], owner);
                    for (int k = 0; k < 3; k++)
                    {
                        int si = srcTris[t * 3 + k];
                        long key = ((long)s << 32) | (uint)si;
                        if (!remap.TryGetValue(key, out int di))
                        {
                            di = verts.Count;
                            remap[key] = di;
                            verts.Add(srcVerts[si]);
                            norms.Add(si < srcNorms.Length ? srcNorms[si] : Vector3.up);
                            cols.Add(si < srcColors.Length ? srcColors[si] : tint);
                            ids.Add(new Vector2(owner, s));
                        }
                        tris.Add(di);
                    }
                    triMem.Add(owner);
                    triSys.Add(s);
                }
            }
            if (tris.Count == 0) return null;

            // Origin at the region's centre so a grab holds the limb, not the pelvis.
            Vector3 c = Vector3.zero;
            for (int i = 0; i < verts.Count; i++) c += verts[i];
            c /= verts.Count;
            for (int i = 0; i < verts.Count; i++) verts[i] -= c;

            var mesh = new Mesh { name = title };
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetColors(cols);
            mesh.SetUVs(1, ids);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();

            var go = new GameObject(title);
            go.transform.SetPositionAndRotation(
                m_Root.TransformPoint(c), m_Root.rotation);
            go.transform.localScale = m_Root.lossyScale;

            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            var mat = new Material(Shader.Find("Anatomy/Structure")) { name = title };
            mat.SetFloat(AlphaId, 0.96f);
            mat.SetFloat(HighlightIdProp, -1f);
            mat.SetFloat(IsolateIdProp, -1f);
            mat.SetFloat(StateCountProp, 1f);
            mat.SetFloat(UsePaletteProp, 0f);
            mr.sharedMaterial = mat;

            var col = go.AddComponent<MeshCollider>();
            // A whole-limb cook freezes the headset. CornerBounds already
            // gives a box to grab; triangle pick falls back to member centres.
            int faces = tris.Count / 3;
            if (faces <= 8000)
            {
                col.sharedMesh = mesh;
                col.convex = memId.Count <= 1;
            }
            else
            {
                col.enabled = false;
            }

            var piece = go.AddComponent<ExtractedPiece>();
            piece.SystemIndex = seedSys;
            piece.StructureId = seedId;
            piece.MemberIds = memId.ToArray();
            piece.MemberSys = memSys.ToArray();
            piece.TriangleToMember = triMem.ToArray();
            piece.TriangleToSys = triSys.ToArray();
            piece.MemberFiles = files.ToArray();
            piece.RegionKey = regionKey;
            piece.KindKey = kindKey;
            piece.TreeLevel = string.IsNullOrEmpty(kindKey)
                ? AnatomyTree.LevelRegion
                : AnatomyTree.LevelTissue;
            if (memId.Count == 1) piece.TreeLevel = AnatomyTree.LevelPart;
            piece.DisplayName = title;
            piece.System = m_Slots[seedSys].Mesh.Structures[seedId].system;
            piece.SourceFile = m_Slots[seedSys].Mesh.Structures[seedId].file;
            piece.LowResMesh = mesh;
            piece.OriginalScale = go.transform.localScale;
            FillMemberCenters(piece);

            var ghostSlot = m_Slots[seedSys];
            AttachGhost(piece, ghostSlot, mesh);
            if (piece.Ghost != null)
            {
                piece.Ghost.transform.SetParent(m_Root, false);
                piece.Ghost.transform.localPosition = c;
                piece.Ghost.transform.localRotation = Quaternion.identity;
                piece.Ghost.transform.localScale = Vector3.one;
            }
            if (piece.BodyTether != null)
            {
                Destroy(piece.BodyTether.gameObject);
                piece.BodyTether = null;
            }
            SelectedPiece = piece;

            for (int n = 0; n < memId.Count; n++)
            {
                int s = memSys[n];
                int id = memId[n];
                if (s < 0 || s >= m_Slots.Count) continue;
                var slot = m_Slots[s];
                if (id >= 0 && id < slot.Extracted.Length) slot.Extracted[id] = true;
            }
            for (int s = 0; s < m_Slots.Count; s++) PushState(m_Slots[s]);

            m_Extracted.Add(piece);
            AnatomyPieceMenu.Attach(piece, this);
            InvalidatePick();
            Debug.Log($"[Anatomy] extracted '{title}' ({memId.Count} parts, {tris.Count / 3} tris).");
            return go;
        }

        void FillMemberCenters(ExtractedPiece piece)
        {
            if (piece.MemberIds == null) return;
            int n = piece.MemberIds.Length;
            piece.MemberCenters = new Vector3[n];
            piece.MemberVolumes = new float[n];
            for (int i = 0; i < n; i++)
            {
                int s = piece.MemberSys != null && i < piece.MemberSys.Length
                    ? piece.MemberSys[i] : piece.SystemIndex;
                int id = piece.MemberIds[i];
                if (s < 0 || s >= m_Slots.Count || id < 0 ||
                    id >= m_Slots[s].Mesh.StructureBounds.Count)
                {
                    piece.MemberCenters[i] = Vector3.zero;
                    piece.MemberVolumes[i] = 1f;
                    continue;
                }
                var b = m_Slots[s].Mesh.StructureBounds[id];
                Vector3 world = m_Root.TransformPoint(b.center);
                piece.MemberCenters[i] = piece.transform.InverseTransformPoint(world);
                Vector3 sz = b.size;
                piece.MemberVolumes[i] = Mathf.Max(sz.x * sz.y * sz.z, 1e-8f);
            }
        }

        public void PickOnPiece(ExtractedPiece piece, Vector3 world, int triangle,
                                out int sys, out int id)
        {
            sys = piece.SystemIndex;
            id = piece.StructureId;
            if (triangle >= 0 && piece.TriangleToMember != null &&
                triangle < piece.TriangleToMember.Length)
            {
                id = piece.TriangleToMember[triangle];
                sys = piece.SystemAtTriangle(triangle);
                return;
            }
            if (piece.MemberCenters == null || piece.MemberIds == null) return;

            Vector3 local = piece.transform.InverseTransformPoint(world);
            float best = float.MaxValue;
            for (int i = 0; i < piece.MemberIds.Length; i++)
            {
                int s = piece.MemberSys != null && i < piece.MemberSys.Length
                    ? piece.MemberSys[i] : piece.SystemIndex;
                // Prefer bone/muscle/vessels over a wrapping skin shell.
                float w = piece.MemberVolumes[i];
                if (s >= 0 && s < m_Slots.Count)
                {
                    string name = m_Slots[s].Mesh.SystemName;
                    if (name != null && name.StartsWith("9:", System.StringComparison.Ordinal))
                        w *= 40f;
                    if (name != null && name.StartsWith("2:", System.StringComparison.Ordinal))
                        w *= 20f;
                }
                float d = (piece.MemberCenters[i] - local).sqrMagnitude * w;
                if (d >= best) continue;
                best = d;
                id = piece.MemberIds[i];
                sys = s;
            }
        }

        public void RebuildPieceMesh(ExtractedPiece piece)
        {
            if (piece == null) return;
            if (piece.MemberIds == null || piece.MemberIds.Length == 0)
            {
                BecomeHub(piece);
                return;
            }
            if (!FilterPieceToMembers(piece, piece.MemberSys, piece.MemberIds))
            {
                BecomeHub(piece);
                return;
            }
            FillMemberCenters(piece);
            GetComponent<AnatomyGrab>()?.AttachBoundsPublic(piece);
            InvalidatePick();
        }

        /// <summary>
        /// Keep only the listed members on an existing cube. Same transform, same
        /// vertex frame — the leftover mesh is cut out, the cube does not jump.
        /// </summary>
        bool FilterPieceToMembers(ExtractedPiece piece, int[] keepSys, int[] keepId)
        {
            var mf = piece.GetComponent<MeshFilter>();
            var src = mf != null ? mf.sharedMesh : null;
            if (src == null || keepId == null || keepId.Length == 0) return false;
            if (piece.TriangleToMember == null || piece.TriangleToMember.Length == 0)
                return false;

            var want = new HashSet<long>();
            for (int i = 0; i < keepId.Length; i++)
            {
                int s = keepSys != null && i < keepSys.Length ? keepSys[i] : piece.SystemIndex;
                want.Add(((long)s << 32) | (uint)keepId[i]);
            }

            var srcTris = src.triangles;
            var srcVerts = src.vertices;
            var srcNorms = src.normals;
            var srcColors = src.colors;
            var remap = new Dictionary<int, int>();
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var cols = new List<Color>();
            var tris = new List<int>();
            var triMem = new List<int>();
            var triSys = new List<int>();

            int nTri = Mathf.Min(piece.TriangleToMember.Length, srcTris.Length / 3);
            for (int t = 0; t < nTri; t++)
            {
                int id = piece.TriangleToMember[t];
                int s = piece.SystemAtTriangle(t);
                if (!want.Contains(((long)s << 32) | (uint)id)) continue;
                for (int k = 0; k < 3; k++)
                {
                    int si = srcTris[t * 3 + k];
                    if (!remap.TryGetValue(si, out int di))
                    {
                        di = verts.Count;
                        remap[si] = di;
                        verts.Add(srcVerts[si]);
                        norms.Add(si < srcNorms.Length ? srcNorms[si] : Vector3.up);
                        cols.Add(si < srcColors.Length ? srcColors[si] : Color.white);
                    }
                    tris.Add(di);
                }
                triMem.Add(id);
                triSys.Add(s);
            }
            if (tris.Count == 0) return false;

            var mesh = new Mesh { name = piece.DisplayName };
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetColors(cols);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();

            var old = mf.sharedMesh;
            mf.sharedMesh = mesh;
            piece.LowResMesh = mesh;
            piece.TriangleToMember = triMem.ToArray();
            piece.TriangleToSys = triSys.ToArray();

            var col = piece.GetComponent<MeshCollider>();
            if (col != null)
            {
                col.sharedMesh = null;
                col.convex = keepId.Length <= 1;
                col.sharedMesh = mesh;
            }

            if (old != null && old != mesh && old != piece.HighResMesh) Destroy(old);
            if (piece.Bounds != null) piece.Bounds.SetBounds(mesh.bounds);
            return true;
        }

        ExtractedPiece DetachMembers(ExtractedPiece host, List<int> takeSys, List<int> takeId,
                                     string title, string region, string kind)
        {
            if (host == null || takeId == null || takeId.Count == 0) return null;
            var mf = host.GetComponent<MeshFilter>();
            var src = mf != null ? mf.sharedMesh : null;
            if (src == null || host.TriangleToMember == null) return null;

            var want = new HashSet<long>();
            for (int i = 0; i < takeId.Count; i++)
            {
                int s = i < takeSys.Count ? takeSys[i] : host.SystemIndex;
                want.Add(((long)s << 32) | (uint)takeId[i]);
            }

            var srcTris = src.triangles;
            var srcVerts = src.vertices;
            var srcNorms = src.normals;
            var srcColors = src.colors;
            var remap = new Dictionary<int, int>();
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var cols = new List<Color>();
            var tris = new List<int>();
            var triMem = new List<int>();
            var triSys = new List<int>();

            int nTri = Mathf.Min(host.TriangleToMember.Length, srcTris.Length / 3);
            for (int t = 0; t < nTri; t++)
            {
                int id = host.TriangleToMember[t];
                int s = host.SystemAtTriangle(t);
                if (!want.Contains(((long)s << 32) | (uint)id)) continue;
                for (int k = 0; k < 3; k++)
                {
                    int si = srcTris[t * 3 + k];
                    if (!remap.TryGetValue(si, out int di))
                    {
                        di = verts.Count;
                        remap[si] = di;
                        verts.Add(srcVerts[si]);
                        norms.Add(si < srcNorms.Length ? srcNorms[si] : Vector3.up);
                        cols.Add(si < srcColors.Length ? srcColors[si] : Color.white);
                    }
                    tris.Add(di);
                }
                triMem.Add(id);
                triSys.Add(s);
            }
            if (tris.Count == 0) return null;

            var mesh = new Mesh { name = title };
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetColors(cols);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();

            var go = new GameObject(title);
            go.transform.SetPositionAndRotation(host.transform.position, host.transform.rotation);
            go.transform.localScale = host.transform.localScale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            var mat = new Material(Shader.Find("Anatomy/Structure")) { name = title };
            mat.SetFloat(AlphaId, 0.96f);
            mat.SetFloat(HighlightIdProp, -1f);
            mat.SetFloat(IsolateIdProp, -1f);
            mat.SetFloat(StateCountProp, 1f);
            mat.SetFloat(UsePaletteProp, 0f);
            mr.sharedMaterial = mat;
            var col = go.AddComponent<MeshCollider>();
            col.sharedMesh = mesh;
            col.convex = takeId.Count <= 1;

            var child = go.AddComponent<ExtractedPiece>();
            child.SystemIndex = takeSys[0];
            child.StructureId = takeId[0];
            child.MemberIds = takeId.ToArray();
            child.MemberSys = takeSys.ToArray();
            child.TriangleToMember = triMem.ToArray();
            child.TriangleToSys = triSys.ToArray();
            child.MemberFiles = new string[takeId.Count];
            for (int i = 0; i < takeId.Count; i++)
            {
                int s = takeSys[i], id = takeId[i];
                child.MemberFiles[i] = s >= 0 && s < m_Slots.Count &&
                                       id >= 0 && id < m_Slots[s].Count
                    ? m_Slots[s].Mesh.Structures[id].file : "";
            }
            child.RegionKey = region;
            child.KindKey = kind;
            child.TreeLevel = takeId.Count <= 1
                ? AnatomyTree.LevelPart
                : string.IsNullOrEmpty(kind) ? AnatomyTree.LevelRegion
                : AnatomyTree.LevelGroup;
            child.DisplayName = title;
            child.System = takeSys[0] >= 0 && takeSys[0] < m_Slots.Count
                ? m_Slots[takeSys[0]].Mesh.SystemName : host.System;
            child.SourceFile = child.MemberFiles.Length > 0 ? child.MemberFiles[0] : "";
            child.LowResMesh = mesh;
            child.OriginalScale = go.transform.localScale;
            child.BodyRoot = m_Root;
            FillMemberCenters(child);

            LinkChild(host, child);
            m_Extracted.Add(child);
            AnatomyPieceMenu.Attach(child, this);
            GetComponent<AnatomyGrab>()?.AttachBoundsPublic(child);
            InvalidatePick();
            return child;
        }

        /// <summary>
        /// Pulls one structure out of its system as an independent object, so it can be
        /// grabbed, scaled and moved on its own.
        ///
        /// The triangles are lifted out of the already-combined mesh rather than
        /// re-loading the GLB: the data is in memory, the vertex colours come with it,
        /// and it is instant instead of a disk round-trip.
        /// </summary>
        public GameObject ExtractStructure(int sysIndex, int structureId)
        {
            if (sysIndex < 0 || sysIndex >= m_Slots.Count) return null;

            var slot = m_Slots[sysIndex];
            var sys = slot.Mesh;
            if (structureId < 0 || structureId >= sys.Structures.Count) return null;

            var seed = sys.Structures[structureId];
            // Aggregate source structures are real geometry and remain available in regional views.

            if (SingleSystemMode)
            {
                if (sysIndex != m_ActiveSystem || !slot.UserVisible) return null;
                ReturnAllPieces();
            }
            var members = new List<int>();
            string groupKey;
            string title;
            if (RegionalDetail)
            {
                groupKey = seed.name;
                title = seed.name;
                members.Add(structureId);
            }
            else if (ExtractByRegion && structureId < sys.StructureBounds.Count)
            {
                groupKey = RegionOf(slot, structureId);
                title = AnatomyLibrary.RegionTitle(groupKey);
                for (int i = 0; i < sys.Structures.Count; i++)
                {
                    if (slot.Extracted[i]) continue;
                    if (AnatomyLibrary.IsLeftoverGroup(sys.Structures[i].name)) continue;
                    if (RegionOf(slot, i) == groupKey)
                        members.Add(i);
                }
            }
            else
            {
                groupKey = AnatomyLibrary.GroupKey(seed.name);
                title = AnatomyLibrary.GroupTitle(groupKey);
                for (int i = 0; i < sys.Structures.Count; i++)
                {
                    if (slot.Extracted[i]) continue;
                    if (AnatomyLibrary.IsLeftoverGroup(sys.Structures[i].name)) continue;
                    if (AnatomyLibrary.GroupKey(sys.Structures[i].name) == groupKey)
                        members.Add(i);
                }
            }
            if (members.Count == 0) return null;

            var memberSet = new HashSet<int>(members);

            var src = sys.Mesh;
            var srcTris = src.triangles;
            var srcVerts = src.vertices;
            var srcNorms = src.normals;
            var srcColors = src.colors;

            var remap = new Dictionary<int, int>();
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var cols = new List<Color>();
            var ids = new List<Vector2>();
            var tris = new List<int>();
            var triToMember = new List<int>();

            for (int t = 0; t < sys.TriangleToStructure.Length; t++)
            {
                int owner = sys.TriangleToStructure[t];
                if (!memberSet.Contains(owner)) continue;

                for (int k = 0; k < 3; k++)
                {
                    int si = srcTris[t * 3 + k];
                    if (!remap.TryGetValue(si, out int di))
                    {
                        di = verts.Count;
                        remap[si] = di;
                        verts.Add(srcVerts[si] + StructureOffset(slot, owner));
                        norms.Add(si < srcNorms.Length ? srcNorms[si] : Vector3.up);
                        cols.Add(si < srcColors.Length ? srcColors[si] : Color.white);
                        ids.Add(new Vector2(owner, 0f));
                    }
                    tris.Add(di);
                }
                triToMember.Add(owner);
            }

            if (tris.Count == 0) return null;

            var entry = sys.Structures[structureId];
            var mesh = new Mesh { name = entry.name };
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetColors(cols);
            mesh.SetUVs(1, ids);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();

            var go = new GameObject(members.Count > 1 ? title : entry.name);
            var srcTf = slot.Root;
            go.transform.SetPositionAndRotation(srcTf.position, srcTf.rotation);
            go.transform.localScale = srcTf.lossyScale;

            go.AddComponent<MeshFilter>().sharedMesh = mesh;

            var mr = go.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;

            var mat = new Material(Shader.Find("Anatomy/Structure")) { name = entry.name };
            mat.SetFloat(SolidId, 1f); mat.SetFloat(ZWriteId, 1f);
            mat.SetFloat(SrcBlendId, 1f); mat.SetFloat(DstBlendId, 0f); mat.renderQueue = 2000;
            mat.SetFloat(AlphaId, 1f);      // an extracted part is the subject: near solid
            mat.SetFloat(HighlightIdProp, -1f);
            mat.SetFloat(IsolateIdProp, -1f);
            mat.SetFloat(StateCountProp, 1f);
            mr.sharedMaterial = mat;

            var col = go.AddComponent<MeshCollider>();
            col.sharedMesh = mesh;
            col.convex = false;

            var piece = go.AddComponent<ExtractedPiece>();
            piece.SystemIndex = sysIndex;
            piece.StructureId = structureId;
            piece.MemberIds = members.ToArray();
            piece.MemberSys = new int[members.Count];
            for (int i = 0; i < members.Count; i++) piece.MemberSys[i] = sysIndex;
            piece.TriangleToMember = triToMember.ToArray();
            piece.TriangleToSys = new int[triToMember.Count];
            for (int i = 0; i < triToMember.Count; i++) piece.TriangleToSys[i] = sysIndex;
            piece.MemberFiles = new string[members.Count];
            for (int i = 0; i < members.Count; i++)
                piece.MemberFiles[i] = sys.Structures[members[i]].file;
            piece.DisplayName = members.Count > 1 ? title : entry.name;
            piece.System = entry.system;
            piece.SourceFile = entry.file;
            piece.LowResMesh = mesh;
            piece.OriginalScale = go.transform.localScale;   // the datum for scale limits

            // No permanent duplicate ghost: the regional context already shows assembly.
            if (!RegionalDetail) AttachGhost(piece, slot, mesh);
            SelectedPiece = piece;

            for (int i = 0; i < members.Count; i++)
                slot.Extracted[members[i]] = true;
            PushState(slot);
            m_Extracted.Add(piece);

            AnatomyPieceMenu.Attach(piece, this);

            Debug.Log($"[Anatomy] extracted '{piece.DisplayName}' " +
                      $"({members.Count} parts, {tris.Count / 3} tris).");
            return go;
        }

        /// <summary>
        /// One step down the set tree: region → tissue → group → part.
        /// </summary>
        public ExtractedPiece PeelNextLevel(ExtractedPiece host, int sysIndex, int structureId)
        {
            if (host == null || !host.HasMany) return null;

            if (host.HasManySystems || host.TreeLevel == AnatomyTree.LevelRegion)
                return PeelOrganType(host, sysIndex);

            int groups = CountGroups(host);
            if (groups > 1 || host.TreeLevel == AnatomyTree.LevelTissue)
                return PeelSubpart(host, sysIndex, structureId);

            return PeelFromPiece(host, sysIndex, structureId, becomeHub: true);
        }

        int CountGroups(ExtractedPiece host)
        {
            if (host.MemberIds == null) return 0;
            var seen = new HashSet<string>();
            for (int i = 0; i < host.MemberIds.Length; i++)
            {
                int s = host.MemberSys != null && i < host.MemberSys.Length
                    ? host.MemberSys[i] : host.SystemIndex;
                int id = host.MemberIds[i];
                if (s < 0 || s >= m_Slots.Count || id < 0 || id >= m_Slots[s].Count) continue;
                seen.Add(AnatomyTree.GroupOf(m_Slots[s].Mesh.Structures[id]));
            }
            return seen.Count;
        }

        public ExtractedPiece PeelOrganType(ExtractedPiece host, int sysIndex)
        {
            if (host == null || host.MemberIds == null || host.MemberSys == null) return null;
            var takeSys = new List<int>();
            var takeId = new List<int>();
            var keepSys = new List<int>();
            var keepId = new List<int>();
            for (int i = 0; i < host.MemberIds.Length; i++)
            {
                int s = i < host.MemberSys.Length ? host.MemberSys[i] : host.SystemIndex;
                int id = host.MemberIds[i];
                if (s == sysIndex)
                {
                    takeSys.Add(s);
                    takeId.Add(id);
                }
                else
                {
                    keepSys.Add(s);
                    keepId.Add(id);
                }
            }
            if (takeId.Count == 0) return null;

            string kind = (sysIndex >= 0 && sysIndex < m_Slots.Count)
                ? m_Slots[sysIndex].Mesh.SystemName : "";
            string title = AnatomyLibrary.CubeTitle(host.RegionKey, kind);
            var child = DetachMembers(host, takeSys, takeId, title, host.RegionKey, kind);
            if (child == null) return null;

            host.MemberIds = keepId.ToArray();
            host.MemberSys = keepSys.ToArray();
            if (keepId.Count == 0) BecomeHub(host);
            else RebuildPieceMesh(host);
            child.TreeLevel = AnatomyTree.LevelTissue;
            host.TreeLevel = keepId.Count == 0 ? AnatomyTree.LevelPart
                : host.HasManySystems ? AnatomyTree.LevelRegion : AnatomyTree.LevelTissue;
            SelectedPiece = child;
            return child;
        }

        public ExtractedPiece PeelSubpart(ExtractedPiece host, int sysIndex, int structureId)
        {
            if (host == null || host.MemberIds == null || host.MemberIds.Length <= 1)
                return null;
            if (sysIndex < 0 || sysIndex >= m_Slots.Count) return null;
            var sys = m_Slots[sysIndex].Mesh;
            if (structureId < 0 || structureId >= sys.Structures.Count) return null;

            string finer = RegionOf(m_Slots[sysIndex], structureId);
            string group = AnatomyLibrary.GroupKey(sys.Structures[structureId].name);

            bool useRegion = !string.IsNullOrEmpty(host.RegionKey) &&
                             finer != host.RegionKey &&
                             AnatomyLibrary.IsLimbRegion(finer);

            var takeSys = new List<int>();
            var takeId = new List<int>();
            var keepSys = new List<int>();
            var keepId = new List<int>();

            for (int i = 0; i < host.MemberIds.Length; i++)
            {
                int s = host.MemberSys != null && i < host.MemberSys.Length
                    ? host.MemberSys[i] : host.SystemIndex;
                int id = host.MemberIds[i];
                bool take = false;
                if (s >= 0 && s < m_Slots.Count && id >= 0 && id < m_Slots[s].Count)
                {
                    if (useRegion)
                        take = RegionOf(m_Slots[s], id) == finer;
                    else
                        take = s == sysIndex &&
                               AnatomyLibrary.GroupKey(m_Slots[s].Mesh.Structures[id].name) == group;
                }
                if (take)
                {
                    takeSys.Add(s);
                    takeId.Add(id);
                }
                else
                {
                    keepSys.Add(s);
                    keepId.Add(id);
                }
            }
            if (takeId.Count == 0)
                return PeelFromPiece(host, sysIndex, structureId, becomeHub: true);

            string extra = useRegion ? finer : group;
            string kind = !string.IsNullOrEmpty(host.KindKey) ? host.KindKey
                : (sysIndex >= 0 ? m_Slots[sysIndex].Mesh.SystemName : "");
            string title = AnatomyLibrary.CubeTitle(useRegion ? finer : host.RegionKey, kind, extra);
            var child = DetachMembers(host, takeSys, takeId, title,
                                      useRegion ? finer : host.RegionKey, kind);
            if (child == null) return null;
            host.MemberIds = keepId.ToArray();
            host.MemberSys = keepSys.ToArray();
            if (keepId.Count == 0) BecomeHub(host);
            else RebuildPieceMesh(host);
            child.TreeLevel = useRegion ? AnatomyTree.LevelRegion
                : takeId.Count <= 1 ? AnatomyTree.LevelPart : AnatomyTree.LevelGroup;
            SelectedPiece = child;
            return child;
        }

        void LinkChild(ExtractedPiece host, ExtractedPiece child)
        {
            if (child.Tether != null) Destroy(child.Tether.gameObject);
            var line = HoloFactory.Line(null, "Tether",
                                        new Color(0.55f, 0.85f, 1f, 0.85f), 0.0014f, 1.2f, 0.6f);
            line.useWorldSpace = true;
            line.positionCount = 2;
            child.Tether = line;
            child.ParentPiece = host;
        }

        /// <summary>
        /// Peel every named mesh part out of a group. Not a left/right cut —
        /// each child is one atlas structure (or a tighter same-name group).
        /// </summary>
        public void SplitPiece(ExtractedPiece piece)
        {
            if (piece == null || piece.IsHub) return;
            if (piece.MemberIds == null || piece.MemberIds.Length <= 1)
            {
                m_Hands?.ErrorBuzz(XRNode.RightHand);
                return;
            }
            if (piece.SystemIndex < 0 || piece.SystemIndex >= m_Slots.Count) return;

            var slot = m_Slots[piece.SystemIndex];
            var keys = new HashSet<string>();
            var seeds = new List<int>();
            for (int i = 0; i < piece.MemberIds.Length; i++)
            {
                int id = piece.MemberIds[i];
                if (id < 0 || id >= slot.Count) continue;
                string key = AnatomyLibrary.PartKey(slot.Mesh.Structures[id].name);
                if (!keys.Add(key)) continue;
                seeds.Add(id);
            }

            BecomeHub(piece);
            var parentPos = piece.transform.position;
            var parentRot = piece.transform.rotation;
            int n = seeds.Count;
            for (int i = 0; i < n; i++)
            {
                var child = PeelFromPiece(piece, seeds[i], becomeHub: false);
                if (child == null) continue;
                float ang = (i / (float)Mathf.Max(n, 1)) * Mathf.PI * 2f;
                float radius = 0.05f;
                child.transform.SetPositionAndRotation(
                    parentPos + parentRot * new Vector3(Mathf.Cos(ang) * radius, 0.012f,
                                                        Mathf.Sin(ang) * radius),
                    parentRot);
            }

            piece.MemberIds = new int[0];
            m_Hands?.SeatPulse(XRNode.RightHand);
        }

        /// <summary>
        /// Pull one named part (same PartKey) out of an already-extracted group.
        /// Trigger on a group is iterable: each squeeze takes the next mesh.
        /// </summary>
        public ExtractedPiece PeelFromPiece(ExtractedPiece host, int seedId, bool becomeHub = true) =>
            PeelFromPiece(host, host != null ? host.SystemIndex : -1, seedId, becomeHub);

        public ExtractedPiece PeelFromPiece(ExtractedPiece host, int sysIndex, int seedId,
                                            bool becomeHub = true)
        {
            if (host == null || host.MemberIds == null || host.MemberIds.Length <= 1)
                return null;
            if (sysIndex < 0 || sysIndex >= m_Slots.Count) return null;
            var slot = m_Slots[sysIndex];
            if (seedId < 0 || seedId >= slot.Count) return null;

            string key = AnatomyLibrary.PartKey(slot.Mesh.Structures[seedId].name);
            var takeSys = new List<int>();
            var takeId = new List<int>();
            var keepSys = new List<int>();
            var keepId = new List<int>();
            for (int i = 0; i < host.MemberIds.Length; i++)
            {
                int s = host.MemberSys != null && i < host.MemberSys.Length
                    ? host.MemberSys[i] : host.SystemIndex;
                int id = host.MemberIds[i];
                bool take = s == sysIndex && id >= 0 && id < slot.Count &&
                            AnatomyLibrary.PartKey(slot.Mesh.Structures[id].name) == key;
                if (take)
                {
                    takeSys.Add(s);
                    takeId.Add(id);
                }
                else
                {
                    keepSys.Add(s);
                    keepId.Add(id);
                }
            }
            if (takeId.Count == 0) return null;

            string title = AnatomyLibrary.GroupTitle(key);
            var child = DetachMembers(host, takeSys, takeId, title, host.RegionKey, host.KindKey);
            if (child == null) return null;

            host.MemberIds = keepId.ToArray();
            host.MemberSys = keepSys.ToArray();
            if (becomeHub && keepId.Count == 0) BecomeHub(host);
            else if (keepId.Count > 0) RebuildPieceMesh(host);
            SelectedPiece = child;
            return child;
        }

        GameObject ExtractOne(int sysIndex, int structureId)
        {
            if (sysIndex < 0 || sysIndex >= m_Slots.Count) return null;
            var slot = m_Slots[sysIndex];
            var sys = slot.Mesh;
            if (structureId < 0 || structureId >= sys.Structures.Count) return null;
            if (slot.Extracted[structureId]) return null;

            var src = sys.Mesh;
            var srcTris = src.triangles;
            var srcVerts = src.vertices;
            var srcNorms = src.normals;
            var srcColors = src.colors;
            var remap = new Dictionary<int, int>();
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var cols = new List<Color>();
            var tris = new List<int>();

            for (int t = 0; t < sys.TriangleToStructure.Length; t++)
            {
                if (sys.TriangleToStructure[t] != structureId) continue;
                for (int k = 0; k < 3; k++)
                {
                    int si = srcTris[t * 3 + k];
                    if (!remap.TryGetValue(si, out int di))
                    {
                        di = verts.Count;
                        remap[si] = di;
                        verts.Add(srcVerts[si]);
                        norms.Add(si < srcNorms.Length ? srcNorms[si] : Vector3.up);
                        cols.Add(si < srcColors.Length ? srcColors[si] : Color.white);
                    }
                    tris.Add(di);
                }
            }
            if (tris.Count == 0) return null;

            var entry = sys.Structures[structureId];
            var mesh = new Mesh { name = entry.name };
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetColors(cols);
            mesh.SetUVs(1, new List<Vector2>(new Vector2[verts.Count]));
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();

            var go = new GameObject(entry.name);
            go.transform.SetPositionAndRotation(slot.Root.position, slot.Root.rotation);
            go.transform.localScale = slot.Root.lossyScale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            var mat = new Material(Shader.Find("Anatomy/Structure")) { name = entry.name };
            mat.SetFloat(AlphaId, 0.96f);
            mat.SetFloat(HighlightIdProp, -1f);
            mat.SetFloat(IsolateIdProp, -1f);
            mat.SetFloat(StateCountProp, 1f);
            mr.sharedMaterial = mat;
            var col = go.AddComponent<MeshCollider>();
            col.sharedMesh = mesh;
            col.convex = true;

            var piece = go.AddComponent<ExtractedPiece>();
            piece.SystemIndex = sysIndex;
            piece.StructureId = structureId;
            piece.MemberIds = new[] { structureId };
            piece.DisplayName = entry.name;
            piece.System = entry.system;
            piece.SourceFile = entry.file;
            piece.LowResMesh = mesh;
            piece.OriginalScale = go.transform.localScale;

            slot.Extracted[structureId] = true;
            PushState(slot);
            m_Extracted.Add(piece);
            AnatomyPieceMenu.Attach(piece, this);
            var grab = GetComponent<AnatomyGrab>();
            grab?.AttachBoundsPublic(piece);
            return go;
        }

        static void BecomeHub(ExtractedPiece piece)
        {
            piece.IsHub = true;
            float s = Mathf.Max(piece.transform.lossyScale.x, 1e-4f);
            float local = 0.036f / s;

            var mf = piece.GetComponent<MeshFilter>();
            var col = piece.GetComponent<MeshCollider>();
            if (mf != null) mf.sharedMesh = HubCube(local);
            if (col != null) col.enabled = false;

            var box = piece.GetComponent<BoxCollider>();
            if (box == null) box = piece.gameObject.AddComponent<BoxCollider>();
            box.center = Vector3.zero;
            box.size = Vector3.one * local;

            if (piece.Bounds != null)
                piece.Bounds.SetBounds(new Bounds(Vector3.zero, Vector3.one * local));

            var rend = piece.GetComponent<MeshRenderer>();
            if (rend != null && rend.sharedMaterial != null)
                rend.sharedMaterial.SetFloat(AlphaId, 0.55f);
        }

        static Mesh HubCube(float size)
        {
            float h = size * 0.5f;
            var mesh = new Mesh { name = "Hub" };
            mesh.vertices = new[]
            {
                new Vector3(-h, -h, -h), new Vector3( h, -h, -h),
                new Vector3( h,  h, -h), new Vector3(-h,  h, -h),
                new Vector3(-h, -h,  h), new Vector3( h, -h,  h),
                new Vector3( h,  h,  h), new Vector3(-h,  h,  h),
            };
            mesh.triangles = new[]
            {
                0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7,
                0, 1, 5, 0, 5, 4, 2, 3, 7, 2, 7, 6,
                0, 4, 7, 0, 7, 3, 1, 2, 6, 1, 6, 5,
            };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// The only writer of a system's visibility texture.
        ///
        /// Two unrelated things want a structure to stop drawing - it has been pulled out
        /// of the body, or it is not part of the functional system being isolated - and
        /// the texture has one bit per structure to say so. When each reason wrote the
        /// texel directly, clearing either one cleared the other's work: returning a part
        /// un-hid every structure an isolation had filtered, and clearing an isolation put
        /// back the copies of parts that were still lying on the floor. Keeping the two
        /// reasons as separate arrays and computing the texel from both is the difference
        /// between state and a side effect.
        /// </summary>
        void PushState(SystemSlot slot)
        {
#if ANATOMY_USB_AUTOMATION
            UsbRevokeOpaqueNoDiscard("state_change");
#endif
            if (slot.StateTex == null) return;

            int n = slot.StateTex.width;
            var pixels = new Color[n];

            for (int i = 0; i < n; i++)
            {
                bool hidden = (i < slot.Extracted.Length && slot.Extracted[i]) ||
                              (i < slot.FilteredOut.Length && slot.FilteredOut[i]);
                pixels[i] = hidden ? Color.red : Color.black;
            }

            slot.StateTex.SetPixels(pixels);
            slot.StateTex.Apply(false);
            slot.GeometryRevision++;
            if (slot.Collider != null) slot.Collider.enabled = false;
            InvalidatePick();
        }

        // Rebuild only the visible layer, once per state change. Hidden triangles must
        // leave BOTH drawing and physics; shader discard alone leaves unpickable holes.
        async void RefreshVisibleGeometry(SystemSlot slot)
        {
#if ANATOMY_USB_AUTOMATION
            UsbRevokeOpaqueNoDiscard("geometry_refresh");
#endif
            slot.GeometryPending = true;
            Mesh next = null, focusPick = null;
            try
            {
                int revision = slot.GeometryRevision;
                bool developmentCanonical=DevelopmentActive&&m_DevelopmentPreview;
                var hidden = new bool[slot.Count];
                int system = m_Slots.IndexOf(slot);
                for (int i = 0; i < hidden.Length; i++)
                    hidden[i] = slot.Extracted[i] || slot.FilteredOut[i];
                int[] source = slot.SourceTriangles;
                int[] ids = slot.Mesh.TriangleToStructure;
                var result = await Task.Run(() => VisibleTriangles.Build(source, ids, hidden));
                if (this == null || slot.Root == null || revision != slot.GeometryRevision) return;
                next = Instantiate(slot.Mesh.Mesh);
                next.name = "Visible_" + slot.Mesh.SystemName;
                float bakedAmount=BurstAmount;
                var presented = PresentedVertices(slot);
                if (presented != null) { next.vertices = presented; if(!DevelopmentActive)next.RecalculateBounds(); }
                if(slot.ExplosionOffsets!=null)next.SetUVs(2,slot.ExplosionOffsets);
                next.triangles = result.Indices;
                Mesh picking = next;
                var pickIds = result.Ids;
                if (m_IsolatedSystem == system)
                {
                    var pickHidden = (bool[])hidden.Clone();
                    for (int i = 0; i < pickHidden.Length; i++) pickHidden[i] |= i != m_IsolatedStructure;
                    var pickResult = VisibleTriangles.Build(source, ids, pickHidden);
                    focusPick = Instantiate(next); focusPick.triangles = pickResult.Indices;
                    picking = focusPick; pickIds = pickResult.Ids;
                }
                if (result.Ids.Length > 0 && !developmentCanonical)
                {
                    var id = picking.GetEntityId();
                    await Task.Run(() => Physics.BakeMesh(id, false));
                }
                if (this == null || slot.Root == null || revision != slot.GeometryRevision) return;
                var previous = slot.DisplayMesh;
                slot.DisplayMesh = next;
                next = null;
                slot.Filter.sharedMesh = slot.DisplayMesh;
                if (slot.PickMesh != null) Destroy(slot.PickMesh);
                slot.PickMesh = focusPick; focusPick = null;
                slot.Collider.sharedMesh = !developmentCanonical && pickIds.Length > 0 ? picking : null;
                slot.PickIds = pickIds;
                slot.PickTriangles = picking.triangles;
                slot.PickWeights = picking.uv2;
                slot.AppliedGeometryRevision = revision;
                slot.DevelopmentCanonical=developmentCanonical;
                if(DevelopmentActive&&m_DevelopmentGenerator!=null)m_DevelopmentGenerator.Bind(slot.Material,developmentCanonical,bakedAmount);
                slot.CommittedBounds=slot.DisplayMesh.bounds;slot.AppliedBurstAmount=bakedAmount;PushExplosionPreview(slot);
                ArticulationAfterRebuild(slot);
                PushVisibility(slot);
                InvalidatePick();
                if (previous != null) Destroy(previous);
            }
            catch (System.Exception error)
            {
                Debug.LogException(error);
                // No stale collider is exposed after a failed topology update.
                slot.PickIds = System.Array.Empty<int>();
                if (slot.Collider != null) { slot.Collider.sharedMesh = null; slot.Collider.enabled = false; }
                // Fail closed and stop retries until the next deliberate state change.
                slot.AppliedGeometryRevision = slot.GeometryRevision;
            }
            finally
            {
                if (next != null) Destroy(next);
                if (focusPick != null) Destroy(focusPick);
                slot.GeometryPending = false;
            }
        }

        void OnDestroy() { DisposeRegion(); }

        /// <summary>Put one extracted part back into the body it came from.</summary>
        public void ReturnPiece(ExtractedPiece piece)
        {
            if (piece == null) return;

            if (m_Grab != null) m_Grab.AbandonAll();

            int sys = piece.SystemIndex;
            int id = piece.StructureId;

            if (piece.Ghost != null) Destroy(piece.Ghost);
            if (piece.Tether != null) Destroy(piece.Tether.gameObject);
            if (piece.HighResMesh != null) Destroy(piece.HighResMesh);

            var members = piece.MemberIds;
            var memSys = piece.MemberSys;
            if (piece.IsHub)
            {
                var children = new List<ExtractedPiece>();
                foreach (var other in m_Extracted)
                    if (other != null && other != piece && other.ParentPiece == piece)
                        children.Add(other);
                foreach (var child in children)
                    ReturnPiece(child);
            }

            if (SelectedPiece == piece) SelectedPiece = null;
            if (InspectedPiece == piece) InspectedPiece = null;
            m_HighResLive.Remove(piece);
            m_Extracted.Remove(piece);
            piece.gameObject.SetActive(false);
            if (piece.Menu != null) piece.Menu.gameObject.SetActive(false);
            Destroy(piece.gameObject);

            if (members != null)
            {
                for (int i = 0; i < members.Length; i++)
                {
                    int s = memSys != null && i < memSys.Length ? memSys[i] : sys;
                    int mid = members[i];
                    if (s < 0 || s >= m_Slots.Count) continue;
                    if (mid >= 0 && mid < m_Slots[s].Extracted.Length)
                        m_Slots[s].Extracted[mid] = false;
                    PushState(m_Slots[s]);
                }
            }
            else if (sys >= 0 && sys < m_Slots.Count && id >= 0 && id < m_Slots[sys].Extracted.Length)
            {
                m_Slots[sys].Extracted[id] = false;
                PushState(m_Slots[sys]);
            }
            if (m_Hands != null) m_Hands.SeatPulse(XRNode.LeftHand);
            InvalidatePick();
            Debug.Log($"[Anatomy] returned '{piece.DisplayName}'.");
        }

        /// <summary>
        /// True only when per-part high-res GLBs ('anatomy-hires') are bundled and the viewer
        /// is not already in shared-bank regional detail mode.
        /// </summary>
        public bool HighResAvailable => !RegionalDetail && AdvancedEnabled &&
            System.IO.Directory.Exists(System.IO.Path.Combine(Application.streamingAssetsPath, AnatomyLibrary.HighResRoot));

        /// <summary>
        /// Swap the decimated extract for the original per-file GLB when available.
        /// Quest standalone regional builds stream from the shared bank ('anatomy-shared')
        /// and do not bundle 'anatomy-hires', so RegionalDetail returns immediately.
        /// </summary>
        public async void LoadHighRes(ExtractedPiece piece)
        {
            if (RegionalDetail)
            {
                Debug.Log("[Anatomy] Regional detail uses shared-bank geometry directly; per-part 'anatomy-hires' GLB swap is not active.");
                return;
            }
            if (!AdvancedEnabled) return;
            if (piece == null || piece.HighResPending) return;
            if (piece.HighResLoaded)
            {
                UnloadHighRes(piece);
                m_Hands?.SeatPulse(XRNode.RightHand);
                return;
            }

            // One structure at a time. A group HI-RES used to replace the
            // whole cluster with a single leaf (or fail silently).
            if (piece.MemberIds != null && piece.MemberIds.Length > 1)
            {
                Debug.LogWarning($"[Anatomy] HI-RES needs a single part, '{piece.DisplayName}' is {piece.MemberIds.Length}.");
                m_Hands?.ErrorBuzz(XRNode.RightHand);
                return;
            }

            if (string.IsNullOrEmpty(piece.SourceFile))
            {
                m_Hands?.ErrorBuzz(XRNode.RightHand);
                Debug.LogWarning($"[Anatomy] no source file for '{piece.DisplayName}'.");
                return;
            }

            while (m_HighResLive.Count >= HighResLimit)
            {
                var old = m_HighResLive[0];
                m_HighResLive.RemoveAt(0);
                UnloadHighRes(old);
            }

            piece.HighResPending = true;
            if (piece.LowResMesh == null)
            {
                var mf0 = piece.GetComponent<MeshFilter>();
                if (mf0 != null) piece.LowResMesh = mf0.sharedMesh;
            }

            // Every member, not just the seed. Loading one file of an L+R
            // group was the "HI-RES cut it in half" report.
            var files = new List<string>();
            if (piece.MemberFiles != null)
            {
                for (int i = 0; i < piece.MemberFiles.Length; i++)
                    if (!string.IsNullOrEmpty(piece.MemberFiles[i]))
                        files.Add(piece.MemberFiles[i]);
            }
            if (files.Count == 0 && !string.IsNullOrEmpty(piece.SourceFile))
                files.Add(piece.SourceFile);

            Mesh mesh = null;
            if (files.Count == 1)
                mesh = await AnatomyLibrary.LoadPartMesh(files[0]);
            else
            {
                var parts = new List<Mesh>();
                for (int i = 0; i < files.Count; i++)
                {
                    var part = await AnatomyLibrary.LoadPartMesh(files[i]);
                    if (part != null) parts.Add(part);
                }
                mesh = CombineMeshes(parts);
            }

            if (piece == null || !AdvancedEnabled)
            {
                if (mesh != null) Destroy(mesh);
                return;
            }

            piece.HighResPending = false;
            if (mesh == null)
            {
                m_Hands?.ErrorBuzz(XRNode.RightHand);
                return;
            }

            if (piece.SystemIndex >= 0 && piece.SystemIndex < m_Slots.Count)
            {
                var entry = m_Slots[piece.SystemIndex].Mesh.Structures[piece.StructureId];
                var tint = AnatomyLibrary.StructureColor(entry, piece.StructureId);
                var cols = new List<Color>(mesh.vertexCount);
                for (int i = 0; i < mesh.vertexCount; i++) cols.Add(tint);
                mesh.SetColors(cols);
            }

            var mf = piece.GetComponent<MeshFilter>();
            var col = piece.GetComponent<MeshCollider>();
            if (mf != null) mf.sharedMesh = mesh;
            if (col != null)
            {
                var meshId = mesh.GetEntityId();
                await System.Threading.Tasks.Task.Run(() => Physics.BakeMesh(meshId, true));
                if (piece == null) return;
                col.sharedMesh = mesh;
            }

            if (piece.Bounds != null)
                piece.Bounds.SetBounds(mesh.bounds);

            piece.HighResMesh = mesh;
            piece.HighResLoaded = true;
            if (!m_HighResLive.Contains(piece)) m_HighResLive.Add(piece);
            m_Hands?.SeatPulse(XRNode.RightHand);
            Debug.Log($"[Anatomy] high-res '{piece.DisplayName}' {piece.SourceFile} ({mesh.triangles.Length / 3} tris).");
        }

        void UnloadHighRes(ExtractedPiece piece)
        {
            if (piece == null || !piece.HighResLoaded) return;
            var mf = piece.GetComponent<MeshFilter>();
            var col = piece.GetComponent<MeshCollider>();
            if (mf != null && piece.LowResMesh != null) mf.sharedMesh = piece.LowResMesh;
            if (col != null && piece.LowResMesh != null) col.sharedMesh = piece.LowResMesh;
            if (piece.HighResMesh != null) Destroy(piece.HighResMesh);
            piece.HighResMesh = null;
            piece.HighResLoaded = false;
            m_HighResLive.Remove(piece);
            Debug.Log($"[Anatomy] high-res dropped '{piece.DisplayName}'.");
        }

        static Mesh CombineMeshes(List<Mesh> parts)
        {
            if (parts == null || parts.Count == 0) return null;
            if (parts.Count == 1) return parts[0];

            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var cols = new List<Color>();
            var tris = new List<int>();
            for (int i = 0; i < parts.Count; i++)
            {
                var m = parts[i];
                if (m == null) continue;
                int baseV = verts.Count;
                verts.AddRange(m.vertices);
                var n = m.normals;
                var c = m.colors;
                for (int v = 0; v < m.vertexCount; v++)
                {
                    norms.Add(v < n.Length ? n[v] : Vector3.up);
                    cols.Add(v < c.Length ? c[v] : Color.white);
                }
                var t = m.triangles;
                for (int k = 0; k < t.Length; k++) tris.Add(baseV + t[k]);
            }
            if (tris.Count == 0) return null;
            var mesh = new Mesh { name = "HighResGroup" };
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetColors(cols);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        void AttachGhost(ExtractedPiece piece, SystemSlot slot, Mesh mesh)
        {
            var ghost = new GameObject(piece.DisplayName + " ghost");
            ghost.transform.SetParent(slot.Root, false);
            ghost.transform.localPosition = Vector3.zero;
            ghost.transform.localRotation = Quaternion.identity;
            ghost.transform.localScale = Vector3.one;
            ghost.AddComponent<MeshFilter>().sharedMesh = mesh;
            var gmr = ghost.AddComponent<MeshRenderer>();
            gmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            gmr.receiveShadows = false;
            var gmat = new Material(Shader.Find("Anatomy/Structure")) { name = "Ghost" };
            gmat.SetFloat(AlphaId, 0.12f);
            gmat.SetFloat(HighlightIdProp, -1f);
            gmat.SetFloat(IsolateIdProp, -1f);
            gmat.SetFloat(StateCountProp, 1f);
            gmr.sharedMaterial = gmat;
            piece.Ghost = ghost;

            var line = HoloFactory.Line(null, "Tether",
                                        new Color(0.55f, 0.85f, 1f, 0.85f), 0.0016f, 1.2f, 0.6f);
            line.useWorldSpace = true;
            line.positionCount = 2;
            piece.Tether = line;
            piece.BodyRoot = m_Root;
        }

        /// <summary>
        /// Everything back to one body: extracted parts destroyed, systems shown,
        /// explode cleared, isolation cleared. The wrist menu's escape hatch — once a
        /// few dozen parts are scattered around the room, putting them back by hand is
        /// not realistic.
        /// </summary>
        public void ResetAll()
        {
            if(MovementActive&&!RegionLoading)ResetMovement();
            if(BiomechanicsActive)ClearBiomechanicsOnReset();
            // First, and before anything is destroyed: make the hands let go.
            //
            // Reset used to leave this to whoever called it - the wrist row called
            // ResetAll() and then ForgetAll() as two separate statements, and ForgetAll
            // did not clear the whole-system drag at all. Resetting mid-drag therefore
            // destroyed the pieces, put every layer back, and then the still-live drag
            // wrote its layer straight back out of place on the very next frame, and the
            // grip release after that committed that pose as the layer's new home. One
            // control whose entire job is "put everything back" cannot depend on its
            // callers remembering a second call.
            // Cleared here as well as inside AbandonAll, so a scene assembled without an
            // AnatomyGrab still gets a reset that fully resets.
            m_Grab?.AbandonAll();
            ShowAllSystems = false;
            Coloring = ColorMode.Solid;
            m_ActiveSystem = 0;
            ExtractByRegion = false;
            BodyHeight = RegionKey == "overview" ? 0.32f : 0.30f;
            BurstAmount = 0f;
            ForcedExplode = -1f;
            SuppressExplode = false;
            HeldSystem = null;

            ReturnAllPieces();

            LabelPinned = false;    // before ClearHover, which the pin would otherwise veto
            ClearHover();

            // The sticky "last pointed at" goes too. It outlives the hover on purpose, so
            // a reset that left it standing would let the next press of a panel action
            // isolate or pin a structure chosen before the reset.
            m_LastSystem = -1;
            m_LastStructure = -1;

            // Orientation is assembly state, so it goes; where the body stands and how
            // big it is are placement preferences, so they stay. Recenter draws the line
            // the other way round - it moves the body to the user without straightening
            // it - and between them the two controls cover both intentions.
            Yaw = 0f;
            m_BodyRotationOffset = Quaternion.identity;
            ApplyBodyTransform();

            EnsureFunctionalOn();
            for (int i = 0; i < m_FunctionalOn.Length; i++) m_FunctionalOn[i] = true;
            ClipMode = 0;
            EnsureClip();
            ApplyClip();
            Burst3D = false;
            SelectedPiece = null;
            m_IsolatedSystem = -1;
            m_IsolatedStructure = -1;
            m_HighlightSystem = -1;
            m_HighlightStructure = -1;
            Surface = SurfaceMode.Opaque;
            SurfaceOpacity = .55f;
            CoveringFasciaVisible = true;
            m_BodyRotationOffset = Quaternion.identity;
            m_Explode = 0f;
            HideExplodeLabels();

            // The restore set, stated once and in full. Anything a grab, an isolation or
            // a filter can change about a system has to appear in this loop; the previous
            // version restored position, renderer state and the isolate id, and silently
            // did not restore rotation, scale, alpha, the extracted-structure bits or the
            // filter bits. Reset then genuinely did put "most" of the body back, which is
            // exactly the report: sometimes it works, sometimes it comes back shuffled.
            foreach (var slot in m_Slots)
            {
                slot.PoseIsUserSet = false;
                slot.HomePosition = m_LayoutOffset;
                slot.HomeRotation = Quaternion.identity;
                slot.HomeScale = Vector3.one;

                slot.Root.localPosition = slot.HomePosition;
                slot.Root.localRotation = slot.HomeRotation;
                slot.Root.localScale = slot.HomeScale;

                // Back to how the app opened, not to everything-on. Reset is the control
                // that undoes a session, and turning on layers that were off from the
                // first frame is not undoing anything - it is a state the user has never
                // seen, produced by the button labelled "put it back".
                slot.Presentation = InitialLayerState(slot.Mesh.SystemName, RegionNavigation);
                slot.UserVisible = slot.Presentation != AnatomyLayerState.Hidden &&
                    (!SingleSystemMode || m_Slots.IndexOf(slot) == m_ActiveSystem);
                slot.FilteredWholesale = false;
                PushVisibility(slot);

                System.Array.Clear(slot.Extracted, 0, slot.Extracted.Length);
                System.Array.Clear(slot.FilteredOut, 0, slot.FilteredOut.Length);
                HideLeftovers(slot);
                PushState(slot);

                slot.Material.SetFloat(IsolateIdProp, -1f);
                slot.Material.SetFloat(HighlightIdProp, -1f);
                slot.Material.SetFloat(SelectedIdProp, -1f);
                PushSurface(slot);
            }

            if (m_Hands != null) m_Hands.SeatPulse(XRNode.LeftHand);
            NormaliseScale();
            ApplyColorMode();
            InvalidatePick();
            SetSurfaceMode(SurfaceMode.Opaque);
            Debug.Log("[Anatomy] reset: opaque, default scale, default systems, no extracts.");
        }

        /// <summary>Active colour mode. Set through <see cref="CycleColorMode"/>.</summary>
        public ColorMode Coloring { get; private set; } = ColorMode.Solid;

        public void SetColorMode(ColorMode mode)
        {
            if (mode == ColorMode.Anatomical && SurfaceOpacity >= .54f) SurfaceOpacity = .38f;
            Coloring = mode;
            // Anatomy and Hologram are explicit surface choices. Diagram/density
            // colours preserve the user's opacity instead of unexpectedly enabling overdraw.
            if(mode==ColorMode.Solid)SetSurfaceMode(SurfaceMode.Opaque);
            else if(mode==ColorMode.Anatomical)SetSurfaceMode(SurfaceMode.SeeThrough);
            ApplyColorMode();
        }

        public void CycleColorMode()
        {
            if (!AdvancedEnabled) return;
            var next = Coloring switch
            {
                ColorMode.Solid => ColorMode.Anatomical,
                ColorMode.Anatomical => ColorMode.Vibrant,
                ColorMode.Vibrant => ColorMode.Density,
                _ => ColorMode.Solid,
            };
            SetColorMode(next);
            Debug.Log($"[Anatomy] colour mode: {Coloring}");
        }

        /// <summary>
        /// Rewrites the per-structure palette textures. A few hundred texels per system
        /// rather than millions of vertex colours, so a mode switch is instant.
        /// </summary>
        void ApplyColorMode()
        {
            // Density is only meaningful against the range across the whole body, so
            // the extremes are found once before any structure is coloured.
            float logMin = float.MaxValue, logMax = float.MinValue;

            if (Coloring == ColorMode.Density)
            {
                foreach (var slot in m_Slots)
                    for (int s = 0; s < slot.Count; s++)
                    {
                        float d = slot.Mesh.DensityOf(s);
                        if (d <= 0f) continue;

                        float l = Mathf.Log10(d);
                        logMin = Mathf.Min(logMin, l);
                        logMax = Mathf.Max(logMax, l);
                    }

                if (logMin > logMax) { logMin = 0f; logMax = 1f; }
            }

            for (int i = 0; i < m_Slots.Count; i++)
            {
                var sys = m_Slots[i].Mesh;
                var tex = m_Slots[i].PaletteTex;
                if (tex == null) continue;

                var pixels = new Color[tex.width];
                bool grayWhiteMeshMode = WireframeMode || (Surface == SurfaceMode.SeeThrough && Coloring != ColorMode.Vibrant && Coloring != ColorMode.Density);
                for (int s = 0; s < pixels.Length; s++)
                {
                    if (s >= sys.Structures.Count) { pixels[s] = Color.grey; continue; }

                    Color baseCol = Coloring switch
                    {
                        ColorMode.Vibrant => AnatomyPalette.Vibrant(s, i),
                        ColorMode.Density => AnatomyPalette.Density(sys.DensityOf(s), logMin, logMax),
                        _ => DevelopmentActive && i<Development.parts.Length
                            ? new Color(Development.parts[i].color[0],Development.parts[i].color[1],Development.parts[i].color[2])
                            : AnatomyLibrary.StructureColor(sys.Structures[s], s),
                    };
                    if (grayWhiteMeshMode)
                    {
                        float lum = 0.299f * baseCol.r + 0.587f * baseCol.g + 0.114f * baseCol.b;
                        float g = Mathf.Lerp(0.76f, 0.92f, lum);
                        Color grayWhite = new Color(g, g + 0.008f, g + 0.015f, 1f);
                        baseCol = Color.Lerp(baseCol, grayWhite, WireframeMode ? 0.90f : 0.76f);
                    }
                    pixels[s] = baseCol;
                }

                tex.SetPixels(pixels);
                tex.Apply(false);

                // Anatomical is what the vertex colours already hold, so the palette
                // is only consulted for the other two (or when gray-white mesh / X-Ray mode is active).
                bool solid = Coloring == ColorMode.Solid;
                // Solid uses the anatomical palette, opaque. Vertex colours can
                // look washed; the palette is the same StructureColor the body
                // was built with.
                m_Slots[i].Material.SetFloat(UsePaletteProp,
                                             (Coloring == ColorMode.Anatomical && !grayWhiteMeshMode) ? 0f : 1f);
                PushSurface(m_Slots[i]);
            }

            ApplyRegionPalette();
            if (BiomechanicsActive) ApplyBiomechanicsPalette();
            m_MovementView?.ApplyStyle(Coloring, EffectiveOpacity);
            m_KneeView?.ApplyStyle(Coloring, EffectiveOpacity);
            m_MovementBody?.ApplyStyle(Coloring, EffectiveOpacity);
            if (m_Hands != null) m_Hands.Impulse(XRNode.LeftHand, 0.2f, 0.03f);
        }

        /// <summary>Currently hovered structure, or (-1, -1).</summary>
        public (int system, int structure) HoveredStructure => (m_HoverSystem, m_HoverStructure);
        public bool IsHighlighted => m_HighlightSystem >= 0 && m_HighlightStructure >= 0;

        public StructureEntry HoveredEntry =>
            m_HoverSystem >= 0 && m_HoverSystem < m_Slots.Count && m_HoverStructure >= 0
                ? m_Slots[m_HoverSystem].Mesh.Structures[m_HoverStructure]
                : null;

        /// <summary>True while one structure is isolated and the rest are faded.</summary>
        public bool IsIsolated => m_IsolatedSystem >= 0;

        async void Start()
        {
            m_Hands = GetComponent<XrHands>();
            if (m_Hands == null) m_Hands = gameObject.AddComponent<XrHands>();

            // So ResetAll can make the hands let go without its callers having to.
            m_Grab = GetComponent<AnatomyGrab>();

            m_Root = new GameObject("Body").transform;
            m_Root.SetParent(transform, false);

            // Off until the head pose is real. Not a nicety: a body switched on against
            // an unsettled pose is a body at the world origin under the user's feet, and
            // it stays there. Nothing can render in the wrong place if nothing renders.
            m_Root.gameObject.SetActive(false);

            // Before any loading work, so the room is never silent. This is also the
            // module's only diagnostic on device - if the manifest is missing or the
            // pose never settles, the board is where it says so.
            m_Board = new AnatomyLoadBoard(Reach - 0.45f, EyeDrop - 0.10f);

            UpdatePlacement();

            await InitializeRegions();
            await InitializeDevelopment();
        }

        /// <summary>
        /// Re-derives every placement from the live head pose, every frame, until that
        /// pose is genuinely tracked — then locks and stops.
        ///
        /// This replaces a pair of timing guesses: one call in Start against whatever
        /// the camera happened to hold on frame one, and one after the whole set had
        /// loaded on the theory that tracking would surely be up by then. The first was
        /// reliably wrong and the second only ran if loading finished, so a module that
        /// failed to load also never got its placement corrected — the two symptoms fed
        /// each other. There is no window here in which the scene is placed and the pose
        /// is not confirmed: while it is unconfirmed the placement keeps being redone,
        /// and the body is not switched on at all.
        ///
        /// LateUpdate rather than Update, so the tracked pose driver has already written
        /// this frame's camera pose before anything is measured against it.
        /// </summary>
        void LateUpdate()
        {
            if (!m_Anchored) UpdatePlacement();

            // After every Update in the frame, so no component-ordering accident can
            // decide whether the explode or the grab owns a layer's position.
            if (m_Slots.Count > 0 && m_Root != null) ApplySystemPoses();
            if (ClipMode > 0) ApplyClip();
            if (BiomechanicsActive) UpdateBiomechanicsLate();
        }

        void UpdatePlacement()
        {
            bool settled = m_Pose.Poll();
            var head = m_Pose.Head;

            m_Board?.SetHeadState(m_Pose.Reason, settled);

            if (head == null) return;      // nothing to place against; try again next frame

            EnsureHandSpace(head);
            BuildLabels(head);

            PlaceBody(head);
            m_Board?.PlaceInFrontOf(head);

            if (!settled) return;

            m_Anchored = true;
            RefreshAdultSelectionVisibility();
            Debug.Log($"[Anatomy] anchored at {m_Root.position} from head {head.transform.position} " +
                      $"({m_Pose.Reason}, t={Time.time:F2}).");
        }

        // Where the user was standing when the body was placed, and which way they were
        // facing. Kept so Reach, EyeDrop and Yaw can be adjusted afterwards without
        // re-reading the live head - a body that re-derives its position from where you
        // are looking right now is a body that follows you, which is the one thing it
        // must not do.
        Vector3 m_AnchorPos;
        Vector3 m_AnchorFwd = Vector3.forward;

        /// <summary>Degrees the body is turned about its own vertical axis.</summary>
        public float Yaw { get; set; }

        /// <summary>Last extracted or grabbed cube. Sticks talk to this, not the body.</summary>
        public ExtractedPiece SelectedPiece { get; set; }
        // Inspection survives release without redirecting the manipulation controls.
        public ExtractedPiece InspectedPiece { get; set; }

        /// <summary>CAD explode: each layer slides out from the body centre.</summary>
        public bool Burst3D { get; private set; }

        /// <summary>0 closed, 1 fully exploded. Scrubbed by the right stick in burst.</summary>
        public float BurstAmount { get; set; }

        /// <summary>First extract groups by body region instead of organ name.</summary>
        public bool ExtractByRegion { get; private set; }

        /// <summary>When true, all nine layers stay on. Off is the 72 Hz three-layer set.</summary>
        public bool ShowAllSystems { get; private set; }

        public void ToggleExtractMode()
        {
            if (!AdvancedEnabled) return;
            ExtractByRegion = !ExtractByRegion;
            m_Hands?.SeatPulse(XRNode.LeftHand);
        }

        public void ToggleShowAll()
        {
            if (!AdvancedEnabled) return;
            ShowAllSystems = !ShowAllSystems;
            // Nine translucent layers is the 20 FPS report. SHOW ALL stays
            // opaque so the extra systems do not veil the frame rate away.
            if (ShowAllSystems && Coloring == ColorMode.Anatomical)
                SetColorMode(ColorMode.Solid);
            ApplyShowAll();
            m_Hands?.SeatPulse(XRNode.LeftHand);
        }

        void ApplyShowAll()
        {
            for (int i = 0; i < m_Slots.Count; i++)
                SetSystemVisible(i, ShowAllSystems || !StartsHidden(m_Slots[i].Mesh.SystemName));
        }

        public void ToggleBurst()
        {
            SetRegionExplosion(Burst3D ? 0f : .5f);
            m_Hands?.SeatPulse(XRNode.LeftHand);
        }

        public void SetBurstAmount(float t) => SetRegionExplosion(t);

        void PlaceBody(Camera head)
        {
            m_AnchorPos = head.transform.position;
            m_AnchorFwd = HeadRig.FlatForward(head.transform);
            ApplyBodyTransform();
        }

        /// <summary>
        /// Re-derives the body's pose from the anchor plus the three things the user can
        /// adjust. The single writer of the root transform, so nothing can move the body
        /// by a route that Recenter does not know how to undo.
        /// </summary>
        Quaternion m_BodyRotationOffset = Quaternion.identity;

        // Preserve a free grab in the same placement state used by sticks/recenter.
        public void SetBodyPose(Vector3 position, Quaternion rotation)
        {
            m_AnchorPos = position - m_AnchorFwd * Reach + Vector3.up * EyeDrop;
            var baseRotation = Quaternion.LookRotation(-m_AnchorFwd, Vector3.up) * Quaternion.Euler(0f, Yaw, 0f);
            m_BodyRotationOffset = Quaternion.Inverse(baseRotation) * rotation;
            ApplyBodyTransform();
            InvalidatePick();
        }

        public void ApplyBodyTransform()
        {
            if (m_Root == null) return;

            m_Root.position = m_AnchorPos + m_AnchorFwd * Reach + Vector3.down * EyeDrop;
            m_Root.rotation = Quaternion.LookRotation(-m_AnchorFwd, Vector3.up)   // face the user
                            * Quaternion.Euler(0f, Yaw, 0f) * m_BodyRotationOffset;
        }

        /// <summary>
        /// Height the figure is scaled to, in metres.
        ///
        /// Set rather than assigned directly, because the scale is not stored on the
        /// transform - it is derived from this and the measured mesh height every time
        /// a system finishes loading. Writing localScale by hand would work until the
        /// next system arrived and then be silently reverted.
        /// </summary>
        public void SetBodyHeight(float metres)
        {
            BodyHeight = Mathf.Clamp(metres, MinBodyHeight, MaxBodyHeight);
            NormaliseScale();
        }

        /// <summary>
        /// Put the body back in front of the user, wherever they are now.
        ///
        /// Placement happens once and then latches, which is right - a body that chases
        /// the head is unusable and one that re-places itself on a tracking blip is
        /// worse. But it left no way to correct a placement at all: walk two metres
        /// away, or start the app facing a wall, and the figure is somewhere behind you
        /// for the rest of the session with no control that can retrieve it. In a
        /// standalone app there is not even a launcher to bounce off. So the latch stays
        /// and this is the deliberate override.
        ///
        /// Scale and layout are untouched: this only moves the root, so a system the
        /// user has dragged aside keeps its relative pose.
        /// </summary>
        public void Recenter()
        {
            var head = HeadRig.FindHeadCamera();
            if (head == null || m_Root == null) return;

            PlaceBody(head);
            SetBodyHeight(DefaultBodyHeight);

            // The board is placed from the head too, and while it is still up it is the
            // thing the user is reading. Left behind it would sit in the old spot saying
            // the load is fine, several metres from the body it describes.
            m_Board?.PlaceInFrontOf(head);

            if (m_Hands != null) m_Hands.SeatPulse(XRNode.LeftHand);
            Debug.Log($"[Anatomy] recentred at {m_Root.position}.");
        }

        /// <summary>
        /// XrHands parents its two controller anchors to the head camera's parent —
        /// the tracking space poses arrive in — and it does that in Awake. Awake can run
        /// before the XR rig's camera is enabled, in which case there is no camera to
        /// find, the anchors are parented to this object at the world origin instead,
        /// and nothing ever re-checks it.
        ///
        /// Everything hand-held then lands near the origin rather than near the hands:
        /// the wrist panel sits on the floor across the room, and both rays start from
        /// the wrong place, so nothing can be hovered, extracted or grabbed. Same class
        /// of fault as the body placement — a rig reference taken before the rig exists —
        /// so it is corrected in the same loop, once the real camera is known.
        /// </summary>
        void EnsureHandSpace(Camera head)
        {
            if (m_Hands == null) return;

            var space = head.transform.parent;
            if (space == null) return;     // no rig to re-parent to; leave it alone

            Reseat(m_Hands.LeftAnchor, space);
            Reseat(m_Hands.RightAnchor, space);
        }

        static void Reseat(Transform anchor, Transform space)
        {
            if (anchor == null || anchor.parent == space) return;

            string was = anchor.parent != null ? anchor.parent.name : "nothing";

            // worldPositionStays false: the pose is a local one and XrHands rewrites
            // it next frame anyway. Preserving the world position would only hold the
            // wrong place for a frame.
            anchor.SetParent(space, false);
            Debug.LogWarning($"[Anatomy] '{anchor.name}' was parented to '{was}' instead of " +
                             $"the tracking space - reseated on '{space.name}'.");
        }

        void BuildLabels(Camera head)
        {
            if (m_Status != null || head == null) return;

            // Slot and size come from HeadHud so this cannot land on top of the perf
            // readout or the exit countdown, which are anchored to the same camera.
            // Alpha lifted from 0.7: the background here is a passthrough room, and
            // faint white over a bright wall is not readable.
            m_Status = HoloFactory.Label(
                head.transform, "Loading anatomy...",
                HeadHud.Slot(HeadHud.Row.Status), HeadHud.SizeOf(HeadHud.Row.Status),
                new Color(1f, 1f, 1f, 0.92f), TextAlignmentOptions.Right);
            m_Status.gameObject.name = "Anatomy Status";

            m_Label = HoloFactory.Label(
                transform, "", Vector3.zero, 0.030f, Color.white, TextAlignmentOptions.Center);
            m_Label.gameObject.name = "Structure Label";
            m_Label.gameObject.SetActive(false);
        }

        /// <summary>
        /// The whole import, wrapped so it cannot fail quietly.
        ///
        /// This is called from an async void Start, where an escaping exception is
        /// logged to a console nobody wearing the headset can see and then simply stops
        /// the load. The scene keeps running, at full frame rate, with nothing in it.
        /// Every failure here has to end up on the board instead.
        /// </summary>
        async Task LoadAll()
        {
            try
            {
                await LoadAllInner();
            }
            catch (System.Exception e)
            {
                string what = AnatomyLibrary.Ascii($"{e.GetType().Name}: {e.Message}");
                Debug.LogError($"[Anatomy] load aborted - {what}\n{e}");

                m_Board?.Fail($"LOAD ABORTED - {what}");
                m_Board?.Finish("load aborted", 0);   // Fail owns the text; this tears down
                if (m_Status != null) m_Status.text = "Anatomy load failed.";
            }
        }

        /// <summary>
        /// One system, ready to load: its name, how many structures it promises, and the
        /// call that produces it.
        ///
        /// The two tiers differ only in where the bytes come from and how the combine is
        /// paid for; the loop that drives them - board rows, progress text, scale
        /// normalisation, problem counting - is identical and was worth not writing
        /// twice. Nothing after this point knows which tier it is running.
        /// </summary>
        readonly struct SystemPlan
        {
            public readonly string Name;
            public readonly int Expected;
            public readonly System.Func<System.Action<SystemLoad>, Task<SystemMesh>> Build;

            public SystemPlan(string name, int expected,
                              System.Func<System.Action<SystemLoad>, Task<SystemMesh>> build)
            {
                Name = name; Expected = expected; Build = build;
            }
        }

        /// <summary>The nine systems of the combined tier, or null with the board told why.</summary>
        async Task<List<SystemPlan>> PlanCombined()
        {
            var atlas = RegionKey.Contains("+")?await AnatomyShared.SelectionAtlas(RegionKey.Split('+')):await AnatomyCombined.LoadAtlas();
            if (atlas == null)
            {
                m_Board?.Fail("combined atlas could not be read");
                m_Board?.Finish("no atlas", 0);
                if (m_Status != null) m_Status.text = "Anatomy assets not found.";
                return null;
            }

            var clipVolumes=WholeParts||RegionNavigation?null:AnatomyRegionClip.For(RegionKey);
            var plan = new List<SystemPlan>();
            for (int i = 0; i < atlas.systems.Length; i++)
            {
                int index = i;
                plan.Add(new SystemPlan(
                    atlas.systems[i].name, atlas.systems[i].structures,
                    async p => await AnatomyRegionClip.Apply(await AnatomyCombined.BuildSystem(atlas, index, p),atlas.wholeViscera&&atlas.systems[index].id==8?null:clipVolumes,AnatomyRegionClip.CompleteStructures(atlas,atlas.systems[index].id))));
            }

            m_Board?.Note($"{atlas.structures.Length} structures in {atlas.systems.Length} systems");
            return plan;
        }

        /// <summary>The same nine, assembled on the device from 2,904 files.</summary>
        async Task<List<SystemPlan>> PlanIndividual()
        {
            var load = await AnatomyLibrary.LoadManifest();
            var manifest = load.Manifest;

            if (!load.Ok)
            {
                m_Board?.Fail(AnatomyLibrary.Ascii(load.Error ?? "manifest could not be read"));
                m_Board?.Finish("no manifest", 0);   // Fail owns the text; this tears down
                if (m_Status != null) m_Status.text = "Anatomy assets not found.";
                return null;
            }

            // Distinct systems, in manifest order, with the structure count each one is
            // promising. The board needs the totals before the first file is touched,
            // otherwise the first minute is a progress display that cannot say what it
            // is progressing towards.
            var systems = new List<string>();
            var expected = new List<int>();

            foreach (var o in manifest.objects)
            {
                int at = systems.IndexOf(o.system);
                if (at < 0) { systems.Add(o.system); expected.Add(1); }
                else expected[at]++;
            }

            var plan = new List<SystemPlan>();
            for (int i = 0; i < systems.Count; i++)
            {
                string name = systems[i];
                int index = i;
                plan.Add(new SystemPlan(name, expected[i],
                    p => AnatomyLibrary.BuildSystem(manifest, name, index, p)));
            }

            m_Board?.Note($"{manifest.objects.Length} structures in {systems.Count} systems");
            return plan;
        }

        /// <summary>
        /// Quest and Editor use the preserved combined atlas. The further-reduced
        /// anatomy-mobile export is retained for history but is not selected here.
        /// The legacy desktop tier remains explicit; desktop builds belong to the
        /// user's separate PCVR project.
        /// </summary>
        void ResolveTier()
        {
            Tier = DataTier.Combined;
            // Navigation groups share one whole-body selector; only detail indexes differ.
            AnatomyCombined.Root = "anatomy-regions/" + (RegionNavigation ? "overview" : RegionKey);
            Debug.Log($"[Anatomy] region={RegionKey} root={AnatomyCombined.Root}");
        }

        async Task LoadAllInner()
        {
            // Load time is the number this app is judged on before anything else, and it
            // is the one thing a screenshot cannot show. Measured here rather than
            // inferred from timestamps in the log, which only ever gave a lower bound.
            float startedAt = Time.realtimeSinceStartup;

            ResolveTier();
            var plan = Tier == DataTier.Individual ? await PlanIndividual() : await PlanCombined();
            if (plan == null) return;      // the failure is already on the board

            var rows = new List<int>();    // board row per system index, -1 if skipped
            for (int i = 0; i < plan.Count; i++)
                rows.Add(ShouldAutoLoad(plan[i].Name)
                    ? m_Board?.AddRow(Short(plan[i].Name), plan[i].Expected) ?? -1
                    : -1);

            for (int i = 0; i < plan.Count; i++)
            {
                string system = plan[i].Name;
                if (!ShouldAutoLoad(system)) continue;

                int row = rows[i];
                float systemStartedAt = Time.realtimeSinceStartup;
                if (m_Status != null) m_Status.text = $"Loading {Short(system)}...";

                var built = await plan[i].Build(
                    p =>
                    {
                        m_Board?.SetRow(row, p);
                        if (m_Status != null && p.Expected > 0)
                            m_Status.text = $"{Short(system)}  {p.Done * 100f / p.Expected:0}%" +
                                            $"\n<size=60%>{p.Current}</size>";
                    });

                if (built == null)
                {
                    m_Problems++;
                    m_Board?.FailRow(row, "no structures listed");
                    continue;
                }

                if(built.RegionCropped&&built.FaceCount==0){m_Board?.CompleteRow(row,0,0,0,null,0);continue;}

                // An empty vertex buffer is the failure this module actually shipped:
                // structures counted, triangles counted, nothing drawn. Counted as a
                // problem in its own right so the board stays up long enough to say so.
                if (built.Failed > 0 || built.Mesh == null || built.Mesh.vertexCount == 0)
                    m_Problems++;

                if (this == null) { if (built.Mesh != null) Destroy(built.Mesh); return; }
                AddSystem(built);

                // Scale and centre now, not once at the end. Every system arrives at the
                // raw scale and origin of its source GLB, and the first of nine takes
                // long enough on its own that "correct only after all nine" means the
                // body is wrong for as long as anyone is prepared to watch it. Doing it
                // per system means whatever has arrived is always a correctly sized body.
                NormaliseScale();

                m_Board?.CompleteRow(row, built.Structures.Count, built.FaceCount,
                                     built.Failed, built.FirstError,
                                     built.Mesh != null ? built.Mesh.vertexCount : 0);

                Debug.Log($"[Anatomy] {Short(system)} ready in " +
                          $"{Time.realtimeSinceStartup - systemStartedAt:0.00}s.");
            }

            int structures = 0, tris = 0, verts = 0;
            foreach (var slot in m_Slots)
            {
                structures += slot.Mesh.Structures.Count;
                tris += slot.Mesh.FaceCount;
                verts += slot.Mesh.Mesh != null ? slot.Mesh.Mesh.vertexCount : 0;
            }

            // How much of the body the functional mapping actually accounts for.
            //
            // This number cannot be worked out anywhere but here. The classifier is a set
            // of rules over structure names, and the names live in a manifest that is only
            // on the device - so the only honest measure of whether the feature works is
            // the count it produces against the real data, and the only place that count
            // can be read is a panel in the headset. Reported as classified-of-total so a
            // bad rule shows up as a number rather than as a functional system that
            // quietly happens to be empty.
            CountFunctional(out int classified, out int unclassified);
            m_FunctionalSummary = $"{classified}/{classified + unclassified} classified";

            // Loaded and shown are different numbers, and saying only one of them reads as
            // a partial load.
            //
            // Two of the nine layers start switched off - insertions and regions, which
            // between them contribute the most veil for the least anatomy - so a body that
            // has loaded perfectly shows seven. Reported as "9 systems (2 hidden)" because
            // "7 systems" against an atlas that says nine looks exactly like two files
            // having failed, and there is no way from inside the headset to tell the
            // difference.
            int shown = 0;
            for (int i = 0; i < m_Slots.Count; i++) if (IsSystemVisible(i)) shown++;
            int hidden = m_Slots.Count - shown;

            if (m_Status != null)
            {
                // Two short lines rather than one long one. A single 38-character row at
                // this size is nearly half a metre wide at the HUD's depth, and being
                // right-aligned it reaches back across the figure however far right the
                // margin is moved.
                m_Status.text = $"{structures} structures\n" +
                                $"<size=70%><alpha=#99>{m_Slots.Count} systems" +
                                (hidden > 0 ? $" ({hidden} hidden)" : string.Empty) +
                                $" - {tris / 1000}k tris<alpha=#FF></size>";
                Invoke(nameof(HideStatus), 4f);
            }

            // Vertices in the summary as well as triangles. The pair is the whole tell:
            // structures and triangles can both look healthy over a mesh with no
            // vertices in it, and that combination draws precisely nothing.
            Debug.Log($"[Anatomy] loaded {m_Slots.Count} systems ({shown} shown, {hidden} " +
                      $"hidden at start), {structures} structures, " +
                      $"{verts:N0} verts, {tris:N0} tris, {m_Problems} problem(s) " +
                      $"in {Time.realtimeSinceStartup - startedAt:0.0}s ({Tier} tier).");
            Debug.Log($"[Anatomy] functional mapping: {classified} classified, " +
                      $"{unclassified} unclassified.\n{FunctionalBreakdown()}");

            // The names that fell through, not just how many. A coverage number says the
            // mapping is imperfect; the list says which line of AnatomyFunction.Rules to
            // add a keyword to. Capped because logcat throttles, and because the first
            // forty are enough to see the pattern - they are usually all one organ group
            // nobody wrote a rule for.
            if (unclassified > 0) Debug.Log($"[Anatomy] unclassified:\n{UnclassifiedSample(40)}");

            m_Board?.Note($"functional: {m_FunctionalSummary}");
            m_Board?.Finish($"{m_Slots.Count} systems" +
                            (hidden > 0 ? $" ({hidden} hidden)" : string.Empty) +
                            $" - {structures} parts - {tris / 1000}k tris",
                            m_Problems);
        }

        /// <summary>Classified/unclassified across every loaded structure.</summary>
        void CountFunctional(out int classified, out int unclassified)
        {
            classified = 0;
            unclassified = 0;

            foreach (var slot in m_Slots)
                for (int i = 0; i < slot.Count && i < slot.Functional.Length; i++)
                {
                    if (slot.Functional[i] == AnatomyFunction.Unclassified) unclassified++;
                    else classified++;
                }
        }

        /// <summary>Per-functional-system counts, for the log. Auditing needs the shape,
        /// not just the total - one rule swallowing half the body looks fine in a
        /// coverage percentage and obviously wrong in a breakdown.</summary>
        string FunctionalBreakdown()
        {
            var counts = new int[AnatomyFunction.Count];
            foreach (var slot in m_Slots)
                for (int i = 0; i < slot.Count && i < slot.Functional.Length; i++)
                    counts[slot.Functional[i]]++;

            var sb = new System.Text.StringBuilder();
            for (int f = 0; f < counts.Length; f++)
                sb.AppendLine($"  {AnatomyFunction.NameOf(f),-16} {counts[f]}");
            return sb.ToString();
        }

        /// <summary>The first few structures no rule claimed, with their source folder.</summary>
        string UnclassifiedSample(int max)
        {
            var sb = new System.Text.StringBuilder();
            int shown = 0;

            foreach (var slot in m_Slots)
                for (int i = 0; i < slot.Count && i < slot.Functional.Length; i++)
                {
                    if (slot.Functional[i] != AnatomyFunction.Unclassified) continue;
                    if (shown++ >= max) return sb.Append("  ...").ToString();

                    var e = slot.Mesh.Structures[i];
                    sb.AppendLine($"  [{e.system}] {e.name}");
                }

            return sb.ToString();
        }

        /// <summary>Coverage, in words, for the wrist panel.</summary>
        public string FunctionalSummary => m_FunctionalSummary;
        string m_FunctionalSummary = "not classified yet";

        public int FunctionalOf(int sysIndex, int structureId)
        {
            if (sysIndex < 0 || sysIndex >= m_Slots.Count) return AnatomyFunction.Unclassified;

            var slot = m_Slots[sysIndex];
            return structureId >= 0 && structureId < slot.Functional.Length
                ? slot.Functional[structureId]
                : AnatomyFunction.Unclassified;
        }

        /// <summary>Structures the mapping put in one functional system, across all sources.</summary>
        public int FunctionalCount(int functional)
        {
            int n = 0;
            foreach (var slot in m_Slots)
                for (int i = 0; i < slot.Count && i < slot.Functional.Length; i++)
                    if (slot.Functional[i] == functional) n++;
            return n;
        }

        /// <summary>How many functional groups are currently shown. -1 means all.</summary>
        public int Filter
        {
            get
            {
                if (m_FunctionalOn == null) return -1;
                int on = 0, last = -1;
                for (int i = 0; i < m_FunctionalOn.Length; i++)
                    if (m_FunctionalOn[i]) { on++; last = i; }
                if (on == 0 || on == m_FunctionalOn.Length) return -1;
                return on == 1 ? last : -2;
            }
        }

        bool[] m_FunctionalOn;

        public bool IsFunctionalOn(int functional)
        {
            EnsureFunctionalOn();
            return functional >= 0 && functional < m_FunctionalOn.Length && m_FunctionalOn[functional];
        }

        void EnsureFunctionalOn()
        {
            if (m_FunctionalOn != null && m_FunctionalOn.Length == AnatomyFunction.Count) return;
            m_FunctionalOn = new bool[AnatomyFunction.Count];
            for (int i = 0; i < m_FunctionalOn.Length; i++) m_FunctionalOn[i] = true;
        }

        /// <summary>Toggle one functional group. Several can be on at once.</summary>
        public void SetAllFunctional(bool on)
        {
            EnsureFunctionalOn();
            for (int i = 0; i < m_FunctionalOn.Length; i++) m_FunctionalOn[i] = on;
            ApplyFunctionalFilter();
            m_Hands?.SeatPulse(XRNode.LeftHand);
        }

        public void ToggleFunctional(int functional)
        {
            EnsureFunctionalOn();
            if (functional < 0 || functional >= m_FunctionalOn.Length) return;
            m_FunctionalOn[functional] = !m_FunctionalOn[functional];
            ApplyFunctionalFilter();
            m_Hands?.SeatPulse(XRNode.LeftHand);
        }

        /// <summary>Kept so older call sites still compile. Toggles one group.</summary>
        public void IsolateFunctional(int functional) => ToggleFunctional(functional);

        public bool CoveringFasciaVisible { get; private set; } = true;
        public static bool IsCoveringFasciaName(string name) =>
            !string.IsNullOrEmpty(name) &&
            name.IndexOf("fascia", System.StringComparison.OrdinalIgnoreCase) >= 0 &&
            name.IndexOf("fasciae", System.StringComparison.OrdinalIgnoreCase) < 0;
        public static bool IsSuperficialSheathName(string name) =>
            IsCoveringFasciaName(name) ||
            (!string.IsNullOrEmpty(name) &&
             (name.IndexOf("iliotibial tract", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
              name.IndexOf("gluteal aponeurosis", System.StringComparison.OrdinalIgnoreCase) >= 0));

        public void SetCoveringFasciaVisible(bool visible)
        {
            if (CoveringFasciaVisible == visible) return;
            CoveringFasciaVisible = visible;
            ApplyFunctionalFilter();
        }
        public void ToggleCoveringFascia() => SetCoveringFasciaVisible(!CoveringFasciaVisible);

        void ApplyFunctionalFilter()
        {
            EnsureFunctionalOn();
            bool anyOff = false;
            for (int i = 0; i < m_FunctionalOn.Length; i++)
                if (!m_FunctionalOn[i]) { anyOff = true; break; }

            foreach (var slot in m_Slots)
            {
                bool anyKept = false, changed = false;
                for (int i = 0; i < slot.FilteredOut.Length; i++)
                {
                    int fn = i < slot.Functional.Length ? slot.Functional[i] : AnatomyFunction.Unclassified;
                    bool hide = (anyOff && fn >= 0 && fn < m_FunctionalOn.Length && !m_FunctionalOn[fn]) ||
                        (!CoveringFasciaVisible && i < slot.Mesh.Structures.Count && IsCoveringFasciaName(slot.Mesh.Structures[i].name)) ||
                        (BiomechanicsActive && i < slot.Mesh.Structures.Count && IsBiomechanicsFilteredOut(slot.Mesh.SystemName, slot.Mesh.Structures[i].name)) ||
                        (MacroOrganFocusActive && i < slot.Mesh.Structures.Count && IsMacroOrganFilteredOut(slot.Mesh.SystemName, slot.Mesh.Structures[i].name));
                    changed |= slot.FilteredOut[i] != hide;
                    slot.FilteredOut[i] = hide;
                    if (!hide) anyKept = true;
                }
                slot.FilteredWholesale = (anyOff || !CoveringFasciaVisible || BiomechanicsActive || MacroOrganFocusActive) && !anyKept;
                // Unchanged systems retain their mesh, collider and revision.
                if(changed)PushState(slot);
                PushVisibility(slot);
            }
        }

        void HideStatus()
        {
            if (m_Status != null) m_Status.gameObject.SetActive(false);
        }

        bool StartsHidden(string system)
        {
            if (HiddenAtStart == null || string.IsNullOrEmpty(system)) return false;

            foreach (var prefix in HiddenAtStart)
                if (!string.IsNullOrEmpty(prefix) &&
                    system.StartsWith(prefix, System.StringComparison.Ordinal)) return true;
            return false;
        }

        bool ShouldAutoLoad(string system)
        {
            if (AutoLoad == null || AutoLoad.Length == 0) return true;   // all nine

            foreach (var prefix in AutoLoad)
                if (system.StartsWith(prefix, System.StringComparison.Ordinal)) return true;
            return false;
        }

        static string Short(string system)
        {
            int colon = system.IndexOf(':');
            return colon >= 0 && colon + 2 < system.Length ? system.Substring(colon + 2) : system;
        }

        /// <summary>Name that fits above a 30 cm column during the grip fan.</summary>
        static string LayerCaption(string system) => Short(system) switch
        {
            "Skeletal system" => "Skeletal",
            "Muscular insertions" => "Insertions",
            "Joints" => "Joints",
            "Muscular system" => "Muscular",
            "Cardiovascular system" => "Vessels",
            "Lymphoid organs" => "Lymphoid",
            "Nervous system & Sense organs" => "Nervous",
            "Visceral systems" => "Visceral",
            "Regions of human body" => "Regions",
            _ => AnatomyLibrary.Ascii(Short(system), 14),
        };

        /// <summary>
        /// Brings one system into the scene, all at once or not at all.
        ///
        /// The object used to be parented to the body and left drawing while the collider
        /// cooked on a worker thread - tens of seconds for muscular - and only afterwards
        /// added to the lists. For that whole window the body had a child that no list
        /// knew about: it drew, it could not be hovered or grabbed because it had no
        /// collider yet, and every loop bounded by min(childCount, listCount) skipped it,
        /// so it sat still while the explode fanned everything else apart. Building it
        /// inactive and attaching it in the same breath as its slot means a system is
        /// either completely present or not present, and there is no third state for the
        /// rest of the module to trip over.
        /// </summary>
        void AddSystem(SystemMesh sys)
        {
            var go = new GameObject(Short(sys.SystemName));
            go.SetActive(false);

            // Add the empty collider before the MeshFilter: Unity otherwise assigns
            // the filter's source mesh automatically when adding a MeshCollider.
            var col = go.AddComponent<MeshCollider>();
            col.enabled = false;
            col.convex = false;

            go.AddComponent<MeshFilter>().sharedMesh = sys.Mesh;

            var mr = go.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;

            var shader = Shader.Find("Anatomy/Structure");
            var mat = new Material(shader) { name = $"Anatomy_{sys.SystemIndex:00}" };
            float alpha = sys.SystemName.StartsWith("1:") ? 0.95f
                        : sys.SystemName.StartsWith("5:") ? 0.92f
                        : sys.SystemName.StartsWith("6:") ? 0.90f
                        : sys.SystemName.StartsWith("7:") ? 0.90f
                        : 0.62f;
            mat.SetFloat(AlphaId, alpha);
            // Object-space inflate so thin tubes stay visible at 20 cm.
            // Nerves only, and a little. Lymph grow turned nodes into blobs.
            float grow = sys.SystemName.StartsWith("7:") ? 0.0028f
                       : sys.SystemName.StartsWith("5:") ? 0.0016f
                       : 0f;
            // Geometry must match the collider; stylised tube inflation is lab-only.
            mat.SetFloat(GrowId, 0f); // Preserve source geometry and exact raycast alignment.
            mat.SetFloat(HighlightIdProp, -1f);
            mat.SetFloat(IsolateIdProp, -1f);

            // Visibility state, one texel per structure. Point filtering and clamp:
            // any bleed between texels would hide a neighbouring structure.
            var state = new Texture2D(Mathf.Max(sys.Structures.Count, 1), 1,
                                      TextureFormat.R8, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                name = $"AnatomyState_{sys.SystemIndex:00}"
            };
            var clear = new Color[state.width];
            for (int p = 0; p < clear.Length; p++) clear[p] = Color.black;
            state.SetPixels(clear);
            state.Apply(false);

            mat.SetTexture(StateTexProp, state);
            mat.SetFloat(StateCountProp, state.width);

            // Companion palette, same indexing. Point filtering again: any bleed
            // between texels would tint the neighbouring structure.
            var palette = new Texture2D(state.width, 1, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                name = $"AnatomyPalette_{sys.SystemIndex:00}"
            };
            mat.SetTexture(PaletteTexProp, palette);
            mat.SetFloat(UsePaletteProp, 0f);

            mr.sharedMaterial = mat;

            // Prepare collision only when this system becomes visible. The display
            // topology path bakes the exact pick mesh off-thread before enabling it.
            // Cooking the unfiltered source here duplicated that work for the active
            // system and eagerly cooked all eight hidden systems during startup.
            // The collider stays empty until RefreshVisibleGeometry publishes it.

            int n = Mathf.Max(sys.Structures.Count, 1);
            var slot = new SystemSlot
            {
                Mesh = sys,
                Root = go.transform,
                Renderer = mr,
                Collider = col,
                Filter = go.GetComponent<MeshFilter>(),
                SourceTriangles = sys.Mesh.triangles,
                PickIds = sys.TriangleToStructure,
                Material = mat,
                StateTex = state,
                PaletteTex = palette,
                HomeAlpha = alpha,
                HomePosition = m_LayoutOffset,
                Extracted = new bool[n],
                FilteredOut = new bool[n],
                Functional = AnatomyFunction.ClassifySystem(sys),
                Presentation = InitialLayerState(sys.SystemName, RegionNavigation),
                UserVisible = InitialLayerState(sys.SystemName, RegionNavigation) != AnatomyLayerState.Hidden &&
                              (!SingleSystemMode || m_Slots.Count == m_ActiveSystem),
            };

            // Parent, place and reveal in one step, then publish the slot. Nothing
            // outside this method ever sees a half-attached system.
            go.transform.SetParent(m_Root, false);
            go.transform.localPosition = slot.HomePosition;
            m_Slots.Add(slot);
            go.SetActive(true);
            if (!CoveringFasciaVisible)
            {
                for (int i = 0; i < slot.FilteredOut.Length && i < sys.Structures.Count; i++)
                    slot.FilteredOut[i] = IsCoveringFasciaName(sys.Structures[i].name);
            }
            PushVisibility(slot);
            PushSurface(slot);
            HideLeftovers(slot);
            PushState(slot);
        }

        static void HideLeftovers(SystemSlot slot)
        {
            // Non-anatomical Blender annotation meshes are excluded by the regional exporter.
            // Every exported anatomical structure remains available here.
        }

        /// <summary>Scale the whole body to a sane physical height once loaded.</summary>
        void NormaliseScale()
        {
            if (MovementActive) { NormaliseMovement(); return; }
            if (m_Slots.Count == 0) return;

            // Work in the root's LOCAL space throughout.
            //
            // The previous version measured world-space renderer bounds, changed the
            // root scale, and only then converted the centre to local — so the
            // conversion used the new scale against a measurement taken under the old
            // one. Every system got recentred by a wrong offset, which is why the body
            // arrived shifted off its placement point.
            //
            // Mesh bounds are already in the child's local space and every system
            // shares the body origin, so combining them needs no world round-trip and
            // no ordering against the scale change.
            var local = new Bounds();
            bool first = true;

            if (MacroOrganFocusActive)
            {
                foreach (var slot in m_Slots)
                {
                    var sys = slot.Mesh;
                    if (sys?.Mesh == null || sys.Mesh.vertexCount == 0 || !slot.UserVisible || slot.FilteredWholesale) continue;
                    for (int i = 0; i < sys.Structures.Count && i < sys.StructureBounds.Count; i++)
                    {
                        if (i < slot.FilteredOut.Length && slot.FilteredOut[i]) continue;
                        var b = sys.StructureBounds[i];
                        if (b.size.sqrMagnitude < 1e-10f) continue;
                        if (first) { local = b; first = false; }
                        else local.Encapsulate(b);
                    }
                }
            }

            if (first)
            {
                foreach (var slot in m_Slots)
                {
                    var mesh = slot.Mesh?.Mesh;
                    if (mesh == null) continue;
                    if (mesh.vertexCount == 0) continue;

                    var b = mesh.bounds;
                    if (first) { local = b; first = false; }
                    else local.Encapsulate(b);
                }
            }

            if (first) return;                       // nothing measurable yet

            float height = Mathf.Max(local.size.x, Mathf.Max(local.size.y, local.size.z));
            float wanted = Mathf.Max(BodyHeight, 0.05f);
            float minHeight = MacroOrganFocusActive ? 0.005f : 0.02f;

            if (height < minHeight)
            {
                Debug.LogError($"[Anatomy] body measures {height:0.####} units tall - refusing to " +
                               $"scale by {wanted / Mathf.Max(height, 1e-6f):0} and leaving it at 1:1.");
                m_Board?.Fail($"BODY MEASURES {height:0.####} UNITS - NOT SCALED");
                m_Root.localScale = Vector3.one;
            }
            else
            {
                m_Root.localScale = Vector3.one * (wanted / height);
            }

            // One shared offset, applied identically to every system, so they stay in
            // register with each other while the body as a whole is centred.
            m_LayoutOffset = -local.center;
            AnatomyLibrary.RegionMidX = local.center.x;

            // The home pose is written from the layout, never read back off the live
            // transform.
            //
            // This is the shuffle. The old version asked each child where it currently
            // was and stored that as home - but this runs once per system, nine times,
            // spread over the minutes the set takes to stream in, and the explode is
            // writing every child's localPosition on every frame of that. Squeeze the
            // grip while a system happens to finish loading and the fanned-out offsets
            // were captured as the resting layout, permanently: the body then "rested"
            // in pieces and no amount of releasing the grip brought it back, because the
            // place it was going back to was already wrong. Whether it happened at all
            // depended on the timing of a disk read against a button, which is exactly
            // the "sometimes" in the report.
            //
            // A layer the user has deliberately dragged keeps its pose - that is what the
            // flag is for, and it is set by exactly one method.
            foreach (var slot in m_Slots)
            {
                if (slot.PoseIsUserSet) continue;
                slot.HomePosition = m_LayoutOffset;
                slot.HomeRotation = Quaternion.identity;
                if (slot.Root != HeldSystem)
                {
                    slot.Root.localPosition = slot.HomePosition;
                    slot.Root.localRotation = slot.HomeRotation;
                }
            }
        }

        /// <summary>
        /// Records where a system was left after a whole-system drag, so the explode
        /// fans out from there instead of hauling it back.
        ///
        /// Without this the drag was silently undone. AnatomyGrab suppressed the explode
        /// while dragging and cleared the suppression on release - and on the very next
        /// frame the explode ran with the grip open, took its "nothing to do" branch and
        /// wrote every child back to its home position. The layer you had just moved
        /// aside snapped back one frame after you let go of it, which looked like the
        /// grab had failed rather than like it had been overwritten.
        /// </summary>
        public void CommitSystemPose(Transform system)
        {
            if (system == null || m_Root == null) return;

            foreach (var slot in m_Slots)
            {
                if (slot.Root != system) continue;

                slot.HomePosition = system.localPosition;
                slot.HomeRotation = system.localRotation;
                slot.PoseIsUserSet = true;
                return;
            }
        }

        /// <summary>Index of the system a transform belongs to, or -1.</summary>
        int SlotIndexOf(Transform system)
        {
            for (int i = 0; i < m_Slots.Count; i++)
                if (m_Slots[i].Root == system) return i;
            return -1;
        }

        /// <summary>
        /// True while AnatomyGrab is dragging this layer, so the explode leaves it alone.
        /// Set by the grab on the frame it takes hold, read only from LateUpdate.
        /// </summary>
        public Transform HeldSystem { get; set; }

        /// <summary>
        /// What the right-hand ray is on this frame. One resolution, shared by hover,
        /// extraction and the whole-system drag.
        /// </summary>
        public readonly struct RayPick
        {
            /// <summary>
            /// The wrist row under the ray. Carried here rather than resolved again by
            /// the menu: the menu used its own 2.5 m raycast against the viewer's 3 m
            /// one, so between those two distances the viewer refused to grab because it
            /// could see a panel row while the menu refused to activate because it could
            /// not. Both halves of the control were dead and neither said why.
            /// </summary>
            public readonly WristRowTag Row;

            public readonly ExtractedPiece Piece;
            public readonly ClipHandle Clip;
            public readonly int System;         // -1 when the ray is not on the body
            public readonly int Structure;
            public readonly Transform SystemRoot;
            public readonly Vector3 Point;

            /// <summary>
            /// Metres along the ray to <see cref="Point"/>, and zero when the ray is on
            /// nothing at all.
            ///
            /// Carried rather than recomputed from Point, because a pick that hit nothing
            /// has Point at the origin and "distance to the origin" is a plausible-looking
            /// number that means nothing. The pointer needs one flag for "is there
            /// anything under the ray", and this is it.
            /// </summary>
            public readonly float Distance;
            public readonly int Triangle;

            public RayPick(WristRowTag row, ExtractedPiece piece, int system, int structure,
                           Transform systemRoot, Vector3 point, float distance, int triangle = -1,
                           ClipHandle clip = null)
            {
                Row = row; Piece = piece; Clip = clip; System = system;
                Structure = structure; SystemRoot = systemRoot; Point = point;
                Distance = distance; Triangle = triangle;
            }

            /// <summary>The panel owns the input; nothing else may act on it.</summary>
            public bool WristRow => Row != null;

            public bool OnBody => Distance > 0 && System >= 0 && Structure >= 0;
        }

        [Header("Aim")]
        [Tooltip("Depth window behind the first system hit inside which a smaller, more " +
                 "specific structure is preferred over a larger enclosing one.")]
        public float OverlapWindow = 0.25f;

        /// <summary>
        /// This frame's pick. Resolved on the first read of each frame and cached, so
        /// every consumer gets the same answer however the components happen to be
        /// ordered.
        ///
        /// Assigning it from Update instead would have worked only while this component's
        /// Update ran before the grab's and the menu's, which is true today because the
        /// scene builder adds them in that order and false the moment anyone reorders
        /// them. Nothing about a shared ray needs to depend on that.
        /// </summary>
        public RayPick Pick
        {
            get
            {
                if (m_PickFrame == Time.frameCount) return m_Pick;

                m_PickFrame = Time.frameCount;
                m_Pick = ResolvePick();
                return m_Pick;
            }
        }

        RayPick m_Pick;
        int m_PickFrame = -1;

        // 32 is comfortably past the nine systems plus whatever pieces are in the way;
        // RaycastNonAlloc silently truncates rather than growing, so this is sized for
        // the worst case rather than the typical one.
        readonly RaycastHit[] m_HitBuffer = new RaycastHit[32];

        /// <summary>
        /// Resolves the ray to exactly one target, by an explicit and inspectable rule.
        ///
        /// This is the "one in ten" bug. Everything used plain Physics.Raycast, which
        /// returns the nearest collider and nothing else - and the nine systems are not
        /// laid out side by side, they are nested inside one another. "Regions of human
        /// body" is a set of enclosing shells around the whole figure, drawn at 0.62
        /// alpha so it is nearly invisible, and it is in front of everything. Pointing at
        /// a kidney and pulling the trigger therefore resolved to whichever shell the ray
        /// happened to cross first, so the label named a region, extraction pulled out a
        /// region, and it looked like the grab had missed. Which one won came down to
        /// millimetres of aim, which is what "don't know what's random" is describing.
        ///
        /// The rule: take every hit, nearest first. A wrist row beats everything, because
        /// a control surface in your hand must not be shot through. An extracted piece
        /// beats the body, because it is a discrete object you have already chosen. Among
        /// the body's own overlapping shells, prefer the *smallest* structure within
        /// OverlapWindow of the nearest hit - the enclosing region is by definition
        /// larger than the organ inside it, so specificity is the honest tie-break and it
        /// needs no hardcoded list of which systems are allowed to win.
        /// </summary>
        RayPick ResolvePick()
        {
            if (m_Hands == null || !m_Hands.Interaction.Tracked || m_Hands.InteractionAim == null)
                return default;

            // The AIM pose, not the device pose.
            //
            // This used to raycast along RightAnchor.forward, which is the grip pose - the
            // axis of the controller's handle, which sits tens of degrees above the
            // direction the controller visually points. Every pick therefore landed high
            // and to the far side of what was aimed at, and with no ray drawn anywhere the
            // only symptom was that pointing at one structure selected a different one
            // somewhere above it. See XrHands.AimTiltFallback.
            Vector3 origin = m_Hands.InteractionAim.position;
            Vector3 dir = m_Hands.InteractionAim.forward;

            int count = Physics.RaycastNonAlloc(origin, dir, m_HitBuffer, GrabRange);
            if (count <= 0) return default;

            float bestWrist = float.MaxValue, bestPiece = float.MaxValue;
            WristRowTag row = null;
            ExtractedPiece piece = null;
            int bestPieceTri = -1, bestWristTri = -1;
            ClipHandle clip = null;
            float bestClip = float.MaxValue;

            int bestSys = -1, bestStruct = -1;
            float bestSysDist = float.MaxValue, bestBodyDistance = float.MaxValue;
            Vector3 bestPoint = Vector3.zero;
            float bestDist = 0f;
            Transform bestRoot = null;

            // Two passes, because the depth window has to be measured against the nearest
            // body hit and that is not known until every hit has been seen.
            for (int i = 0; i < count; i++)
            {
                var h = m_HitBuffer[i];
                if (h.transform == null) continue;

                var tag = h.transform.GetComponentInParent<WristRowTag>();
                if (tag != null)
                {
                    if (h.distance < bestWrist) { bestWrist = h.distance; row = tag; bestWristTri = h.collider is MeshCollider ? h.triangleIndex : -1; }
                    continue;
                }

                var p = h.transform.GetComponentInParent<ExtractedPiece>();
                if (p != null)
                {
                    if (h.distance < bestPiece)
                    {
                        bestPiece = h.distance;
                        piece = p;
                        // A box (sci-cube padding, CornerBounds) reports triangle 0,
                        // which is some other structure's first face. Only a
                        // MeshCollider triangle is a real member id.
                        bestPieceTri = h.collider is MeshCollider ? h.triangleIndex : -1;
                    }
                    continue;
                }

                var ch = h.transform.GetComponentInParent<ClipHandle>();
                if (ch != null)
                {
                    if (h.distance < bestClip) { bestClip = h.distance; clip = ch; }
                    continue;
                }

                int s = SlotIndexOf(h.transform);
                if (s < 0) continue;

                bestSysDist = Mathf.Min(bestSysDist, h.distance);
            }

            if (row != null && bestWrist <= bestPiece && bestWrist <= bestSysDist && bestWrist <= bestClip)
                return new RayPick(row, null, -1, -1, null, origin + dir * bestWrist, bestWrist, bestWristTri);

            if (clip != null && bestClip <= bestPiece && bestClip <= bestSysDist)
                return new RayPick(null, null, -1, -1, null, origin + dir * bestClip, bestClip, clip: clip);

            if (piece != null && bestPiece <= bestSysDist)
                return new RayPick(null, piece, -1, -1, null, origin + dir * bestPiece, bestPiece, bestPieceTri);

            // Keep shared UI/guide hits above; unchosen adult world geometry is not pickable.
            if(AdultSelectionPending)return default;

            float bestAnatomicalSysDist = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                var h = m_HitBuffer[i];
                if (h.transform == null) continue;
                int s = SlotIndexOf(h.transform);
                if (s < 0) continue;
                string sysName = m_Slots[s].Mesh?.SystemName;
                if (!RegionNavigation && !string.IsNullOrEmpty(sysName) && sysName.StartsWith("9:", System.StringComparison.Ordinal))
                    continue;
                bestAnatomicalSysDist = Mathf.Min(bestAnatomicalSysDist, h.distance);
            }
            if (bestAnatomicalSysDist < float.MaxValue)
                bestSysDist = bestAnatomicalSysDist;

            for (int i = 0; i < count; i++)
            {
                var h = m_HitBuffer[i];
                // Window scales with the figure. 25 cm on a 30 cm body is the whole
                // figure, so the smallest structure anywhere on it would win every pick.
                float window = Mathf.Clamp(OverlapWindow * (BodyHeight / 1.3f), 0.008f, 0.016f);
                if (h.transform == null) continue;

                int s = SlotIndexOf(h.transform);
                if (s < 0) continue;

                var slot = m_Slots[s];
                string sysName = slot.Mesh?.SystemName;
                bool isRegionShell = !RegionNavigation && !string.IsNullOrEmpty(sysName) && sysName.StartsWith("9:", System.StringComparison.Ordinal);
                if (isRegionShell && bestAnatomicalSysDist < float.MaxValue) continue;
                if (h.distance > bestSysDist + window) continue;

                if (!TryResolveSlotHit(slot, origin, dir, h, out int id, out var resolvedHit))
                    continue;

                float effectiveDist = resolvedHit.distance;
                if (effectiveDist >= bestBodyDistance) continue;

                bestBodyDistance = effectiveDist;
                bestSys = s;
                bestStruct = id;
                bestPoint = resolvedHit.point;
                bestDist = effectiveDist;
                bestRoot = slot.Root;
            }

            return bestSys < 0
                ? default
                : new RayPick(null, null, bestSys, bestStruct, bestRoot, bestPoint, bestDist);
        }

        bool TryResolveSlotHit(SystemSlot slot, Vector3 origin, Vector3 dir, RaycastHit initialHit, out int resolvedId, out RaycastHit resolvedHit)
        {
            resolvedId = -1;
            resolvedHit = initialHit;
            if (slot == null || slot.PickIds == null || slot.Mesh?.Structures == null) return false;

            var pickMesh = slot.Collider != null ? slot.Collider.sharedMesh : null;
            var triangles = slot.PickTriangles;
            var weights = slot.PickWeights;
            float maxSheathStepDepth = Mathf.Clamp(0.045f * (BodyHeight / 0.32f), 0.015f, 0.12f);

            int fallbackSheathId = -1;
            RaycastHit fallbackSheathHit = initialHit;
            RaycastHit curHit = initialHit;
            float curDistFromOrigin = initialHit.distance;

            for (int step = 0; step < 8; step++)
            {
                int triIdx = curHit.triangleIndex;
                bool validTri = triIdx >= 0 && triIdx < slot.PickIds.Length;
                int id = validTri ? slot.PickIds[triIdx] : -1;
                bool visibleTri = validTri && id >= 0 && id < slot.Mesh.Structures.Count;

                if (visibleTri && RegionalDetail && pickMesh != null && triangles != null && weights != null)
                {
                    int ti = triIdx * 3;
                    if (ti + 2 < triangles.Length)
                    {
                        var bary = curHit.barycentricCoordinate;
                        float opacity = weights[triangles[ti]].y * bary.x + weights[triangles[ti + 1]].y * bary.y + weights[triangles[ti + 2]].y * bary.z;
                        if (opacity < .12f) visibleTri = false;
                    }
                }
                if (visibleTri && ((id < slot.Extracted.Length && slot.Extracted[id]) ||
                                   (id < slot.FilteredOut.Length && slot.FilteredOut[id])))
                {
                    visibleTri = false;
                }

                if (visibleTri)
                {
                    string sName = slot.Mesh.Structures[id].name;
                    if (!RegionNavigation && IsSuperficialSheathName(sName))
                    {
                        if (fallbackSheathId < 0)
                        {
                            fallbackSheathId = id;
                            fallbackSheathHit = curHit;
                        }
                    }
                    else
                    {
                        resolvedId = id;
                        resolvedHit = curHit;
                        resolvedHit.distance = curDistFromOrigin;
                        return true;
                    }
                }

                if (slot.Collider == null) break;
                float advance = 0.0012f;
                float nextStartDist = curDistFromOrigin + advance;
                if (nextStartDist >= GrabRange) break;
                if (fallbackSheathId >= 0 && nextStartDist - fallbackSheathHit.distance > maxSheathStepDepth) break;

                Vector3 stepOrigin = origin + dir * nextStartDist;
                if (!slot.Collider.Raycast(new Ray(stepOrigin, dir), out var nextHit, GrabRange - nextStartDist))
                    break;

                curDistFromOrigin = nextStartDist + nextHit.distance;
                curHit = nextHit;
                curHit.distance = curDistFromOrigin;
            }

            if (fallbackSheathId >= 0)
            {
                resolvedId = fallbackSheathId;
                resolvedHit = fallbackSheathHit;
                return true;
            }
            return false;
        }

        static float StructureVolume(SystemSlot slot, int id)
        {
            if (id < 0 || id >= slot.Mesh.StructureBounds.Count) return float.MaxValue;

            var s = slot.Mesh.StructureBounds[id].size;

            // Bounds are in the system's local space and every system shares the root's
            // scale, so these are directly comparable without a world round-trip.
            return Mathf.Max(s.x * s.y * s.z, 1e-9f);
        }

        void Update()
        {
            RefreshAdultSelectionVisibility();
            UpdateDevelopment();
            UpdateMovement();
            if (m_Slots.Count == 0) return;
            foreach (var slot in m_Slots)
                if (slot.UserVisible && !slot.FilteredWholesale && !slot.GeometryPending &&
                    slot.AppliedGeometryRevision != slot.GeometryRevision)
                    RefreshVisibleGeometry(slot);

            UpdateHover();

            // A: isolate the hovered structure. A again clears it.
            // A is owned by the hand palette; it must not also highlight anatomy.

            // B: hold the label on whatever is under the ray.
            if (m_Hands.RightSecondaryPressed) TogglePin();
        }

        /// <summary>
        /// True while the label is held on one structure instead of following the ray.
        ///
        /// The label was hover-only, which is right for browsing 2,904 structures and
        /// useless the moment you want to do anything else with the one you found: look
        /// away, reach for the wrist panel, or simply lower your arm, and the name is
        /// gone. Reading a name and acting on it are not simultaneous acts.
        /// </summary>
        public bool LabelPinned { get; private set; }

        /// <summary>
        /// The structure the ray is on, or - when it is not on the body at all - the last
        /// one it was on.
        ///
        /// Every control that acts on "the structure you are looking at" is reached by
        /// pointing somewhere else. Pressing FOCUS means aiming at the wrist panel, which
        /// takes the ray off the body and clears the hover, so the panel's own action read
        /// the hover one frame after it had been thrown away and did nothing at all - a
        /// row that looked live, lit up under the ray, buzzed when pressed and had no
        /// effect. The same is true of every hand-tracking route to isolate and pin, which
        /// have no face buttons to use instead.
        /// </summary>
        public (int system, int structure) PointedStructure =>
            m_HoverStructure >= 0 ? (m_HoverSystem, m_HoverStructure)
                                  : (m_LastSystem, m_LastStructure);

        public StructureEntry PointedEntry
        {
            get
            {
                var (sys, str) = PointedStructure;
                return sys >= 0 && sys < m_Slots.Count && str >= 0 &&
                       str < m_Slots[sys].Mesh.Structures.Count
                    ? m_Slots[sys].Mesh.Structures[str] : null;
            }
        }

        int m_LastSystem = -1, m_LastStructure = -1;
        Vector3 m_LastPoint;

        /// <summary>Pin the label on whatever was last pointed at, or release it.</summary>
        public void TogglePin()
        {
            if (LabelPinned)
            {
                LabelPinned = false;
                ClearHover();
                m_Hands.Impulse(XRNode.RightHand, 0.15f, 0.02f);
                return;
            }

            var (sys, str) = PointedStructure;

            // Nothing pointed at yet is not a pin. Buzzing rather than silently doing
            // nothing, because the alternative is a button that appears broken.
            if (str < 0) { m_Hands.ErrorBuzz(XRNode.RightHand); return; }

            // Re-establish the highlight when the pin is coming from the panel rather than
            // from the ray: the hover was dropped the moment the ray left the body.
            if (sys != m_HoverSystem || str != m_HoverStructure) ApplyHover(sys, str, m_LastPoint);

            LabelPinned = true;
            m_Hands.SeatPulse(XRNode.RightHand);
            Debug.Log($"[Anatomy] pinned '{PointedEntry?.name}'.");
        }

        void UpdateHover()
        {
            // A pinned label owns the highlight and the text until it is released.
            if (LabelPinned) return;

            var pick = Pick;
            if (ClipMode > 0 || !pick.OnBody || pick.Piece != null)
            {
                ClearHover();
                return;
            }

            m_LastSystem = pick.System;
            m_LastStructure = pick.Structure;
            m_LastPoint = pick.Point;

            if (pick.System == m_HoverSystem && pick.Structure == m_HoverStructure)
            {
                PositionLabel(pick.Point);
                return;
            }

            ApplyHover(pick.System, pick.Structure, pick.Point);

            // A tick as the ray crosses onto a new structure — with 2,904 of them the
            // hand is a faster confirmation than reading the label.
            m_Hands.Impulse(XRNode.RightHand, 0.07f, 0.012f);
        }

        /// <summary>
        /// Puts the highlight and the label on one structure. Split out of UpdateHover so
        /// a control that names a structure without the ray being on it - the wrist
        /// panel's pin - can produce exactly the same state rather than an approximation
        /// of it.
        /// </summary>
        void ApplyHover(int system, int structure, Vector3 point)
        {
            ClearHover();

            if (system < 0 || system >= m_Slots.Count) return;

            var slot = m_Slots[system];
            if (structure < 0 || structure >= slot.Mesh.Structures.Count) return;

            var entry = slot.Mesh.Structures[structure];

            m_HoverSystem = system;
            m_HoverStructure = structure;
            ApplyHighlightVisual();

            if (m_Label == null || !LabelsEnabled) return;

            // The functional system is named alongside the source one. The whole point of
            // the functional grouping is that it cuts across the folders the data ships
            // in, and that is not believable until you can see, on a part you are pointing
            // at, that a muscle is being called respiratory.
            string fn = AnatomyFunction.NameOf(FunctionalOf(system, structure));

            // The two dynamic parts are sanitised, the markup is not. Running the whole
            // assembled string through Ascii would truncate it mid-tag and TMP renders a
            // broken tag as literal text; the manifest names are the only part that can
            // carry a glyph LiberationSans SDF does not have.
            string fasciaNote = IsCoveringFasciaName(entry.name) ? "  -  Covering fascia" : "";
            m_Label.text = $"{AnatomyLibrary.Ascii(entry.name, 96)}\n" +
                           $"<size=55%><alpha=#99>{AnatomyLibrary.Ascii(Short(entry.system), 48)}" +
                           $"  -  {fn}{fasciaNote}<alpha=#FF></size>";
            m_Label.gameObject.SetActive(true);
            PositionLabel(point);
        }

        void PositionLabel(Vector3 worldPoint)
        {
            if (m_Label == null) return;
            var head = HeadRig.FindHeadCamera();
            if (head == null) return;

            // Offset toward the viewer so the label never buries itself in the mesh.
            Vector3 toHead = (head.transform.position - worldPoint).normalized;
            m_Label.transform.position = worldPoint + toHead * 0.06f + Vector3.up * 0.04f;
            m_Label.transform.rotation =
                Quaternion.LookRotation(m_Label.transform.position - head.transform.position, Vector3.up);
        }

        void ClearHover()
        {
            m_HoverSystem = -1;
            m_HoverStructure = -1;
            ApplyHighlightVisual();
            if (m_Label != null) m_Label.gameObject.SetActive(false);
        }

        void ApplyHighlightVisual()
        {
            for (int i = 0; i < m_Slots.Count; i++)
            {
                var material = m_Slots[i].Material;
                if (material == null) continue;
                material.SetFloat(HighlightIdProp, i == m_HoverSystem ? m_HoverStructure : -1f);
                material.SetFloat(SelectedIdProp, i == m_HighlightSystem ? m_HighlightStructure : -1f);
            }
        }

        public void ToggleHighlightPointed()
        {
            var (sys, str) = PointedStructure;
            if (sys < 0 || sys >= m_Slots.Count || str < 0 || str >= m_Slots[sys].Count ||
                !m_Slots[sys].UserVisible || m_Slots[sys].Extracted[str])
            {
                if (IsHighlighted) { ClearHighlight(); return; }
                m_Hands?.ErrorBuzz(XRNode.RightHand);
                return;
            }
            if (m_HighlightSystem == sys && m_HighlightStructure == str)
            {
                ClearHighlight();
                return;
            }
            m_HighlightSystem = sys;
            m_HighlightStructure = str;
            ApplyHighlightVisual();
            if (sys != m_HoverSystem || str != m_HoverStructure)
                ApplyHover(sys, str, m_LastPoint);
            m_Hands?.SeatPulse(XRNode.RightHand);
        }

        public void ClearHighlight()
        {
            m_HighlightSystem = -1;
            m_HighlightStructure = -1;
            ApplyHighlightVisual();
            m_Hands?.Impulse(XRNode.RightHand, 0.15f, 0.02f);
        }

        /// <summary>
        /// Fade everything except the structure being pointed at, or clear that. Public
        /// because a hand has no A button, so the wrist panel has to be able to reach it.
        /// </summary>
        public void ToggleIsolate()
        {
            var (sys, str) = PointedStructure;

            // Nothing aimed at yet is not a toggle-off. The old `str < 0 || already
            // isolated` test cleared isolation (and looked like a dead button) every
            // time ISOLATE was pressed after recenter, after the ray left the body,
            // or after a false pinch had already thrown the last pick away.
            if (str < 0)
            {
                if (m_IsolatedSystem >= 0) { ClearIsolate(); return; }
                m_Hands?.ErrorBuzz(XRNode.RightHand);
                return;
            }

            // Same structure again: release. A different one: move the isolation.
            if (m_IsolatedSystem == sys && m_IsolatedStructure == str)
            {
                ClearIsolate();
                return;
            }

            ApplyIsolate(sys, str);
        }

        /// <summary>Isolate the last pointed structure without changing layer toggles.</summary>
        public void FocusPointed()
        {
            var (sys, str) = PointedStructure;
            if (str < 0) { m_Hands?.ErrorBuzz(XRNode.RightHand); return; }
            ApplyIsolate(sys, str);
        }

        /// <summary>
        /// Selects, highlights, and optionally pins/isolates a structure at its 3D atlas centroid.
        /// Enables direct structure search and landmark stepping without requiring a ray hit.
        /// </summary>
        public bool SelectStructureByCentroid(int sys, int str, bool isolate = false, bool pin = true)
        {
            if (sys < 0 || sys >= m_Slots.Count) return false;
            var slot = m_Slots[sys];
            if (slot?.Mesh?.Structures == null || str < 0 || str >= slot.Mesh.Structures.Count) return false;
            if (!slot.UserVisible || slot.FilteredWholesale) return false;
            if ((slot.Extracted != null && str < slot.Extracted.Length && slot.Extracted[str]) ||
                (slot.FilteredOut != null && str < slot.FilteredOut.Length && slot.FilteredOut[str]))
                return false;

            var entry = slot.Mesh.Structures[str];
            Vector3 localCenter = str < slot.Mesh.StructureBounds.Count
                ? slot.Mesh.StructureBounds[str].center
                : (entry.HasAtlasCentroid ? entry.AtlasCentroid : Vector3.zero);
            Vector3 worldPoint = slot.Root != null ? slot.Root.TransformPoint(localCenter)
                : (m_Root != null ? m_Root.TransformPoint(localCenter) : localCenter);

            LabelPinned = false;
            m_LastSystem = sys;
            m_LastStructure = str;
            m_LastPoint = worldPoint;
            m_HighlightSystem = sys;
            m_HighlightStructure = str;
            ApplyHover(sys, str, worldPoint);
            if (pin) LabelPinned = true;
            if (isolate) ApplyIsolate(sys, str);
            else m_Hands?.SeatPulse(XRNode.RightHand);
            return true;
        }

        /// <summary>
        /// Finds a visible anatomical structure by name (exact, prefix, or substring match)
        /// and highlights/pins it at its 3D centroid.
        /// </summary>
        public bool FindAndSelectStructure(string query, bool isolate = false, bool pin = true)
        {
            if (string.IsNullOrWhiteSpace(query) || m_Slots.Count == 0) return false;
            string q = query.Trim();
            int bestSys = -1, bestStr = -1, bestRank = int.MaxValue;

            for (int s = 0; s < m_Slots.Count; s++)
            {
                var slot = m_Slots[s];
                if (slot?.Mesh?.Structures == null || !slot.UserVisible || slot.FilteredWholesale) continue;
                if (!RegionNavigation && slot.Mesh.SystemName != null &&
                    slot.Mesh.SystemName.StartsWith("9:", System.StringComparison.Ordinal))
                    continue;

                for (int i = 0; i < slot.Mesh.Structures.Count; i++)
                {
                    if ((slot.Extracted != null && i < slot.Extracted.Length && slot.Extracted[i]) ||
                        (slot.FilteredOut != null && i < slot.FilteredOut.Length && slot.FilteredOut[i]))
                        continue;
                    string name = slot.Mesh.Structures[i]?.name;
                    if (string.IsNullOrEmpty(name)) continue;
                    int rank = string.Equals(name, q, System.StringComparison.OrdinalIgnoreCase) ? 0
                        : name.StartsWith(q, System.StringComparison.OrdinalIgnoreCase) ? 1
                        : name.IndexOf(q, System.StringComparison.OrdinalIgnoreCase) >= 0 ? 2 : -1;
                    if (rank < 0 || rank >= bestRank) continue;
                    bestRank = rank;
                    bestSys = s;
                    bestStr = i;
                    if (rank == 0) break;
                }
                if (bestRank == 0) break;
            }

            return bestSys >= 0 && SelectStructureByCentroid(bestSys, bestStr, isolate, pin);
        }

        /// <summary>
        /// Steps forward or backward through visible anatomical structures in the active region.
        /// </summary>
        public bool StepStructure(int delta = 1, bool pin = true)
        {
            if (m_Slots.Count == 0) return false;
            var candidates = new List<(int sys, int str)>();
            for (int s = 0; s < m_Slots.Count; s++)
            {
                var slot = m_Slots[s];
                if (slot?.Mesh?.Structures == null || !slot.UserVisible || slot.FilteredWholesale) continue;
                if (!RegionNavigation && slot.Mesh.SystemName != null &&
                    slot.Mesh.SystemName.StartsWith("9:", System.StringComparison.Ordinal))
                    continue;
                for (int i = 0; i < slot.Mesh.Structures.Count; i++)
                {
                    if ((slot.Extracted != null && i < slot.Extracted.Length && slot.Extracted[i]) ||
                        (slot.FilteredOut != null && i < slot.FilteredOut.Length && slot.FilteredOut[i]))
                        continue;
                    candidates.Add((s, i));
                }
            }
            if (candidates.Count == 0) return false;

            var (curSys, curStr) = PointedStructure;
            int idx = candidates.FindIndex(c => c.sys == curSys && c.str == curStr);
            int step = delta >= 0 ? 1 : -1;
            int next = idx < 0 ? (step > 0 ? 0 : candidates.Count - 1)
                : (idx + step + candidates.Count) % candidates.Count;
            return SelectStructureByCentroid(candidates[next].sys, candidates[next].str, isolate: false, pin: pin);
        }

        void ClearIsolate()
        {
            foreach (var slot in m_Slots) slot.Material.SetFloat(IsolateIdProp, -1f);
            m_IsolatedSystem = -1;
            m_IsolatedStructure = -1;
            foreach (var slot in m_Slots) { PushState(slot); PushSurface(slot); PushVisibility(slot); }
            m_Hands?.Impulse(XRNode.RightHand, 0.2f, 0.04f);
        }

        void ApplyIsolate(int sys, int str)
        {
            m_IsolatedSystem = sys;
            m_IsolatedStructure = str;

            // Only the owning system isolates; the others fade wholesale, which reads
            // as "everything except this" without needing an id they do not contain.
            for (int i = 0; i < m_Slots.Count; i++)
                m_Slots[i].Material.SetFloat(IsolateIdProp,
                    i == m_IsolatedSystem ? m_IsolatedStructure : float.MaxValue);

            foreach (var slot in m_Slots) { PushState(slot); PushSurface(slot); PushVisibility(slot); }
            m_Hands?.SeatPulse(XRNode.RightHand);
            Debug.Log($"[Anatomy] isolated '{PointedEntry?.name}'.");
        }

        /// <summary>
        /// Right grip fans the systems apart sideways. Layered anatomy is only legible
        /// when the layers separate, and separating whole systems is more useful here
        /// than scattering individual structures.
        ///
        /// Sideways, not along the view axis. This used to displace on the root's local
        /// Z, and the root is turned to face the user - so the systems separated in
        /// depth, held the same screen position, and an exploded body read as a single
        /// stack. ToolBench had exactly this bug with the drive and it was fixed by
        /// turning the assembly broadside; the fix is the same here, done on the axis
        /// rather than the model.
        /// </summary>
        /// <summary>
        /// Raised by <see cref="AnatomyGrab"/> while the grip is dragging a system, so
        /// the same button does not simultaneously scrub the explode.
        /// </summary>
        public bool SuppressExplode { get; set; }

        /// <summary>
        /// Writes every system's pose, once, after every Update in the frame has run.
        ///
        /// This was in Update, and AnatomyGrab's whole-system drag is also in Update, and
        /// nothing decides which of the two components goes first - Unity orders equal
        /// scripts by an internal sequence that is not part of the contract. The grab
        /// raised SuppressExplode on the frame it took hold, but if the explode had
        /// already run that frame it had already displaced the layer, so the drag
        /// captured its grab offset against a pose that was mid-fan and the layer jumped
        /// the instant it was picked up. This project has had this exact bug before, in
        /// the same shape: a per-frame pass overwriting the thing being dragged, with the
        /// winner decided by component order.
        ///
        /// LateUpdate settles it by construction rather than by suppression. Every grab
        /// decision for the frame has already been made by the time this runs, the held
        /// layer is simply skipped, and the order of the Updates stops mattering.
        /// </summary>
        void ApplySystemPoses()
        {
            // Frozen, not just ignored, while a layer is being dragged: the grip is
            // doing duty as the drag button, and letting its analogue value keep
            // scrubbing the explode underneath the drag is what made a layer arrive
            // somewhere different from where it was pulled.
            // Armed, as well as held. A grip still down from the launcher is down on this
            // scene's first frame, and reading the held state directly meant the body
            // fanned itself apart before the user had done anything in it. XrHands
            // suppresses its press edges for exactly this reason and exposes Armed so
            // that code tracking a held state can honour the same rule.
            if (!AnatomyEdition.Desktop)
            {
                foreach (var slot in m_Slots)
                {
                    if (slot.Root == HeldSystem || slot.PoseIsUserSet) continue;
                    slot.Root.localPosition = slot.HomePosition;
                    slot.Root.localRotation = slot.HomeRotation;
                    slot.Root.localScale = slot.HomeScale;
                }
                return;
            }
            // Left grip fans a CAD explode. Right grip never does.
            // Not while the wrist panel is up — that squeeze is the latch.
            var menu = GetComponent<AnatomyWristMenu>();
            bool panelUp = menu != null && menu.IsVisible;
            bool gripping = m_Hands.Armed && m_Hands.Left.GripHeld &&
                            !m_Hands.Right.GripHeld && !panelUp;

            float target = !AdvancedEnabled ? 0f : ForcedExplode >= 0f
                ? ForcedExplode
                : Burst3D ? 1f
                : !SuppressExplode && gripping
                    ? Mathf.Clamp01(m_Hands.Left.Grip)
                    : SuppressExplode ? m_Explode : 0f;

            m_Explode = ForcedExplode >= 0f || Burst3D
                ? target
                : Mathf.Lerp(m_Explode, target, 1f - Mathf.Exp(-Time.deltaTime * 8f));

            // World-space spread scales with the figure. A fixed 0.9 m fan on a 30 cm
            // body threw the layers across the room; the same number on a 1.3 m body
            // was only just enough. Fraction of height keeps the gaps in proportion.
            // Divided by the root scale because this writes localPosition.
            float scale = m_Root.localScale.x;
            float spread = BodyHeight * ExplodeFraction * m_Explode * 2f
                           / (scale > 1e-5f ? scale : 1f);

            // Rank among the layers that are actually drawn, not among all of them.
            //
            // The fan used to index every slot whether or not it was visible, so
            // switching four systems off left four empty seats in the row: the remaining
            // layers stayed at whatever offsets their original indices gave them, no
            // longer evenly spaced and no longer centred on the body. Hiding layers is
            // the main thing anyone does here, so that was the common case, not the edge
            // one.
            int visible = 0;
            foreach (var s in m_Slots) if (s.UserVisible && !s.FilteredWholesale) visible++;

            var headCam = HeadRig.FindHeadCamera();
            Vector3 worldRight = HeadRig.FlatRight(headCam != null ? headCam.transform : null);
            Vector3 localRight = m_Root.InverseTransformDirection(worldRight);
            localRight.y = 0f;
            if (localRight.sqrMagnitude < 1e-6f) localRight = Vector3.right;
            else localRight.Normalize();

            int rank = 0;
            foreach (var slot in m_Slots)
            {
                // The layer in the user's hand is theirs until they let go of it.
                if (slot.Root == HeldSystem) continue;
                // A layer already parked in the room must not ride the fan.
                if (slot.PoseIsUserSet) continue;

                bool shown = slot.UserVisible && !slot.FilteredWholesale;

                Vector3 offset = Vector3.zero;
                if (shown && visible > 1)
                {
                    float t = (rank / (float)(visible - 1)) - 0.5f;
                    offset = localRight * (t * spread);
                }
                if (shown) rank++;

                slot.Root.localPosition = slot.HomePosition + offset;
                slot.Root.localRotation = slot.HomeRotation;
            }

            UpdateExplodeLabels();
            m_PrevExplode = m_Explode;
        }

        const float ExplodeLabelShow = 2.4f;
        const float ExplodeLabelFade = 0.55f;

        /// <summary>
        /// Names each fanned layer, briefly, on top of the column.
        ///
        /// The grip fan is otherwise nine anonymous slabs. Trigger extract already
        /// names the one part in your hand; this is the other verb, and without a
        /// caption it is just "the body came apart".
        /// </summary>
        void UpdateExplodeLabels()
        {
            if (m_Explode > 0.12f && m_PrevExplode <= 0.12f)
                m_ExplodeLabelAt = Time.unscaledTime;

            // A forced shot holds the names up so they can be photographed.
            if (ForcedExplode >= 0.12f && m_ExplodeLabelAt < 0f)
                m_ExplodeLabelAt = Time.unscaledTime;

            bool open = m_Explode > 0.08f;
            float age = Time.unscaledTime - m_ExplodeLabelAt;
            float alpha = !open ? 0f
                : ForcedExplode >= 0f ? 1f
                : age < ExplodeLabelShow ? 1f
                : Mathf.InverseLerp(ExplodeLabelShow + ExplodeLabelFade, ExplodeLabelShow, age);

            float scale = m_Root != null ? m_Root.localScale.x : 1f;
            if (scale < 1e-4f) scale = 1f;
            float localSize = 0.012f / scale;
            float lift = 0.042f / scale;

            float topY = float.MinValue;
            foreach (var slot in m_Slots)
            {
                if (slot.Mesh?.Mesh == null || !slot.UserVisible || slot.FilteredWholesale) continue;
                topY = Mathf.Max(topY, slot.Mesh.Mesh.bounds.max.y);
            }
            if (topY < -1e8f) topY = 0f;

            foreach (var slot in m_Slots)
            {
                bool show = alpha > 0.02f && slot.UserVisible && !slot.FilteredWholesale
                            && slot.Mesh?.Mesh != null && slot.Root != null;

                if (!show)
                {
                    if (slot.ExplodeLabel != null)
                        slot.ExplodeLabel.gameObject.SetActive(false);
                    continue;
                }

                if (slot.ExplodeLabel == null)
                {
                    var tmp = HoloFactory.Label(
                        slot.Root, LayerCaption(slot.Mesh.SystemName),
                        Vector3.zero, localSize,
                        Color.white, TextAlignmentOptions.Center,
                        new Vector2(0.09f / scale, 0.018f / scale));
                    tmp.gameObject.name = "ExplodeLabel";
                    tmp.enableWordWrapping = false;
                    tmp.overflowMode = TextOverflowModes.Ellipsis;
                    tmp.fontStyle = FontStyles.Bold;
                    tmp.gameObject.AddComponent<FaceUser>().Damping = 0f;
                    slot.ExplodeLabel = tmp;
                }

                var b = slot.Mesh.Mesh.bounds;
                slot.ExplodeLabel.transform.localPosition =
                    new Vector3(b.center.x, topY + lift, b.center.z);
                slot.ExplodeLabel.fontSize = localSize * 1000f;

                var tint = AnatomyLibrary.SystemColor(slot.Mesh.SystemName);
                slot.ExplodeLabel.color = new Color(
                    Mathf.Lerp(tint.r, 1f, 0.20f),
                    Mathf.Lerp(tint.g, 1f, 0.20f),
                    Mathf.Lerp(tint.b, 1f, 0.20f),
                    alpha);
                slot.ExplodeLabel.text = AnatomyLibrary.Ascii(LayerCaption(slot.Mesh.SystemName), 12);
                if (!slot.ExplodeLabel.gameObject.activeSelf)
                    slot.ExplodeLabel.gameObject.SetActive(true);
            }
        }

        void HideExplodeLabels()
        {
            m_ExplodeLabelAt = -100f;
            m_PrevExplode = 0f;
            foreach (var slot in m_Slots)
                if (slot.ExplodeLabel != null)
                    slot.ExplodeLabel.gameObject.SetActive(false);
        }
    }

    /// <summary>Glass slab the user slides through the body for a live cross-section.</summary>
    public class ClipHandle : MonoBehaviour { }

    /// <summary>
    /// Decides when the head pose is real, as opposed to when a head camera exists.
    ///
    /// Under AR Foundation and OpenXR the rig's camera object is there from frame one,
    /// but it carries no tracked pose until the runtime has localised - it reads as the
    /// identity, which is the floor at the world origin. Anything placed against that
    /// lands under the user's feet and stays there. A camera being findable is not the
    /// test, and neither is a timer; both have already been tried here.
    ///
    /// Three things have to agree, because each one on its own has a way of lying:
    ///   - the centre-eye device reports tracked, with the position and rotation state
    ///     bits set. It says untracked before localisation, which is honest, but on some
    ///     runtimes it flips true a frame or two before a pose is actually delivered;
    ///   - the camera transform is carrying that pose. Until the tracked pose driver has
    ///     written it the camera sits wherever the prefab left it while the device
    ///     already reports something real - which is the exact gap the old code fell
    ///     through, and no amount of waiting closes it, because it is not a race against
    ///     time, it is a race against a different component's Update;
    ///   - it holds for several consecutive frames, so one fluke frame cannot latch it.
    ///
    /// Two fallbacks, both stated out loud rather than assumed. A camera whose pose has
    /// moved off its frame-one value is being driven by something real, and an AR session
    /// reporting SessionTracking has localised - either is accepted after a few seconds
    /// for rigs whose centre-eye device never reports. Failing everything, it gives up
    /// after twelve seconds and places against whatever is there, because a body that is
    /// merely in the wrong place can be found, and a body that never appears cannot.
    ///
    /// It latches. A tracking dropout later must not re-place a body someone is already
    /// working with.
    /// </summary>
    public class HeadPoseGate
    {
        const int StableFrames = 5;
        const float Tolerance = 0.05f;      // metres between driver-applied and reported
        const float CorroborateAfter = 3f;  // seconds before the weaker signals count
        const float GiveUpAfter = 12f;      // seconds before placing regardless

        /// <summary>The camera being drawn, refreshed on every poll.</summary>
        public Camera Head { get; private set; }

        /// <summary>Latches true once the pose is trusted, and never goes back.</summary>
        public bool Settled { get; private set; }

        /// <summary>Why, in ASCII, for the loading board. There is no console on a headset.</summary>
        public string Reason { get; private set; } = "looking for the head camera";

        int m_Stable;
        float m_FirstSeen = -1f;
        Vector3 m_FirstPos;
        Quaternion m_FirstRot;

        public bool Poll()
        {
            Head = HeadRig.FindHeadCamera();
            if (Head == null)
            {
                m_Stable = 0;
                Reason = "no camera is drawing yet";
                return Settled;
            }

            if (Settled) return true;

            if (m_FirstSeen < 0f)
            {
                m_FirstSeen = Time.unscaledTime;
                m_FirstPos = Head.transform.position;
                m_FirstRot = Head.transform.rotation;
            }

            if (Tracked(out string why))
            {
                if (++m_Stable >= StableFrames) return Latch("tracked");

                Reason = "tracking, settling";
                return false;
            }

            m_Stable = 0;
            Reason = why;

            float waited = Time.unscaledTime - m_FirstSeen;

            // No XR at all: editor play mode, or a build running flat. There is no such
            // thing as an unsettled pose then - the camera is wherever the scene put it,
            // and that is the whole answer. Given a beat first, because XR reports
            // inactive for a moment while its loader comes up, and latching inside that
            // window would be precisely the bug this class exists to prevent.
            if (waited > 1f && !XRSettings.isDeviceActive) return Latch("no XR device - flat camera");

            if (waited < CorroborateAfter) return false;

            if (Moved()) return Latch("camera pose is live");
            if (ARSession.state == ARSessionState.SessionTracking) return Latch("AR session tracking");

            if (waited > GiveUpAfter) return Latch("NOT CONFIRMED - placed from the camera as found");
            return false;
        }

        bool Latch(string reason)
        {
            Settled = true;
            Reason = reason;
            return true;
        }

        bool Tracked(out string why)
        {
            var device = InputDevices.GetDeviceAtXRNode(XRNode.CenterEye);
            if (!device.isValid) { why = "no head device"; return false; }

            if (!device.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) || !tracked)
            { why = "head not tracked yet"; return false; }

            // isTracked can go true while the pose is still being estimated; the state
            // bits are the ones that say which parts of it are real.
            const InputTrackingState full = InputTrackingState.Position | InputTrackingState.Rotation;
            if (device.TryGetFeatureValue(CommonUsages.trackingState, out InputTrackingState state) &&
                (state & full) != full)
            { why = "pose is only partial"; return false; }

            // And the camera has to be carrying it. Poses arrive in tracking space, which
            // is the camera's parent - the same space XrHands puts the controllers in -
            // so the driver-written local position is directly comparable to the reported
            // one. A camera still holding its prefab pose fails here while the device
            // above says everything is fine, which is the whole point of the check.
            if (Head.transform.parent != null &&
                device.TryGetFeatureValue(CommonUsages.centerEyePosition, out Vector3 eye) &&
                (Head.transform.localPosition - eye).sqrMagnitude > Tolerance * Tolerance)
            { why = "pose not applied to the camera"; return false; }

            why = null;
            return true;
        }

        /// <summary>
        /// Has the camera left the pose it held on the first frame it was seen? A head
        /// on a person is never perfectly still; an identity pose never moves at all.
        /// </summary>
        bool Moved() =>
            (Head.transform.position - m_FirstPos).sqrMagnitude > 1e-4f ||
            Quaternion.Angle(Head.transform.rotation, m_FirstRot) > 1f;
    }

    /// <summary>
    /// The loading display: what the headset shows while 2,904 GLBs stream in.
    ///
    /// It exists because an empty passthrough room at 72 FPS is indistinguishable from a
    /// crash, and this module is empty for a long time by construction - nine systems of
    /// several hundred files each, imported one at a time. Without something to read, the
    /// only available reading of the scene is "broken", which is exactly the reading it
    /// got, and it was right for the wrong reason.
    ///
    /// It is also the module's only diagnostic on device. There is no console in a
    /// headset: if the manifest is missing, if a system's files are not in the APK, if a
    /// system bakes an empty mesh, if the head pose never settles - this is where it says
    /// so, in words, at eye level, per system.
    ///
    /// It is placed by the same settled-pose logic as the body and destroyed when the
    /// load finishes, because a diagnostic that outstays the fault becomes the fault.
    /// </summary>
    public class AnatomyLoadBoard
    {
        const float Width = 0.46f;
        const float Height = 0.38f;
        const float Inset = 0.022f;
        const float RowStep = 0.0255f;
        const float RowSize = 0.0145f;
        const int Cells = 10;               // progress bar cells

        // TMP rebuilds its mesh on every assignment and the callback fires once per
        // file. Ten repaints a second is more than anyone can read anyway.
        const float PaintInterval = 0.1f;

        /// <summary>Metres left of the body's bearing. See <see cref="PlaceInFrontOf"/>.</summary>
        const float Aside = 0.62f;

        readonly float m_Distance;
        readonly float m_Drop;

        InstrumentPanel m_Panel;
        TextMeshPro m_Note;
        TextMeshPro m_Head;
        readonly List<TextMeshPro> m_Rows = new List<TextMeshPro>();
        readonly List<string> m_Names = new List<string>();
        readonly List<float> m_NextPaint = new List<float>();

        float m_NextRowY;

        // Sticky: once something has gone wrong the note belongs to the error, not to
        // the next routine status line that happens along.
        bool m_Failed;

        public AnatomyLoadBoard(float distance, float drop)
        {
            m_Distance = Mathf.Max(distance, 0.5f);
            m_Drop = drop;

            // Unparented and world-placed, like the wrist panel: it is positioned from
            // the head rather than carried by it, so it holds still in the room once the
            // pose is settled instead of swimming with every glance.
            m_Panel = InstrumentUI.Panel(null, "AnatomyLoading", new Vector2(Width, Height), Vector3.zero);

            // Switched off until it has been placed. Built at the origin, an unplaced
            // panel is a panel on the floor - the same fault it is here to report,
            // committed by the thing reporting it. Off at the object, not just wiped:
            // the reveal fades the panel surface and leaves the text on it legible.
            m_Panel.Hide(true);
            m_Panel.gameObject.SetActive(false);

            float y = m_Panel.Header("LOADING ANATOMY", Inset, 0.020f);

            m_Note = InstrumentUI.Label(m_Panel.Content, "reading manifest...",
                                   new Vector3(m_Panel.TopLeft(Inset).x, y, 0f),
                                   RowSize, InstrumentPalette.Ink);

            m_Head = InstrumentUI.Label(m_Panel.Content, "",
                                   new Vector3(m_Panel.TopLeft(Inset).x, y - RowStep * 0.85f, 0f),
                                   RowSize * 0.9f, InstrumentPalette.Muted);

            m_NextRowY = y - RowStep * 2f;
        }

        /// <summary>
        /// Beside the body, not in front of it.
        ///
        /// This used to be placed on the same bearing as the figure and simply nearer,
        /// which put a 0.46 m panel squarely across the chest of the thing it was
        /// reporting on - the first capture that ever got a body into frame has the
        /// board nailed to its sternum, hiding the ribs. Being closer is exactly what
        /// makes that worse, not better.
        ///
        /// Yawed out to the left instead. At this distance the offset clears the widest
        /// part of a 1.3 m figure with room to spare, and the board still sits inside a
        /// comfortable glance of centre - which is all it needs, because it is a status
        /// display and not the subject.
        ///
        /// A panel's +Z is its back, which is why this looks along the direction of
        /// travel while the body looks back down it.
        /// </summary>
        public void PlaceInFrontOf(Camera head)
        {
            if (m_Panel == null || head == null) return;

            Vector3 fwd = HeadRig.FlatForward(head.transform);
            Vector3 left = Vector3.Cross(Vector3.up, fwd).normalized;

            Vector3 pos = head.transform.position
                        + fwd * m_Distance
                        + left * Aside
                        + Vector3.down * m_Drop;

            // Square to the user rather than to the world: at this yaw a board facing
            // straight down the forward axis is read at an angle.
            Vector3 away = pos - head.transform.position;
            away.y = 0f;
            if (away.sqrMagnitude < 1e-4f) away = fwd;

            m_Panel.transform.SetPositionAndRotation(
                pos, Quaternion.LookRotation(away.normalized, Vector3.up));

            // Revealed on the first placement, never before it. Both calls are idempotent.
            m_Panel.gameObject.SetActive(true);
            m_Panel.Show();
        }

        /// <summary>The one-line state under the header. An error already there wins.</summary>
        public void Note(string text)
        {
            if (m_Note == null || m_Failed) return;
            m_Note.text = AnatomyLibrary.Ascii(text, 46);
        }

        /// <summary>Why placement is still waiting, so a stuck scene says what it is stuck on.</summary>
        public void SetHeadState(string reason, bool settled)
        {
            if (m_Head == null) return;

            m_Head.text = AnatomyLibrary.Ascii($"head pose: {reason}", 46);
            m_Head.color = settled ? InstrumentPalette.Muted : InstrumentPalette.Amber;
        }

        /// <summary>A system row, created before its first file is touched. Returns its index.</summary>
        public int AddRow(string system, int expected)
        {
            if (m_Panel == null) return -1;

            string name = Compact(system);

            // The placeholder is the widest string the row will ever hold, so the row's
            // own auto-shrink sizes for the finished state instead of resizing halfway.
            var value = m_Panel.Row(name, $"[{new string('.', Cells)}] 0/{expected}",
                                    m_NextRowY, Inset, RowSize);

            m_NextRowY -= RowStep;
            m_Rows.Add(value);
            m_Names.Add(name);
            m_NextPaint.Add(0f);
            return m_Rows.Count - 1;
        }

        public void SetRow(int row, SystemLoad p)
        {
            var label = Row(row);
            if (label == null) return;

            if (Time.unscaledTime < m_NextPaint[row]) return;
            m_NextPaint[row] = Time.unscaledTime + PaintInterval;

            label.text = Bar(p.Done, p.Expected) +
                         (p.Failed > 0 ? $"  {p.Failed} FAILED" : string.Empty);
            label.color = p.Failed > 0 ? InstrumentPalette.Alert : InstrumentPalette.Ink;
        }

        /// <summary>
        /// The finished row. Vertices rather than triangles, because an empty vertex
        /// buffer with a healthy triangle count is a state this module has actually
        /// shipped in, and it is the one number that cannot be faked by a mesh that
        /// draws nothing.
        /// </summary>
        public void CompleteRow(int row, int structures, int faces, int failed,
                                string error, int vertices)
        {
            var label = Row(row);
            if (label == null) return;

            m_NextPaint[row] = 0f;

            bool empty = vertices == 0;
            label.text = empty
                ? AnatomyLibrary.Ascii($"{structures} parts, NO GEOMETRY", 30)
                : AnatomyLibrary.Ascii($"{structures} parts  {faces / 1000}k tris" +
                                       (failed > 0 ? $"  {failed} FAILED" : string.Empty), 30);

            label.color = empty || failed > 0 ? InstrumentPalette.Alert : InstrumentPalette.Ink;

            if (error != null) Fail(error);
            else if (empty) Fail($"{m_Names[row]} baked no vertices");
        }

        public void FailRow(int row, string why)
        {
            var label = Row(row);
            if (label == null) return;

            m_NextPaint[row] = 0f;
            label.text = AnatomyLibrary.Ascii(why, 30);
            label.color = InstrumentPalette.Alert;
        }

        /// <summary>
        /// Something went wrong. The note stops being a status line and becomes the
        /// error, and stays that way - but teardown still runs through Finish, so there
        /// is exactly one path that destroys this thing and no way to strand it.
        /// </summary>
        public void Fail(string what)
        {
            if (m_Note == null) return;

            m_Note.text = AnatomyLibrary.Ascii(what, 46);
            m_Note.color = InstrumentPalette.Alert;
            m_Failed = true;
        }

        /// <summary>
        /// Loading is over, successfully or not. A clean run clears almost immediately;
        /// a run with anything wrong stays long enough to be read, and then still clears,
        /// because this is a passthrough scene and a permanent panel in the middle of it
        /// is not acceptable however useful its contents are.
        /// </summary>
        public void Finish(string summary, int failed)
        {
            if (m_Panel == null) return;

            if (failed > 0) Fail($"{summary} - {failed} FAILED");
            else Note(summary);

            // Twenty seconds when something went wrong. That is a long time to leave a
            // panel floating in someone's room, and it is still shorter than the round
            // trip of taking the headset off to read logcat.
            float linger = failed > 0 || m_Failed ? 20f : 1.2f;

            m_Panel.Hide();
            Object.Destroy(m_Panel.gameObject, linger);

            // Dropped now rather than when the object actually goes, so a late progress
            // callback writes to nothing instead of to a destroyed label.
            m_Panel = null;
            m_Note = null;
            m_Head = null;
        }

        TextMeshPro Row(int row) =>
            m_Panel != null && row >= 0 && row < m_Rows.Count ? m_Rows[row] : null;

        static string Bar(int done, int total)
        {
            int filled = total > 0 ? Mathf.Clamp(done * Cells / total, 0, Cells) : 0;

            // '#' and '.', not a block glyph: LiberationSans SDF has neither the block
            // nor the shaded characters, and both come out as hollow boxes.
            return $"[{new string('#', filled)}{new string('.', Cells - filled)}] {done}/{total}";
        }

        /// <summary>
        /// "7: Nervous system &amp; Sense organs" -> "NERVOUS". The generic tail says
        /// nothing under a header that already reads LOADING ANATOMY, and a row that
        /// overruns its column is unreadable at any distance.
        /// </summary>
        static string Compact(string system)
        {
            string s = system ?? string.Empty;

            int colon = s.IndexOf(':');
            if (colon >= 0 && colon + 2 <= s.Length) s = s.Substring(colon + 1).Trim();

            int cut = s.IndexOfAny(new[] { '&', ',' });
            if (cut > 0) s = s.Substring(0, cut).Trim();

            foreach (var tail in new[] { " system", " systems", " organs", " of human body" })
                if (s.EndsWith(tail, System.StringComparison.OrdinalIgnoreCase))
                    s = s.Substring(0, s.Length - tail.Length);

            return AnatomyLibrary.Ascii(s.Trim(), 13);
        }
    }
}
