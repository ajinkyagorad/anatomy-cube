using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
namespace Anatomy.EditorTools
{
    public static class AnatomyCapValidation
    {
        static void Check(bool ok,string why){if(!ok)throw new Exception("Cross-section: "+why);}
        static Mesh Tube(bool hollow)
        {
            var v=new List<Vector3>();var t=new List<int>();
            foreach(float y in new[]{-1f,1f})foreach(float r in new[]{1f,.5f})foreach(var xz in new[]{new Vector2(-1,-1),new Vector2(1,-1),new Vector2(1,1),new Vector2(-1,1)})v.Add(new Vector3(xz.x*r,y,xz.y*r));
            void Quad(int a,int b,int c,int d){t.AddRange(new[]{a,b,c,a,c,d});}
            for(int k=0;k<4;k++)
            {
                int next=(k+1)%4;Quad(k,next,next+8,k+8);
                if(hollow){Quad(k+4,k+12,next+12,next+4);Quad(k,k+4,next+4,next);Quad(k+8,next+8,next+12,k+12);}
            }
            if(!hollow){Quad(0,3,2,1);Quad(8,9,10,11);}
            var m=new Mesh{name="Closed source test"};m.SetVertices(v);m.SetTriangles(t,0);m.RecalculateNormals();
            var c=new Color[v.Count];var ids=new Vector2[v.Count];for(int i=0;i<c.Length;i++){c[i]=Color.red;ids[i]=Vector2.up;}m.colors=c;m.uv2=ids;return m;
        }
        public static async Task<int> Run()
        {
            int checks=0;
            var low=new AnatomyRegionClip.Volume{planes=new[]{0f,1,0,0}};
            var high=new AnatomyRegionClip.Volume{planes=new[]{0f,-1,0,0}};
            var corner=new AnatomyRegionClip.Volume{planes=new[]{0f,1,0,0,-1f,0,0,0}};
            for(int test=0;test<5;test++)
            {
                bool hollow=test==1;var mesh=Tube(hollow);
                var system=new SystemMesh{Mesh=mesh,Expected=1};system.Structures.Add(new StructureEntry{name="Source solid",source_faces=mesh.triangles.Length/3});system.StructureBounds.Add(mesh.bounds);
                var volumes=test==2?new[]{low,high}:test==3?new[]{low,low}:test==4?new[]{corner}:new[]{low};
                await AnatomyRegionClip.Apply(system,volumes);var v=system.Mesh.vertices;var t=system.Mesh.triangles;var normals=system.Mesh.normals;float capArea=0,totalArea=0;
                for(int i=0;i<t.Length;i+=3)
                {
                    var a=v[t[i]];var b=v[t[i+1]];var c=v[t[i+2]];float area=Vector3.Cross(b-a,c-a).magnitude*.5f;totalArea+=area;
                    if(Mathf.Abs(a.y)+Mathf.Abs(b.y)+Mathf.Abs(c.y)<.00001f)
                    {
                        capArea+=area;Check(normals[t[i]].y>.99f||test==2,"Cap faces outwards");
                        if(hollow){var center=(a+b+c)/3;Check(Mathf.Abs(center.x)>=.4999f||Mathf.Abs(center.z)>=.4999f,"Lumen remains hollow");}
                    }
                }
                float expected=test==1?3:test==2?0:test==4?2:4;
                Check(Mathf.Abs(capArea-expected)<.0001f,"Cut area case "+test+" actual "+capArea+" expected "+expected);checks++;
                if(test==2){Check(Mathf.Abs(totalArea-24)<.0001f,"Adjacent union adds no internal wall or duplicate shell");checks++;}
                foreach(var point in v)Check(AnatomyRegionClip.Contains(point,volumes),"Cap never escapes selected union");checks++;
                foreach(int owner in system.TriangleToStructure)Check(owner==0,"Cap retains pick/extraction owner");checks++;
                UnityEngine.Object.Destroy(system.Mesh);
            }
            return checks;
        }
    }
}
