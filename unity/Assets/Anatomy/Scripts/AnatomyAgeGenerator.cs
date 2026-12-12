using System;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;

namespace Anatomy
{
    /// <summary>Learned continuous-age stationary velocity field. One shared deformation
    /// keeps the eight canonical tissue surfaces together; no per-age meshes are stored.</summary>
    public sealed class AnatomyAgeGenerator : IDisposable
    {
        public int Size {get;private set;}
        public int Steps {get;private set;}
        public Vector3 CanonicalCenter {get;private set;}
        public Vector3 CanonicalExtent {get;private set;}
        public Vector3 Center {get;private set;}
        public Vector3 Extent {get;private set;}
        Vector3[] coefficients;
        float[] affine;
        readonly float[] weights=new float[9];
        readonly Vector4[] gpuWeights=new Vector4[9];
        ComputeShader shader;
        ComputeBuffer buffer;
        RenderTexture a,b;
        int initKernel,squareKernel;
        public RenderTexture Flow {get;private set;}
        public float Week {get;private set;}=float.NaN;
        public int DispatchCount {get;private set;}
        public bool ManualSampling {get;private set;}
        public static AnatomyAgeGenerator Parse(byte[] bytes)
        {
            using var r=new BinaryReader(new MemoryStream(bytes,false));
            if(r.ReadUInt32()!=0x31475841)throw new InvalidDataException("Generator format");
            int n=r.ReadInt32(),knots=r.ReadInt32(),steps=r.ReadInt32();
            if(n<16||n>64||knots!=9||steps<5||steps>9||r.ReadInt32()!=29)
                throw new InvalidDataException("Generator dimensions");
            long expected=20+24+54*4+9L*n*n*n*6;
            if(bytes.Length!=expected)throw new InvalidDataException("Generator byte count");
            var g=new AnatomyAgeGenerator{Size=n,Steps=steps};
            g.CanonicalCenter=ReadVector(r);g.CanonicalExtent=ReadVector(r);
            if(g.CanonicalExtent.x<=0||g.CanonicalExtent.y<=0||g.CanonicalExtent.z<=0)
                throw new InvalidDataException("Generator extent");
            g.affine=new float[54];
            for(int i=0;i<54;i++){g.affine[i]=r.ReadSingle();if(!float.IsFinite(g.affine[i]))throw new InvalidDataException("Affine coefficient");}
            g.coefficients=new Vector3[9*n*n*n];
            for(int i=0;i<g.coefficients.Length;i++)
            {
                var v=new Vector3(Mathf.HalfToFloat(r.ReadUInt16()),Mathf.HalfToFloat(r.ReadUInt16()),Mathf.HalfToFloat(r.ReadUInt16()));
                if(!float.IsFinite(v.sqrMagnitude)||v.sqrMagnitude>100)throw new InvalidDataException("Velocity coefficient");
                g.coefficients[i]=v;
            }
            return g;
        }
        static Vector3 ReadVector(BinaryReader r)
        {
            var v=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
            if(!float.IsFinite(v.sqrMagnitude))throw new InvalidDataException("Generator coordinates");return v;
        }
        public static float ClampWeek(float week)
        {
            if(!float.IsFinite(week))throw new ArgumentOutOfRangeException(nameof(week));
            return Mathf.Clamp(week,21,37);
        }
        public static void Basis(float week,float[] result)
        {
            Array.Clear(result,0,result.Length);
            float p=(ClampWeek(week)-21)*.5f;int i=Mathf.Min((int)p,7);float u=p-i,u2=u*u,u3=u2*u;
            result[Mathf.Clamp(i-1,0,8)]+=-.5f*u+u2-.5f*u3;
            result[i]+=1-2.5f*u2+1.5f*u3;
            result[i+1]+=.5f*u+2*u2-1.5f*u3;
            result[Mathf.Clamp(i+2,0,8)]+=-.5f*u2+.5f*u3;
            result[4]-=1;
        }
        public void Parameters(float week,out Vector3 center,out Vector3 extent)
        {
            var w=new float[9];Basis(week,w);Parameters(w,out center,out extent);
        }
        void Parameters(float[] w,out Vector3 center,out Vector3 extent)
        {
            center=CanonicalCenter;var log=Vector3.zero;
            for(int i=0;i<9;i++)
            {
                center+=new Vector3(affine[i*6],affine[i*6+1],affine[i*6+2])*w[i];
                log+=new Vector3(affine[i*6+3],affine[i*6+4],affine[i*6+5])*w[i];
            }
            extent=Vector3.Scale(CanonicalExtent,new Vector3(Mathf.Exp(log.x),Mathf.Exp(log.y),Mathf.Exp(log.z)));
        }
        public void InitializeGpu()
        {
            if(!SystemInfo.supportsComputeShaders)throw new NotSupportedException("This anatomy generator requires compute shaders.");
            ManualSampling=!SystemInfo.IsFormatSupported(UnityEngine.Experimental.Rendering.GraphicsFormat.R32G32B32A32_SFloat,
                UnityEngine.Experimental.Rendering.FormatUsage.Linear);
#if UNITY_EDITOR
            ManualSampling|=Environment.GetEnvironmentVariable("ANATOMY_GENERATOR_MANUAL_SAMPLING")=="1";
#endif
            var source=Resources.Load<ComputeShader>("AnatomyAgeGenerator");
            if(source==null)throw new FileNotFoundException("Generator compute shader");
            shader=UnityEngine.Object.Instantiate(source);initKernel=shader.FindKernel("Initialize");squareKernel=shader.FindKernel("Square");
            var upload=new Vector4[coefficients.Length];for(int i=0;i<upload.Length;i++)upload[i]=coefficients[i];
            buffer=new ComputeBuffer(upload.Length,16);buffer.SetData(upload);
            a=Texture("Age flow A");b=Texture("Age flow B");
            shader.SetInt("_Size",Size);shader.SetInt("_ManualSampling",ManualSampling?1:0);shader.SetFloat("_InitialScale",1f/(1<<Steps));
            shader.SetBuffer(initKernel,"_Coefficients",buffer);
        }
        RenderTexture Texture(string name)
        {
            var t=new RenderTexture(Size,Size,0){name=name,dimension=TextureDimension.Tex3D,volumeDepth=Size,
                graphicsFormat=UnityEngine.Experimental.Rendering.GraphicsFormat.R32G32B32A32_SFloat,
                enableRandomWrite=true,useMipMap=false,filterMode=ManualSampling?FilterMode.Point:FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};
            if(!t.Create()){UnityEngine.Object.Destroy(t);throw new NotSupportedException("Could not allocate anatomy flow texture");}return t;
        }
        public void EvaluateGpu(float week)
        {
            week=ClampWeek(week);if(week==Week)return;
            Basis(week,weights);for(int i=0;i<9;i++)gpuWeights[i]=new Vector4(weights[i],0,0,0);
            Parameters(weights,out var c,out var e);Center=c;Extent=e;
            shader.SetVectorArray("_Weights",gpuWeights);shader.SetTexture(initKernel,"_Output",a);
            int groups=(Size+3)/4;shader.Dispatch(initKernel,groups,groups,groups);DispatchCount++;
            var read=a;var write=b;
            for(int i=0;i<Steps;i++)
            {
                shader.SetTexture(squareKernel,"_Input",read);shader.SetTexture(squareKernel,"_Output",write);
                shader.Dispatch(squareKernel,groups,groups,groups);DispatchCount++;
                var swap=read;read=write;write=swap;
            }
            Flow=read;Week=week;
        }
        public void Bind(Material material,bool enabled,float bakedExplosion=0)
        {
            if(enabled)
            {
                material.EnableKeyword("ANATOMY_DEVELOPMENT");
                material.SetTexture("_DevelopmentFlow",Flow);
                material.SetVector("_DevelopmentCanonicalCenter",CanonicalCenter);
                material.SetVector("_DevelopmentCanonicalExtent",CanonicalExtent);
                material.SetVector("_DevelopmentCenter",Center);material.SetVector("_DevelopmentExtent",Extent);
                material.SetFloat("_DevelopmentGridSize",Size);material.SetFloat("_DevelopmentManualSampling",ManualSampling?1:0);material.SetFloat("_DevelopmentBakedBurst",bakedExplosion);
            }
            else material.DisableKeyword("ANATOMY_DEVELOPMENT");
        }
        public Vector3[] EvaluateCpu(float week)
        {
            var w=new float[9];Basis(week,w);int count=Size*Size*Size;
            var flow=new Vector3[count];var next=new Vector3[count];float scale=1f/(1<<Steps);
            for(int k=0;k<9;k++)
            {
                float factor=w[k]*scale;if(factor==0)continue;
                for(int i=0;i<count;i++)flow[i]+=coefficients[k*count+i]*factor;
            }
            float grid=2f/(Size-1);
            for(int step=0;step<Steps;step++)
            {
                for(int z=0;z<Size;z++)for(int y=0;y<Size;y++)for(int x=0;x<Size;x++)
                {
                    int i=x+Size*(y+Size*z);
                    next[i]=flow[i]+Sample(flow,new Vector3(x*grid-1,y*grid-1,z*grid-1)+flow[i],Size);
                }
                var swap=flow;flow=next;next=swap;
            }
            return flow;
        }
        public static Vector3 Sample(Vector3[] values,Vector3 q,int n)
        {
            float k=(n-1)*.5f;float px=Mathf.Clamp((q.x+1)*k,0,n-1),py=Mathf.Clamp((q.y+1)*k,0,n-1),pz=Mathf.Clamp((q.z+1)*k,0,n-1);
            int x=(int)px,y=(int)py,z=(int)pz,xx=Mathf.Min(x+1,n-1),yy=Mathf.Min(y+1,n-1),zz=Mathf.Min(z+1,n-1);
            float fx=px-x,fy=py-y,fz=pz-z;
            Vector3 low=Vector3.LerpUnclamped(Vector3.LerpUnclamped(values[x+n*(y+n*z)],values[xx+n*(y+n*z)],fx),
                Vector3.LerpUnclamped(values[x+n*(yy+n*z)],values[xx+n*(yy+n*z)],fx),fy);
            Vector3 high=Vector3.LerpUnclamped(Vector3.LerpUnclamped(values[x+n*(y+n*zz)],values[xx+n*(y+n*zz)],fx),
                Vector3.LerpUnclamped(values[x+n*(yy+n*zz)],values[xx+n*(yy+n*zz)],fx),fy);
            return Vector3.LerpUnclamped(low,high,fz);
        }
        public Vector3 Deform(Vector3 position,Vector3[] flow,Vector3 center,Vector3 extent)
        {
            var voxel=new Vector3(-position.x,position.z,position.y)*2000;
            var q=voxel-CanonicalCenter;q=new Vector3(q.x/CanonicalExtent.x,q.y/CanonicalExtent.y,q.z/CanonicalExtent.z);
            voxel=Vector3.Scale(q+Sample(flow,q,Size),extent)+center;
            return new Vector3(-voxel.x,voxel.z,voxel.y)*.0005f;
        }
        public Vector3 Normal(Vector3 p,Vector3 normal,Vector3[] flow,Vector3 center,Vector3 extent)
        {
            var tangent=Vector3.Cross(normal,Mathf.Abs(normal.y)<.9f?Vector3.up:Vector3.right).normalized;
            var bitangent=Vector3.Cross(normal,tangent);
            const float h=.00005f;
            var origin=Deform(p,flow,center,extent);
            var a=Deform(p+tangent*h,flow,center,extent)-origin;
            var b=Deform(p+bitangent*h,flow,center,extent)-origin;
            return Vector3.Cross(a/h,b/h).normalized;
        }
        public void Dispose()
        {
            buffer?.Dispose();buffer=null;
            if(a!=null){a.Release();UnityEngine.Object.Destroy(a);}if(b!=null){b.Release();UnityEngine.Object.Destroy(b);}
            if(shader!=null)UnityEngine.Object.Destroy(shader);a=null;b=null;shader=null;Flow=null;
        }
    }
}
