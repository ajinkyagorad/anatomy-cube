#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using UnityEngine;

namespace Anatomy.EditorTools
{
    // Run only in the private-defined workspace with the staged shader imported.
    public static class AnatomyUsbOpaqueProbeValidation
    {
        const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        const string Keyword = "ANATOMY_OPAQUE_NO_DISCARD";
        [Serializable] sealed class CheckRow { public string name; public bool passed; }
        [Serializable] sealed class Report
        {
            public bool passed, physicalQuestTested, performanceMeasured;
            public string error, receipt_path, region, final_snapshot;
            public List<CheckRow> checks = new List<CheckRow>();
        }
        sealed class SavedSlot
        {
            public object Slot; public MeshRenderer Renderer; public MeshFilter Filter;
            public Mesh Display, Source; public Texture2D State;
            public Material Material, MaterialSnapshot; public Texture TextureBinding; public uint StateUpdate;
            public float Alpha, ClipOn; public bool KeywordState;
        }
        static object Field(object obj, string name) => obj.GetType().GetField(name, F).GetValue(obj);
        static void SetField(object obj, string name, object value) => obj.GetType().GetField(name, F).SetValue(obj, value);
        static object Call(AnatomyViewer viewer, string name, params object[] args)
        {
            var method = typeof(AnatomyViewer).GetMethod(name, F);
            if (method == null) throw new InvalidOperationException("Private gate API unavailable: " + name);
            try { return method.Invoke(viewer, args); }
            catch (TargetInvocationException error) { throw error.InnerException ?? error; }
        }
        static void Check(Report report, bool passed, string name)
        {
            report.checks.Add(new CheckRow { name = name, passed = passed });
            if (!passed) throw new InvalidOperationException(name);
        }
        static bool Armed(AnatomyViewer viewer) => (bool)Field(Call(viewer, "UsbOpaqueNoDiscardSnapshot"), "saved");
        static void Restore(AnatomyViewer viewer) => Call(viewer, "UsbRestoreOpaqueNoDiscard");
        static void Arm(AnatomyViewer viewer) => Call(viewer, "UsbSetOpaqueNoDiscard", true);
        static bool Validate(AnatomyViewer viewer) => (bool)Call(viewer, "UsbValidateOpaqueNoDiscardBeforeRender");
        static bool Consume(AnatomyViewer viewer) => (bool)Call(viewer, "UsbConsumeOpaqueRevocation");
        static bool PriorKeywords(List<SavedSlot> slots)
        {
            foreach (var saved in slots)
                if (saved.Material == null || saved.Material.IsKeywordEnabled(Keyword) != saved.KeywordState) return false;
            return true;
        }
        static void Negative(Report report, AnatomyViewer viewer, List<SavedSlot> slots, string reason)
        {
            bool rejected = false;
            try { Arm(viewer); }
            catch (InvalidOperationException error) { rejected = error.Message.Contains(reason); }
            Check(report, rejected, "Reject " + reason + " using the actual arming proof");
            Check(report, !Armed(viewer) && PriorKeywords(slots), "Rejected proof never leaves a fast material armed");
        }
        static void Revoked(Report report, AnatomyViewer viewer, List<SavedSlot> slots, string name)
        {
            Check(report, Validate(viewer), name + ": pre-render guard reports revocation");
            Check(report, !Armed(viewer) && PriorKeywords(slots), name + ": original keywords restored before draw");
            Check(report, Consume(viewer) && !Consume(viewer), name + ": notification is consumed exactly once");
        }
        public static async Task Run(AnatomyViewer viewer, string evidenceDirectory)
        {
            var report = new Report { region = viewer != null ? viewer.RegionKey : "" };
            var slots = new List<SavedSlot>();
            var clones = new List<UnityEngine.Object>();
            Exception failure = null;
            string path = Path.Combine(Path.GetFullPath(evidenceDirectory), "opaque-no-discard-gate-" +
                DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffffffZ") + "-" + Guid.NewGuid().ToString("N") + ".json");
            Directory.CreateDirectory(Path.GetDirectoryName(path)); report.receipt_path = path;
            try
            {
                Check(report, viewer != null && viewer.LearningMode == AnatomyLearningMode.AdultAnatomy &&
                    viewer.RegionKey == "abdomen-volume", "Fixture uses the actually loaded adult Abdomen");
                float deadline = Time.realtimeSinceStartup + 120;
                while (viewer.NavigationBusy || viewer.RegionLoading || !viewer.GeometryReady)
                { if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("Actual Abdomen readiness"); await Task.Yield(); }
                Check(report, !Armed(viewer), "Fixture begins without a pre-existing private probe");
                foreach (object slot in (IList)typeof(AnatomyViewer).GetField("m_Slots", F).GetValue(viewer))
                {
                    var renderer = (MeshRenderer)Field(slot, "Renderer");
                    if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                    var material = (Material)Field(slot, "Material"); var mesh = (Mesh)Field(slot, "DisplayMesh");
                    var source = (SystemMesh)Field(slot, "Mesh"); var state = (Texture2D)Field(slot, "StateTex");
                    var materialSnapshot = UnityEngine.Object.Instantiate(material); clones.Add(materialSnapshot);
                    slots.Add(new SavedSlot { Slot = slot, Renderer = renderer, Filter = (MeshFilter)Field(slot, "Filter"),
                        Display = mesh, Source = source.Mesh, State = state, Material = material, MaterialSnapshot = materialSnapshot,
                        TextureBinding = material.GetTexture("_StateTex"), StateUpdate = state.updateCount,
                        Alpha = material.GetFloat("_Alpha"), ClipOn = material.GetFloat("_ClipOn"),
                        KeywordState = material.IsKeywordEnabled(Keyword) });
                }
                Check(report, slots.Count > 0, "Actual visible indexed atlas slots exist");
                SavedSlot target = slots[0];
                foreach (var slot in slots) if (slot.Display.vertexCount < target.Display.vertexCount) target = slot;
                int index = -1;
                for (int sub = 0; sub < target.Display.subMeshCount && index < 0; sub++)
                { var indices = target.Display.GetIndices(sub, true); if (indices.Length > 0) index = indices[0]; }
                Check(report, index >= 0, "Negative controls use a truly submitted index");
                var uv = new List<Vector2>(); target.Display.GetUVs(1, uv);
                int owner = (int)uv[index].x;

                Arm(viewer);
                Check(report, Armed(viewer) && !Validate(viewer), "Actual opaque Abdomen proof arms and remains valid before render");
                foreach (var slot in slots) Check(report, slot.Material.IsKeywordEnabled(Keyword), "Proven active material is armed: " + slot.Material.name);
                Restore(viewer); Check(report, !Armed(viewer) && PriorKeywords(slots), "Explicit disable restores exact prior flags");

                var focusClone = UnityEngine.Object.Instantiate(target.Display); clones.Add(focusClone);
                var focus = new List<Vector2>(uv); focus[index] = new Vector2(focus[index].x, .5f); focusClone.SetUVs(1, focus);
                try
                {
                    SetField(target.Slot, "DisplayMesh", focusClone); target.Filter.sharedMesh = focusClone;
                    Negative(report, viewer, slots, "submitted_focus_not_one");
                }
                finally { Restore(viewer); SetField(target.Slot, "DisplayMesh", target.Display); target.Filter.sharedMesh = target.Display; }

                var hiddenClone = UnityEngine.Object.Instantiate(target.State); clones.Add(hiddenClone);
                var hidden = hiddenClone.GetPixels(0); hidden[owner] = Color.red; hiddenClone.SetPixels(hidden); hiddenClone.Apply(false);
                try
                {
                    SetField(target.Slot, "StateTex", hiddenClone); target.Material.SetTexture("_StateTex", hiddenClone);
                    Negative(report, viewer, slots, "referenced_owner_hidden");
                }
                finally { Restore(viewer); SetField(target.Slot, "StateTex", target.State); target.Material.SetTexture("_StateTex", target.TextureBinding); }

                try { Arm(viewer); target.Material.SetFloat("_Alpha", .55f); Revoked(report, viewer, slots, "Actual alpha property mutation"); }
                finally { Restore(viewer); target.Material.SetFloat("_Alpha", target.Alpha); }
                try { Arm(viewer); target.Material.SetFloat("_ClipOn", 1f); Revoked(report, viewer, slots, "Actual clip property mutation"); }
                finally { Restore(viewer); target.Material.SetFloat("_ClipOn", target.ClipOn); }

                var applyClone = UnityEngine.Object.Instantiate(target.State); clones.Add(applyClone);
                try
                {
                    SetField(target.Slot, "StateTex", applyClone); target.Material.SetTexture("_StateTex", applyClone);
                    Arm(viewer); uint before = applyClone.updateCount;
                    applyClone.SetPixel(owner, 0, Color.red); applyClone.Apply(false);
                    Check(report, applyClone.GetPixel(owner, 0).r == 1f, "A genuinely changed referenced clone texel is applied");
                    Check(report, applyClone.updateCount != before, "Real referenced clone pixel mutation changes the texture revision");
                    Revoked(report, viewer, slots, "Bound StateTex clone upload");
                }
                finally { Restore(viewer); SetField(target.Slot, "StateTex", target.State); target.Material.SetTexture("_StateTex", target.TextureBinding); }

                var bindingClone = UnityEngine.Object.Instantiate(target.Display); clones.Add(bindingClone);
                try { Arm(viewer); target.Filter.sharedMesh = bindingClone; Revoked(report, viewer, slots, "Actual filter mesh binding mutation"); }
                finally { Restore(viewer); target.Filter.sharedMesh = target.Display; }

                Arm(viewer); Call(viewer, "PushSurface", target.Slot);
                Check(report, !Armed(viewer) && PriorKeywords(slots), "Actual guarded PushSurface restores before changing material state");
                Check(report, Consume(viewer) && !Consume(viewer), "Mutator hook emits one-shot revocation for timing reset");
                Arm(viewer); Restore(viewer);
                Check(report, !Armed(viewer) && PriorKeywords(slots), "Final re-arm/restore survives all negative controls");
                report.passed = true;
            }
            catch (Exception error) { failure = error; report.error = error.ToString(); report.passed = false; }
            finally
            {
                try
                {
                    if (viewer != null) Restore(viewer);
                    foreach (var saved in slots)
                    {
                        SetField(saved.Slot, "DisplayMesh", saved.Display); saved.Filter.sharedMesh = saved.Display;
                        SetField(saved.Slot, "StateTex", saved.State); saved.Material.CopyPropertiesFromMaterial(saved.MaterialSnapshot);
                        saved.Material.SetTexture("_StateTex", saved.TextureBinding);
                        saved.Material.SetFloat("_Alpha", saved.Alpha); saved.Material.SetFloat("_ClipOn", saved.ClipOn);
                        if (saved.KeywordState) saved.Material.EnableKeyword(Keyword); else saved.Material.DisableKeyword(Keyword);
                        Check(report, ReferenceEquals(Field(saved.Slot, "DisplayMesh"), saved.Display) &&
                            saved.Filter.sharedMesh == saved.Display && ((SystemMesh)Field(saved.Slot, "Mesh")).Mesh == saved.Source &&
                            ReferenceEquals(Field(saved.Slot, "StateTex"), saved.State) && saved.State.updateCount == saved.StateUpdate,
                            "Finally restores exact source/display/texture identities without applying source textures");
                    }
                    Check(report, PriorKeywords(slots), "Finally preserves every prior material keyword");
                    if (viewer != null) report.final_snapshot = JsonUtility.ToJson(Call(viewer, "UsbOpaqueNoDiscardSnapshot"));
                }
                catch (Exception cleanupError) { report.passed = false; report.error += "\nRESTORE: " + cleanupError; failure = failure ?? cleanupError; }
                foreach (var clone in clones) if (clone != null) UnityEngine.Object.DestroyImmediate(clone);
                using (var output = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read)))
                    output.Write(JsonUtility.ToJson(report, true));
            }
            if (failure != null) throw new InvalidOperationException("Private opaque gate validation failed; evidence " + path, failure);
        }
    }
}
#endif
