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
    static int step, cue, lesson, frames, filmIndex, flow;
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
                flow=0;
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
                cube.SeekStory(Mathf.Lerp(cube.Story.StepStart(cue),cube.Story.StepStart(cue+1),
                    ids[lesson].Id=="hormone-insulin" ? new[]{.22f,.30f,.16f,.80f,.50f}[cue] :
                    ids[lesson].Id=="hormone-vasopressin" ? new[]{.67f,.46f,.85f,.20f,.22f}[cue] :
                    ids[lesson].Id=="care-knee" ? .50f : Mathf.Min(.9f,1.4f/(cube.Story.StepStart(cue+1)-cube.Story.StepStart(cue)))));
                frames=Time.frameCount+12; step=3;
            }else if(step==3){
                int samples=ids[lesson].Id=="hormone-vasopressin"?20:
                    ids[lesson].Id=="hormone-insulin" && !cube.UsingPartsLesson?24:0;
                if(samples>0 && cue==1 && flow<=samples){
                    var stages=cube.Story.Current.Beats.Where(b=>b.Circulation).ToArray();
                    if(flow>0){
                        Debug.Log($"[Blood] stage {flow} {cube.SubmittedTriangles}+{cube.ContextTriangles} dropped {cube.StoryDropped}");
                        if(cube.StoryDropped!=0 || cube.SubmittedTriangles+cube.ContextTriangles>cube.TriangleBudget || cube.StoryMidTier)
                            throw new Exception("Transit over budget "+flow);
                    }
                    if(flow<samples){
                        var b=stages[flow/2];
                        cube.SeekStory(Mathf.Lerp(b.Start,b.End,(flow++%2==0)?.04f:.5f));
                    }else{
                        flow++;
                        cube.SeekStory(Mathf.Lerp(cube.Story.StepStart(cue),cube.Story.StepStart(cue+1),
                    ids[lesson].Id=="hormone-insulin" ? new[]{.22f,.30f,.16f,.80f,.50f}[cue] :
                    ids[lesson].Id=="hormone-vasopressin" ? new[]{.67f,.46f,.85f,.20f,.22f}[cue] :
                    ids[lesson].Id=="care-knee" ? .50f : Mathf.Min(.9f,1.4f/(cube.Story.StepStart(cue+1)-cube.Story.StepStart(cue)))));
                    }
                    frames=Time.frameCount+12;return;
                }

                string id=ids[lesson].Id;
                if(samples>0 && cue==1){
                    var route=cube.Story.Current.Beats;
                    int count=0;
                    for(int i=0;i<route.Length;i++)
                        if(route[i].Circulation){
                            if(cube.Story.BeatIds(i).Count==0) throw new Exception("Unmapped circulation beat "+i);
                            count++;
                        }
                    if(count!=samples/2)throw new Exception("Unexpected route count "+count);
                    Debug.Log($"PASS {count} circulation stages");
                }
                if (id=="care-knee" || id=="hormone-vasopressin" || (id=="hormone-insulin" && cue<=3)||(id=="care-cold" && (cue==0||cue==3))||(id=="hormone-vasopressin" && (cue==1||cue==3))||(id=="care-flu" && cue==2)||(id=="care-coronary" && cue==0)) {
                    var cam=Camera.main; var perf=GameObject.Find("Perf HUD"); if(perf!=null) perf.SetActive(false);
                    var body=cube.BodyAnchor;
                    var pos=cam.transform.position; var rot=cam.transform.rotation;
                    float fov=cam.fieldOfView,aspect=cam.aspect;
                    var bg=cam.backgroundColor;var flags=cam.clearFlags;
                    bool open=menu.gameObject.activeSelf;
                    menu.gameObject.SetActive(false);
                    var center=body.TransformPoint(new Vector3(0,1.26f,0));
                    var zoom=Get<Vector3>("m_ZoomTarget");
                    var from=body.TransformPoint(new Vector3(-.07f,1.40f,1.40f));
                    var look=cube.StoryZoomed?Vector3.Lerp(center,zoom,.35f):center;
                    cam.transform.SetPositionAndRotation(from,Quaternion.LookRotation(look-from,Vector3.up));
                    cam.fieldOfView=49;cam.aspect=1.6f;
                    cam.clearFlags=CameraClearFlags.SolidColor;cam.backgroundColor=new Color(.049f,.077f,.12f);
                    var rt=new RenderTexture(1440,900,24){antiAliasing=4};
                    var old=cam.targetTexture;var prev=RenderTexture.active;
                    cam.targetTexture=rt;cam.Render();cam.targetTexture=old;
                    RenderTexture.active=rt;
                    var tx=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
                    tx.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0); tx.Apply();
                    File.WriteAllBytes(path+"/"+id+cue+"-scene.png",tx.EncodeToPNG());
                    RenderTexture.active=prev;rt.Release();UnityEngine.Object.Destroy(rt);UnityEngine.Object.Destroy(tx);
                    cam.transform.SetPositionAndRotation(pos,rot);cam.fieldOfView=fov;cam.aspect=aspect;
                    cam.backgroundColor=bg;cam.clearFlags=flags;
                    menu.gameObject.SetActive(open);
                    Debug.Log($"[SceneView] {id} zoomed={cube.StoryZoomed} eye={pos} body={center} zoom={zoom}");
                }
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
                    int anchor=(id=="hormone-insulin" && cue==2) ? 1 :
                        (id=="hormone-vasopressin" && cue==4) ? 3 : cue;
                    var attached=cube.Story.BeatIds(cube.Story.StepBeatIndex(anchor));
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
                var inspected=Get<CellularFilm>("m_Cell");
                if(inspected.RbcBase!=null && inspected.RbcBase.Length>1){
                    var positions=inspected.RbcBase.Select(m=>(Vector3)m.GetColumn(3)).Distinct().Count();
                    if(positions!=inspected.RbcBase.Length)throw new Exception("Red cell pile-up "+films[filmIndex]);
                    Debug.Log($"PASS dispersed red cells {films[filmIndex]} {positions}");
                }
                Debug.Log("PASS standalone playback entry "+films[filmIndex]);
                if (++filmIndex<films.Length) {
                    cube.OpenCellFilm(films[filmIndex]);
                    return;
                }
                if (AnatomyCubeSection.CellApkNames) {
                    if (cube.CellFetchMisses!=0) throw new Exception("Android file fallbacks "+cube.CellFetchMisses);
                    Debug.Log("PASS Android asset paths without fallback names");
                }
                cube.OpenCellFilm("glycolysis"); step=9;return;
            }else if(step==9){
                if(!cube.CellularActive||cube.CellFilmId!="glycolysis"||!cube.CellPlaying)return;
                cube.CellPause();
                var film=Get<CellularFilm>("m_Cell");
                cube.CellZoom(.72f);
                cube.CellSeek(film.Segs[2].Start+1f);
                frames=Time.frameCount+35;step=10;return;
            }else if(step==10 || step==11 || step==14){
                if(Math.Abs(Get<double>("m_CellZoom")-(step==14?1.0:.72))>.01)throw new Exception("Zoom was reset");
                var cam=Camera.main;
                var point=Get<Vector3>("m_CellBoxPos");
                var rotation=Get<Quaternion>("m_CellBoxRot");
                cam.transform.SetPositionAndRotation(point+rotation*new Vector3(0,.05f,-1.2f),rotation);
                cam.fieldOfView=55;cam.aspect=1.6f;
                cam.clearFlags=CameraClearFlags.SolidColor;cam.backgroundColor=Color.white;
                var rt=new RenderTexture(1440,900,24){antiAliasing=4};
                var old=cam.targetTexture;var prev=RenderTexture.active;
                cam.targetTexture=rt;cam.Render();cam.targetTexture=old;
                RenderTexture.active=rt;
                var tx=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
                tx.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0); tx.Apply();
                File.WriteAllBytes(path+"/"+(step==10?"cellular-scene.png":step==11?"blood-scene.png":"guided-blood.png"),tx.EncodeToPNG());
                RenderTexture.active=prev;rt.Release();UnityEngine.Object.Destroy(rt);UnityEngine.Object.Destroy(tx);

                var film=Get<CellularFilm>("m_Cell");
                if(step==10){
                    var tag=film.Labels.First(l=>l.Text=="right vastus lateralis");
                    if(Vector3.Distance(tag.Pos,film.Halos["vl"].Pos)>.0001f) throw new Exception("Thigh target offset");
                    Debug.Log("PASS thigh landmark and persistent zoom after seek");
                    Debug.Log("PASS persistent zoom after seek");
                    cube.CellSeek(film.Segs[2].Start+film.Segs[2].Dur*.94f);
                    frames=Time.frameCount+90;step=11;return;
                }
                var printed=Get<Transform[]>("m_CellCaptionBack").Count(o=>o.gameObject.activeSelf);
                Debug.Log($"[BloodCloseup] captions={printed} clock={cube.CellTime} guided={cube.CellGuided}");
                if(step==11) {
                    cube.CellSetGuided(true);
                    cube.CellSeek(film.Segs[2].Start+film.Segs[2].Dur*.88f);
                    step=14;frames=Time.frameCount+70;return;
                }
                cube.CellSetGuided(true);
                if(Math.Abs(cube.CellZoomFactor-1)>.0001)throw new Exception("Guided reset");
                cube.OpenCellFilm("beta-oxidation");step=12;return;
            }else if(step==12 || step==13){
                var name=step==12?"beta-oxidation":"glycogen-synthesis-liver";
                if(!cube.CellularActive||cube.CellFilmId!=name||!cube.CellPlaying||Get<bool>("m_CellWarming"))return;
                var film=Get<CellularFilm>("m_Cell");
                int i=Array.FindIndex(film.Segs,k=>k.Text.Contains("shown are chosen so that you can follow them"));
                if(i<1)throw new Exception("Count line absent");
                var type=typeof(AnatomyCubeSection);
                var fl=BindingFlags.NonPublic|BindingFlags.Instance;
                type.GetField("m_SawCounts",fl).SetValue(cube,true);
                void At(float t) {
                    type.GetProperty("CellTime").SetValue(cube,t);
                    type.GetMethod("CellFilmTick",fl).Invoke(cube,null);
                }
                float start=film.Segs[i].Start;
                cube.CellSeek(start-.3f); At(start-.2f); At(start+.01f);
                if(step==12){
                    if(Get<int>("m_CellSeg")!=i || string.IsNullOrEmpty(Get<string>("m_CellScienceText")))
                        throw new Exception("Science skipped");
                    At(film.Segs[i].Speech+11.4f);
                }
                if(Get<int>("m_CellSeg")!=i+1)throw new Exception("Repeated line retained "+name);
                cube.CellSeek(start+.1f);At(start+.1f);
                if(Get<int>("m_CellSeg")!=i||Get<string>("m_CellScienceText")!=null)
                    throw new Exception("Manual seek to full passage failed");
                Debug.Log("PASS optional replay of count explanation "+name);
                if(step==12){cube.OpenCellFilm("glycogen-synthesis-liver");step=13;return;}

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
