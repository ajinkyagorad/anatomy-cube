using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace Anatomy
{
    [Serializable] public sealed class DevelopmentFramePart {public int vertices,triangles,sourceTriangles;}
    [Serializable] public sealed class DevelopmentFile {public string file,sha256;public int bytes,week,decodedBytes,vertices,triangles;public DevelopmentFramePart[] parts;}
    [Serializable] public sealed class DevelopmentPart { public string name; public float[] color; }
    [Serializable] public sealed class DevelopmentManifest
    {
        public int version, vertices, triangles;
        public string id, title, sourceUrl, publicationUrl, license, licenseUrl, attribution;
        public string coverage, ageBasis, temporalMethod, changes;
        public float[] boundsMin, boundsMax;
        public DevelopmentFile canonical,generator;
        public DevelopmentFile[] stages;
        public DevelopmentPart[] parts;
    }

    /// <summary>One explicitly scoped developmental atlas. Raw scans never load in XR.
    /// One canonical surface and a learned continuous-age deformation generator.</summary>
    public static class AnatomyDevelopmentData
    {
        public const string Root="anatomy-development/cinema-fetal-brain";
        public const int FirstWeek=21,LastWeek=37;
        static string Url(string file)
        {
#if UNITY_EDITOR
            var fixture=Environment.GetEnvironmentVariable("ANATOMY_GENERATOR_FIXTURE_ROOT");
            if(!string.IsNullOrEmpty(fixture))return new Uri(Path.Combine(fixture,file)).AbsoluteUri;
#endif
            return AnatomyLibrary.Url(file,Root);
        }
        public static async Task<DevelopmentManifest> Manifest()
        {
            using var request=UnityWebRequest.Get(Url("manifest.json"));
            await request.SendWebRequestAsync();
            if(request.result!=UnityWebRequest.Result.Success)throw new IOException("Development atlas manifest unavailable");
            var m=JsonUtility.FromJson<DevelopmentManifest>(request.downloadHandler.text);
            Validate(m);return m;
        }
        public static void Validate(DevelopmentManifest m)
        {
            if(m==null||m.version!=3||m.id!="cinema-fetal-brain"||m.license!="CC-BY-4.0"||
                m.parts?.Length!=8||m.canonical==null||m.generator==null||m.boundsMin?.Length!=3||m.boundsMax?.Length!=3||
                m.sourceUrl!="https://zenodo.org/records/17023473")
                throw new InvalidDataException("Unsupported developmental atlas");
            for(int i=0;i<1;i++)
            {
                var f=m.canonical;
                if(f==null||f.week!=29||f.file!="canonical-29.axf"||
                    f.bytes<=0||f.bytes>32000000||f.decodedBytes<=0||f.decodedBytes>128000000||
                    f.sha256?.Length!=64||f.parts?.Length!=8||f.triangles<=0)
                    throw new InvalidDataException("Invalid developmental frame");
                long expected=12;int vertices=0,triangles=0;
                foreach(var part in f.parts)
                {
                    if(part.vertices<3||part.vertices>1000000||part.triangles<1||part.triangles>2000000)
                        throw new InvalidDataException("Invalid tissue dimensions");
                    vertices+=part.vertices;triangles+=part.triangles;
                    expected+=8L+part.vertices*24L+part.triangles*12L;
                }
                if(expected!=f.decodedBytes||vertices!=f.vertices||triangles!=f.triangles)
                    throw new InvalidDataException("Frame dimensions do not match manifest");
            }
            var g=m.generator;
            if(g.file!="generator.axg"||g.bytes<=0||g.bytes>20000000||g.decodedBytes<1000||g.decodedBytes>20000000||g.sha256?.Length!=64)
                throw new InvalidDataException("Invalid generator manifest");
            for(int i=0;i<3;i++)
                if(!float.IsFinite(m.boundsMin[i])||!float.IsFinite(m.boundsMax[i])||m.boundsMax[i]<=m.boundsMin[i])
                    throw new InvalidDataException("Invalid atlas extent");
            foreach(var part in m.parts)
                if(part==null||string.IsNullOrEmpty(part.name)||part.color?.Length!=3)
                    throw new InvalidDataException("Missing tissue label");
        }
        public static int StageForWeek(float week)
        {
            if(!float.IsFinite(week))throw new ArgumentOutOfRangeException(nameof(week));
            return Mathf.Clamp(Mathf.RoundToInt(week),FirstWeek,LastWeek)-FirstWeek;
        }
        static async Task<byte[]> Read(DevelopmentFile file)
        {
            using var request=UnityWebRequest.Get(Url(file.file));
            await request.SendWebRequestAsync();
            if(request.result!=UnityWebRequest.Result.Success)throw new IOException("Could not load "+file.file);
            var data=request.downloadHandler.data;
            await Task.Run(()=>{
                using var sha=SHA256.Create();
                var hash=BitConverter.ToString(sha.ComputeHash(data)).Replace("-","").ToLowerInvariant();
                if(data.Length!=file.bytes||hash!=file.sha256)
                    throw new InvalidDataException("Development data checksum failed: "+file.file);
            });return data;
        }
        public static byte[] Inflate(byte[] data,int expected)
        {
            using var input=new MemoryStream(data,false);
            using var gzip=new GZipStream(input,CompressionMode.Decompress);
            var result=new byte[expected];int at=0;
            while(at<expected){int n=gzip.Read(result,at,expected-at);if(n==0)throw new InvalidDataException("Truncated development data");at+=n;}
            if(gzip.ReadByte()!=-1)throw new InvalidDataException("Oversized development data");
            return result;
        }
        public static async Task<AnatomyAgeGenerator> LoadGenerator(DevelopmentManifest m)
        {
            var data=await Read(m.generator);return await Task.Run(()=>AnatomyAgeGenerator.Parse(Inflate(data,m.generator.decodedBytes)));
        }
        sealed class Frame
        {
            public Vector3[][] Positions=new Vector3[8][],Normals=new Vector3[8][];
            public int[][] Indices=new int[8][];
        }
        public static async Task<List<SystemMesh>> LoadStage(DevelopmentManifest m,int index)
        {
            if(index<0||index>16)throw new ArgumentOutOfRangeException(nameof(index));
            var file=m.canonical;var data=await Read(file);
            var frame=await Task.Run(()=>{
                using var r=new BinaryReader(new MemoryStream(Inflate(data,file.decodedBytes)));
                if(r.ReadUInt32()!=0x32465841||r.ReadInt32()!=file.week||r.ReadInt32()!=8)
                    throw new InvalidDataException("Development stage header mismatch");
                var f=new Frame();
                for(int p=0;p<8;p++)
                {
                    int nv=r.ReadInt32(),nt=r.ReadInt32();
                    if(nv!=file.parts[p].vertices||nt!=file.parts[p].triangles)throw new InvalidDataException("Tissue dimensions mismatch");
                    f.Positions[p]=new Vector3[nv];f.Normals[p]=new Vector3[nv];f.Indices[p]=new int[nt*3];
                    for(int i=0;i<nv;i++)
                    {
                        var v=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
                        var n=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
                        if(!float.IsFinite(v.sqrMagnitude)||!float.IsFinite(n.sqrMagnitude)||v.sqrMagnitude>4||
                            n.sqrMagnitude<.5f||n.sqrMagnitude>1.5f)throw new InvalidDataException("Invalid development vertex");
                        f.Positions[p][i]=v;f.Normals[p][i]=n;
                    }
                    for(int i=0;i<nt*3;i++){int vi=r.ReadInt32();if(vi<0||vi>=nv)throw new InvalidDataException("Invalid tissue index");f.Indices[p][i]=vi;}
                }
                return f;
            });
            var result=new List<SystemMesh>(8);
            try
            {
                for(int p=0;p<8;p++)
                {
                    string name=m.parts[p].name;
                    var mesh=new Mesh{name=$"CINeMA_{file.week}w_{p}",indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};
                    var sys=new SystemMesh{SystemName="7: "+name,SystemIndex=p,Mesh=mesh,Expected=1,TriangleToStructure=new int[file.parts[p].triangles]};
                    result.Add(sys);mesh.vertices=frame.Positions[p];mesh.normals=frame.Normals[p];mesh.triangles=frame.Indices[p];
                    var colors=new Color[mesh.vertexCount];var ids=new Vector2[mesh.vertexCount];var c=m.parts[p].color;
                    for(int i=0;i<colors.Length;i++){colors[i]=new Color(c[0],c[1],c[2],1);ids[i]=new Vector2(0,1);}
                    mesh.colors=colors;mesh.uv2=ids;mesh.RecalculateBounds();sys.StructureBounds.Add(mesh.bounds);
                    sys.Structures.Add(new StructureEntry{system=sys.SystemName,name=name,file=$"cinema-fetal-brain/week-{file.week}/part-{p}",
                        source_faces=file.parts[p].triangles,HasAtlasCentroid=true,AtlasCentroid=mesh.bounds.center});
                    var bounds=new Bounds();bounds.SetMinMax(new Vector3(m.boundsMin[0],m.boundsMin[1],m.boundsMin[2]),new Vector3(m.boundsMax[0],m.boundsMax[1],m.boundsMax[2]));
                    mesh.bounds=bounds;
                }return result;
            }
            catch{foreach(var part in result)if(part.Mesh!=null)UnityEngine.Object.Destroy(part.Mesh);throw;}
        }
    }

    public partial class AnatomyViewer
    {
        public DevelopmentManifest Development {get;private set;}
        public int DevelopmentStage {get;private set;}=-1;
        public float DevelopmentWeek {get;private set;}=21;
        public bool DevelopmentActive => DevelopmentStage>=0;
        public bool DevelopmentPlaying {get;private set;}
        public bool DevelopmentGenerating => m_DevelopmentBakePending;
        public bool DevelopmentPreviewActive => m_DevelopmentPreview;
        public string DevelopmentError {get;private set;}="";
        AnatomyAgeGenerator m_DevelopmentGenerator;
        Vector3[][] m_DevelopmentPositions,m_DevelopmentNormals;
        bool m_DevelopmentPreview,m_DevelopmentBakePending;
        int m_DevelopmentGeneration;
        string m_AdultRegion="overview";
        Task m_DevelopmentInitialization;
        Task InitializeDevelopment(bool retryFailed = false)
        {
            if (Development != null) return Task.CompletedTask;
            if (m_DevelopmentInitialization == null ||
                (retryFailed && m_DevelopmentInitialization.IsCompleted))
                m_DevelopmentInitialization = InitializeDevelopmentCoreAsync();
            return m_DevelopmentInitialization;
        }
        async Task InitializeDevelopmentCoreAsync()
        {
            try {Development=await AnatomyDevelopmentData.Manifest();}
            catch(Exception e){DevelopmentError=e.Message;Debug.LogWarning("[AnatomyDevelopment] "+e.Message);}
            if(this!=null)RegionRevision++;
        }
        void DisposeDevelopment()
        {
            m_DevelopmentGeneration++;DevelopmentPlaying=false;m_DevelopmentPreview=false;m_DevelopmentBakePending=false;
            m_DevelopmentGenerator?.Dispose();m_DevelopmentGenerator=null;
            m_DevelopmentPositions=null;m_DevelopmentNormals=null;
        }
        void DevelopmentTitle()
        {
            DevelopmentStage=AnatomyDevelopmentData.StageForWeek(DevelopmentWeek);
            if(CurrentRegion!=null)CurrentRegion.name=$"Fetal brain | {DevelopmentWeek:0.00} weeks GA";
        }
        public void SelectDevelopmentWeek(float week){_=OpenDevelopmentAgeAsync(week);}
        public Task OpenDevelopmentStageAsync(int index)=>OpenDevelopmentAgeAsync(Mathf.Clamp(index,0,16)+21);
        public async Task OpenDevelopmentAgeAsync(float week)
        {
            week=AnatomyAgeGenerator.ClampWeek(week);
            if(RegionLoading||Development==null)return;
            if(DevelopmentActive){await CommitDevelopmentWeekAsync(week);return;}
            RegionLoading=true;RegionRevision++;DevelopmentError="";
            List<SystemMesh> built=null;Task<List<SystemMesh>> meshes=null;AnatomyAgeGenerator generator=null;int adopted=0;
            try
            {
                meshes=AnatomyDevelopmentData.LoadStage(Development,8);
                var field=AnatomyDevelopmentData.LoadGenerator(Development);
                await Task.WhenAll(meshes,field);built=meshes.Result;generator=field.Result;
                if(this==null)return;
                generator.InitializeGpu();generator.EvaluateGpu(week);
                if(!MovementActive)m_AdultRegion=RegionKey;
                var position=m_Root.position;var rotation=m_Root.rotation;float yaw=Yaw;
                ResetAll();DisposeRegion();await Task.Yield();if(this==null)return;
                m_DevelopmentGenerator=generator;generator=null;
                DevelopmentWeek=week;DevelopmentStage=AnatomyDevelopmentData.StageForWeek(week);
                RegionKey="development-fetal-brain";
                CurrentRegion=new AnatomyRegion{key=RegionKey,children=Array.Empty<AnatomyRegionLink>()};DevelopmentTitle();
                BodyHeight=.30f;
                m_DevelopmentPositions=new Vector3[8][];m_DevelopmentNormals=new Vector3[8][];
                foreach(var system in built)
                {
                    m_DevelopmentPositions[adopted]=system.Mesh.vertices;m_DevelopmentNormals[adopted]=system.Mesh.normals;
                    AddSystem(system);adopted++;
                }
                NormaliseScale();PrepareExplosionOffsets();Yaw=yaw;SetBodyPose(position,rotation);
                SetColorMode(ColorMode.Solid);
                for(int i=0;i<8;i++)SetLayerState(i,i==0?AnatomyLayerState.Hidden:AnatomyLayerState.Active);
                m_DevelopmentPreview=true;
                // First geometry publication binds the generator, then pause bakes exact picking surfaces.
                await CommitDevelopmentWeekAsync(week);
                Debug.Log($"[AnatomyDevelopment] Continuous generator ready at {week:0.00} weeks; one reference surface, no age-frame bank.");
            }
            catch(Exception e)
            {
                DevelopmentPlaying=false;DevelopmentError="Could not generate anatomy; retry.";
                ReportLearningNavigationError(DevelopmentError);
                Debug.LogError("[AnatomyDevelopment] "+e);
            }
            finally
            {
                generator?.Dispose();
                if(built==null&&meshes!=null&&meshes.Status==TaskStatus.RanToCompletion)built=meshes.Result;
                if(built!=null)for(int i=adopted;i<built.Count;i++)if(built[i].Mesh!=null)Destroy(built[i].Mesh);
                if(this!=null){RegionLoading=false;RegionRevision++;}
            }
        }
        void BeginDevelopmentPreview()
        {
            if(m_DevelopmentBakePending){m_DevelopmentGeneration++;m_DevelopmentBakePending=false;}
            if(m_DevelopmentPreview)return;
            m_DevelopmentGeneration++;m_DevelopmentBakePending=false;
            ReturnAllPieces();m_Grab?.AbandonAll();ClearHighlight();
            m_DevelopmentPreview=true;
            for(int i=0;i<m_Slots.Count;i++)
            {
                var slot=m_Slots[i];slot.Mesh.Mesh.vertices=m_DevelopmentPositions[i];slot.Mesh.Mesh.normals=m_DevelopmentNormals[i];
                PushState(slot);
            }
        }
        void GenerateDevelopmentPreview(float week)
        {
            DevelopmentWeek=AnatomyAgeGenerator.ClampWeek(week);DevelopmentTitle();
            m_DevelopmentGenerator.EvaluateGpu(DevelopmentWeek);
            foreach(var slot in m_Slots)
            {
                if(slot.DevelopmentCanonical)m_DevelopmentGenerator.Bind(slot.Material,true,slot.AppliedBurstAmount);
                PushVisibility(slot);
            }
        }
        public void PreviewDevelopmentWeek(float week)
        {
            if(!DevelopmentActive||RegionLoading||m_DevelopmentGenerator==null)return;
            DevelopmentPlaying=false;BeginDevelopmentPreview();GenerateDevelopmentPreview(week);
        }
        public async Task CommitDevelopmentWeekAsync(float week)
        {
            if(!DevelopmentActive||m_DevelopmentGenerator==null)return;
            DevelopmentPlaying=false;BeginDevelopmentPreview();GenerateDevelopmentPreview(week);
            int request=++m_DevelopmentGeneration;m_DevelopmentBakePending=true;
            var generator=m_DevelopmentGenerator;var positions=m_DevelopmentPositions;var normals=m_DevelopmentNormals;
            var outputPositions=new Vector3[8][];var outputNormals=new Vector3[8][];
            generator.Parameters(DevelopmentWeek,out var center,out var extent);float age=DevelopmentWeek;
            try
            {
                await Task.Run(()=>{
                    var flow=generator.EvaluateCpu(age);
                    for(int p=0;p<8;p++)
                    {
                        outputPositions[p]=new Vector3[positions[p].Length];outputNormals[p]=new Vector3[normals[p].Length];
                        for(int i=0;i<positions[p].Length;i++)
                        {
                            outputPositions[p][i]=generator.Deform(positions[p][i],flow,center,extent);
                            outputNormals[p][i]=generator.Normal(positions[p][i],normals[p][i],flow,center,extent);
                        }
                    }
                });
                if(this==null||request!=m_DevelopmentGeneration||generator!=m_DevelopmentGenerator)return;
                m_DevelopmentPreview=false;
                for(int p=0;p<m_Slots.Count;p++)
                {
                    var slot=m_Slots[p];slot.Mesh.Mesh.vertices=outputPositions[p];slot.Mesh.Mesh.normals=outputNormals[p];
                    var bounds=new Bounds(outputPositions[p][0],Vector3.zero);
                    foreach(var v in outputPositions[p])bounds.Encapsulate(v);
                    slot.Mesh.StructureBounds[0]=bounds;slot.Mesh.Structures[0].AtlasCentroid=bounds.center;
                    PushState(slot);
                }
            }
            catch(Exception e)
            {
                if(this!=null&&request==m_DevelopmentGeneration){DevelopmentError="Pause geometry could not update; retry the age.";Debug.LogException(e);}
            }
            finally{if(this!=null&&request==m_DevelopmentGeneration)m_DevelopmentBakePending=false;}
        }
        public void ShowAdultAnatomy(){DevelopmentPlaying=false;OpenRegion(m_AdultRegion);}
        public void ToggleDevelopmentPlayback()
        {
            if(RegionLoading||!DevelopmentActive||m_DevelopmentGenerator==null)return;
            if(DevelopmentPlaying){_=CommitDevelopmentWeekAsync(DevelopmentWeek);return;}
            BeginDevelopmentPreview();GenerateDevelopmentPreview(DevelopmentWeek>=37?21:DevelopmentWeek);
            DevelopmentPlaying=true;
        }
        void UpdateDevelopment()
        {
            if(!DevelopmentPlaying||!DevelopmentActive)return;
            if(m_Hands==null||!m_Hands.Armed){_=CommitDevelopmentWeekAsync(DevelopmentWeek);return;}
            if(RegionLoading||!GeometryReady)return;
            float next=Mathf.Min(37,DevelopmentWeek+Mathf.Min(Time.unscaledDeltaTime,.1f)*.4f);
            GenerateDevelopmentPreview(next);
            if(next>=37)_=CommitDevelopmentWeekAsync(37);
        }
    }
}
