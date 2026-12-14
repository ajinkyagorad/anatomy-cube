using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Anatomy;
[InitializeOnLoad]
public static class HormonePlayCheck
{
    const string Key = "CubeTest.Hormone";
    static double deadline;
    static int step, cue, lesson, frames, filmIndex;
    static bool treatments, requested, spot, cuts;
    static bool Parts => Environment.GetEnvironmentVariable("CUBE_AUDIT_BP") == "1";
    static readonly string[] ExpectedParts = {
        "hormone-insulin","hormone-glucagon","hormone-adrenaline","hormone-melatonin",
        "care-flu","care-coronary","care-diabetes","care-depression","care-anxiety"
    };
    static string path;
    static HormonePlayCheck()
    {
        if (SessionState.GetBool(Key,false))
        {
            deadline = EditorApplication.timeSinceStartup + 540;
            path=Environment.GetEnvironmentVariable("CUBE_AUDIT_DIR");
            EditorApplication.update += Check;
        }
    }
    public static void Run()
    {
        ServerBuild.VerifyCubeAtlas();
        EditorSceneManager.OpenScene("Assets/Anatomy/AnatomyCube.unity");
        SessionState.SetBool(Key,true);
        EditorApplication.EnterPlaymode();
    }
    static void Capture(AnatomyCubeMenu menu, string name)
    {
        var t=menu.transform;
        var pos=t.position;var rot=t.rotation;var scale=t.localScale;
        bool active=menu.gameObject.activeSelf;
        menu.gameObject.SetActive(true);
        t.SetPositionAndRotation(new Vector3(30,10,0),Quaternion.identity);
        t.localScale=Vector3.one;
        typeof(AnatomyCubeMenu).GetMethod("Refresh",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(menu,null);
        var cam=new GameObject("Hormone page").AddComponent<Camera>();
        cam.transform.position=t.TransformPoint(0,(.94f-menu.GlassHeight)/2,-.95f);
        cam.transform.rotation=t.rotation;
        cam.clearFlags=CameraClearFlags.SolidColor;
        cam.backgroundColor=new Color(.025f,.055f,.1f);
        cam.fieldOfView=51;cam.nearClipPlane=.1f;
        var rt=new RenderTexture(860,1800,24);
        cam.targetTexture=rt;cam.Render();
        var prev=RenderTexture.active;RenderTexture.active=rt;
        var tex=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
        tex.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);tex.Apply();
        File.WriteAllBytes(path+"/"+name+".png",tex.EncodeToPNG());
        RenderTexture.active=prev;cam.targetTexture=null;rt.Release();
        UnityEngine.Object.Destroy(cam.gameObject);UnityEngine.Object.Destroy(tex);UnityEngine.Object.Destroy(rt);
        t.SetPositionAndRotation(pos,rot);t.localScale=scale;menu.gameObject.SetActive(active);
    }
    static void Check()
    {
        try {
            if (EditorApplication.timeSinceStartup > deadline) throw new Exception($"timeout phase {step} lesson {lesson} cue {cue}");
            if (!EditorApplication.isPlaying || EditorApplication.isCompiling || frames>Time.frameCount) return;
            if (Environment.GetEnvironmentVariable("CUBE_AUDIT_ANDROID_NAMES")=="1")
                AnatomyCubeSection.CellApkNames=true;
            var cube = UnityEngine.Object.FindAnyObjectByType<AnatomyCubeSection>();
            if (cube==null || !cube.Ready || !cube.IndexReady) return;
            T Get<T>(string field) => (T)typeof(AnatomyCubeSection).GetField(field,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(cube);
            if(!Get<bool>("m_HormoneReady") || Get<bool>("m_IntroHold"))return;
            var menu=Get<AnatomyCubeMenu>("m_HandMenu");
            void Press(string title) {
                var b=menu.Buttons.FirstOrDefault(b=>(b.Page<0 || b.Page==menu.CurrentPage) && b.Text==title);
                if (b==null) throw new Exception("button not found "+title+" on "+menu.CurrentPage);
                b.Click();
            }
            int page=treatments ? AnatomyCubeSection.HandTreatments : AnatomyCubeSection.HandHormones;
            var ids=cube.Scenarios.Where(s=>s.Category==(treatments?"treatments":"hormones")).ToArray();
            if (Parts && step==0 && !treatments) {
                if (!requested) { requested=true; cube.SetView(4); return; }
                if (cube.View!=4) return;
                if (!spot) {
                    spot=true;
                    cube.SetSpot(772);
                    if (Get<int>("m_SpotTris")<=0 || cube.StructureName(772)!="Pancreas")
                        throw new Exception("BP3D spotlight");
                    frames=Time.frameCount+3;
                    return;
                }
                if (!cuts) {
                    cuts=true;
                    cube.SetSpot(0);
                    cube.SetSideMode(true);
                    cube.SetSkin(1);
                    cube.SetShape(AnatomyCubeSection.Shape.Box);
                    cube.LensHidden=false;
                    cube.SetStyle(0);
                    cube.AllTissue();
                    cube.SetFilledCuts(true);
                    cube.Cube.position=Get<Transform>("m_Body").TransformPoint(new Vector3(0,1.12f,0));
                    frames=Time.frameCount+12;
                    return;
                }
                if (!cube.CapsReady) return;
                if (cube.CapTriangles<1) throw new Exception("BP3D cap empty");
                Debug.Log($"PASS BP3D cut surfaces {cube.CapTriangles} triangles");
                cube.SetFilledCuts(false);
                cube.SetSideMode(false);
                cube.SetSkin(0);
            }
            if(step==0){
                // No tracked wrist is present in batch mode. A hidden menu
                // accepts callbacks but Unity skips child LateUpdate methods.
                typeof(AnatomyCubeSection).GetProperty("m_HandPreview",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(cube,true);
                menu.gameObject.SetActive(true);
                Press(treatments?"TREATMENTS":"HORMONES");
                if(menu.CurrentPage!=page||ids.Length!=(treatments?10:12)||cube.Scenarios.Count!=77)throw new Exception("menu count");
                var items=menu.Buttons.Where(b=>b.Page==page || b.Page<0).ToArray();
                foreach(var b in items)foreach(var c in items)
                    if(c!=b && b.Rect.Overlaps(c.Rect))throw new Exception($"overlap {b.Text} {c.Text}");
                Debug.Log($"PASS page {page} {items.Length} buttons, {ids.Length} lessons, height {menu.PageHeight[page]}");
                if(!treatments)File.WriteAllText(path+"/samples.csv","lesson,step,triangles,context_triangles,draws,budget,dropped\n");
                step=1;
            }else if(step==1){
                Press(ids[lesson].Name=="PTH"?"PARATHYROID":ids[lesson].Name=="EPO"?"ERYTHROPOIETIN":ids[lesson].Name);
                if(!cube.StoryActive || cube.Story.Current.Id!=ids[lesson].Id)throw new Exception("wrong lesson");
                bool expected=Parts && ExpectedParts.Contains(ids[lesson].Id);
                if(cube.UsingPartsLesson!=expected || cube.Story.Missing.Count!=0)
                    throw new Exception("Wrong atlas or incomplete mapping "+ids[lesson].Id);
                Debug.Log($"[AtlasCheck] {ids[lesson].Id} BP3D={cube.UsingPartsLesson}");
                cube.TogglePlay();
                frames=Time.frameCount+4;step=2;
            }else if(step==2){
                if(Get<int>("m_StoryBuilt")<Get<System.Collections.IList>("m_StoryChunks").Count||Get<bool>("m_VoiceLoading"))return;
                var clips=Get<AudioClip[]>("m_Clips");
                if(clips==null || clips.Count(x=>x!=null)!=5)throw new Exception("clips "+ids[lesson].Id);
                Press("STEP "+(cue+1));
                if(cube.Story.StepAt(cube.Story.Clock)!=cue)throw new Exception("seek");
                // Verify both libraries keep rendering after the wrist or main panel closes.
                if (cue==2)menu.gameObject.SetActive(false);
                cube.SeekStory(cube.Story.StepStart(cue)+1.4f);
                frames=Time.frameCount+12; step=3;
            }else if(step==3){
                if (cube.UsingPartsLesson) {
                    var anchored=cube.Story.BeatIds(cube.Story.StepBeatIndex(cue));
                    if (anchored.Count==0 || anchored.Any(i=>cube.Story.BoundsOf(i).size.sqrMagnitude<=0))
                        throw new Exception("No anatomical bounds");
                    if (ids[lesson].Id=="hormone-insulin" && cue==2 && anchored.Count!=9)
                        throw new Exception("Missing hepatic segments");
                    File.AppendAllText(path+"/targets.csv",ids[lesson].Id+","+cue+","+string.Join(" ",anchored)+"\n");
                    if (cue==0 || cue==2 || ids[lesson].Id=="hormone-insulin")
                        cube.CaptureLessonSite(cue,path+"/"+ids[lesson].Id+cue+".png");
                }
                if(!treatments && lesson==0 && cue==1)Capture(menu,"menu");
                if(cue==2 && menu.gameObject.activeSelf)throw new Exception("expected hidden panel");
                if(cue==2)menu.gameObject.SetActive(true);
                var motion=cube.Story.LessonMotion(cube.Story.Clock);
                if (motion.w < 2) throw new Exception("Missing in-body timeline");
                if (!treatments && cube.Story.StepBeat(cue).SignalRole==0) throw new Exception("Missing hormone phase");
                if (menu.GetComponentsInChildren<MeshFilter>(true).Any(m=>m.sharedMesh!=null && m.sharedMesh.name=="Active anatomy tissue"))
                    throw new Exception("Anatomical detail parented to menu");
                int site=Get<int>("tissueTarget");
                if(site!=0) {
                    var attached=cube.Story.BeatIds(cube.Story.StepBeatIndex(cue));
                    if(!attached.Contains(site))throw new Exception("Tissue attached to wrong site");
                }
                File.AppendAllText(path+"/models.csv",$"{ids[lesson].Id},{cue},{site},{motion.x},{motion.y},{motion.z},{motion.w}\n");
                if (cube.StoryDropped != 0 || cube.SubmittedTriangles+cube.ContextTriangles>cube.TriangleBudget)
                    throw new Exception("Lesson exceeded geometry budget "+ids[lesson].Id+" step "+cue+$" body {cube.SubmittedTriangles} context {cube.ContextTriangles} dropped {cube.StoryDropped} cap {cube.TriangleBudget}");
                if(treatments && cue==3 && lesson==2)Capture(menu,"controls");
                if(cube.StoryMidTier)throw new Exception("lower tier");
                string line=$"{ids[lesson].Id},{cue+1},{cube.SubmittedTriangles},{cube.ContextTriangles},{cube.Draws},{cube.TriangleBudget},{cube.StoryDropped}";
                File.AppendAllText(path+"/samples.csv",line+"\n");
                if(cube.SubmittedTriangles<1)throw new Exception("zero triangles "+line);
                if(++cue<5)step=2;
                else{
                    Press("REPLAY");Press("STOP");
                    if(cube.StoryActive || cube.UsingPartsLesson || (Parts && cube.View!=4))throw new Exception("stop");
                    if(Shader.GetGlobalTexture("_StoryTex")!=cube.Story.Texture ||
                       Shader.GetGlobalTexture("_AnatTex")!=Get<Texture2D>("m_AnatTex"))
                        throw new Exception("atlas texture leaked");
                    Debug.Log($"PASS {ids[lesson].Id} audio and 5 organ jumps");
                    cue=0;
                    if(++lesson<ids.Length)step=1;
                    else if(!treatments){treatments=true;lesson=0;step=0;}
                    else {
                        Press("HORMONES"); treatments=false;step=4;

                    }
                }
            }else if(step==4){
                if (Parts) {
                    Press("INSULIN");
                    if (!cube.UsingPartsLesson) throw new Exception("re-enter BP3D");
                    cube.SetView(0);
                    if (cube.StoryActive || cube.UsingPartsLesson || cube.View!=0) throw new Exception("atlas exit");
                }
                Press("VASOPRESSIN"); Press("RELATED");
                if(menu.CurrentPage!=AnatomyCubeSection.HandCellular || cube.StoryActive)throw new Exception("handoff");
                step++;
            }else if(step==5){
                if(!cube.CellularActive)return;
                if(cube.CellFilmId!="aquaporin-2-pore")throw new Exception("film");
                Press("HORMONES");
                if(cube.CellularActive||menu.CurrentPage!=page)throw new Exception("return");
                Debug.Log("PASS Aquaporin handoff and return");
                Press("CELLULAR"); step++;
            }else if(step==6){
                if(!cube.CellMapReady)return;
                var heart=cube.CellSites.Single(s=>s.Key=="heart");
                if(cube.CellSites.Count!=8 || cube.CellSites.Sum(s=>s.Films.Count)!=26 || heart.MeshName!="body-map/left-ventricle")throw new Exception("incomplete body map");
                var meshes=Get<System.Collections.IList>("m_CellMapMeshes");
                foreach(object mm in meshes)if((Mesh)mm.GetType().GetField("Mesh").GetValue(mm)==null)throw new Exception("unloaded mesh "+mm.GetType().GetField("Name").GetValue(mm));
                Debug.Log($"PASS body map {meshes.Count} meshes, 8 sites and 26 films");
                cube.CellMapPlay(heart.Films.Single());
                step++;
            }else if(step==7){
                if(!cube.CellularActive)return;
                if(cube.CellFilmId!="cardiac-excitation-contraction")throw new Exception("heart film");
                Debug.Log("PASS heart film from map");
                if (AnatomyCubeSection.EmbeddedFilmsBuild) {
                    if (!AnatomyCubeSection.IncludedFilmsBuild || !AnatomyCubeSection.ModulesStartDone ||
                        AnatomyCubeSection.CellApkListsFilms || AnatomyCubeSection.CellLockedCount()!=0 ||
                        AnatomyCubeSection.ModulesMounted.Count!=0 || cube.AddonPromptShown ||
                        Get<object>("m_CellAddonFile")!=null || Get<object>("m_AddonPrompt")!=null ||
                        menu.Buttons.Any(b=>b.Text=="GET ADD-ON" || b.Text=="BROWSE LOCAL ADD-ON"))
                        throw new Exception("Standalone build still exposes an add-on path");
                    Debug.Log("PASS standalone library without locked films, mounts or add-on controls");
                    step++;
                    cube.OpenCellFilm(AnatomyCubeSection.CellListed[filmIndex]);
                    return;
                }
                Finish(0);
            }else if(step==8){
                var films=AnatomyCubeSection.CellListed;
                if (cube.AddonPromptShown) throw new Exception("Unexpected prompt for "+films[filmIndex]);
                if (!cube.CellularActive || cube.CellFilmId!=films[filmIndex]) return;
                Debug.Log("PASS standalone playback entry "+films[filmIndex]);
                if (++filmIndex<films.Length) {
                    cube.OpenCellFilm(films[filmIndex]);
                    return;
                }
                if (AnatomyCubeSection.CellApkNames) {
                    if (cube.CellFetchMisses!=0) throw new Exception("Android file fallbacks "+cube.CellFetchMisses);
                    Debug.Log("PASS Android asset paths without fallback names");
                }
                Finish(0);
            }
            frames=Math.Max(frames,Time.frameCount+1);
        }catch(Exception e){Debug.LogException(e);Finish(1);}
    }
    static void Finish(int code)
    {
        EditorApplication.update -= Check;
        SessionState.EraseBool(Key);
        EditorApplication.Exit(code);
    }
}
