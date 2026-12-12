using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEditor;

namespace Anatomy.EditorTools
{
    public static class AnatomyRegionValidation
    {
        [Serializable] sealed class Report
        {
            public bool passed, physicalQuestTested = false, sustained72FpsVerified = false;
            public int checks, detailedRegions, maximumRegionTriangles;
            public string error;
            public List<string> verifiedRegions = new List<string>();
        }
        static Report report = new Report();
        static bool started, done;
        static int index, phase, due;
        static List<AnatomyRegion> regions;
        static Mesh previousSource;
        static ExtractedPiece extracted, arrangedFirst, arrangedSecond;
        static string directory;
        static void Check(bool value, string why)
        {
            if (!value) throw new InvalidOperationException(why);
            report.checks++;
        }
        static IList Slots(AnatomyViewer v) => (IList)typeof(AnatomyViewer).GetField("m_Slots", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(v);
        static object Field(object o, string name) => o.GetType().GetField(name).GetValue(o);

        static void Capture(AnatomyViewer viewer, string path, int w, int h, bool cover, bool logo)
        {
            if (Environment.GetEnvironmentVariable("ANATOMY_REGION_NO_CAPTURES") != "1" || (Environment.GetEnvironmentVariable("ANATOMY_CAPTURE_CHEST")=="1" && Path.GetFileName(path).StartsWith("upper-chest-right-front")))
                AnatomyStoreCapture.Render(viewer,path,w,h,cover,logo);
        }

        public static bool Tick(AnatomyViewer viewer)
        {
            if (done) return true;
            if (viewer == null || viewer.RegionLoading || viewer.SystemCount == 0 || !viewer.GeometryReady || Time.frameCount < due) return false;
            try
            {
                if (!started)
                {
                    viewer.ValidationUseWholeParts(true);
                    directory = Environment.GetEnvironmentVariable("ANATOMY_REGION_EVIDENCE") ?? "/home/triton/design-reviews/anatomy-regions-20260917";
                    Directory.CreateDirectory(directory);
                    Check(viewer.RegionKey == "overview" && viewer.RegionNavigation, "Starts in body overview");
                    Check(viewer.VisibleTriangleCount == 60000, "Whole body uses the smoother 60k navigation surface");
                    Check(viewer.CurrentRegion.children.Length == 6, "Overview exposes six anatomical groups");
                    Check(!viewer.SingleSystemMode, "Regional layers are independent, not radio buttons");
                    Capture(viewer, Path.Combine(directory, "00-body-overview.png"), 1400, 1400, false, false);
                    regions = new List<AnatomyRegion>();
                    foreach (var region in viewer.RegionCatalog.regions)
                        if (region.children == null || region.children.Length == 0) regions.Add(region);
                    Check(regions.Count >= 42, "All primary anatomical regions retained with density subdivisions");
                    // Exercise the real body-point selection path, not just menu navigation.
                    int hand = viewer.SystemAt(0).Structures.FindIndex(s => s.file == "left-hand");
                    Check(hand >= 0, "Hand can be selected directly on whole body");
                    viewer.ExtractFromBody(0, hand);
                    started = true; phase = -1; due = Time.frameCount + 3; return false;
                }
                if (phase == -1)
                {
                    Check(viewer.RegionKey == "left-hand" && viewer.RegionalDetail, "Pointing at overview hand opens full-detail hand directly");
                    Check(viewer.AdvancedEnabled, "Regional visualization controls enabled on Quest");
                    Check(viewer.LayerState(0) == AnatomyLayerState.Active, "Bone starts active");
                    viewer.SetLayerState(0, AnatomyLayerState.Hidden); phase = -2; due = Time.frameCount + 3; return false;
                }
                if (phase == -2)
                {
                    var slot = Slots(viewer)[0];
                    Check(!((Renderer)Field(slot,"Renderer")).enabled && !((Collider)Field(slot,"Collider")).enabled, "Hidden removes drawing and picking");
                    viewer.CycleLayerState(0); phase = -3; due = Time.frameCount + 3; return false;
                }
                if (phase == -3)
                {
                    var slot = Slots(viewer)[0];
                    Check(viewer.LayerState(0) == AnatomyLayerState.Context, "Hidden cycles to context");
                    Check(((Renderer)Field(slot,"Renderer")).enabled && !((Collider)Field(slot,"Collider")).enabled, "Faded layer does not intercept rays");
                    viewer.CycleLayerState(0); phase = -4; due = Time.frameCount + 3; return false;
                }
                if (phase == -4)
                {
                    Check(viewer.LayerState(0) == AnatomyLayerState.Active && ((Collider)Field(Slots(viewer)[0],"Collider")).enabled, "Active restores ray selection");
                    viewer.FocusStructure(0,0); phase = -5; due = Time.frameCount + 3; return false;
                }
                if (phase == -5)
                {
                    Check(viewer.IsIsolated && viewer.VisibleTriangleCount == viewer.CurrentRegion.triangles, "Highlight preserves all context geometry");
                    var slot = Slots(viewer)[0]; var mat=(Material)Field(slot,"Material");
                    Check(mat.GetFloat("_IsolateId") == 0, "Selection remains highlighted after pointer leaves");
                    foreach (int id in (int[])Field(slot,"PickIds")) Check(id == 0,"Focused pick mesh contains only selected structure");
                    for (int i=1;i<viewer.SystemCount;i++) Check(!((Collider)Field(Slots(viewer)[i],"Collider")).enabled,"Passive layers cannot intercept focused structure");
                    viewer.ClearFocus(); viewer.SetRegionExplosion(.5f); phase = -6; due = Time.frameCount + 3; return false;
                }
                if (phase == -6)
                {
                    // Clearing focus starts geometry refresh, so the first explode may be deferred.
                    if (!viewer.Burst3D) { viewer.SetRegionExplosion(.5f); due=Time.frameCount+3;return false; }
                    Check(viewer.BurstAmount == .5f, "Explicit radial explode amount retained");
                    for (int i=0;i<viewer.SystemCount;i++)
                    {
                        var slot=Slots(viewer)[i];var display=((MeshFilter)Field(slot,"Filter")).sharedMesh;var source=viewer.SystemAt(i).Mesh;
                        Check(((MeshCollider)Field(slot,"Collider")).sharedMesh==display,"Exploded visual and collision geometry agree");
                        if(viewer.SystemAt(i).SystemName.StartsWith("1:")) Check(display.bounds==source.bounds,"Bones remain at assembly center");
                        else Check(display.vertices[0]!=source.vertices[0],"Nonbone structure moves radially");
                    }
                    viewer.SetRegionExplosion(0); phase=-7;due=Time.frameCount+3;return false;
                }
                if (phase == -7)
                {
                    for(int i=0;i<viewer.SystemCount;i++) Check(((MeshFilter)Field(Slots(viewer)[i],"Filter")).sharedMesh.vertices[0]==viewer.SystemAt(i).Mesh.vertices[0],"Reassemble restores source position exactly");
                    float before=viewer.BodyHeight;viewer.ScaleRegion(1.2f);Check(viewer.BodyHeight>before,"Larger button scales region");viewer.ScaleRegion(1f/1.2f);Check(Mathf.Abs(viewer.BodyHeight-before)<1e-5f,"Smaller reverses scale");
                    for(int i=0;i<4;i++)viewer.CycleColorMode();Check(viewer.Coloring==ColorMode.Solid,"All four visualization modes reachable and cycle back");
                    viewer.SetColorMode(ColorMode.Anatomical);
                    var modeMaterial=(Material)Field(Slots(viewer)[0],"Material");
                    Check(modeMaterial.GetFloat("_Solid")==0 && modeMaterial.GetFloat("_ZWrite")==0,"Hologram uses smooth transparent original rendering");
                    Check(modeMaterial.GetFloat("_SrcBlend")==5 && modeMaterial.GetFloat("_DstBlend")==10,"Transparency has alpha blend factors");
                    viewer.SetColorMode(ColorMode.Solid);
                    Check(modeMaterial.GetFloat("_Solid")==1 && modeMaterial.GetFloat("_ZWrite")==1,"Real Anatomy restores solid depth writing");
                    foreach (var style in new[] { ColorMode.Solid, ColorMode.Vibrant, ColorMode.Density })
                    {
                        viewer.SetColorMode(style);
                        foreach(var slot in Slots(viewer))
                        {
                            var material=(Material)Field(slot,"Material");
                            Check(material.GetFloat("_Solid")==1 && material.GetFloat("_Context")==0,
                                "Opaque style restores every visible layer: "+style);
                        }
                    }
                    viewer.SetSurfaceOpacity(.35f);
                    Check(Mathf.Abs(modeMaterial.GetFloat("_Alpha")-.35f)<.001f,"Opacity reaches actual shader");
                    viewer.FocusStructure(0,0);
                    viewer.SetSurfaceMode(SurfaceMode.Opaque);
                    Check(!viewer.IsIsolated && modeMaterial.GetFloat("_Solid")==1,"Opaque escapes faded isolation");
                    var flags=BindingFlags.Instance|BindingFlags.NonPublic;
                    typeof(AnatomyViewer).GetField("m_HoverSystem",flags).SetValue(viewer,-1);
                    typeof(AnatomyViewer).GetField("m_HoverStructure",flags).SetValue(viewer,-1);
                    typeof(AnatomyViewer).GetField("m_LastSystem",flags).SetValue(viewer,0);
                    typeof(AnatomyViewer).GetField("m_LastStructure",flags).SetValue(viewer,0);
                    viewer.ToggleHighlightPointed();
                    typeof(AnatomyViewer).GetMethod("ClearHover",flags).Invoke(viewer,null);
                    Check(viewer.IsHighlighted && modeMaterial.GetFloat("_SelectedId")==0,"Persistent highlight survives ray leaving");
                    typeof(AnatomyViewer).GetField("m_LastStructure",flags).SetValue(viewer,1);
                    viewer.ToggleHighlightPointed();
                    Check(modeMaterial.GetFloat("_SelectedId")==1,"Highlight moves to newly pointed structure");
                    viewer.ClearHighlight();
                    Check(!viewer.IsHighlighted && modeMaterial.GetFloat("_SelectedId")==-1,"Clear releases highlight without changing visibility");
                    viewer.SetColorMode(ColorMode.Solid);
                    Vector3 position=viewer.Body.position+new Vector3(.08f,.04f,.02f);
                    Quaternion rotation=Quaternion.Euler(14,32,7);
                    viewer.SetBodyPose(position,rotation);viewer.ApplyBodyTransform();
                    Check(Vector3.Distance(viewer.Body.position,position)<.0001f && Quaternion.Angle(viewer.Body.rotation,rotation)<.01f,
                        "Whole-region free grab pose survives normal transform updates");
                    foreach(var systemSlot in Slots(viewer))
                    {
                        var mesh=((SystemMesh)Field(systemSlot,"Mesh")).Mesh;
                        bool bounded=true;foreach(var weight in mesh.uv2) bounded &= weight.y>=0 && weight.y<=1;Check(bounded,"Imported Gaussian weights bounded");
                    }
                    var dashboard=viewer.GetComponent<AnatomyWristMenu>();dashboard.ShowSources();
                    var dashboardRows=(IList)typeof(AnatomyWristMenu).GetField("m_Rows",flags).GetValue(dashboard);
                    foreach(string label in new[]{"Anatomy","Hologram","Vibrant","Density","REASSEMBLE","GRAB","SYSTEMS","SAVE","RESTORE","TOOLS"})
                    {
                        bool present=false;foreach(var row in dashboardRows)if((string)Field(row,"Text")==label)present=true;
                        Check(present,"Main panel directly exposes "+label);
                    }
                    int sliders=0;foreach(var row in dashboardRows)if(Field(row,"Drag")!=null && (string)Field(row,"Text")=="")sliders++;
                    Check(sliders==3,"Opacity, size and explosion sliders remain together on main panel");
                    Check(AnatomyUiMeshes.Forearm.triangles.Length/3==4687,"Style previews use actual simplified forearm geometry");
                    Check(AnatomyUiMeshes.Body.triangles.Length/3==30000,"Miniature body uses indexed source regions");
                    var mini=dashboard.PanelTransform.Find("Pick a body region");
                    var selector=mini.GetComponent<MeshCollider>();
                    bool miniWasActive=mini.root.gameObject.activeSelf;mini.root.gameObject.SetActive(true);Physics.SyncTransforms();
                    bool hitMini=selector.Raycast(new Ray(mini.TransformPoint(new Vector3(0,.25f,-1)),mini.forward),out var miniHit,1);
                    mini.root.gameObject.SetActive(miniWasActive);
                    Check(hitMini && !string.IsNullOrEmpty(AnatomyUiMeshes.BodyRegion(miniHit.triangleIndex)),"Miniature ray hit resolves an anatomical region");
                    var wrist=viewer.GetComponent<AnatomyWristMenu>();wrist.ShowRegions();
                    Check(wrist.PanelTransform!=null,"All regions navigation is reachable");wrist.ShowSources();
                    viewer.CycleClip();Check(viewer.ClipMode==1,"Section tool reachable");viewer.CycleClip();
                    arrangedFirst = viewer.ExtractFromBody(0,0)?.GetComponent<ExtractedPiece>();
                    arrangedSecond = viewer.ExtractFromBody(0,1)?.GetComponent<ExtractedPiece>();
                    Check(arrangedFirst != null && arrangedSecond != null, "Two independent regional parts can be extracted");
                    viewer.ArrangeLooseParts();phase=-8;due=Time.frameCount+3;return false;
                }
                if (phase == -8)
                {
                    Check(!arrangedFirst.GetComponent<Renderer>().bounds.Intersects(arrangedSecond.GetComponent<Renderer>().bounds), "Arrange parks loose parts without overlapping their bounds");
                    Check(arrangedFirst.Bounds == null && arrangedSecond.Bounds == null, "Regional parts have no persistent bounding boxes");
                    Check(arrangedFirst.Menu != null && arrangedSecond.Menu != null, "Detached controls retained");
                    var vf = BindingFlags.Instance | BindingFlags.NonPublic;
                    var cache = typeof(AnatomyViewer).GetField("m_Pick", vf);
                    var frame = typeof(AnatomyViewer).GetField("m_PickFrame", vf);
                    var tick = typeof(AnatomyPieceMenu).GetMethod("LateUpdate", vf);
                    var menu = arrangedFirst.Menu;
                    var panel = (Component)typeof(AnatomyPieceMenu).GetField("m_Panel", vf).GetValue(menu);
                    cache.SetValue(viewer, new AnatomyViewer.RayPick(null, arrangedFirst, -1, -1, null, Vector3.zero, 1));
                    frame.SetValue(viewer, Time.frameCount); tick.Invoke(menu,null);
                    Check(panel.gameObject.activeSelf, "Pointing at a loose part reveals its controls");
                    var row = menu.GetComponentInChildren<WristRowTag>(true);
                    cache.SetValue(viewer, new AnatomyViewer.RayPick(row, null, -1, -1, null, Vector3.zero, 1));
                    tick.Invoke(menu,null);
                    Check(panel.gameObject.activeSelf, "Moving from part onto its menu keeps controls reachable");
                    cache.SetValue(viewer, new AnatomyViewer.RayPick(null, null, -1, -1, null, Vector3.zero, 0));
                    tick.Invoke(menu,null);
                    Check(panel.gameObject.activeSelf, "Detached part controls stay available after pointer leaves");
                    viewer.InspectedPiece=arrangedSecond;
                    tick.Invoke(menu,null);
                    Check(!panel.gameObject.activeSelf,"Selecting another part hides previous card");
                    viewer.InspectedPiece=arrangedFirst;tick.Invoke(menu,null);
                    var rows=(IList)typeof(AnatomyPieceMenu).GetField("m_Rows",vf).GetValue(menu);
                    var lockRow=rows[0];var returnRow=rows[1];
                    var lockChip=(Component)Field(lockRow,"Chip");var returnChip=(Component)Field(returnRow,"Chip");
                    Check(Mathf.Abs(lockChip.transform.localPosition.y-returnChip.transform.localPosition.y)<.0001f,"Lock and return share one compact row");
                    ((Action)Field(lockRow,"Activate"))();Check(arrangedFirst.Locked,"Detached lock action works");
                    ((Action)Field(lockRow,"Activate"))();Check(!arrangedFirst.Locked,"Detached unlock action works");
                    var fullName=arrangedFirst.DisplayName;
                    var labels=menu.GetComponentsInChildren<TMPro.TextMeshPro>(true);
                    Check(Array.Exists(labels,t=>t.text==AnatomyLibrary.Ascii(fullName,int.MaxValue)),"Detached title contains full source name");
                    frame.SetValue(viewer,-1);
                    viewer.ReturnAllPieces();Check(viewer.ExtractedCount==0,"Return all clears the comparison layout");
                    viewer.ResetAll();viewer.OpenRegion(regions[0].key);phase=0;due=Time.frameCount+3;return false;
                }
                var current = regions[Math.Min(index, regions.Count - 1)];
                if (phase == 0)
                {
                    Check(viewer.RegionKey == current.key && viewer.RegionalDetail, "Detailed region loaded: " + current.key);
                    Check(previousSource == null, "Previous source mesh unloaded: " + current.key);
                    Check(AnatomyCombined.Root == "anatomy-regions/" + current.key, "Loader restricted to selected region");
                    var atlas = JsonUtility.FromJson<AnatomyAtlas>(File.ReadAllText(Path.Combine(Application.streamingAssetsPath, AnatomyCombined.Root, "atlas.json")));
                    Check(viewer.SystemCount == atlas.systems.Length && viewer.VisibleSystemCount == viewer.SystemCount, "Every available regional system visible");
                    Check(viewer.VisibleTriangleCount == current.triangles, "All clipped triangles retained: " + current.key);
                    Check(viewer.VisibleTriangleCount <= 1000000, "Whole-structure region stays below one million source triangles");
                    if (current.key.EndsWith("-hand"))
                    {
                        Check(Array.Exists(atlas.systems, s => s.id == 5), "Hand includes original blood vessels");
                        Check(Array.Exists(atlas.systems, s => s.id == 7), "Hand includes original peripheral nerves");
                    }
                    Check(viewer.ExtractedCount == 0, "No pieces from previous region");
                    foreach (var slot in Slots(viewer))
                    {
                        var root = (Transform)Field(slot,"Root");
                        Check(root.localPosition == ((Transform)Field(Slots(viewer)[0],"Root")).localPosition, "All newly loaded systems share one anatomical origin");
                        var collider = (MeshCollider)Field(slot,"Collider");
                        var renderer = (MeshRenderer)Field(slot,"Renderer");
                        var filter = (MeshFilter)Field(slot,"Filter");
                        var pick = (int[])Field(slot,"PickIds");
                        int slotIndex = Slots(viewer).IndexOf(slot);
                        Check(renderer.enabled && collider.enabled == (viewer.LayerState(slotIndex) == AnatomyLayerState.Active), "Context is visible but lets active anatomy receive input");
                        Check(collider.sharedMesh == filter.sharedMesh && collider.sharedMesh.triangles.Length == pick.Length * 3, "Picking and visible triangles agree");
                    }
                    report.maximumRegionTriangles = Math.Max(report.maximumRegionTriangles, viewer.VisibleTriangleCount);
                    viewer.Yaw = 0; viewer.ApplyBodyTransform();
                    Capture(viewer, Path.Combine(directory, current.key + "-surface.png"), 1000, 1000, false, false);
                    for (int s=0;s<viewer.SystemCount;s++)
                        if (viewer.SystemAt(s).SystemName.StartsWith("9:") || viewer.SystemAt(s).SystemName.StartsWith("2:") || viewer.SystemAt(s).SystemName.StartsWith("4:")) viewer.SetSystemVisible(s,false);
                    phase=1; due=Time.frameCount+3;return false;
                }
                if (phase == 1)
                {
                    Capture(viewer, Path.Combine(directory, current.key + "-inside.png"), 1000, 1000, false, false);
                    viewer.ResetAll();
                    phase=2;due=Time.frameCount+3;return false;
                }
                if (phase == 2)
                {
                    Check(viewer.VisibleSystemCount == viewer.SystemCount && viewer.VisibleTriangleCount == current.triangles,"Reset restores all regional layers and geometry");
                    extracted=viewer.ExtractFromBody(0,0)?.GetComponent<ExtractedPiece>();
                    Check(extracted != null && extracted.MemberIds.Length == 1 && extracted.StructureId == 0,"Pointing extracts exactly one clipped structure");
                    phase=3;due=Time.frameCount+3;return false;
                }
                if (phase == 3)
                {
                    var col=extracted.GetComponent<MeshCollider>();
                    Check(col!=null && col.sharedMesh!=null && !col.convex,"Extracted detail keeps precise nonconvex collider");
                    Check(viewer.VisibleTriangleCount < current.triangles,"Extracted triangles removed from body rendering");
                    viewer.ResetAll();phase=4;due=Time.frameCount+3;return false;
                }
                if (phase == 4)
                {
                    Check(viewer.ExtractedCount==0 && viewer.VisibleTriangleCount==current.triangles,"Reset returns extracted regional detail");
                    report.verifiedRegions.Add(current.key);report.detailedRegions++;
                    File.WriteAllText(Path.Combine(directory,"runtime-progress.json"),JsonUtility.ToJson(report,true));
                    previousSource=viewer.SystemAt(0).Mesh;
                    index++;
                    if(index<regions.Count) {viewer.OpenRegion(regions[index].key);phase=0;due=Time.frameCount+3;return false;}
                    viewer.ShowBodyOverview();phase=5;due=Time.frameCount+3;return false;
                }
                if (phase == 5)
                {
                    Check(viewer.RegionKey=="overview" && viewer.VisibleTriangleCount==60000,"Return to lightweight whole body");
                    Check(previousSource==null,"Last detailed source unloaded");
                    report.checks+=AnatomyControllerGuideValidation.Validate().Count;
                    report.passed=true;done=true;
                    File.WriteAllText(Path.Combine(directory,"runtime-verification.json"),JsonUtility.ToJson(report,true));
                    Debug.Log($"[AnatomyRegions] REGIONS_OK {report.checks} checks; {report.detailedRegions} regions; max {report.maximumRegionTriangles} triangles. Physical Quest untested.");
                    return true;
                }
            }
            catch(Exception error)
            {
                report.error=error.ToString();
                Directory.CreateDirectory(directory);
                File.WriteAllText(Path.Combine(directory,"runtime-verification.json"),JsonUtility.ToJson(report,true));
                Debug.LogException(error);EditorApplication.Exit(1);
            }
            return false;
        }
    }
}
