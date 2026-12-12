using System;
using System.Threading.Tasks;
using UnityEngine;
namespace Anatomy.EditorTools
{
    public static class AnatomyClipValidation
    {
        public static async Task<int> Run()
        {
            var x=new AnatomyRegionClip.Volume{planes=new[]{-1f,0,0,-.25f}};
            var y=new AnatomyRegionClip.Volume{planes=new[]{0f,1,0,-.25f}};
            var away=new AnatomyRegionClip.Volume{planes=new[]{-1f,0,0,1f}};
            var sets=new[]{new[]{x},new[]{x,y},new[]{x,x},new[]{away}};var areas=new[]{.21875f,.375f,.21875f,0};int checks=0;
            for(int i=0;i<sets.Length;i++)
            {
                var mesh=new Mesh{name="Synthetic clip regression"};mesh.vertices=new[]{Vector3.zero,Vector3.right,Vector3.up};mesh.normals=new[]{Vector3.forward,Vector3.forward,Vector3.forward};mesh.colors=new[]{Color.red,Color.red,Color.red};mesh.uv2=new[]{Vector2.up,Vector2.up,Vector2.up};mesh.triangles=new[]{0,1,2};
                var system=new SystemMesh{Mesh=mesh,TriangleToStructure=new[]{0},Expected=1};system.Structures.Add(new StructureEntry{name="Synthetic structure",source_faces=1});system.StructureBounds.Add(mesh.bounds);
                await AnatomyRegionClip.Apply(system,sets[i]);float area=0;
                if(system.Mesh!=null)
                {
                    var v=system.Mesh.vertices;var t=system.Mesh.triangles;
                    for(int j=0;j<t.Length;j+=3)area+=Vector3.Cross(v[t[j+1]]-v[t[j]],v[t[j+2]]-v[t[j]]).magnitude*.5f;
                    foreach(var normal in system.Mesh.normals)if(Vector3.Distance(normal,Vector3.forward)>.00001f)throw new Exception("Clipped normals changed");
                    UnityEngine.Object.Destroy(system.Mesh);
                }
                if(Mathf.Abs(area-areas[i])>.00001f)throw new Exception("Union clip area case "+i+": "+area+" expected "+areas[i]);checks++;
            }
            return checks+await AnatomyCapValidation.Run();
        }
    }
}
