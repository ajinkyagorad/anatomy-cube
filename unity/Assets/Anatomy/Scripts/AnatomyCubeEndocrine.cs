using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace Anatomy
{
    // Geometry is immutable. Scrubbing, pausing and replay only change the transforms
    // and section planes. All positions are in the grip-rotatable viewer's frame.
    sealed class EndocrineDetail
    {
        struct Part { public Mesh mesh; public int tris; }
        readonly Dictionary<string, Part> parts = new Dictionary<string, Part>();
        struct Layer { public Mesh mesh; public MaterialPropertyBlock block; public Matrix4x4 matrix; }
        readonly Layer[] layers = new Layer[32];
        readonly Material mat;
        int count, triangles;
        public float Opening { get; private set; }
        public string Caption { get; private set; }
        static readonly int Frame = Shader.PropertyToID("_Frame"), Section = Shader.PropertyToID("_Section");
        public EndocrineDetail()
        {
            mat=new Material(Resources.Load<Shader>("EndocrineSurface"));
            var data=Resources.Load<TextAsset>("EndocrineDetail");
            using var reader=new BinaryReader(new MemoryStream(data.bytes));
            int total=reader.ReadInt32();
            for(int j=0;j<total;++j)
            {
                string key=reader.ReadString();
                int n=reader.ReadInt32(), ne=reader.ReadInt32();
                var xyz=new Vector3[n]; var rgb=new Color32[n]; var faces=new int[ne];
                for(int i=0;i<n;++i) xyz[i]=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
                for(int i=0;i<n;++i) rgb[i]=new Color32(reader.ReadByte(),reader.ReadByte(),reader.ReadByte(),reader.ReadByte());
                for(int i=0;i<ne;++i) faces[i]=reader.ReadUInt16();
                var mesh=new Mesh { name=key, vertices=xyz, colors32=rgb, triangles=faces };
                mesh.RecalculateNormals();
                mesh.UploadMeshData(true);
                parts.Add(key,new Part{mesh=mesh,tris=ne/3});
            }
            Resources.UnloadAsset(data);
        }
        public void Dispose()
        {
            foreach(var p in parts.Values) Object.Destroy(p.mesh);
            Object.Destroy(mat);
        }
        void Add(string name, float scale, float x=0,float y=0,float z=0,float cut=-1,float aperture=0)
        {
            if(scale<.00001f || aperture>.8f && cut>.5f)return;
            Part part=parts[name];
            ref Layer l=ref layers[count++];
            l.mesh=part.mesh;
            l.matrix=Matrix4x4.TRS(new Vector3(x,y,z),Quaternion.identity,Vector3.one*scale);
            if(l.block==null) l.block=new MaterialPropertyBlock();
            l.block.SetVector(Frame,new Vector4(x,y,z,scale));
            l.block.SetVector(Section,new Vector4(cut,aperture,0,0));
            triangles+=part.tris;
        }
        public int Draw(Matrix4x4 matrix,int layer)
        {
            var rp=new RenderParams(mat) { shadowCastingMode=ShadowCastingMode.Off,receiveShadows=false,layer=layer };
            for(int j=0;j<count;++j)
            {
                ref var l=ref layers[j];
                rp.matProps=l.block;
                Graphics.RenderMesh(rp,l.mesh,0,matrix*l.matrix);
            }
            return count;
        }
        float t;
        float Ease(float a,float b) => Mathf.SmoothStep(0,1,Mathf.InverseLerp(a,b,t));
        // The next scale opens from the previous one, with a moving section through
        // the surrounding tissue. No alpha overlay or luminous background.
        void Field(string name,float enter,float exit,float width,float slice=-1,float radius=0,float y=0)
        {
            if(t<=enter || t>=exit+width)return;
            float a=Ease(enter,enter+width), b=Ease(exit,exit+width);
            float mag=a*(1+1.6f*b);
            Add(name,mag,0,y*mag,0,Mathf.Lerp(slice,.56f,Mathf.Sqrt(b)),Mathf.Lerp(radius,.85f,b*b));
        }
        public int Prepare(bool insulin,float time)
        {
            count=triangles=0;t=time;
            Opening=insulin ? Ease(.89f,1.08f)-Ease(2.53f,2.71f)+Ease(3.32f,3.54f)
                : Ease(.06f,.27f)-Ease(1.77f,1.99f)+Ease(2.50f,2.69f)-Ease(4.36f,4.58f);
            if(insulin) Insulin(); else Vasopressin();
            return triangles;
        }
        void Synthesis(float start,float end,bool insulin)
        {
            if(t<=start || t>=end+.18f)return;
            Field("er",start,end,.18f);
            float p=Ease(start+.06f,end+.05f), s=Ease(start,start+.18f)*(1-Ease(end,end+.18f));
            float x=Mathf.Lerp(-.26f,.26f,p);
            if(insulin)
            {
                float fold=.0074f*s;
                Add("insulin",fold,x,.025f,-.21f);
                Add("cleave",fold,x,.025f,-.21f);
                Add("connecting",fold,x,.025f,-.21f);
            }
            else Add("granule",.19f*s,x,.04f,-.19f);
        }
        void Insulin()
        {
            Caption=t<1.17f?"Pancreas  /  islet":t<1.41f?"Islet  /  beta cell":t<1.72f?"Rough ER  /  proinsulin":
                t<1.93f?"Golgi  /  secretory pathway":t<2.31f?"Granule  /  C-peptide cleavage":
                t<3?"Release  /  portal blood":t<3.69f?"Muscle membrane  /  GLUT4":t<4?"Glucose uptake":"Beta cell  /  reduced secretion";
            Field("lobule",.89f,1.13f,.19f);
            Field("wall",1.08f,1.36f,.20f,.09f,.285f);
            Field("beta",1.08f,1.36f,.20f);
            Synthesis(1.36f,1.84f,true);
            if(t>1.84f && t<2.71f)
            {
                float size=Ease(1.84f,2.02f)*(1-Ease(2.53f,2.71f));
                float split=Ease(2.04f,2.34f), release=Ease(2.3f,2.61f);
                float scale=.012f*size;
                Add("granule",size*(1-release),0,.19f*release,0,.03f,.29f);
                Add("insulin",scale,.10f*split,.43f*release,-.06f);
                Add("connecting",scale,-.25f*split,.38f*release,-.06f);
                Add("cleave",scale*(1-Ease(2.03f,2.10f)),0,0,-.06f);
                Add("lipid",size*Ease(2.18f,2.4f),0,.24f,.08f);
            }
            if(t>3.32f && t<4.09f)
            {
                float size=Ease(3.32f,3.54f)*(1-Ease(3.91f,4.09f));
                float move=Ease(3.44f,3.73f);
                Add("lipid",size);
                Add("granule",.43f*size*(1-move),0,-.26f*(1-move));
                Add("glut",.007f*size,0,-.26f*(1-move));
                Add("glucose",.034f*size,0,.34f-.68f*Ease(3.7f,3.98f),-.025f);
            }
            Field("wall",3.93f,6,.2f,.09f,.285f);
            Field("beta",3.93f,6,.2f);
        }
        void Vasopressin()
        {
            Caption=t<.44f?"Hypothalamus  /  secretory neuron":t<.77f?"Soma  /  rough ER":t<1?"Golgi  /  granules":
                t<1.52f?"Axon  /  transport":t<2?"Posterior pituitary  /  release":
                t<2.75f?"Kidney cortex  /  tubules":t<2.94f?"Collecting duct  /  lumen":
                t<3.36f?"Blood side  /  AVP and V2":t<3.64f?"Principal cell  /  cAMP and PKA":
                t<4?"Urine side  /  AQP2":"Water  /  AQP2 to AQP4";
            Field("axon",.06f,.34f,.23f);
            Synthesis(.34f,.9f,false);
            Field("axon",.90f,1.77f,.22f,-.01f,.43f);
            if(t>.92f && t<1.98f)
            {
                float s=Ease(.92f,1.13f)*(1-Ease(1.77f,1.98f));
                for(int i=0;i<3;i++)
                {
                    float d=i*.042f;
                    float x=Mathf.Lerp(-.33f,.34f,Ease(1+d,1.58f+d));
                    float release=Ease(1.57f+d,1.87f+d);
                    float y=.03f*Mathf.Sin(9*x)-.32f*release;
                    float z=.05f*Mathf.Cos(7*x)-.049f;
                    Add("granule",.071f*s*(1-release),x,y,z);
                }
                float outflow=Ease(1.58f,1.87f);
                Add("avp",.006f*s*outflow,.34f,-.30f*outflow,-.15f);
            }
            Field("cortex",2.50f,2.70f,.18f);
            Field("duct",2.70f,2.88f,.18f,-1,0,.07f);
            if(t>2.88f && t<4.58f)
            {
                float size=Ease(2.88f,3.07f)*(1-Ease(4.36f,4.58f));
                // Keep both membrane faces in frame. The V2 binding pocket faces
                // blood below and the mobile AQP2 population docks above.
                float up=Ease(3.27f,3.8f), mag=.96f*size;
                float basal=-.29f*mag+.024f*size*(1-2*up), apical=basal+.58f*mag;
                Add("cell",mag,0,(basal+apical)*.5f,.14f);
                Add("v2",.0049f*mag,-.18f,basal,-.077f);
                Add("avp",.0049f*mag,-.18f,basal-.125f*(1-Ease(3.01f,3.29f)),-.077f);
                Add("exit",.0036f*mag,.16f,basal,-.07f);
                float bind=Ease(3.22f,3.46f);
                float pka=.0063f*mag*Ease(3.16f,3.34f)*(1-Ease(3.57f,3.79f));
                Add("pka",pka,-.14f,.02f,-.12f);
                Add("camp",pka,-.14f,.02f-.16f*(1-bind),-.12f);
                float insert=Ease(3.52f,3.91f), y=apical-.17f*mag*(1-insert);
                Add("granule",.38f*mag*(1-insert),.16f,y,-.02f);
                Add("aqp",.0037f*mag,.16f,y,-.07f);
                if(t>3.9f)
                {
                    for(int i=0;i<4;i++)
                    {
                        float a=3.9f+.054f*i;
                        float q=Ease(a,a+.43f);
                        Add("water",.022f*size*Ease(a,a+.06f)*(1-Ease(a+.39f,a+.46f)),.16f,
                            Mathf.Lerp(apical+.15f,basal-.15f,q),-.07f);
                    }
                }
            }
        }
    }
}
