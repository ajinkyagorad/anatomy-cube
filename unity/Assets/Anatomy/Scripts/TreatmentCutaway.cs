using System;
using System.Collections.Generic;
using UnityEngine;

namespace Anatomy
{
    public partial class AnatomyCubeSection
    {
        // This is drawn by the story pass using the same body matrix as the
        // selected structures. There is deliberately no UI object or second scene.
        // A selected organ stays in anatomical space. Its microscopic section
        // occupies the existing grip-rotatable detail cube, never the organ wall.
        int tissueTarget;
        string tissueCaption;
        int PrepareTissueDetail()
        {
            tissueTarget=0;
            if (!FullDetailLesson || !StoryZoomed || m_Story.StepCount!=5) return 0;
            int k=Mathf.Clamp(m_Story.StepAt(m_Story.Clock),0,4);
            var ids=m_Story.BeatIds(m_Story.StepBeatIndex(k));
            if(ids.Count==0)return 0;
            string id=m_Story.Current.Id;
            float clock=m_Story.Clock;
            float f=Mathf.InverseLerp(m_Story.StepStart(k),m_Story.StepStart(k+1),clock);
            switch(id)
            {
                case "care-cold": tissueCaption="Nasal passage  /  coronal section";break;
                case "care-rhinitis": tissueCaption=k<2?"Nasal passage  /  coronal section":"Histamine  /  receptor blockade";break;
                case "care-flu": tissueCaption="Ciliated airway  /  viral release";break;
                case "care-pressure": if(k==1||k==4)return 0;tissueCaption="Vessel wall  /  blood flow";break;
                case "care-coronary": tissueCaption=k==2||k==3?"Liver  /  LDL uptake":"Coronary artery  /  plaque";break;
                case "care-diabetes": if(k==0||k==4)return 0;tissueCaption=k==1?"Muscle  /  glucose uptake":"Liver  /  glucose output";break;
                case "care-depression": case "care-anxiety":
                    if(k<2||k>3)return 0;tissueCaption="Serotonin  /  reuptake";break;
                case "hormone-insulin":
                    if(k==0)tissueCaption="Intestinal absorption  /  glucose";
                    else if(k==1||k==4)tissueCaption="Beta cell  /  insulin secretion";
                    else if(k==2)tissueCaption="Liver  /  glycogen chain segment";
                    else tissueCaption="Muscle  /  GLUT4 uptake";
                    break;
                case "hormone-vasopressin":
                    if(k<2||k>3 || (k==2 && f<.28f))return 0;
                    tissueCaption="Collecting duct  /  aquaporin-2";
                    break;
                default:return 0;
            }
            tissueTarget=ids[0];
            if (m_TreatmentView==null) m_TreatmentView=new TreatmentCutaway();
            return m_TreatmentView.Build(id,k,f,clock)+12;
        }

        int DrawTissueDetail(Matrix4x4 body)
        {
            if(!m_Box2Drawn)return 0;
            var rp=new RenderParams(AnatomyCubeIcons.Material)
            {
                shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off,
                receiveShadows=false, layer=gameObject.layer
            };
            var model=Matrix4x4.TRS(m_ZoomTarget,m_ViewerSpin*BodyT.rotation*Quaternion.Euler(0,180,0),
                Vector3.one*(RemoteEdge/118f));
            // Depth-tested inward faces make the section legible against bright skies.
            var back=new RenderParams(m_TreatmentView.Backing)
            {
                shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off,
                receiveShadows=false, layer=gameObject.layer
            };
            Graphics.RenderMesh(back,m_TreatmentView.Shell,0,
                Matrix4x4.TRS(m_ZoomTarget,m_ViewerSpin*BodyT.rotation,Vector3.one*(RemoteEdge*.996f)));
            Graphics.RenderMesh(rp,m_TreatmentView.Mesh,0,model);
            return 1;
        }
    }

    // Only the active tissue patch is generated. Time follows the story clock.
    internal sealed class TreatmentCutaway
    {
        readonly List<Vector3> vertices = new List<Vector3>(24000);
        readonly List<Color32> colours = new List<Color32>(24000);
        readonly List<int> indices = new List<int>(64000);
        static readonly Color wall = new Color(.83f,.32f,.29f), lining = new Color(1f,.65f,.52f),
            bone = new Color(.94f,.87f,.69f), blue = new Color(.31f,.68f,.95f),
            mint = new Color(.13f,.89f,.72f), gold = new Color(1,.72f,.24f),
            purple = new Color(.64f,.52f,.91f), dark = new Color(.39f,.12f,.18f);
        readonly Vector2[] circle = new Vector2[49];
        public readonly Mesh Mesh = new Mesh { name = "Active anatomy tissue" };
        string previous;
        float last=-1;

        public readonly Mesh Shell=Resources.GetBuiltinResource<Mesh>("Cube.fbx");
        public readonly Material Backing=new Material(AnatomyCubeIcons.Material){name="Section contrast"};
        internal TreatmentCutaway()
        {
            for (int i=0; i<circle.Length; ++i)
            {
                float a=i*(2*Mathf.PI/48);
                circle[i]=new Vector2(Mathf.Cos(a),Mathf.Sin(a));
            }
            Mesh.MarkDynamic();
            Backing.SetFloat("_IconCull",(float)UnityEngine.Rendering.CullMode.Front);
            Backing.SetColor("_IconTint",new Color(.018f,.035f,.055f,1));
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
            Mesh.bounds=new Bounds(Vector3.zero,new Vector3(130,130,130));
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

        // Reference backbone edges and all atoms of the small ligands are read
        // once. The clock moves rigid conformers, not fabricated atom vibrations.
        sealed class Structure
        {
            public Vector3[] xyz;
            public byte[] kind;
            public int[] bonds;
        }
        static readonly Structure[] structures=LoadStructures();
        static Structure[] LoadStructures()
        {
            var bytes=Resources.Load<TextAsset>("LessonStructures");
            if(bytes==null)throw new InvalidOperationException("Missing lesson molecular structures");
            var models=new Structure[8];
            using var reader=new System.IO.BinaryReader(new System.IO.MemoryStream(bytes.bytes));
            for(int j=0;j<models.Length;j++)
            {
                int n=reader.ReadInt32(),edges=reader.ReadInt32();
                var m=new Structure{xyz=new Vector3[n],kind=new byte[n],bonds=new int[2*edges]};
                for(int i=0;i<n;i++)
                {
                    m.xyz[i]=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
                    m.kind[i]=reader.ReadByte();
                }
                for(int i=0;i<m.bonds.Length;i++)m.bonds[i]=reader.ReadUInt16();
                models[j]=m;
            }
            return models;
        }
        static readonly Color carbon=new Color(.13f,.19f,.24f), oxygen=new Color(.96f,.12f,.09f),
            nitrogen=new Color(.14f,.38f,.9f), pearl=new Color(.91f,.95f,1f);
        readonly Vector3[] transformed=new Vector3[600];
        void Rod(Vector3 a,Vector3 b,float radius,Color c,int sides=6)
        {
            var v=(b-a).normalized;
            var u=Vector3.Cross(v,Mathf.Abs(v.y)>.9f?Vector3.right:Vector3.up).normalized;
            var w=Vector3.Cross(v,u);
            int k=vertices.Count;
            for(int i=0;i<sides;i++)
            {
                var t=circle[i*48/sides];
                var n=u*t.x+w*t.y;
                float light=.72f+.21f*n.y-.19f*n.z;
                Vertex(a+n*radius,c,light);Vertex(b+n*radius,c,light);
                int p=k+i*2,q=k+((i+1)%sides)*2;
                Quad(p,p+1,q+1,q);
            }
        }
        // Spherical atomic radii only. The connectivity and regular chair
        // conformation distinguish glucose even in a paused, rotated view.
        void Atom(Vector3 p,float r, Color c)
        {
            int k=vertices.Count;
            for(int j=-12;j<=12;j+=6)
            {
                var v=circle[(48+j)%48];
                for(int i=0;i<8;i++)
                {
                    var q=circle[i*6];
                    var n=new Vector3(v.x*q.x,v.y,v.x*q.y);
                    Vertex(p+n*r,c,.73f+.18f*n.y-.24f*n.z-.12f*n.x);
                    if(j==-12) continue;
                    int a=k+i,b=k+(i+1)%8;
                    Quad(a-8,b-8,b,a);
                }
                k+=8;
            }
        }
        void Molecule(int id, Vector3 at, float scale, Quaternion turn)
        {
            var m=structures[id];
            for(int i=0;i<m.xyz.Length;i++)transformed[i]=at+turn*(m.xyz[i]*scale);
            bool protein=id>=3 && id<=6;
            for(int j=0;j<m.bonds.Length;j+=2)
            {
                int i=m.bonds[j],next=m.bonds[j+1];
                var a=transformed[i];var b=transformed[next];
                if(protein)
                {
                    var d=(b-a)*.15f;
                    Color c=id==3?(m.kind[i]==1?gold:mint):
                        Color.Lerp(new Color(.11f,.41f,.56f),mint,.5f+.45f*circle[(i/5)%48].x);
                    Rod(a-d,b+d,scale*1.25f,c,4);
                }
                else Rod(a,b,scale*.13f,pearl,6);
            }
            if(protein)return;
            for(int i=0;i<m.xyz.Length;i++)
            {
                byte k=m.kind[i];
                Atom(transformed[i],scale*(k==1?.31f:.48f), k==0?carbon:k==1?pearl:k==2?oxygen:nitrogen);
            }
        }
        void Water(Vector3 p)
        {
            Atom(p,1.8f,oxygen);
            for(int side=-1;side<=1;side+=2)
            {
                Vector3 h=p+new Vector3(1.9f*side,1.47f,0);
                Rod(p,h,.27f,pearl);Atom(h,.93f,pearl);
            }
        }
        // Folded bilayer in cross-section. Continuous lips leave room for
        // the embedded protein. Hydrocarbon chains face one another.
        void Membrane(float y,float gap,float z,bool curved=false)
        {
            for(int side=-1;side<=1;side+=2)
            for(int i=0;i<12;i++)
            {
                float dx=(52-gap)/12,x=side*(gap+(i+.5f)*dx);
                float mid=y+(curved?.004f*x*x:0);
                for(int leaf=-1;leaf<=1;leaf+=2)
                {
                    var p=new Vector3(x,mid+leaf*7,z);
                    Color hue=leaf>0?lining:wall;
                    Rod(p-Vector3.right*dx*.52f,p+Vector3.right*dx*.52f,1.9f,hue,8);
                    for(int t=-1;t<=1;t+=2)
                    {
                        var a=p+new Vector3(.69f*t,0,0);
                        var b=a+new Vector3(.28f,-leaf*3.2f,0);
                        Rod(a,b,.42f,bone,4);
                        Rod(b,b+new Vector3(-.72f,-leaf*2.9f,.22f),.42f,bone,4);
                    }
                }
            }
        }
        void Transport(bool water,float p,float time)
        {
            float inserted=water?Ease(2.32f,2.77f,p):Ease(.01f,.36f,p);
            Membrane(0,12*inserted,0);
            float y=-30*(1-inserted);
            // The front half of the single transport unit is cut away by
            // depth ordering. Transport is illustrative, not a dynamics run.
            Molecule(water?4:5,new Vector3(0,y,2),water?.49f:.55f,Quaternion.identity);
            for(int j=0;j<3;j++)
            {
                float t=Mathf.Repeat(time*.18f+j/3f,1);
                float v=Mathf.Lerp(43,-43,t);
                float x=(j-1)*Mathf.Abs(v)*.46f;
                if(inserted<.95f){v=21+5*circle[j*13].y+4*Mathf.Sin(time+j);x=(j-1)*22;}
                var at=new Vector3(x,v,-12);
                if(water)Water(at);
                else Molecule(0,at,1.72f,Quaternion.Euler(12,32*Mathf.Sin(time+j),j*27));
            }
        }
        // Biconcave red cells. The axial profile has a central depression
        // on both faces and a rounded edge. Only used for vessel close-ups.
        void BloodCell(Vector3 centre,float scale,float tilt)
        {
            var q=Quaternion.Euler(tilt,22,18);
            for(int i=0;i<=12;i++)
            {
                Vector2 v=circle[i*2];
                float r=v.y,x=r*r,h=v.x*(.10f+.85f*x-.54f*x*x);
                for(int j=0;j<=16;j++)
                {
                    var u=circle[j*3];
                    Vertex(centre+q*(new Vector3(r*u.x,h,r*u.y)*scale),new Color(.85f,.065f,.052f),
                        .62f+.27f*r-.21f*u.y+.09f*v.x);
                    int n=vertices.Count-1;
                    if(i>0&&j>0)Quad(n-18,n-17,n,n-1);
                }
            }
        }
        // Coronal section through paired nasal fossae. A continuous medial
        // septum, floor and folded lateral walls replace the old circular tube.
        void Nose(float rinse,float open,float time)
        {
            for(int side=-1;side<=1;side+=2)
            {
                for(int j=0;j<=96;j++)
                {
                    float t=j*Mathf.PI/48, sn=Mathf.Sin(t), co=Mathf.Cos(t);
                    float y=40*sn;
                    float inner=6+.6f*Mathf.Sin(y*.1f);
                    float outer=35-.20f*(y+4);
                    float concha=18*Bell(y+18,10)+14*Bell(y-6,9)+7*Bell(y-23,6);
                    float a=inner+(outer-inner)*.5f, b=(outer-inner)*.5f;
                    float edge=a+b*co;
                    // Continue the medial wall into the septum on the cut surface.
                    float cutEdge=co<0?Mathf.Lerp(edge,4,Mathf.SmoothStep(0,1,-co*5)):edge;
                    float rib=concha*Mathf.SmoothStep(0,1,Mathf.Max(0,co)*2);
                    float lumen=edge-rib*(.93f-.38f*open);
                    float wallX=Mathf.Lerp(a,lumen,.60f+.34f*open);
                    float mucus=1.5f*(1-rinse)*(.7f+.27f*Mathf.Sin(7*t+time*.36f));
                    float surface=Mathf.Lerp(a,wallX,1-mucus*.09f);
                    float light=.81f+.12f*sn-.1f*co;
                    void Point(float x,float h,float z,Color c,float l) =>
                        Vertex(new Vector3(side*x,h,z),c,l);
                    Point(cutEdge,y,19,wall,.36f);
                    Point(cutEdge,y,-13,wall,light*.68f);
                    Point(wallX,y*(.84f+.12f*open),-13,lining,light);
                    Point(surface,y*(.84f+.12f*open)-mucus*sn,-13,new Color(.96f,.83f,.57f),light);
                    float height=y*(.84f+.12f*open)-mucus*sn;
                    Point(surface,height,-12.98f,wall,light*.24f);
                    Point(surface,height,7,wall,.055f);
                    int n=vertices.Count-6;
                    if(j>0)for(int m=0;m<5;m++)
                        if(m!=3)Quad(n-6+m,n+m,n+m+1,n-5+m);
                }
                // Vascular tissue follows the lateral folds. The channels narrow as swelling subsides.
                Vector3 prev=default;
                for(int j=0;j<=42;j++)
                {
                    float y=-28+57*j/42f;
                    float co=Mathf.Sqrt(1-y*y/1600);
                    float inner=6+.6f*Mathf.Sin(y*.1f),outer=35-.20f*(y+4);
                    float a=(inner+outer)*.5f,edge=a+(outer-inner)*.5f*co;
                    float rib=18*Bell(y+18,10)+14*Bell(y-6,9)+7*Bell(y-23,6);
                    float x=Mathf.Lerp(a,edge-rib*(.93f-.38f*open),.60f+.34f*open);
                    Vector3 v=new Vector3(side*Mathf.Lerp(x,edge,.57f),y*(.92f+.06f*open),-13.2f);
                    if(j>0)Rod(prev,v,.26f+(1-open)*.55f,new Color(.56f,.085f,.13f));
                    prev=v;
                }
                for(int i=0;i<3;i++)
                {
                    float z=Mathf.Repeat(time*(8+10*open)+11*i,33)-20;
                    float x=side*(15+i*1.35f);
                    var start=new Vector3(x,-18+i*6,z);
                    Rod(start,start+new Vector3(-side*1.7f,1.9f+3*open,5+7*open),.49f,blue);
                }
            }
            // Join the cut septal surface under the bridge.
            for(int i=0;i<=24;i++)
            {
                float y=-40+80*i/24f,half=5.9f+.6f*Mathf.Sin(y*.1f);
                Vertex(new Vector3(-half,y,-12.8f),lining,.68f);
                Vertex(new Vector3(0,y,-12.9f),bone,.94f);
                Vertex(new Vector3(half,y,-12.8f),lining,.68f);
                int n=vertices.Count-3;
                if(i>0){Quad(n-3,n-2,n+1,n);Quad(n-2,n-1,n+2,n+1);}
            }
        }
        static float Bell(float d,float w)=>Mathf.Exp(-d*d/(w*w));
        // A longitudinal membrane section with a fusion pore. The inner
        // lumen opens first and the insulin trace exits into extracellular fluid.
        void Secretion(float p,float time)
        {
            float t=Mathf.Repeat(time*(p>=4?.075f:.19f),1);
            float pore=Ease(.26f,.48f,t)*(1-Ease(.7f,.95f,t));
            float y=-29+15*Ease(0,.27f,t);
            Membrane(0,pore*12,0);
            for(int side=-1;side<=1;side+=2)
            {
                Vector3 prev=default;
                for(int j=0;j<=16;j++)
                {
                    float a=Mathf.PI*(j/16f)*(1-.24f*pore);
                    var q=new Vector3(side*15*Mathf.Sin(a),y-15*Mathf.Cos(a),1);
                    if(j!=0)Rod(prev,q,1.42f,purple);
                    prev=q;
                }
            }
            float h=Mathf.Lerp(y,42,Ease(.37f,.94f,t));
            Molecule(3,new Vector3(0,h,-2),.64f,Quaternion.Euler(12,65*t,10));
        }
        void Vessel(float relaxed,bool plaque,float time)
        {
            float lumen=plaque?23:16+11*relaxed;
            for(int i=0;i<=64;i++)
            {
                float a=i*Mathf.PI/32, x=Mathf.Cos(a),y=Mathf.Sin(a);
                float fatty=plaque?Mathf.Pow(.5f+.5f*x,4):0;
                float r=lumen-20*fatty;
                float l=.76f+.17f*y-.12f*x;
                void Ring(float radius,float z,Color c,float intensity)=>
                    Vertex(new Vector3(x*radius,y*radius,z),c,l*intensity);
                Ring(42,19,dark,.61f);Ring(42,-18,wall,.72f);
                Ring(38,-18,lining,.96f);Ring(36,-18,wall,1);
                Ring(lumen+3,-18,wall,.64f);Ring(lumen+2,-18,lining,.98f);
                Ring(lumen,-18,fatty>.08f?gold:lining,.9f);
                Ring(r,-18,fatty>.08f?gold:lining,.84f);Ring(r-1,-18,lining,1);
                Ring(r-1,19,dark,.76f);
                int n=vertices.Count-10;
                if(i>0)for(int j=0;j<9;j++)Quad(n+j-10,n+j,n+j+1,n+j-9);
            }
            for(int i=0;i<5;i++)
            {
                float t=Mathf.Repeat(time*.29f+i*.2f,1);
                float x=plaque?-10:6*circle[i*10].x;
                BloodCell(new Vector3(x,circle[i*10].y*7,25-51*t),5.7f,i*39+time*11);
            }
        }
        // Curved envelopes with individual surface proteins. The same
        // tessellation supports lipoprotein shells and actuator-bound particles.
        void Envelope(Vector3 at,float r,bool flu)
        {
            const int columns=16;
            for(int j=-12;j<=12;j+=3)
            {
                var h=circle[(48+j)%48];
                for(int i=0;i<=columns;i++)
                {
                    var q=circle[(i*3)%48];
                    var n=new Vector3(q.x*h.x,h.y,q.y*h.x);
                    var p=at+r*(1+.055f*circle[(i*9+j+48)%48].x)*n;
                    Vertex(p,flu?new Color(.25f,.46f,.64f):gold,.76f+.19f*n.y-.19f*n.z);
                    int k=vertices.Count-1;
                    if(j>-12 && i>0)Quad(k-columns-2,k-columns-1,k,k-1);
                }
            }
            for(int i=0;i<25;i++)
            {
                var y=1-(i+.5f)*2/25;
                var t=circle[(i*19)%48]*Mathf.Sqrt(1-y*y);
                var n=new Vector3(t.x,y,t.y);
                var tip=at+r*1.29f*n;
                Rod(at+r*.88f*n,tip,r*.058f,flu?lining:bone,4);
                if(flu)Rod(tip,tip+r*n*.15f,r*.108f,(i%4==0)?gold:lining,4);
            }
        }
        void Airway(float time,float inhibited)
        {
            // Adjacent columnar cells share their borders. Cilia arise on
            // the apical side. No external nuclear markers are drawn.
            for(int j=0;j<9;j++)
            {
                float x=(j-4)*11.5f;
                for(int row=0;row<=10;row++)
                {
                    float t=row/10f;
                    for(int i=0;i<=8;i++)
                    {
                        float f=i/8f;
                        float xx=x+11.5f*(f-.5f)+1.55f*Mathf.Sin(t*5);
                        float yy=-41+35*t+Mathf.Sin(xx*.17f)*2;
                        float depth=-4*Mathf.Sin(f*Mathf.PI);
                        Vertex(new Vector3(xx,yy,depth),lining,(.57f+.19f*t-depth*.043f)*(j%2==0?1:.91f));
                        int k=vertices.Count-1;
                        if(i>0&&row>0)Quad(k-10,k-9,k,k-1);
                        if(row==10 && i<8)
                        {
                            float wave=Mathf.Sin(time*4+xx*.11f);
                            var a=new Vector3(xx,yy,0);var b=a+new Vector3(.35f*wave,3,0);
                            Rod(a,b,.32f,bone,4);Rod(b,b+new Vector3(1.7f*wave,3,0),.24f,bone,4);
                        }
                    }
                }
            }
            for(int j=-2;j<=2;j++)
            {
                float t=Mathf.Repeat(time*.118f+(j+2)*.21f,1);
                float release=j==2?1:1-inhibited;
                var centre=new Vector3(j*20,7+34*t*release,1);
                Envelope(centre,5.7f,true);
                if(release<.45f)Rod(new Vector3(j*20,-5,1),centre,.51f,gold);
            }
        }
        void CaptureParticle(int i,float p,float time)
        {
            float t=Mathf.Repeat(time*.14f+.31f*i,1);
            float strength=i==0?1:Ease(2.15f,2.9f,p);
            float x=i*33;
            for(int side=-1;side<=1;side+=2)
            {
                var a=new Vector3(x,-18,0);var b=a+new Vector3(side*5,10,0)*strength;
                var c=b+new Vector3(side*3,8,2)*strength;
                if(strength>.01f){Rod(a,b,1.8f,mint);Rod(b,c,1.25f,mint);}
            }
            float y=Mathf.Lerp(34,-1,Ease(.05f,.61f,t)) - 34*Ease(.67f,.99f,t)*strength;
            Envelope(new Vector3(x+(1-strength)*11*t,y+(1-strength)*18,-6),6.1f,false);
        }

        void Draw(string id,float p,float time)
        {
            float rinse=Ease(1.05f,1.88f,p), drug=Ease(2.15f,2.88f,p), effect=Ease(3.04f,3.8f,p);
            switch(id)
            {
                case "care-cold":
                    Nose(rinse,.54f*drug+.46f*effect,time);break;
                case "care-rhinitis":
                    if(p<2){Nose(rinse,.16f,time);break;}
                    Membrane(-18,0,3,true);
                    for(int j=-1;j<=1;j++)
                    {
                        float x=j*29;
                        for(int s=-1;s<=1;s+=2)
                        {
                            Rod(new Vector3(x+3*s,-23,0),new Vector3(x+s*7,-7,0),2.1f,mint);
                            Rod(new Vector3(x+s*7,-7,0),new Vector3(x+s*4,-3,0),1.8f,mint);
                        }
                        float block=j==1?0:drug;
                        if(block>0)Rod(new Vector3(x-6*block,0,0),new Vector3(x+6*block,0,0),2.7f,purple);
                        Molecule(2,new Vector3(x,4+14*block+18*(.5f+.5f*Mathf.Cos(1.3f*time+j)),0),2,Quaternion.Euler(23,56,time*10));
                    }
                    break;
                case "care-flu":Airway(time,drug);break;
                case "care-pressure":Vessel(.62f*drug+.38f*effect,false,time);break;
                case "care-coronary":
                    if(p<2||p>=4)Vessel(0,true,time);
                    else{Membrane(-19,0,0,true);for(int j=-1;j<=1;j++)CaptureParticle(j,p,time);}
                    break;
                case "care-depression":case "care-anxiety":
                    Membrane(22,15,0);Membrane(-31,0,0,true);
                    Molecule(6,new Vector3(0,20,0),.51f,Quaternion.Euler(0,0,180));
                    if(drug>.01f)Rod(new Vector3(-6*drug,12,-12),new Vector3(6*drug,12,-12),2.3f,purple);
                    for(int i=0;i<3;i++)
                    {
                        float t=Mathf.Repeat(time*.14f+i*.333f,1);
                        Molecule(1,new Vector3((i-1)*25*(1-t*(1-drug)),Mathf.Lerp(-13,35-33*drug,t),-13),1.42f,Quaternion.Euler(14,32*t,i*25));
                    }
                    break;
                case "hormone-vasopressin": Transport(true,p,time); break;
                case "hormone-insulin":
                    if(p>=1&&p<2||p>=4){Secretion(p,time);break;}
                    if(p>=3){Transport(false,p-3,time);break;}
                    if(p>=2)
                    {
                        // Show a resolved five-residue segment of the polymer.
                        // Free glucose is a precursor, not the direct glycosyl donor.
                        float yaw=22*Mathf.Sin(time*.58f);
                        Molecule(7,new Vector3(0,0,0),3.7f,Quaternion.Euler(12,yaw,9));
                        break;
                    }
                    Membrane(-7,0,0);
                    for(int j=-5;j<=5;j++)Rod(new Vector3(j*9,-3,0),new Vector3(j*9,13,1),3.7f,lining,8);
                    for(int j=-1;j<=1;j++)Molecule(0,new Vector3(j*26,35-67*Mathf.Repeat(time*.16f+j*.333f,1),-10),1.85f,Quaternion.Euler(8,24,j*22));
                    break;
                case "care-diabetes":
                    if(p<2){Transport(false,p-1,time);break;}
                    Membrane(0,0,1,true);
                    for(int j=-1;j<=1;j++)
                    {
                        float t=Mathf.Repeat(time*.19f+j/3f,1);
                        float f=j==0?1:1-drug;
                        Molecule(0,new Vector3(29*j,-34+69*t*f,-8),1.9f,Quaternion.Euler(14,13+time*8,j*15));
                    }
                    break;
            }
        }
    }
}
