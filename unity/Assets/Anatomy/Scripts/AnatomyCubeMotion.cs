using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

namespace Anatomy
{
    /// <summary>
    /// MOTION (round 6, owner: "since animations are there, we can expand it to motion of different
    /// sorts ... skeletal motion first ... another tab which relates to all kinds of motion of the body
    /// without breaking a mesh").
    ///
    /// The Z-Anatomy biomechanics rig (Gauthier Kervyn, Z-Biomechanics, CC BY-SA 4.0): 98 rig bones
    /// carry the 686 skeletal and joint structures, and 22 recorded motions move them
    /// (DataPipeline/cube/motion: export_rig.py in Blender, then build_motion.py). Bones are rigid,
    /// so every structure follows its bone exactly - nothing is bent or stretched. The shaders look up
    /// each structure's bone (_BoneOfId) and its matrix for this frame (_BoneTex, 3 rows per bone).
    /// v1 moves the skeleton reference; the lens and skin step aside while a motion plays. Muscles
    /// (origin / insertion lines of action) and tension come next. The rig's arm and hand retargeting is
    /// incomplete (its IK drivers read a property the file lacks): the hand rides the forearm, and in
    /// walking, running and jumping the arms ride the thorax (build_motion.py).
    /// </summary>
    public partial class AnatomyCubeSection
    {
        public const int MotionPage = 5;

        sealed class MotionAction { public string Name, Label; public int Frames, Fps, Offset; }
        sealed class MotionShow { public string Label, Icon; public string[] Actions; public bool Pose; public string Tip; }

        // What the tab offers (the rig's own names, grouped; single-frame poses are eased into and held).
        static readonly MotionShow[] MotionShows =
        {
            new MotionShow { Label = "WALK", Icon = "leg", Actions = new[] { "Walk 1" }, Tip = "Walking: the pelvis tilts and turns, hips, knees and ankles swing in turn, the arms counter-swing." },
            new MotionShow { Label = "WALK 2", Icon = "leg", Actions = new[] { "Walk 2" }, Tip = "A second recorded walk." },
            // JOG left out: the rig's jog bends the trunk about 60 degrees forward (a retargeting fault).
            new MotionShow { Label = "WALK 3", Icon = "leg", Actions = new[] { "Walk 3" }, Tip = "A third recorded walk." },
            new MotionShow { Label = "RUN JUMP", Icon = "leg", Actions = new[] { "Run Jump" }, Tip = "A run-up and a jump." },
            new MotionShow { Label = "JUMP", Icon = "leg", Actions = new[] { "Jump Forward" }, Tip = "A standing jump forward: crouch, extend, land." },
            new MotionShow { Label = "HOP", Icon = "leg", Actions = new[] { "Jump up and down, hop on one foot" }, Tip = "Jumping up and down, then hopping on one foot." },
            new MotionShow { Label = "RANGE", Icon = "arm", Actions = new[] { "Range of motions" }, Tip = "Range of motion: the main joints through their movements one after another." },
            new MotionShow { Label = "PUSH BOX", Icon = "arm", Actions = new[] { "Push heavy box" }, Tip = "Pushing a heavy box: leaning in, legs driving." },
            new MotionShow { Label = "PULL BOX", Icon = "arm", Actions = new[] { "Pull heavy box" }, Tip = "Pulling a heavy box backwards." },
            new MotionShow { Label = "PUSH-UP", Icon = "arm", Actions = new[] { "Push up-up", "Push up-down" }, Tip = "A push-up: between the up and the down position." },
            new MotionShow { Label = "YOGA", Icon = "spark", Actions = new[] { "Yoga-stretch", "Yoga-flex" }, Pose = false, Tip = "Two yoga poses, a stretch and a flex, one into the other." },
            new MotionShow { Label = "FOETAL", Icon = "spark", Actions = new[] { "Foetal pose" }, Pose = true, Tip = "The foetal position, eased into and held." },
        };

        readonly List<MotionAction> m_Actions = new List<MotionAction>();
        byte[] m_MotionBin; int m_MotionBones, m_HipsBone = -1;
        Dictionary<int, int> m_MotionIds;   // structure id -> bone
        Texture2D m_BoneOfId, m_BoneTex; Color[] m_BoneRows;
        public bool MotionReady => m_MotionBin != null && m_BoneOfId != null;
        public bool MotionActive { get; private set; }
        public int MotionShowIndex { get; private set; } = -1;
        public float MotionClock { get; private set; }
        public float MotionSpeed = 1f;
        public bool MotionInPlace = true, MotionPaused;
        static readonly float[] MotionSpeeds = { 0.25f, 0.5f, 1f, 1.5f, 2f };

        IEnumerator LoadMotion()
        {
            string root = Path.Combine(Application.streamingAssetsPath, "anatomy-cube", "motion");
            string json = null;
            yield return ReadStreaming(Path.Combine(root, "motion.json"), t => json = t);
            if (json == null) yield break;
            string bin = Path.Combine(root, "motion.bin"); if (!bin.Contains("://")) bin = "file://" + bin;
            using (var rq = UnityWebRequest.Get(bin))
            {
                yield return rq.SendWebRequest();
                if (rq.result != UnityWebRequest.Result.Success) yield break;
                m_MotionBin = rq.downloadHandler.data;
            }
            if (!(MiniJson.Parse(json) is Dictionary<string, object> d)) { m_MotionBin = null; yield break; }
            var bones = (List<object>)d["bones"];
            m_MotionBones = bones.Count;
            m_HipsBone = bones.FindIndex(b => (string)b == "Hips");
            m_MotionIds = new Dictionary<int, int>();
            foreach (var kv in (Dictionary<string, object>)d["ids"]) m_MotionIds[int.Parse(kv.Key)] = Convert.ToInt32(kv.Value);
            foreach (Dictionary<string, object> a in (List<object>)d["actions"])
                m_Actions.Add(new MotionAction { Name = (string)a["name"], Frames = Convert.ToInt32(a["frames"]), Fps = Convert.ToInt32(a["fps"]), Offset = Convert.ToInt32(a["offset"]) });
            while (!m_IndexReady) yield return null;
            BuildBoneTextures();
            Debug.Log($"[CubeMotion] {m_Actions.Count} motions, {m_MotionBones} bones, {m_MotionIds.Count} structures rigged");
        }

        void BuildBoneTextures()
        {
            // Structure id -> bone + 1 (0: not rigged), 1024 ids per row.
            int width = 1024, rows = 64;
            m_BoneOfId = new Texture2D(width, rows, TextureFormat.RFloat, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "Bone of id" };
            var px = new float[width * rows];
            foreach (var kv in m_MotionIds) if (kv.Key > 0 && kv.Key < px.Length) px[kv.Key] = kv.Value + 1;
            m_BoneOfId.SetPixelData(px, 0); m_BoneOfId.Apply(false, false);
            m_BoneTex = new Texture2D(m_MotionBones * 3, 1, TextureFormat.RGBAFloat, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "Bone matrices" };
            m_BoneRows = new Color[m_MotionBones * 3];
            Shader.SetGlobalTexture("_BoneOfId", m_BoneOfId);
            Shader.SetGlobalTexture("_BoneTex", m_BoneTex);
            Shader.SetGlobalFloat("_MotionOn", 0f);
        }

        MotionAction FindAction(string name) => m_Actions.Find(a => a.Name == name);

        public void StartMotion(int show)
        {
            if (!MotionReady) { Notify("motion data is not in this build", true); return; }
            if (MotionActive && MotionShowIndex == show) { StopMotion(); return; }
            StopStory();
            MotionShowIndex = show; MotionClock = 0f; MotionActive = true; MotionPaused = false;
            Shader.SetGlobalFloat("_MotionOn", 1f);
            Notify("MOTION " + MotionShows[show].Label + ": the skeleton moves on the Z-Anatomy rig (bones rigid)", false);
        }

        public void StopMotion()
        {
            if (!MotionActive) return;
            MotionActive = false; MotionShowIndex = -1;
            Shader.SetGlobalFloat("_MotionOn", 0f);
        }

        /// <summary>Length in seconds of what a show plays (poses: 1.5 s in, held; two poses: back and forth).</summary>
        float ShowLength(MotionShow s)
        {
            if (s.Actions.Length > 1) return 4f;
            var a = FindAction(s.Actions[0]); if (a == null) return 1f;
            return a.Frames <= 1 ? 1.5f : (a.Frames - 1) / (float)a.Fps;
        }

        void UpdateMotion(float dt)
        {
            if (!MotionActive || !MotionReady) return;
            var show = MotionShows[MotionShowIndex];
            float len = ShowLength(show);
            if (!MotionPaused) MotionClock += dt * MotionSpeed;
            // Poses ease in and hold; motions loop.
            if (show.Actions.Length == 1 && FindAction(show.Actions[0])?.Frames <= 1)
            {
                float w = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(MotionClock / len));
                WriteBones(FindAction(show.Actions[0]), 0f, null, 0f, w);
            }
            else if (show.Actions.Length > 1)
            {
                float u = 0.5f - 0.5f * Mathf.Cos(MotionClock / len * Mathf.PI * 2f);   // A -> B -> A
                float w = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(MotionClock / 1.5f));
                WriteBones(FindAction(show.Actions[0]), 0f, FindAction(show.Actions[1]), u, w);
            }
            else
            {
                var a = FindAction(show.Actions[0]);
                float t = Mathf.Repeat(MotionClock, len);
                WriteBones(a, t * a.Fps, null, 0f, 1f);
            }
        }

        /// <summary>Upload this frame's bone matrices: action A at frame f, blended toward action B's first
        /// frame by u, and from the rest pose by w. Matrices are body space (the rig is in atlas space).</summary>
        void WriteBones(MotionAction a, float f, MotionAction b, float u, float w)
        {
            if (a == null) return;
            int f0 = Mathf.Clamp(Mathf.FloorToInt(f), 0, a.Frames - 1), f1 = Mathf.Min(f0 + 1, a.Frames - 1);
            float ft = f - f0;
            Vector3 hold = Vector3.zero;
            if (MotionInPlace && m_HipsBone >= 0 && a.Frames > 1)
            {
                // Keep the body where it stands: take out the pelvis's travel over the ground.
                var h = Row3(a, f0, m_HipsBone, 3) * (1 - ft) + Row3(a, f1, m_HipsBone, 3) * ft - Row3(a, 0, m_HipsBone, 3);
                hold = new Vector3(h.x, 0f, h.z);
            }
            for (int k = 0; k < m_MotionBones; k++)
            {
                for (int r = 0; r < 3; r++)
                {
                    Vector4 row = Row(a, f0, k, r) * (1 - ft) + Row(a, f1, k, r) * ft;
                    if (b != null) row = row * (1 - u) + Row(b, 0, k, r) * u;
                    var id = new Vector4(r == 0 ? 1 : 0, r == 1 ? 1 : 0, r == 2 ? 1 : 0, 0);
                    row = id * (1 - w) + row * w;
                    row.w -= r == 0 ? hold.x * w : r == 2 ? hold.z * w : 0f;
                    if (!FlipX)
                    {
                        // The chunks are in Unity space (build_cube_chunks negates glTF x), the rig is in
                        // glTF space: F M F, F = diag(-1, 1, 1). (FlipX mirrors the body back to glTF.)
                        // Round 7: this was applied the wrong way round, so each arm moved by the other's motion.
                        if (r == 0) { row.y = -row.y; row.z = -row.z; } else { row.x = -row.x; }
                        if (r == 0) row.w = -row.w;
                    }
                    m_BoneRows[k * 3 + r] = new Color(row.x, row.y, row.z, row.w);
                }
            }
            m_BoneTex.SetPixels(m_BoneRows); m_BoneTex.Apply(false, false);
        }

        Vector4 Row(MotionAction a, int frame, int bone, int r)
        {
            int o = a.Offset + ((frame * m_MotionBones + bone) * 12 + r * 4) * 4;
            return new Vector4(BitConverter.ToSingle(m_MotionBin, o), BitConverter.ToSingle(m_MotionBin, o + 4),
                               BitConverter.ToSingle(m_MotionBin, o + 8), BitConverter.ToSingle(m_MotionBin, o + 12));
        }

        /// <summary>The translation column of a bone's matrix.</summary>
        Vector3 Row3(MotionAction a, int frame, int bone, int col)
        {
            int o = a.Offset + (frame * m_MotionBones + bone) * 48;
            return new Vector3(BitConverter.ToSingle(m_MotionBin, o + col * 4), BitConverter.ToSingle(m_MotionBin, o + 16 + col * 4), BitConverter.ToSingle(m_MotionBin, o + 32 + col * 4));
        }

        /// <summary>A body-space point of structure id, moved by its bone now (for tests).</summary>
        public Vector3 MotionPoint(int id, Vector3 b)
        {
            if (!MotionActive || m_MotionIds == null || !m_MotionIds.TryGetValue(id, out int k)) return b;
            var r0 = m_BoneRows[k * 3]; var r1 = m_BoneRows[k * 3 + 1]; var r2 = m_BoneRows[k * 3 + 2];
            return new Vector3(r0.r * b.x + r0.g * b.y + r0.b * b.z + r0.a, r1.r * b.x + r1.g * b.y + r1.b * b.z + r1.a, r2.r * b.x + r2.g * b.y + r2.b * b.z + r2.a);
        }

        // ---- the MOTION page ----
        float BuildMotionPage(float y)
        {
            m_Menu.LiveLine(() => "<b>MOTION</b>  <alpha=#99>the skeleton on the Z-Anatomy rig: bones move as rigid pieces", y, 0.0078f, 0.02f);
            y -= 0.03f;
            for (int i = 0; i < MotionShows.Length; i++)
            {
                int k = i; var s = MotionShows[i];
                float x = -0.106f + (i % 3) * 0.106f;
                var bt = m_Menu.Add(s.Label, x, y, 0.102f, () => StartMotion(k), () => MotionActive && MotionShowIndex == k, null, 0.029f, AnatomyCubeMenu.Kind.Demo, s.Icon);
                bt.Tip = s.Tip + " Press again to stop.";
                if (i % 3 == 2) y -= 0.031f;
            }
            y -= 0.008f;
            var R = AnatomyCubeMenu.Kind.Round;
            T(m_Menu.SwapButton(-0.13f, y, 0.03f, () => MotionPaused = !MotionPaused, () => MotionActive && !MotionPaused, "play", "pause"), "PLAY / PAUSE the motion.");
            T(m_Menu.Add("<", -0.09f, y, 0.024f, () => MotionSpeed = MotionSpeeds[Mathf.Max(0, Array.IndexOf(MotionSpeeds, MotionSpeed) - 1)], null, null, 0.024f, R), "Slower (down to 0.25x).");
            T(m_Menu.Add("SPEED", -0.05f, y, 0.05f, () => MotionSpeed = MotionSpeeds[(Array.IndexOf(MotionSpeeds, MotionSpeed) + 1) % MotionSpeeds.Length], null, () => $"{MotionSpeed:0.##}x", 0.03f, AnatomyCubeMenu.Kind.Cycler),
              "Speed of the motion, 0.25x to 2x.");
            T(m_Menu.Add(">", -0.01f, y, 0.024f, () => MotionSpeed = MotionSpeeds[Mathf.Min(MotionSpeeds.Length - 1, Array.IndexOf(MotionSpeeds, MotionSpeed) + 1)], null, null, 0.024f, R), "Faster (up to 2x).");
            T(m_Menu.Add("IN PLACE", 0.06f, y, 0.08f, () => MotionInPlace = !MotionInPlace, () => MotionInPlace, null, 0.03f, AnatomyCubeMenu.Kind.Toggle),
              "IN PLACE: the body walks or jumps on the spot. Off: it travels as recorded (and comes back each loop).");
            T(m_Menu.Add("STOP", 0.135f, y, 0.05f, StopMotion), "Stop: back to the anatomical position.");
            y -= 0.034f;
            m_Menu.HelpLine("Turn the body with TURN BODY or the stick to watch from any side.\n" +
                            "Rig and motions: Z-Anatomy Z-Biomechanics (Gauthier Kervyn), CC BY-SA 4.0.\nMuscles and their tension follow in the next version.", y, 0.04f);
            m_Menu.BakeIcons(MotionPage);
            return y;
        }
    }
}
