#if UNITY_EDITOR
using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
namespace Anatomy {
public partial class AnatomyCubeSection {
 public void CaptureLessonSite(int cue, string file) {
  var ids=new HashSet<int>(m_Story.BeatIds(m_Story.StepBeatIndex(cue)));
  var bounds=new Bounds();
  bool first=true;
  foreach(int id in ids){
   if(first)bounds=m_Story.BoundsOf(id);
   else bounds.Encapsulate(m_Story.BoundsOf(id));
   first=false;
  }
  RenderAudit(ids,file,bounds.center,Math.Max(.009f,Math.Max(bounds.size.x,bounds.size.y)*.62f),true);
 }
 void RenderAudit(HashSet<int> ids,string file,Vector3 centre,float extent,bool useStory){
  var shader=Shader.Find("Anatomy/CubeSection");
  UnityEditor.ShaderUtil.allowAsyncCompilation=false;
  var cmd=new UnityEngine.Rendering.CommandBuffer();
  var target=new RenderTexture(768,768,24);
  target.Create();
  cmd.SetRenderTarget(target);cmd.ClearRenderTarget(true,true,new Color(.005f,.011f,.023f));
  var eye=centre+Vector3.forward;
  var view=Matrix4x4.TRS(eye,Quaternion.Euler(0,180,0),new Vector3(1,1,-1)).inverse;
  cmd.SetViewProjectionMatrices(view,Matrix4x4.Ortho(-extent,extent,-extent,extent,.01f,2f));
  cmd.SetGlobalVector("_WorldSpaceCameraPos",eye);
  cmd.SetGlobalMatrix("_BodyWorldToLocal", Matrix4x4.identity);
  cmd.SetGlobalMatrix("_BodyLocalToWorld", Matrix4x4.identity);
  cmd.SetGlobalFloat("_StoryMode",useStory?1:0);
  cmd.SetGlobalFloat("_StoryClock",m_Story.Clock);
  cmd.SetGlobalFloat("_StoryDim",.12f);
  cmd.SetGlobalVector("_LessonMotion",useStory?m_Story.LessonMotion(m_Story.Clock):Vector4.zero);
  cmd.SetGlobalTexture("_StoryTex",m_Story.Texture);
  cmd.SetGlobalTexture("_AnatTex",UsingPartsLesson ? m_PartsTex : m_AnatTex);
  cmd.SetGlobalFloat("_AnatReady",1);
  UploadCats();
  var meshes=new List<Mesh>();var mats=new List<Material>();
  for(int s=0;s<StorySystemCount;s++){
   var sd=StoryDetail(s);
   var mat=SystemMaterial(shader,s,"test",true,UnityEngine.Rendering.CullMode.Off);mats.Add(mat);
   mat.SetFloat("_StoryMat",useStory?1:0);
   for(int i=0;i<sd.Chunks.Length;i++){
    if(!Array.Exists(sd.ChunkIds[i],id=>ids.Contains(id)))continue;
    var c=sd.Chunks[i];
    var mesh=BuildFilteredMesh(sd.Bytes,in c,ids,out int tris);
    if(mesh==null)continue;
    meshes.Add(mesh);cmd.DrawMesh(mesh,ChunkMatrix(in c),mat,0,0);
   }
  }
  Graphics.ExecuteCommandBuffer(cmd);cmd.Release();
  var old=RenderTexture.active;RenderTexture.active=target;
  var tex=new Texture2D(768,768,TextureFormat.RGB24,false);
  tex.ReadPixels(new Rect(0,0,768,768),0,0);tex.Apply();File.WriteAllBytes(file,tex.EncodeToPNG());
  RenderTexture.active=old;target.Release();
  DestroyImmediate(tex);DestroyImmediate(target);
  foreach(var m in meshes)DestroyImmediate(m);foreach(var m in mats)DestroyImmediate(m);
  foreach(var msg in UnityEditor.ShaderUtil.GetShaderMessages(shader)) Debug.Log("CUBE SHADER "+msg.message);
 }
 public static void ReviewAtlas() {
  var root=Path.Combine(Application.streamingAssetsPath,Folder);
  var output=Environment.GetEnvironmentVariable("CUBE_AUDIT_DIR");
  var cube=new GameObject("Review").AddComponent<AnatomyCubeSection>();
  cube.ConfigurePrimaryAtlas(Resources.Load<TextAsset>("BodyPartsOnly"));
  if(BodyPartsOnly){
   foreach(string tag in new[]{"shell-skeleton","shell-skin"}){
    var shell=new SystemData{Bytes=File.ReadAllBytes(root+"/"+tag+".chk")};
    if(!ParseIndex(shell)||shell.Chunks.Length==0) throw new Exception(tag);
    cube.m_Shells.Add(shell);
   }
  }
  foreach(var row in File.ReadLines(root+"/names.tsv")){
   var col=row.Split('\t'); if(col.Length>=2)cube.m_Names[int.Parse(col[0])]=AnatomyLibrary.Ascii(col[1].Trim());
  }
  var bytes=new List<byte[]>(); var chunks=new List<Chunk[]>();
  foreach(var file in Files){
   var sd=new SystemData{Bytes=File.ReadAllBytes(root+"/"+file+".chk")};
   if(!ParseIndex(sd)) throw new Exception(file);
   bytes.Add(sd.Bytes);chunks.Add(sd.Chunks);cube.m_Systems.Add(sd);
  }
  var r=ScanIds(bytes,chunks);
  for(int s=0;s<Files.Length;s++)cube.m_Systems[s].ChunkIds=r.ids[s];
  var story=cube.m_Story;
  AnatomyCubeStory.SetNameSet(cube.m_Names.Values);
  story.Bind(r.width,r.min,r.max,r.centroid,r.system,cube.m_Names);
  cube.BuildAnatomy(r.system,r.width);
  if(BodyPartsOnly){
   if(!cube.Ready || r.count!=2233 || r.width!=2235 || cube.m_Names.Count!=2234)throw new Exception("incomplete viewer");
   for(int id=1;id<=2234;id++)if(cube.m_Cat[id]!=cube.m_PrimaryTissues[id])throw new Exception("wrong group "+id);
   if(cube.m_Cat[1787]!=(byte)Cat.Urinary || cube.m_Cat[1509]!=(byte)Cat.Skin)throw new Exception("BP3D identity");
   cube.SetView(PartsView);
   if(cube.View==PartsView)throw new Exception("recursive switch");
   cube.TissueCats=AllCats;
   if(SystemInfo.graphicsDeviceType!=UnityEngine.Rendering.GraphicsDeviceType.Null){
    foreach(var cat in new[]{Cat.Urinary,Cat.Heart,Cat.Bone}){
     var ids=new HashSet<int>();for(int j=0;j<r.width;j++)if(cube.m_Cat[j]==(int)cat)ids.Add(j);
     cube.RenderAudit(ids,output+"/BodyParts"+cat+".png",new Vector3(0,cat==Cat.Heart?1.29f:cat==Cat.Urinary?1f:.86f,0),cat==Cat.Heart?.14f:cat==Cat.Urinary?.26f:.92f,false);
    }
   }
   Debug.Log("PASS BodyParts3D only: 2234 named structures, full anatomy and skin");
   return;
  }
  if(cube.m_Cat[2605]!=(byte)Cat.Digest || cube.m_Cat[2640]!=(byte)Cat.Glands ||
     cube.m_Cat[2966]!=(byte)Cat.Artery || cube.m_Cat[2910]!=(byte)Cat.Heart || r.system[18]!=255)
     throw new Exception("Tissue classification");
  for(int s=0;s<8;s++)foreach(var ch in chunks[s])if(ch.Categories==0)throw new Exception("empty mask");
  cube.TissueCats=1<<(int)Cat.Vein;
  for(int id=1;id<r.width;id+=7)if(r.system[id]!=255){
    var nearest=cube.NearestStructure(r.centroid[id],cube.LensMask,.02f,out _);
    if(nearest!=0 && cube.m_Cat[nearest]!=(byte)Cat.Vein)throw new Exception("hidden id");
  }
  cube.TissueCats=AllCats;
  var bpdir=root+"/bodyparts/";
  var bp=new SystemData{Bytes=File.ReadAllBytes(bpdir+"detail.chk")};
  ParseIndex(bp);
  var lookup=new Color32[2235];
  foreach(string line in File.ReadLines(bpdir+"parts.tsv")){
   var row=line.Split('\t');lookup[int.Parse(row[0])].a=byte.Parse(row[1]);
  }
  IndexPartsTissues(bp,lookup);
  foreach(var ch in bp.Chunks)if(ch.Categories==0)throw new Exception("BP3D empty chunk");
  Debug.Log("PASS category, visible selection, chunk masks");
  using(var log=new StreamWriter(output+"/atlas.tsv")){
   foreach(var kv in cube.m_Names){
    int id=kv.Key;
    if(id>=r.width||r.system[id]==255)continue;
    var c=(Cat)cube.m_Cat[id];
    log.WriteLine($"{id}\t{kv.Value}\t{c}\t{ColorUtility.ToHtmlStringRGB(AnatomicalColour(kv.Value,c))}\t{r.centroid[id].ToString("F4")}\t{r.system[id]}");
   }
  }
  using(var log=new StreamWriter(output+"/stories.tsv"))
  foreach(var file in JsonUtility.FromJson<IndexDto>(File.ReadAllText(root+"/phenomena/index.json")).files){
   if(Array.IndexOf(HeldBack,Path.GetFileNameWithoutExtension(file))>=0)continue;
   var sc=AnatomyCubeStory.Parse(File.ReadAllText(root+"/phenomena/"+file),out string err);
   if(sc==null)throw new Exception(err);
   bool treatment=sc.Id.StartsWith("care-");
   bool guidedLesson=treatment || sc.Id.StartsWith("hormone-");
   if(guidedLesson && (sc.Category!=(treatment?"treatments":"hormones") || sc.Beats.Length!=5 || AnatomyCubeStory.s_ParseWarnings.Count!=0))throw new Exception("parse failed "+sc.Id);
   var lens=JsonUtility.FromJson<DurationsDto>(File.ReadAllText(root+"/voice/"+sc.Id+"/durations.json")).seconds;
   foreach(var b in sc.Beats)if(b.JsonIndex<lens.Length)b.VoiceLength=lens[b.JsonIndex];
   var nar=AnatomyCubeStory.Narrated(sc);story.Begin(nar,cube.m_Names);
   for(int i=0;i<nar.Beats.Length;i++){
    var b=nar.Beats[i]; story.Seek(b.Start);
    if(guidedLesson){
     if(story.Missing.Count>0||story.BeatIds(i).Count<1||b.VoiceLength<=0||b.Effect!=AnatomyCubeStory.Effect.Endocrine)
       throw new Exception("bad cue "+sc.Id+" "+i+" "+string.Join(",",story.Missing));
     {
      story.Seek(b.Start+1.6f);
      var keep=new HashSet<int>(story.BeatIds(i));
      Vector3 lo=Vector3.one*99f,hi=-lo;
      foreach(int id in keep) {lo=Vector3.Min(lo,r.min[id]);hi=Vector3.Max(hi,r.max[id]);}
      if(i==2 && (sc.Id=="care-asthma" || sc.Id=="hormone-insulin"))
       cube.RenderAudit(keep,output+"/"+sc.Id+i+".png",(lo+hi)*.5f,Math.Max(.009f,Math.Max((hi-lo).x,(hi-lo).y)*.62f),true);
     }
    }
    log.WriteLine($"{sc.Id}\t{b.JsonIndex}\t{b.Start}\t{b.End}\t{b.Effect}\t{string.Join(",",story.BeatIds(i))}\t{b.VoiceLength}\t{b.Say}");
   }
  if(sc.Id=="heartbeat"||sc.Id=="breathing"){
   bool heart=sc.Id=="heartbeat";
   var active=new HashSet<int>(story.BeatIds(heart?7:6));
   active.UnionWith(story.BeatIds(heart?2:3));
   var poses=heart?new[]{2,3,8,12,14}:new[]{3,6,10,11,13};
   foreach(int k in poses){
    story.Seek(nar.Beats[k].Start);
    var phase=story.LessonMotion(story.Clock);
    Debug.Log($"POSE {sc.Id} {k} {phase}");
    float expected = heart ? (k==3||k==12||k==14 ? 1f:0f) : (k==6?.25f:k==10||k==11?1f:0f);
    if(Mathf.Abs(phase.x+phase.y+phase.z-expected)>.0001f)throw new Exception("phase "+phase);
    if(phase.w!=1)throw new Exception("missing motion "+sc.Id);
    if(SystemInfo.graphicsDeviceType!=UnityEngine.Rendering.GraphicsDeviceType.Null)
      cube.RenderAudit(active,output+"/"+sc.Id+k+".png",heart?new Vector3(-.02f,1.29f,0):new Vector3(0,1.235f,0),heart?.105f:.255f,true);
   }
   for(int f=0;f<=1000;f++){
    var v=story.LessonMotion(nar.Period*f/1000f);
    if(v.x<0||v.x>1||v.y<0||v.y>1||v.z<0||v.z>1)throw new Exception("phase range");
   }
  }
   Debug.Log("AUDIT "+sc.Id+" "+nar.Beats.Length+" missing "+string.Join("|",story.Missing));
  }
  if(SystemInfo.graphicsDeviceType!=UnityEngine.Rendering.GraphicsDeviceType.Null){
   foreach(var cat in new[]{Cat.Urinary,Cat.Heart,Cat.Artery}){
    var ids=new HashSet<int>();for(int j=0;j<r.width;j++)if(cube.m_Cat[j]==(int)cat)ids.Add(j);
    cube.RenderAudit(ids,output+"/"+cat+".png",cat==Cat.Urinary?new Vector3(0,.99f,0):new Vector3(-.02f,1.29f,0),cat==Cat.Urinary?.235f:.13f,false);
   }
  }
  Debug.Log("ATLAS DONE "+r.count);
 }
}
}
#endif
