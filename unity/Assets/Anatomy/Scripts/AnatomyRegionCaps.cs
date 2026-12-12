using System;
using System.Collections.Generic;
using UnityEngine;
using LibTessDotNet;
namespace Anatomy
{
    public static partial class AnatomyRegionClip
    {
        // Close only loops actually intersected by a region plane. Original open
        // source boundaries remain open; this is a geometric section, not tissue data.
        sealed class ContourGraph
        {
            public readonly List<Vector3> points=new List<Vector3>();
            public readonly List<List<int>> neighbors=new List<List<int>>();
            readonly Dictionary<(int,int,int),int> map=new Dictionary<(int,int,int),int>();
            readonly HashSet<(int,int)> edges=new HashSet<(int,int)>();
            public Color color;
            int Id(Vector3 p)
            {
                const float weld=1000000;
                var key=(Mathf.RoundToInt(p.x*weld),Mathf.RoundToInt(p.y*weld),Mathf.RoundToInt(p.z*weld));
                if(map.TryGetValue(key,out int id))return id;
                id=points.Count;map.Add(key,id);points.Add(p);neighbors.Add(new List<int>());return id;
            }
            public void Add(Vector3 a,Vector3 b)
            {
                int x=Id(a),y=Id(b);if(x==y)return;var edge=x<y?(x,y):(y,x);
                if(!edges.Add(edge))return;neighbors[x].Add(y);neighbors[y].Add(x);
            }
            public List<List<Vector3>> Loops()
            {
                var loops=new List<List<Vector3>>();var seen=new bool[points.Count];
                for(int start=0;start<points.Count;start++)
                {
                    if(seen[start])continue;var component=new List<int>();var pending=new Stack<int>();pending.Push(start);seen[start]=true;bool closed=true;
                    while(pending.Count>0){int v=pending.Pop();component.Add(v);if(neighbors[v].Count!=2)closed=false;foreach(int n in neighbors[v])if(!seen[n]){seen[n]=true;pending.Push(n);}}
                    if(!closed||component.Count<3)continue;
                    var loop=new List<Vector3>();int previous=-1,current=start;
                    do{loop.Add(points[current]);var n=neighbors[current];int next=n[0]==previous?n[1]:n[0];previous=current;current=next;}while(current!=start&&loop.Count<=component.Count);
                    if(current==start&&loop.Count==component.Count)loops.Add(loop);
                }
                return loops;
            }
        }
        sealed class CapSection {public int owner;public Color color;public Vector3 normal;public List<Vector3[]> triangles=new List<Vector3[]>();}
        static string PlaneKey(float[] p,int j)=>p[j].ToString("R",System.Globalization.CultureInfo.InvariantCulture)+","+p[j+1].ToString("R",System.Globalization.CultureInfo.InvariantCulture)+","+p[j+2].ToString("R",System.Globalization.CultureInfo.InvariantCulture)+","+p[j+3].ToString("R",System.Globalization.CultureInfo.InvariantCulture);
        static List<CapSection> Sections(Vector3[] positions,Color[] colors,Vector2[] ids,int[] indices,float[] plane,int j,bool[] complete)
        {
            var graphs=new Dictionary<int,ContourGraph>();var n=new Vector3(-plane[j],plane[j+1],plane[j+2]);float d=plane[j+3];
            var distance=new float[positions.Length];for(int i=0;i<distance.Length;i++)distance[i]=Vector3.Dot(positions[i],n)+d;
            const float epsilon=1e-7f;var hits=new Vector3[3];
            for(int t=0;t<indices.Length;t+=3)
            {
                int a=indices[t],b=indices[t+1],c=indices[t+2];
                int owner=Mathf.RoundToInt(ids[a].x);if(Preserve(owner,complete))continue;
                if(Mathf.Min(distance[a],Mathf.Min(distance[b],distance[c]))>=-epsilon||Mathf.Max(distance[a],Mathf.Max(distance[b],distance[c]))<=epsilon)continue;
                int count=0;
                for(int k=0;k<3;k++)
                {
                    int v=indices[t+k],w=indices[t+(k+1)%3];float dv=distance[v],dw=distance[w];Vector3 point;
                    if(Mathf.Abs(dv)<=epsilon)point=positions[v];
                    else if((dv<0&&dw>epsilon)||(dv>0&&dw<-epsilon))point=Vector3.LerpUnclamped(positions[v],positions[w],dv/(dv-dw));
                    else continue;
                    bool duplicate=false;for(int h=0;h<count;h++)if((hits[h]-point).sqrMagnitude<1e-14f)duplicate=true;
                    if(!duplicate&&count<3)hits[count++]=point;
                }
                if(count!=2)continue;
                if(!graphs.TryGetValue(owner,out var graph)){graph=new ContourGraph{color=colors[a]};graphs.Add(owner,graph);}
                graph.Add(hits[0],hits[1]);
            }
            var result=new List<CapSection>();n.Normalize();
            foreach(var pair in graphs)
            {
                var loops=pair.Value.Loops();if(loops.Count==0)continue;var tess=new Tess();
                foreach(var loop in loops)
                {
                    var contour=new ContourVertex[loop.Count];for(int k=0;k<loop.Count;k++)contour[k]=new ContourVertex(new Vec3{X=loop[k].x,Y=loop[k].y,Z=loop[k].z});
                    tess.AddContour(contour);
                }
                tess.Tessellate(WindingRule.EvenOdd,ElementType.Polygons,3,null,new Vec3{X=n.x,Y=n.y,Z=n.z});
                var section=new CapSection{owner=pair.Key,color=pair.Value.color,normal=n};
                for(int k=0;k<tess.ElementCount;k++)
                {
                    int a=tess.Elements[k*3],b=tess.Elements[k*3+1],c=tess.Elements[k*3+2];if(a<0||b<0||c<0)continue;
                    var aa=tess.Vertices[a].Position;var bb=tess.Vertices[b].Position;var cc=tess.Vertices[c].Position;
                    var triangle=new[]{new Vector3(aa.X,aa.Y,aa.Z),new Vector3(bb.X,bb.Y,bb.Z),new Vector3(cc.X,cc.Y,cc.Z)};
                    if(Vector3.Dot(Vector3.Cross(triangle[1]-triangle[0],triangle[2]-triangle[0]),n)<0){var swap=triangle[1];triangle[1]=triangle[2];triangle[2]=swap;}
                    section.triangles.Add(triangle);
                }
                result.Add(section);
            }
            return result;
        }
        static void AddCaps(Output output,Vector3[] positions,Color[] colors,Vector2[] ids,int[] indices,Volume[] volumes,bool[] complete)
        {
            var cache=new Dictionary<string,List<CapSection>>();
            for(int cell=0;cell<volumes.Length;cell++)
            {
                var planes=volumes[cell].planes;
                for(int plane=0;plane<planes.Length;plane+=4)
                {
                    string key=PlaneKey(planes,plane);
                    if(!cache.TryGetValue(key,out var sections)){sections=Sections(positions,colors,ids,indices,planes,plane,complete);cache.Add(key,sections);}
                    foreach(var section in sections)foreach(var triangle in section.triangles)
                    {
                        var polygon=new List<Vertex>(3);foreach(var point in triangle)polygon.Add(new Vertex{p=point,n=section.normal,c=section.color,owner=section.owner});
                        // Intersect the full source cross-section with this cell.
                        for(int j=0;j<planes.Length&&polygon.Count>=3;j+=4)if(j!=plane)polygon=PlaneCut(polygon,planes,j);
                        if(polygon.Count<3)continue;var pieces=new List<List<Vertex>>{polygon};
                        for(int other=0;other<volumes.Length&&pieces.Count>0;other++)
                        {
                            if(other==cell)continue;
                            var test=(float[])volumes[other].planes.Clone();
                            // At a shared wall, look just OUTSIDE this cell: a neighbor
                            // there makes this an internal wall and it must not be drawn.
                            // Earlier coincident cells also remove duplicate outer caps.
                            for(int j=0;j<test.Length;j+=4)
                            {
                                var normal=new Vector3(-test[j],test[j+1],test[j+2]);
                                test[j+3]+=Vector3.Dot(normal,section.normal)*.000001f;
                                if(other<cell)test[j+3]-=.0000015f*normal.magnitude;
                            }
                            var remaining=new List<List<Vertex>>();
                            foreach(var piece in pieces)
                            {
                                var inside=piece;
                                for(int j=0;j<test.Length&&inside.Count>=3;j+=4){var outside=PlaneCut(inside,test,j,true);if(outside.Count>=3)remaining.Add(outside);inside=PlaneCut(inside,test,j);}
                            }
                            pieces=remaining;
                        }
                        foreach(var piece in pieces)for(int k=1;k<piece.Count-1;k++)
                        {
                            if(Vector3.Cross(piece[k].p-piece[0].p,piece[k+1].p-piece[0].p).sqrMagnitude<1e-20f)continue;
                            output.triangles.Add(output.Add(piece[0]));output.triangles.Add(output.Add(piece[k]));output.triangles.Add(output.Add(piece[k+1]));output.owners.Add(section.owner);
                        }
                    }
                }
            }
        }
    }
}
