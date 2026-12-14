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
        readonly Layer[] layers = new Layer[96];
        readonly Material mat;
        readonly Vector3[] pore;
        float magnification=1,open;
        static readonly int Spin=Shader.PropertyToID("_Spin");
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
            pore=new Vector3[reader.ReadInt32()];
            for(int j=0;j<pore.Length;j++) pore[j]=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
            Resources.UnloadAsset(data);
        }
        public void Dispose()
        {
            foreach(var p in parts.Values) Object.Destroy(p.mesh);
            Object.Destroy(mat);
        }
        void Add(string name, float scale, float x=0,float y=0,float z=0,float cut=-1,float aperture=0,float roll=0,float yaw=0,bool slit=false)
        {
            scale*=magnification;x*=magnification;y*=magnification;z*=magnification;
            if(open>0) { cut=Mathf.Max(cut,.53f); aperture=Mathf.Max(aperture,open); }
            if(scale<.00001f || aperture>.8f && cut>.5f)return;
            Part part=parts[name];
            ref Layer l=ref layers[count++];
            l.mesh=part.mesh;
            var q=Quaternion.Euler(0,yaw,roll);
            l.matrix=Matrix4x4.TRS(new Vector3(x,y,z),q,Vector3.one*scale);
            if(l.block==null) l.block=new MaterialPropertyBlock();
            l.block.SetVector(Spin,new Vector4(q.x,q.y,q.z,q.w));
            l.block.SetVector(Frame,new Vector4(x,y,z,scale));
            l.block.SetVector(Section,new Vector4(cut,aperture,slit && open<=0?1:0,0));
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
        // At a scale boundary the incoming field grows through a section of
        // the previous one. Coordinates are relative to the same tracked grip.
        float t;
        bool insulin;
        float E(float a,float b)=>Mathf.SmoothStep(0,1,Mathf.InverseLerp(a,b,t));
        float Travel(float a,float b,float start,float end)=>Mathf.Lerp(a,b,E(start,end));
        bool View(float start,float end,string name,float width=.27f)
        {
            if(t<start-width*.5f || t>=end+width*.5f)return false;
            float enter=E(start-width*.5f,start+width*.5f);
            float exit=E(end-width*.5f,end+width*.5f);
            if(t>=start && t<end)Caption=name;
            open=.78f*exit;
            magnification=(.05f+.95f*enter)*(1+.46f*exit);
            return true;
        }
        public int Prepare(bool isInsulin,float position)
        {
            count=triangles=0;t=position;insulin=isInsulin;Caption="";
            Opening=1;
            if(isInsulin) Insulin(); else Vasopressin();
            if(Caption=="")Caption="Circulation  /  blood vessel";
            return triangles;
        }

        void Blood(float y,float z,float speed=.42f)
        {
            Add("capillary",.96f,0,y,z);
            for(int j=0;j<4;j++)
            {
                float w=t*speed+j*.25f;
                Add("rbc",.153f,Mathf.Repeat(w,1.08f)-.54f,y+.026f*Mathf.Sin(7*w),z,roll:23*Mathf.Sin(9*w),yaw:18);
            }
        }
        void Nucleus(float start)
        {
            Add("nucleus",1,cut:-.025f,aperture:.265f);
            Add("message",E(start+.05f,start+.35f),Travel(.03f,.32f,start+.3f,start+.99f),0,-.021f);
        }
        void Translation(float start)
        {
            // Mammalian 80S and its bound Sec61 have a single shared coordinate frame.
            Add("translation",1.14f,0,-.22f,0);
            Add("bilayer",.78f,0,-.22f);
            float feed=E(start+.19f,start+.94f);
            Add("message",.77f,Travel(-.14f,.14f,start,start+.8f),.15f,-.19f);
            if(insulin) Pro(.0048f*feed,0,-.24f-.115f*feed,-.065f);
            else Add("precursor",.41f*feed,0,-.24f-.10f*feed,-.09f);
        }
        void Pro(float k,float x,float y,float z)
        {
            Add("insulin",k,x,y,z);Add("connecting",k,x,y,z);Add("cleave",k,x,y,z);
        }
        void Golgi(float start)
        {
            float x=Travel(-.24f,.27f,start,start+.75f);
            float y=Travel(.035f,.255f,start+.62f,start+.98f);
            Add("er",1);
            Add("granule",.34f,x,y,-.235f,cut:-.245f,aperture:.4f);
            if(insulin)Pro(.0042f,x,y,-.255f);
            else Add("precursor",.30f,x,y,-.245f);
        }
        void Beta()
        {
            Add("wall",1,cut:.09f,aperture:.285f);
            Add("beta",1);
        }
        void Potassium(float origin,bool closing)
        {
            Add("bilayer",1,0,.033f);
            Add("katp",1.06f,0,-.034f,0,cut:.02f,aperture:.055f);
            float gate=closing?E(origin+.36f,origin+.62f):1-E(origin+.19f,origin+.54f);
            Add("ATP",.46f,.14f,Mathf.Lerp(-.41f,-.16f,gate),-.17f);
            for(int i=0;i<3;i++)
            {
                float y=Mathf.Repeat((t-origin)*1.6f+i*.29f,.84f)-.42f;
                Add("potassium",.041f*(1-gate),0,y,-.065f);
            }
        }
        void Calcium(float origin,float span=1)
        {
            Add("bilayer",1,0,.075f);
            Add("cav",1.02f,0,.078f,cut:.03f,aperture:.065f);
            for(int j=0;j<6;j++)
            {
                float q=E(origin+span*.05f*j,origin+span*(.60f+.05f*j));
                Add("ca",.033f,(j-2.5f)*.037f*Mathf.Abs(2*q-1),.42f-.71f*q,-.067f);
            }
            Add("granule",.38f,.123f,Travel(-.39f,-.177f,origin+span*.49f,origin+span*.99f),-.086f);
        }
        void Exocytosis(float start,float span=1)
        {
            float docking=E(start-.16f*span,start+.31f*span), release=E(start+.29f*span,start+.84f*span);
            float y=-.26f+.08f*docking;
            Add("bilayer",1);
            Add("snare",.30f*(1-release),.105f,-.11f,-.122f,roll:8);
            Add("granule",.52f*(1-.55f*release),0,y+.11f*release,.015f,cut:0,aperture:.28f);
            Blood(.305f,.021f);
            if(insulin)
            {
                Add("ins",.215f,.037f+release*.18f,y+.476f*release,-.053f);
                Add("connecting",.0035f,-.05f-.08f*release,y+.44f*release,-.05f);
            }
            else Add("avp",.012f,.02f+.14f*release,y+.17f+.487f*release,-.05f);
        }
        void Receptor(float start)
        {
            float binding=E(start+.14f,start+.80f);
            Add("bilayer",.85f,0,-.185f);
            Add("ir",.86f,0,.115f,0);
            Add("bound",.86f,0,.115f+.145f*(1-binding),-.11f*(1-binding));
            Add("irK",.32f,-.089f,-.319f,-.051f);
            Add("irK",.32f,.089f,-.319f,-.051f,yaw:180);
        }
        void Glycolysis(float start)
        {
            float q=E(start+.22f,start+.70f);
            Add("gck",.86f,0,.04f,0,cut:-.017f,aperture:.099f);
            Add("glucose",.034f*(1-q),-.32f+.28f*q,.03f,-.11f);
            Add("ATP",.42f*(1-q),.32f-.23f*q,-.076f,-.12f);
            Add("G6P",.73f*q,.23f*q,-.23f*q,-.16f);
        }
        void Kinase(float origin,bool hepatic)
        {
            Add("bilayer",1,0,.325f,.078f);
            Add("pi3k",.57f,-.227f,.115f,.028f);
            float q=E(origin+.08f,origin+.50f);
            Add("phosphate",.043f,Travel(-.171f,.012f,origin,origin+.47f),.143f+.067f*q,-.14f);
            float r=E(origin+.46f,origin+.90f);
            Add("akt",.62f,.178f,-.247f+.30f*r,-.026f);
            if(hepatic)Add("gsk",.53f,-.148f,-.236f,-.08f);
        }
        void Insulin()
        {
            if(View(0,1,"Jejunum  /  villus and capillary"))
            {
                Add("villus",1);
                float p=E(0,.98f)*Mathf.PI;
                Add("rbc",.045f,.092f*Mathf.Cos(p),-.43f+.77f*Mathf.Sin(p),0);
            }
            if(View(1,2,"Enterocyte  /  brush border above"))
            {
                Add("enterocyte",1);Blood(-.374f,0);
                Add("glucose",.014f,0,.43f-.39f*E(1,2),-.077f);
            }
            if(View(2,3,"Brush border  /  SGLT1 and two Na+"))
            {
                float q=E(2.15f,2.88f);
                Add("bilayer",1);Add("sglt",.93f,cut:.045f,aperture:.116f);
                Add("glucose",.033f,0,.367f-.73f*q,-.076f);
                for(int i=-1;i<=1;i+=2)Add("na",.043f,.062f*i,.38f-.75f*q,-.11f);
            }
            if(View(3,4,"Basolateral membrane  /  Na+ K+ ATPase"))
            {
                Add("bilayer",.98f);Add("pump",1,cut:.03f,aperture:.115f,roll:180);
                Add("ATP",.47f,.24f,.224f,-.11f);
                for(int i=-1;i<=1;i++)Add("na",.045f,i*.05f,Travel(.35f,-.36f,3.06f,3.54f),-.096f);
                for(int i=-1;i<=1;i+=2)Add("potassium",.045f,i*.035f,Travel(-.37f,.37f,3.54f,3.98f),-.136f);
            }
            if(View(4,5,"Enterocyte  /  predicted GLUT2"))
            {
                Add("bilayer",.94f,0,.068f);Add("glut2",.75f,0,.069f,cut:.04f,aperture:.077f);
                Blood(-.301f,0);
                Add("glucose",.032f,0,Travel(.41f,-.29f,4.14f,4.87f),-.065f);
            }
            if(View(5,6,"Portal blood  /  toward liver"))
            {
                Blood(0,0,.77f);
                Add("glucose",.022f,Travel(-.39f,.39f,5,6),.04f,-.063f);
            }
            if(View(6,7,"Pancreas  /  islet capillaries"))Add("lobule",1.04f);
            if(View(7,7.53f,"Pancreatic islet  /  beta cell",.18f))Beta();
            if(View(7.53f,8,"Beta cell  /  insulin messenger RNA",.18f))Nucleus(7.23f);
            if(View(8,9,"Ribosome  /  Sec61 and rough ER"))Translation(8);
            if(View(9,10,"Proinsulin  /  three disulfide bridges"))
            {
                float k=.015f;Pro(k,0,0,0);
            }
            if(View(10,11,"Beta cell  /  ER to Golgi"))Golgi(10);
            if(View(11,13,"Secretory granule  /  C-peptide cleavage"))
            {
                float q=E(11.36f,12.42f);
                Add("granule",1,cut:.01f,aperture:.33f);
                Add("insulin",.011f,.10f*q,0,-.07f);
                Add("connecting",.011f,-.19f*q,.035f*q,-.07f);
                Add("cleave",.011f*(1-E(11.24f,11.44f)),0,0,-.07f);
            }
            if(View(13,13.50f,"Beta-cell surface  /  GLUT1",.18f))
            {
                Add("bilayer",1);Add("glut1",.97f,cut:.02f,aperture:.086f);
                Add("glucose",.035f,0,Travel(.38f,-.385f,13,13.5f),-.089f);
            }
            if(View(13.5f,14,"Glucokinase  /  glucose 6-phosphate",.18f))Glycolysis(13.24f);
            if(View(14,15,"Beta cell  /  ATP-sensitive K+ channel"))Potassium(14,true);
            if(View(15,16,"Depolarization  /  calcium entry"))Calcium(15);
            if(View(16,17,"Insulin release  /  islet capillary"))Exocytosis(16);
            if(View(18,19,"Liver lobule  /  portal to central vein"))
            {
                Add("hepatic",1);
                Add("ins",.07f,Travel(.426f,.012f,18,18.96f),.006f,-.04f);
            }
            if(View(19,20,"Sinusoid  /  space of Disse"))
            {
                Blood(.191f,-.025f);
                Add("hepatocyte",.57f,0,-.165f,.04f);
                Add("ins",.135f,Travel(-.34f,.038f,19.02f,19.57f),Travel(.167f,-.045f,19.5f,19.98f),-.069f);
            }
            if(View(20,20.52f,"Hepatocyte  /  sinusoidal microvilli",.18f))
            {
                Add("hepatocyte",.91f,0,-.063f);
                Add("ins",.13f,.01f,Travel(.41f,.275f,20,20.52f),-.08f);
            }
            if(View(20.52f,21,"Hepatocyte  /  insulin receptor",.18f))Receptor(20.20f);
            if(View(21,22,"Insulin receptor  /  kinase domains"))
            {
                Add("bilayer",.91f,0,.319f);
                Add("irK",.65f,-.178f,.01f,.025f);
                Add("irK",.65f,.178f,.01f,.025f,yaw:180);
                Add("ATP",.46f,0,-.148f,-.145f);
                Add("phosphate",.038f,.121f*E(21,21.56f),-.14f+.145f*E(21,21.56f),-.166f);
                Add("pi3k",.38f*E(21.54f,21.94f),-.22f,-.318f);
            }
            if(View(22,23,"Inner leaflet  /  PI3K and Akt"))Kinase(22,true);
            if(View(23,24,"Hepatocyte  /  GSK3 and predicted GYS2"))
            {
                Add("akt",.57f,-.195f,.095f);
                Add("gsk",.62f,.19f,.043f);
                Add("phosphate",.046f,Travel(-.13f,.128f,23,23.49f),.015f,-.126f);
                Add("gys",.53f,0,-.23f);
            }
            if(View(24,25,"Hepatocyte  /  predicted GLUT2 and GCK"))
            {
                Add("bilayer",.88f,0,.183f);Add("glut2",.65f,0,.185f,cut:.01f,aperture:.07f);
                Add("gck",.50f,.04f,-.237f);
                Add("glucose",.029f*(1-E(24.67f,24.80f)),0,Travel(.43f,-.227f,24.09f,24.72f),-.11f);
                Add("G6P",.46f*E(24.62f,24.78f),.16f,-.229f,-.15f);
            }
            if(View(25,26,"Predicted glycogen synthase  /  glucan"))
            {
                Add("gys",.85f,-.056f,.083f,.071f);
                Add("glucan",.90f,Travel(-.12f,.063f,25.15f,25.89f),-.137f,-.16f);
            }
            if(View(28,28.59f,"Vastus lateralis  /  muscle fibre"))
            {
                Add("fiber",.76f,0,-.131f);Blood(.305f,0);Add("ins",.11f,0,Travel(.315f,.132f,28,28.55f),-.059f);
            }
            if(View(28.59f,29,"Muscle membrane  /  insulin receptor"))Receptor(28.18f);
            if(View(29,30,"Muscle  /  PI3K and Akt"))Kinase(29,false);
            if(View(30,32,"Muscle membrane  /  GLUT4 delivery"))
            {
                float q=E(30.17f,31.05f);
                Add("bilayer",.99f,0,.082f);
                Add("granule",.51f*(1-q),.04f,-.246f+.33f*q);
                Add("snare",.31f*(1-E(30.85f,31.16f)),.137f,-.065f,-.142f);
                Add("glut4",.73f,0,-.22f+.302f*q,0,.01f,.064f);
                Add("glucose",.032f,0,Travel(.397f,-.363f,31.12f,31.93f),-.079f);
            }
            if(View(32,33,"Muscle cytosol  /  glucose 6-phosphate"))
            {
                Add("fiber",.87f,0,-.028f,.175f,cut:.05f,aperture:.25f);
                Add("G6P",.87f,0,0,-.115f,yaw:25*E(32,33));
            }
            if(View(33,34,"Pancreatic islet  /  beta cell"))Beta();
            if(View(34,35,"Beta cell  /  potassium efflux"))Potassium(34,false);
            if(View(35,37,"Beta cell  /  stored granules"))Beta();
            Opening=E(0,.18f)-E(16.87f,17.13f)+E(17.87f,18.13f)-E(25.87f,26.13f)+E(27.87f,28.13f);
        }
        // Always return to the same opened cell. The duct lumen is above,
        // peritubular blood below. The same membrane proteins remain in place.
        void Principal()
        {
            float dock=E(22,23.12f)-E(30.07f,30.68f);
            float bind=E(16.05f,17.78f)-E(30.02f,30.43f);
            Add("cell",.81f,0,.045f,.10f);
            Blood(-.369f,.04f);
            Add("v2s",.32f,-.141f,-.175f,-.078f);
            Add("avp",.0054f*.32f,-.141f,-.175f-.164f*(1-bind),-.078f);
            Add("exit",.003f,.142f,-.18f,-.075f);
            for(int j=0;j<2;j++)
            {
                float x=.131f-.223f*j;
                float y=.105f+.18f*dock;
                Add("granule",.256f*(1-dock),x,y-.046f,-.009f,cut:0,aperture:.39f);
                Add("poreA",.249f,x,y,-.066f);
                Add("poreBCD",.249f,x,y,-.066f);
            }
            if(t<26.8f)return;
            for(int j=0;j<8;j++)
            {
                float u=(t-27)*.62f+j*.124f;
                float m=Mathf.Repeat(u,1);
                float y=.467f-.84f*m;
                float dx=.017f*Mathf.Sin(22*u)*Mathf.Min(1,Mathf.Min(Mathf.Abs(y-.282f)*9,Mathf.Abs(y+.18f)*9));
                float s=dock*E(26.87f,27.15f)*(.021f+.004f*Mathf.Cos(21*u));
                Add("water",s,.136f+dx,y,-.102f,roll:u*350);
                if(j%2==0)Add("water",s,-.092f,.11f+.346f*m,-.096f,roll:-u*325);
            }
        }
        void Pore()
        {
            float z=E(24.23f,25.15f);
            float k=.91f+1.01f*z;
            float radius=.082f*z;
            Add("bilayer",.95f+.23f*z,0,0,.047f,cut:.061f,aperture:.095f+.119f*z);
            Add("poreBCD",k,cut:.036f,aperture:radius,slit:true);
            Add("poreA",k,cut:.036f,aperture:radius,slit:true);
            Add("arginine",k);Add("asn",k);
            for(int j=0;j<11;j++)
            {
                float f=Mathf.Repeat((t-24.65f)*.886f+j/11f,1);
                float index=f*(pore.Length-1);
                int i=Mathf.Min((int)index,pore.Length-2);
                Vector3 p=Vector3.Lerp(pore[i],pore[i+1],index-i)*k;
                float turn=Mathf.SmoothStep(-80,85,Mathf.InverseLerp(.36f,.64f,f));
                Add("water",.0098f*k*z,p.x,p.y,p.z,roll:turn,yaw:25*Mathf.Sin(22*f));
            }
        }
        void Vasopressin()
        {
            if(View(.67f,2,"Hypothalamus  /  magnocellular neuron"))
            {
                Add("axon",.94f,.035f,cut:.01f,aperture:.376f);
                Add("nucleus",.28f,-.26f,0,-.046f);
                Add("er",.26f,-.124f,-.056f,-.068f);
            }
            if(View(2,3,"Neuron  /  nucleus and RNA export"))Nucleus(2);
            if(View(3,4,"Rough ER  /  80S ribosome and Sec61"))Translation(3);
            if(View(4,5,"Prohormone  /  predicted fold"))
                Add("precursor",1.01f,yaw:Travel(-29,42,4,5));
            if(View(5,6,"Golgi  /  dense core granules"))Golgi(5);
            if(View(6,7,"Axon  /  granule transport"))
            {
                Add("track",1);
                float x=Travel(-.281f,.275f,6,7);
                Add("motor",.26f,x,-.036f,0,roll:13*Mathf.Sin(39*t));
                Add("granule",.62f,x,.173f,.035f,cut:0,aperture:.49f);
                Add("precursor",.41f,x,.173f,.01f);
            }
            if(View(7,8,"Vasopressin  /  Cys1 to Cys6"))
                Add("avp",.037f,-.072f,.714f,0,yaw:Travel(-32,31,7,8));
            if(View(8,9,"Posterior pituitary  /  nerve ending"))
            {
                Add("axon",1.47f,-.415f,-.025f);
                for(int i=0;i<4;i++)Add("granule",.102f,Travel(-.48f+i*.105f,.147f+i*.042f,8,8.85f),-.021f+.053f*Mathf.Sin(i*2),-.133f);
                Blood(.305f,0);
            }
            if(View(9,9.52f,"Nerve terminal  /  calcium entry",.17f))Calcium(9,.52f);
            if(View(9.52f,10,"Nerve terminal  /  exocytosis",.17f))Exocytosis(9.52f,.48f);
            if(View(12.45f,14,"Renal cortex  /  peritubular vessels"))
            {
                Add("cortex",.93f);
                Add("bed",1);
            }
            if(View(14,15,"Collecting duct  /  lumen and wall"))
            {
                float zoom=E(14.55f,15.14f);
                float scale=.93f+2.6f*zoom;
                Add("duct",scale,0,.30f*zoom*scale,scale*.46f*zoom);
                Add("bed",1,0,zoom);
                for(int j=0;j<7;j++)
                    Add("water",.027f,.081f*Mathf.Sin(j*7),.09f*Mathf.Cos(j*5)+zoom,.46f-.92f*Mathf.Repeat(t+j*.147f,1),roll:j*41);
            }
            if(View(15,17,"Principal cell  /  lumen above, blood below"))Principal();
            if(View(17,19,"Basolateral V2 receptor  /  Gs"))
            {
                float q=E(17,17.71f);
                Add("bilayer",1,0,-.099f,cut:.12f,aperture:.22f);
                Add("v2s",1.12f,.068f,-.09f);
                Add("avp",.0054f*1.12f,.068f,-.09f-.218f*(1-q),-.12f*(1-q));
                Add("gb",1.12f,.068f,-.09f);
                Add("gs",1.12f,.068f+.126f*E(18.65f,19),-.09f);
                float m=E(18,18.42f), n=E(18.36f,18.83f);
                Add("GDP",.316f*(1-m),.062f+.298f*m,.243f,-.151f);
                Add("GTP",.316f*n,.062f+.29f*(1-n),.243f,-.151f);
            }
            if(View(19,20,"Cyclase  /  AC9 structural example"))
            {
                Add("bilayer",1,0,-.163f,cut:.05f,aperture:.185f);
                Add("ac",1.25f,0,-.044f);
                Add("ga",1.25f,Travel(.15f,0,19,19.37f),-.044f);
                float s=E(19.3f,19.68f), r=E(19.62f,19.96f);
                Add("ATP",.392f*(1-r),-.274f+.218f*s,.38f-.162f*s,-.197f);
                Add("camp",.007f*r,-.109f,.26f+.17f*r,-.193f);
            }
            if(View(20,21,"PKA  /  regulatory subunit and cAMP"))
            {
                Add("pkas",1.17f,cut:.016f,aperture:.259f);
                float r=1-E(20.05f,20.72f);
                Add("camp",.009f*1.17f,0,-.34f*r,-.133f*r);
            }
            if(View(21,22,"AQP2  /  Ser256 tail unresolved"))
            {
                Add("poreA",1.21f,0,.043f);
                // The distal tail is absent in the experimental structure.
                // Keep phosphate on the cytoplasmic side, off the resolved core.
                Add("phosphate",.043f,Travel(.19f,.032f,21,21.8f),Travel(-.446f,-.327f,21,21.8f),-.107f);
            }
            if(View(22,24,"Principal cell  /  apical insertion"))Principal();
            if(View(24,27,t<25?"Apical AQP2  /  four subunits":t<26?"AQP2 pore  /  selectivity filter":"AQP2 pore  /  Asn68 and Asn184"))Pore();
            if(View(27,30.74f,t<28?"Principal cell  /  osmotic water entry":t<29?"Basolateral exit  /  AQP4":t<30?"Interstitial fluid to blood":"Principal cell  /  retrieval"))Principal();
            Opening=E(.54f,.8f)-E(9.87f,10.13f)+E(12.32f,12.58f)-E(30.60f,30.86f);
        }
    }
}
