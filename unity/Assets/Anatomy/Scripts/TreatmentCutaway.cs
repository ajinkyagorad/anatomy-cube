using System;
using System.Collections.Generic;
using UnityEngine;

namespace Anatomy
{
    public partial class AnatomyCubeSection
    {
        // This is drawn by the story pass using the same body matrix as the
        // selected structures. There is deliberately no UI object or second scene.
        readonly Dictionary<int,Vector3> tissueSites = new Dictionary<int,Vector3>();
        Matrix4x4 tissuePose;
        int tissueTarget;
        int PrepareTissueDetail()
        {
            tissueTarget = 0;
            if (!FullDetailLesson || m_Story.StepCount != 5) return 0;
            int k = Mathf.Clamp(m_Story.StepAt(m_Story.Clock),0,4);
            var ids = m_Story.BeatIds(m_Story.StepBeatIndex(k));
            if (ids.Count == 0) return 0;
            var id = m_Story.Current.Id;
            // Keep the actual joint, lung, bronchus, diaphragm and muscle in
            // motion. Only add tissue detail at the site described in the cue.
            bool tissue;
            switch(id)
            {
                case "care-flu": case "care-rhinitis": case "care-cold": tissue=true; break;
                case "care-pressure": tissue=k==0 || k==2 || k==3; break;
                case "care-coronary": tissue=k==2 || k==3; break;
                case "care-diabetes": tissue=k>=1 && k<=3; break;
                case "care-depression": case "care-anxiety": tissue=k==2 || k==3; break;
                case "hormone-insulin": tissue=k==1 || k==3; break;
                case "hormone-vasopressin": tissue=k==2 || k==3; break;
                default: tissue=false; break;
            }
            if (!tissue) return 0;
            int part = ids[0];
            float clock=m_Story.Clock;
            float fraction=Mathf.InverseLerp(m_Story.StepStart(k),m_Story.StepStart(k+1),clock);
            float fade=1;
            // Retract at a change of anatomical site instead of carrying the
            // previous mechanism across unrelated tissues.
            if (k>0 && !SameSite(k-1,part)) fade=Mathf.SmoothStep(0,1,Mathf.Clamp01(fraction*6));
            if (k<4 && !SameSite(k+1,part)) fade*=Mathf.SmoothStep(0,1,Mathf.Clamp01((1-fraction)*6));
            if (fade<=.001f) return 0;
            if (!tissueSites.TryGetValue(part,out Vector3 site))
            {
                site=RegionPoint(part,2,.02f);
                tissueSites.Add(part,site);
            }
            Bounds region=m_Story.BoundsOf(part);
            // The anterior section intersects the active mesh in body metres.
            // Size is illustrative and stays relative to the selected anatomy.
            float extent=Mathf.Clamp(region.size.magnitude*.26f,.015f,.065f);
            tissuePose=Matrix4x4.TRS(site,Quaternion.Euler(0,180,0),Vector3.one*(extent*fade/110));
            tissueTarget=part;
            if (m_TreatmentView == null) m_TreatmentView=new TreatmentCutaway();
            return m_TreatmentView.Build(id,k,fraction,clock);

            bool SameSite(int other,int key)
            {
                var parts=m_Story.BeatIds(m_Story.StepBeatIndex(other));
                return parts.Count>0 && parts[0]==key;
            }
        }

        int DrawTissueDetail(Matrix4x4 body)
        {
            var rp=new RenderParams(AnatomyCubeIcons.Material)
            {
                shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off,
                receiveShadows=false, layer=gameObject.layer
            };
            var model=body*tissuePose;
            Graphics.RenderMesh(rp,m_TreatmentView.Mesh,0,model);
            int draws=1;
            // Reuse How It Works magnification, including its rotated grip pose.
            void InBox(Matrix4x4 pose, Matrix4x4 clip)
            {
                var m=pose*model;
                var c=clip.MultiplyPoint3x4(m.MultiplyPoint3x4(Vector3.zero));
                if(Mathf.Max(Mathf.Abs(c.x),Mathf.Abs(c.y),Mathf.Abs(c.z))>.50f)return;
                Graphics.RenderMesh(rp,m_TreatmentView.Mesh,0,m);
                ++draws;
            }
            if(m_Box2Drawn)InBox(m_Box2M,m_Box2Clip);
            if(m_Box3Drawn)InBox(m_Box3M,m_Box3Clip);
            return draws;
        }
    }

    // Only the active tissue patch is generated. Time follows the story clock.
    internal sealed class TreatmentCutaway
    {
        readonly List<Vector3> vertices = new List<Vector3>(8192);
        readonly List<Color32> colours = new List<Color32>(8192);
        readonly List<int> indices = new List<int>(32768);
        static readonly Color wall = new Color(.83f,.32f,.29f), lining = new Color(1f,.65f,.52f),
            bone = new Color(.94f,.87f,.69f), blue = new Color(.31f,.68f,.95f),
            mint = new Color(.13f,.89f,.72f), gold = new Color(1,.72f,.24f),
            purple = new Color(.64f,.52f,.91f), dark = new Color(.39f,.12f,.18f);
        readonly Vector2[] circle = new Vector2[49];
        public readonly Mesh Mesh = new Mesh { name = "Active anatomy tissue" };
        string previous;
        float last=-1;

        internal TreatmentCutaway()
        {
            for (int i=0; i<circle.Length; ++i)
            {
                float a=i*(2*Mathf.PI/48);
                circle[i]=new Vector2(Mathf.Cos(a),Mathf.Sin(a));
            }
            Mesh.MarkDynamic();
        }

        internal int Build(string id,int step,float fraction,float clock)
        {
            if(id==previous && clock==last) return indices.Count/3;
            last=clock;previous=id;
            vertices.Clear();colours.Clear();indices.Clear();
            Draw(id,step+fraction,clock);
            Mesh.Clear();
            Mesh.SetVertices(vertices);
            Mesh.SetColors(colours);
            Mesh.SetTriangles(indices,0,false);
            Mesh.bounds=new Bounds(Vector3.zero,new Vector3(130,100,86));
            return indices.Count/3;
        }
        static float Ease(float a, float b, float t) =>
            Mathf.SmoothStep(0,1,Mathf.InverseLerp(a,b,t));

        void Vertex(Vector3 v, Color c, float light)
        {

            vertices.Add(v);
            c *= light; c.a=1;
            colours.Add(c);
        }
        void Quad(int a, int b, int c, int d)
        {
            indices.Add(a); indices.Add(b); indices.Add(c);
            indices.Add(a); indices.Add(c); indices.Add(d);
        }

        // Ellipsoids use a shared angular table. Smooth vertex lighting works
        // on the existing stereo vertex-colour shader without extra materials.
        void Oval(float x,float y,float z,float w,float h,float depth,Color colour,float angle=0)
        {
            float ca=Mathf.Cos(angle), sa=Mathf.Sin(angle);
            // Tiny surface details use fewer meridians. The silhouette
            // of the organ, joint, and larger particles keeps its resolution.
            int step = w <= 1.1f && h <= 1.1f ? 8 : 4;
            int stride = 48 / step + 1;
            for (int k=-12; k<=12; k+=4)
            {
                Vector2 v = circle[(48+k)%48];
                for (int j=0; j<=48; j+=step)
                {
                    Vector2 u = circle[j]*v.x;
                    var pt = new Vector3(x + w*u.x*ca - h*v.y*sa, y + w*u.x*sa + h*v.y*ca, z + u.y*depth);
                    Vertex(pt,colour,.68f+.19f*v.y-.24f*u.y-.09f*u.x);
                    int n=vertices.Count-1;
                    if (k>-12 && j>0) Quad(n-stride-1,n-stride,n,n-1);
                }
            }
        }

        // Slightly oblique hollow cylinder with a continuous inner wall and
        // an end face. Radius changes never scale the entire organ.
        void Tube(float inside,float outside,float z,Color c,int folds=0,float amplitude=0)
        {
            for (int j=0;j<=48;j++)
            {
                Vector2 u=circle[j];
                float r=inside+amplitude*circle[(j*folds)%48].x;
                float light=.82f+u.y*.15f-u.x*.12f;
                Vector3 p=new Vector3(u.x*.93f,u.y,0);
                Vector3 front=new Vector3(-3,0,z), back=new Vector3(3,0,16);
                Vertex(p*outside+back,c,light*.42f);
                Vertex(p*outside+front,c,light*.84f);
                Vertex(p*r+front,c,light);
                Vertex(p*r+back,c,light*.45f);
                int n=vertices.Count-4;
                if(j>0) for(int k=0;k<3;k++) Quad(n-4+k,n+k,n+k+1,n-3+k);
            }
        }

        void Draw(string id,float p,float time)
        {
            float care=Ease(1.12f,1.87f,p), drug=Ease(2.16f,2.88f,p), effect=Ease(3.04f,3.8f,p);
            if(id=="care-pressure" || id=="care-cold")
            {
                bool pressure=id=="care-pressure", cold=id=="care-cold";
                float open=.62f*drug+.38f*effect;
                float lumen=(pressure?16:12)+open*13;
                float band=cold?36:23+open*8;
                Tube(band,39,-10,wall);
                Tube(lumen,band,-11,lining,pressure?0:8,pressure?0:2*(1-open));
                if(cold && care<1) Tube(lumen-3.6f*(1-care),lumen,-12,gold,8,2*(1-open));
                for(int i=0;i<5;i++)
                {
                    float t=Mathf.Repeat(time*.42f+i*.2f,1);
                    float r=Mathf.Sin(t*Mathf.PI);
                    float x=3-6*t+circle[i*10].x*(lumen-6)*.52f;
                    float y=circle[i*10].y*(lumen-6)*.59f;
                    Oval(x,y,15-33*t,(pressure?5:1.9f)*r,(pressure?2:1.4f)*r,2*r,pressure?dark:blue,.45f);
                }
            }
            else if (id=="hormone-insulin" || id=="hormone-vasopressin")
            {
                bool secretion=id=="hormone-insulin" && p<2;
                bool water=id=="hormone-vasopressin";
                // Local bilayer with transport sites. Secretion goes out of the
                // cell, while water or glucose enters through membrane proteins.
                for (int i=-6; i<=6; ++i)
                {
                    float x=8*i;
                    Oval(x,-10,0,4.2f,6,6,lining);
                    Oval(x,-21,0,4.2f,6,6,wall);
                }
                for (int i=-2; i<=2; ++i)
                {
                    float x=i*20;
                    float t=Mathf.Repeat(time*.29f+i*.21f,1);
                    float r=Mathf.Sin(t*Mathf.PI)*(water?2.3f:3.3f);
                    if (!secretion)
                    {
                        float insert=water ? Ease(2.1f,2.7f,p) : Ease(3.05f,3.55f,p);
                        for (int side=-1;side<=1;side+=2)
                            Oval(x+side*4,-32+17*insert,-7,3,9,5,purple);
                        Oval(x,27-59*t*insert,-9,r,r,r,water?blue:gold);
                    }
                    else
                    {
                        Oval(x,-29+19*Ease(0,.4f,t),-8,6*(1-Ease(.3f,.62f,t)),6,5,purple);
                        Oval(x,-30+60*t,-12,r,r,r,mint);
                    }
                }
            }
            else if(id=="care-flu")
            {
                for(int i=-2;i<=2;++i)
                {
                    float x=i*22;
                    Oval(x,-17,0,12,21,13,lining);
                    Oval(x,-20,-11,6,8,4,purple);
                    float t=Mathf.Repeat(time*.18f+(i+2)*.2f,1);
                    float y=9+30*t*(i==2?1:1-drug);
                    float scale=i==2?1:1-Ease(.82f,1,t)*(1-drug);
                    Oval(x,y,-4,5*scale,5*scale,5*scale,blue);
                    for(int j=0;j<6;++j) Oval(x+circle[j*8].x*5*scale,y+circle[j*8].y*5*scale,-4,scale,scale,scale,gold);
                }
            }
            else if(id=="care-diabetes")
            {
                // Blood lane with two independent fluxes. The blue muscle
                // takes glucose up and the liver below supplies it.
                for (int j=-1;j<=1;j++)
                    Oval(0,23+j*6,0,53,4,8,blue);
                for (int j=-2;j<=2;j++)
                    Oval(j*20,-25,0,11,11,10,wall);
                for (int j=0;j<9;j++)
                {
                    float t=Mathf.Repeat(time*.22f+j/9f,1);
                    bool uptake=j%2==0;
                    float y=uptake ? 2+care*20*t : -23+21*t*(1-drug);
                    float r=2.9f*Mathf.Sin(Mathf.PI*t);
                    Oval(-44+j*11,y,-11,r,r,r,gold);
                }
            }
            else
            {
                bool ldl=id=="care-coronary", allergy=id=="care-rhinitis";
                // Capture at a liver cell, receptor occupancy in the nasal
                // lining, or a two-terminal synapse with uptake transporters.
                Oval(0,-31,0,58,18,18,ldl?wall:lining);
                if (!ldl && !allergy) Oval(0,32,0,55,18,18,blue);
                for(int i=-2;i<=2;++i)
                {
                    float x=i*18, y=-13-3*i*i*.42f;
                    bool fixedSite=i==0 || i==2;
                    float site=ldl && !fixedSite ? drug : 1;
                    float block=ldl || i==2?0:drug;
                    if(site>.001f)
                    {
                        for(int side=-1;side<=1;side+=2)
                            Oval(x+side*4,y,-9,2,7*site,3,purple,-side*.29f);
                        if(block>0) Oval(x,y+3,-11,4*block,3*block,3*block,mint);
                    }
                    float t=Mathf.Repeat(time*.27f+(i+2)*.21f,1);
                    float progress=Ease(.25f,.9f,t);
                    float stop=ldl?1-site:block;
                    float target=allergy?y+4:y-9;
                    float from=ldl || allergy ? 30:8;
                    float at=Mathf.Lerp(from,Mathf.Lerp(target,y+14,stop),progress);
                    float r=(ldl?5:2.7f)*Ease(0,.12f,t)*(1-Ease(.88f,1,t));
                    Oval(x,at,-12,r,r,r,gold);
                }
            }
        }
    }
}
