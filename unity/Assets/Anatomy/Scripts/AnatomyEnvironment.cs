using UnityEngine;
using UnityEngine.XR.ARFoundation;

namespace Anatomy
{
    /// <summary>
    /// Passthrough is the default. Optional VR rooms for when the real room is
    /// the wrong place to look at a body - a dark theatre and a light clinic.
    /// </summary>
    // Terrace and Studio are Anatomy Cube's VR rooms (AnatomyCubeWorld); the store app never selects them.
    public enum RoomMode { Passthrough, Theater, Clinic, Terrace, Studio }

    public static class AnatomyEnvironment
    {
        public static RoomMode Mode { get; private set; } = RoomMode.Passthrough;

        static GameObject s_Floor;
        static GameObject s_Stage;

        public static void Cycle()
        {
            if (AnatomyEdition.PassthroughOnly) { Set(RoomMode.Passthrough); return; }
            if (AnatomyEdition.Desktop) { Set(Mode == RoomMode.Theater ? RoomMode.Clinic : RoomMode.Theater); return; }
            Mode = Mode switch
            {
                RoomMode.Passthrough => RoomMode.Theater,
                RoomMode.Theater => RoomMode.Clinic,
                _ => RoomMode.Passthrough,
            };
            Apply();
        }

        public static void Set(RoomMode mode)
        {
            // The cube's own rooms are allowed on the headset; the store app stays passthrough-only.
            Mode = mode == RoomMode.Terrace || mode == RoomMode.Studio ? mode
                : AnatomyEdition.PassthroughOnly ? RoomMode.Passthrough
                : AnatomyEdition.Desktop && mode == RoomMode.Passthrough ? RoomMode.Theater : mode;
            Apply();
        }

        public static string Label => Mode switch
        {
            RoomMode.Theater => "ROOM THTR",
            RoomMode.Clinic => "ROOM CLIN",
            RoomMode.Terrace => "ROOM TERRACE",
            RoomMode.Studio => "ROOM STUDIO",
            _ => "ROOM REAL",
        };

        public static void Apply()
        {
            bool vr = Mode != RoomMode.Passthrough;
            // Guardian first (17 Nov 2026): into a VR room it is asked back while passthrough still shows; into REAL ROOM it
            // is hidden once the feed renders (AnatomyBoundary retries until the runtime allows it).
            AnatomyBoundary.Request();

            foreach (var bg in Object.FindObjectsByType<ARCameraBackground>(FindObjectsInactive.Include))
                if (bg != null) bg.enabled = !vr;
            // Round 10 field report (owner: "passthrough is still visible in places, I can see my laptop through transparent
            // parts"): a see-through surface leaves the frame's alpha below 1 and the compositor shows the camera feed
            // there. In a VR room the feed itself is switched off, so nothing can show through. (The store line is
            // passthrough-only and never takes this branch.)
            foreach (var cm in Object.FindObjectsByType<ARCameraManager>(FindObjectsInactive.Include))
                if (cm != null && cm.enabled == vr) cm.enabled = !vr;

            if (!vr)
            {
                if (s_Floor != null) s_Floor.SetActive(false);
                if (s_Stage != null) s_Stage.SetActive(false);
                return;
            }

            // The cube's rooms bring their own floor and walls.
            if (Mode == RoomMode.Terrace || Mode == RoomMode.Studio)
            {
                if (s_Floor != null) s_Floor.SetActive(false);
                if (s_Stage != null) s_Stage.SetActive(false);
                return;
            }

            EnsureFloor();
            s_Floor.SetActive(true);
            if (s_Stage != null) s_Stage.SetActive(true);

            bool theater = Mode == RoomMode.Theater;
            var floor = theater
                ? new Color(0.06f, 0.07f, 0.10f, 1f)
                : new Color(0.78f, 0.74f, 0.68f, 1f);
            var grid = theater
                ? new Color(0.20f, 0.45f, 0.62f, 1f)
                : new Color(0.55f, 0.50f, 0.42f, 1f);

            var floorMr = s_Floor.GetComponent<MeshRenderer>();
            if (floorMr != null && floorMr.sharedMaterial != null)
                floorMr.sharedMaterial.color = floor;

            var stageMr = s_Stage != null ? s_Stage.GetComponent<MeshRenderer>() : null;
            if (stageMr != null && stageMr.sharedMaterial != null)
                stageMr.sharedMaterial.SetColor(HoloTheme.BaseColorId, grid);
        }

        static void EnsureFloor()
        {
            if (s_Floor != null) return;

            var slab = GameObject.CreatePrimitive(PrimitiveType.Quad);
            slab.name = "RoomFloor";
            Object.Destroy(slab.GetComponent<Collider>());
            slab.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            slab.transform.position = new Vector3(0f, 0f, 0f);
            slab.transform.localScale = new Vector3(10f, 10f, 1f);
            var mat = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { name = "RoomFloor" };
            mat.color = new Color(0.78f, 0.74f, 0.68f, 1f);
            slab.GetComponent<MeshRenderer>().sharedMaterial = mat;
            s_Floor = slab;

            var plate = HoloFactory.GridPlate(null, "RoomStage", Vector3.zero, 3.2f,
                                              HoloPalette.Ice, 16f);
            plate.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            plate.transform.position = new Vector3(0f, 0.005f, 0f);
            s_Stage = plate.gameObject;
        }
    }
}
