using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;
using UnityEngine;
namespace Anatomy.EditorTools
{
    /// <summary>Actual shared-loader geometry, not synthetic copies of the clipping condition.</summary>
    public static class AnatomyCompleteStructureValidation
    {
        [Serializable] sealed class CheckRow { public string name;public bool passed; }
        [Serializable] sealed class Geometry
        {
            public string file,name,positions,normals,topology;public int faces,declaredFaces;
            public Vector3 minimum,maximum;public Bounds declaredBounds;
        }
        [Serializable] sealed class EntityChange { public Geometry before,after,legacyCrop;public bool protectedComplete,legacyChanged; }
        [Serializable] sealed class CaseResult { public string key,system;public int sourceFaces,afterFaces,legacyFaces,capFaces;public List<EntityChange> entities=new List<EntityChange>(); }
        [Serializable] sealed class Report
        {
            public bool passed,physicalQuestTested,hardwareFpsMeasured;public string error;
            public string scope="Actual AnatomyShared.BuildSystem owner identity, ordered source triangle positions/normals/topology and bounds; legacy-cut negative control; skin and unknown-system guards";
            public List<CheckRow> checks=new List<CheckRow>();public List<CaseResult> cases=new List<CaseResult>();
        }
        sealed class Writer : IDisposable
        {
            public readonly MemoryStream p=new MemoryStream(),n=new MemoryStream(),t=new MemoryStream();
            public readonly BinaryWriter positions,normals,topology;public readonly Dictionary<int,int> ids=new Dictionary<int,int>();public Geometry proof;
            public Writer(Geometry g){proof=g;positions=new BinaryWriter(p);normals=new BinaryWriter(n);topology=new BinaryWriter(t);}
            public void Add(int original,Vector3 position,Vector3 normal)
            {
                if(!ids.TryGetValue(original,out int local)){local=ids.Count;ids.Add(original,local);}
                topology.Write(local);positions.Write(position.x);positions.Write(position.y);positions.Write(position.z);
                normals.Write(normal.x);normals.Write(normal.y);normals.Write(normal.z);
                proof.minimum=Vector3.Min(proof.minimum,position);proof.maximum=Vector3.Max(proof.maximum,position);
            }
            public void Finish(){positions.Flush();normals.Flush();topology.Flush();proof.positions=Hash(p);proof.normals=Hash(n);proof.topology=Hash(t);}
            public void Dispose(){positions.Dispose();normals.Dispose();topology.Dispose();p.Dispose();n.Dispose();t.Dispose();}
        }
        static string Hash(MemoryStream stream){using var sha=SHA256.Create();return BitConverter.ToString(sha.ComputeHash(stream.GetBuffer(),0,(int)stream.Length)).Replace("-","").ToLowerInvariant();}
        static void Check(Report report,bool pass,string name){report.checks.Add(new CheckRow{name=name,passed=pass});if(!pass)throw new InvalidOperationException(name);}
        static Dictionary<string,Geometry> GeometryOf(SystemMesh system)
        {
            var result=new Dictionary<string,Geometry>();if(system?.Mesh==null)return result;
            var mesh=system.Mesh;var vertices=mesh.vertices;var normals=mesh.normals;var triangles=mesh.triangles;
            if(normals.Length!=vertices.Length||system.TriangleToStructure.Length!=triangles.Length/3)throw new InvalidOperationException("Actual mesh attributes/owner map differ");
            var writers=new Writer[system.Structures.Count];
            try
            {
                for(int i=0;i<writers.Length;i++)
                {
                    var entry=system.Structures[i];var g=new Geometry{file=entry.file,name=entry.name,declaredFaces=entry.source_faces,declaredBounds=system.StructureBounds[i],minimum=new Vector3(float.PositiveInfinity,float.PositiveInfinity,float.PositiveInfinity),maximum=new Vector3(float.NegativeInfinity,float.NegativeInfinity,float.NegativeInfinity)};
                    result.Add(g.file,g);writers[i]=new Writer(g);
                }
                for(int t=0;t<system.TriangleToStructure.Length;t++)
                {
                    var writer=writers[system.TriangleToStructure[t]];writer.proof.faces++;
                    for(int k=0;k<3;k++){int v=triangles[t*3+k];writer.Add(v,vertices[v],normals[v]);}
                }
                foreach(var writer in writers)writer.Finish();return result;
            }
            finally{foreach(var writer in writers)writer?.Dispose();}
        }
        static bool Equal(Geometry a,Geometry b)=>a!=null&&b!=null&&a.file==b.file&&a.name==b.name&&a.faces==b.faces&&a.declaredFaces==b.declaredFaces&&a.positions==b.positions&&a.normals==b.normals&&a.topology==b.topology&&a.minimum.Equals(b.minimum)&&a.maximum.Equals(b.maximum)&&a.declaredBounds.Equals(b.declaredBounds);
        static bool MeshEqual(Dictionary<string,Geometry> a,Dictionary<string,Geometry> b)
        {
            if(a.Count!=b.Count)return false;foreach(var pair in a)if(!b.TryGetValue(pair.Key,out var item)||!Equal(pair.Value,item))return false;return true;
        }
        static void Dispose(SystemMesh system){if(system?.Mesh!=null)UnityEngine.Object.Destroy(system.Mesh);}
        static async Task<AnatomyAtlas> Atlas(string key)
        {
            AnatomyCombined.Root="anatomy-regions/"+key;var a=await AnatomyCombined.LoadAtlas();
            if(a==null||!a.sharedGeometry)throw new InvalidOperationException("Actual shared catalogue missing: "+key);return a;
        }
        static int Index(AnatomyAtlas atlas,int id){for(int i=0;i<atlas.systems.Length;i++)if(atlas.systems[i].id==id)return i;throw new InvalidOperationException("Missing actual source system "+id);}
        static async Task Case(Report report,string key,int id,bool negativeControl,bool skinGuard=false)
        {
            var atlas=await Atlas(key);int index=Index(atlas,id);var volumes=AnatomyRegionClip.For(key);SystemMesh source=null,legacy=null,unknown=null;
            try
            {
                source=await AnatomyCombined.BuildSystem(atlas,index);Check(report,source.Mesh!=null&&source.FaceCount>0,key+": real source mesh loaded for "+id);
                var before=GeometryOf(source);var mask=AnatomyRegionClip.CompleteStructures(atlas,id);var ordered=new List<AtlasStructure>();foreach(var entry in atlas.structures)if(entry.system_id==id)ordered.Add(entry);
                if(id>=1&&id<=8)
                {
                    Check(report,mask!=null&&mask.Length==source.Structures.Count,key+": protection mask matches actual loader owner count");
                    for(int i=0;i<ordered.Count;i++)Check(report,source.Structures[i].file==ordered[i].source&&source.Structures[i].name==ordered[i].name&&source.Structures[i].source_faces==ordered[i].tris,key+": actual loader owner identity "+ordered[i].id);
                }
                else Check(report,mask==null,key+": exterior system never receives whole-internal protection");
                Dictionary<string,Geometry> old=null;
                if(negativeControl||skinGuard)
                {
                    legacy=await AnatomyCombined.BuildSystem(atlas,index);legacy=await AnatomyRegionClip.Apply(legacy,volumes);old=GeometryOf(legacy);
                }
                if(skinGuard){mask=new bool[source.Structures.Count];Array.Fill(mask,true);}
                source=await AnatomyRegionClip.Apply(source,volumes,mask);var after=GeometryOf(source);
                var row=new CaseResult{key=key,system=atlas.systems[index].name,sourceFaces=atlas.systems[index].tris,afterFaces=source.FaceCount,legacyFaces=legacy?.FaceCount??-1,capFaces=source.RegionCapFaces};report.cases.Add(row);
                int changed=0,protectedCount=0;
                for(int i=0;i<ordered.Count;i++)
                {
                    var entry=ordered[i];after.TryGetValue(entry.source,out var actual);Geometry prior=null;old?.TryGetValue(entry.source,out prior);bool protectedComplete=id>=1&&id<=8&&mask[i];bool differs=old!=null&&!Equal(before[entry.source],prior);
                    row.entities.Add(new EntityChange{before=before[entry.source],after=actual,legacyCrop=prior,protectedComplete=protectedComplete,legacyChanged=differs});
                    if(!protectedComplete)
                    {
                        if(id>=1&&id<=8&&old!=null)Check(report,Equal(prior,actual),key+": explicitly regional pathway retains existing crop "+entry.name);
                        continue;
                    }
                    protectedCount++;if(differs)changed++;
                    Check(report,actual!=null,key+": protected source identity retained "+entry.name);
                    Check(report,Equal(before[entry.source],actual),key+": complete ordered positions/normals/topology/faces/bounds unchanged "+entry.name);
                }
                if(negativeControl)
                {
                    Check(report,protectedCount>0,key+": real complete-source entries exist in the actual loader");
                    if(id==1||id==4)Check(report,changed>0,key+": null-mask legacy cut negative control actually changes complete entities");
                }
                if(skinGuard)
                {
                    Check(report,MeshEqual(old,after),key+": even an all-true caller mask cannot change skin clipping");
                    Check(report,!MeshEqual(before,after),key+": actual exterior source is still spatially cropped");
                    bool inside=true;foreach(var position in source.Mesh.vertices)inside&=AnatomyRegionClip.Contains(position,volumes);
                    Check(report,inside,key+": every exterior vertex stays inside selected region");
                }
                if(id==1)
                {
                    unknown=await AnatomyCombined.BuildSystem(atlas,index);unknown.SystemName="Unknown legacy system";var all=new bool[unknown.Structures.Count];Array.Fill(all,true);
                    unknown=await AnatomyRegionClip.Apply(unknown,volumes,all);
                    Check(report,MeshEqual(old,GeometryOf(unknown)),"Unknown system retains null-mask legacy clipping despite a caller mask");
                }
                if(id>=1&&id<=8&&protectedCount==ordered.Count)Check(report,source.RegionCapFaces==0,key+": no synthetic section caps attached to complete anatomy");
            }
            finally{Dispose(source);Dispose(legacy);Dispose(unknown);}
        }
        public static async Task Run(string evidenceDirectory)
        {
            if(string.IsNullOrWhiteSpace(evidenceDirectory))throw new ArgumentException("Unique evidence directory required",nameof(evidenceDirectory));
            var report=new Report();string previous=AnatomyCombined.Root;
            try
            {
                Check(report,AnatomyRegionClip.CompleteStructures(null,1)==null&&AnatomyRegionClip.CompleteStructures(new AnatomyAtlas(),0)==null,"Unknown/null catalogues preserve legacy clipping policy");
                await Case(report,"right-elbow",1,true);await Case(report,"right-elbow",4,true);
                await Case(report,"right-forearm",5,true); // Mixed whole vessels and intentionally regional pathways exercises cap exclusion.
                await Case(report,"right-elbow",9,false,true);await Case(report,"abdomen-volume",8,false);
                report.passed=true;
            }
            catch(Exception error){report.error=error.ToString();throw;}
            finally
            {
                AnatomyCombined.Root=previous;Directory.CreateDirectory(evidenceDirectory);
                string path=Path.Combine(evidenceDirectory,"complete-structure-validation-"+DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffffffZ")+".json");
                using var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write);using var writer=new StreamWriter(stream);writer.Write(JsonUtility.ToJson(report,true));
            }
        }
    }
}
