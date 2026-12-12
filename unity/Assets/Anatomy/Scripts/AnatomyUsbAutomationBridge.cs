#if ANATOMY_USB_AUTOMATION
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.XR;
namespace Anatomy
{
    [Serializable] internal sealed class UsbRequest
    {
        public string id,command,topic,part,control_id,page,capture_mode;
        public float value,distance;public int motion,width,height;public bool hasValue,hasEnabled,enabled,hasRenderScale,hasMsaa;public float render_scale;public int msaa;
    }
    [Serializable] internal sealed class UsbResponse
    {
        public string id,phase,error,snapshot_error;public bool ok,physical_controller_validation,action_attempted,action_issued,do_not_retry_mutation;
        public UsbSnapshot state;public UsbCapture capture;public UsbRayProof ray;
    }
    [Serializable] internal sealed class UsbCapture
    {
        public string kind,sha256,png_base64;public int width,height,bytes,frame;
        public bool xr_performance_certification;
    }
    [Serializable] internal sealed class UsbRayProof
    {
        public bool resolved,synthetic_pointer_probe,physical_controller_validation;
        public string target;public int triangle;public Vector3 origin,direction;
    }
    [Serializable] internal sealed class UsbControl
    {
        public string id,label,kind;public bool active,available,requires_loaded,on;
        public Vector3 center,size;public bool supports_value;
    }
    [Serializable] internal sealed class UsbRender
    {
        public string path,kind,shader;public bool active,enabled,visible,bounds_finite,shader_supported;
        public int triangles,queue,vertices;public long indices;public Vector3 center,size;
        public List<UsbMaterial> materials=new List<UsbMaterial>();
    }
    [Serializable] internal sealed class UsbMaterial
    {
        public string name,shader;public int queue,passes;
        public bool has_alpha,has_zwrite,has_cull,reference_keyword_valid,reference_keyword_enabled;
        public bool has_solid,has_context,has_isolate,has_srcblend,has_dstblend,has_softedges;
        public float alpha,zwrite,cull,solid,context,isolate,srcblend,dstblend,softedges;public List<string> keywords=new List<string>();
    }
    [Serializable] internal sealed class UsbXrRenderTarget
    {
        public int pass,width,height,msaa_samples,volume_depth,parameters;
        public string dimension,graphics_format;public bool dynamic_scale;
    }
    [Serializable] internal sealed class UsbSnapshot
    {
        public string topic,requested_topic,region,navigation_status,navigation_error,head_reason,graphics_api;
        public bool navigation_busy,region_loading,geometry_ready,adult_pending,anchored,debug_placement,body_active,body_active_self,app_focused,input_focused,paused,capture_busy,xr_running;
        public int frame,systems,reported_triangles,active_triangles,visible_triangles,renderers,motion,perf_samples;
        public float opacity,body_height,motion_degrees,mean_frame_ms,worst_frame_ms,app_loop_fps;
        public bool movement_active,movement_paused,gpu_time_available,refresh_rate_available,perf_settling;
        public float xr_app_gpu_ms,display_refresh_hz;public Vector3 body_position,body_scale;
        public UsbOpaqueProbeSnapshot opaque_no_discard;
        public bool shader_reference_saved,shader_reference_enabled;
        public int shader_reference_materials,quality_level,quality_msaa,screen_width,screen_height;
        public bool raster_probe_saved;public float urp_render_scale,raster_probe_original_scale;public int urp_msaa_samples,raster_probe_original_msaa;
        public string render_pipeline,xr_render_descriptor_error;
        public List<UsbXrRenderTarget> xr_render_targets=new List<UsbXrRenderTarget>();
        public List<UsbControl> controls=new List<UsbControl>();public List<UsbRender> hierarchy=new List<UsbRender>();
    }
    /// <summary>Private loopback USB QA only. Entire type is absent without the explicit build symbol.</summary>
    [DefaultExecutionOrder(10000)]
    internal sealed class AnatomyUsbAutomationBridge : MonoBehaviour
    {
        internal const int Port=38367,SessionSeconds=900,MaxRequestBytes=8192;
        const int MaxRequests=256;
        sealed class Job
        {
            internal UsbRequest request;internal readonly ManualResetEventSlim done=new ManualResetEventSlim(false);
            internal int phase;internal string response; //0queued,1started,2finished,3cancelled before execution
        }
        readonly ConcurrentQueue<Job> jobs=new ConcurrentQueue<Job>();
        readonly HashSet<string> requestIds=new HashSet<string>();
        readonly float[] frameTimes=new float[180];readonly List<XRDisplaySubsystem> displays=new List<XRDisplaySubsystem>();
        byte[] token;TcpListener listener;Thread network;volatile bool stopping;bool paused,capturing,previousBackground;
        long deadlineTicks;int frameCount,frameCursor,ignorePerfUntil;float lastPhaseTime;string lastPhase;
        AnatomyViewer viewer;AnatomyWristMenu menu;readonly UsbControlRegistry controls=new UsbControlRegistry();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            string supplied=null;bool enabled=false;
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using var player=new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity=player.GetStatic<AndroidJavaObject>("currentActivity");using var intent=activity.Call<AndroidJavaObject>("getIntent");
                enabled=intent.Call<bool>("getBooleanExtra","anatomy_usb_automation",false);
                supplied=intent.Call<string>("getStringExtra","anatomy_usb_token");
                intent.Call("removeExtra","anatomy_usb_token");
                intent.Call("removeExtra","anatomy_usb_automation");
            }
            catch(Exception exception)
            {
                Debug.LogWarning("[AnatomyUsb] bootstrap failed category="+exception.GetType().Name);
                return;
            }
#elif UNITY_EDITOR
            supplied=Environment.GetEnvironmentVariable("ANATOMY_USB_EDITOR_TOKEN");enabled=!string.IsNullOrEmpty(supplied);
#endif
            if(!enabled||!ValidToken(supplied))return;
            var go=new GameObject("Private USB automation session");DontDestroyOnLoad(go);
            go.AddComponent<AnatomyUsbAutomationBridge>().StartSession(supplied);
        }
        internal static bool ValidToken(string value)
        {
            if(value==null||value.Length!=64)return false;
            foreach(char c in value)if(!((c>='0'&&c<='9')||(c>='a'&&c<='f')))return false;return true;
        }
        void StartSession(string supplied)
        {
            UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering+=OpaqueCameraGuard;
            Application.onBeforeRender+=OpaqueBeforeRenderGuard;
            Camera.onPreCull+=OpaqueBuiltinGuard;
            token=Encoding.ASCII.GetBytes(supplied);deadlineTicks=DateTime.UtcNow.AddSeconds(SessionSeconds).Ticks;
            previousBackground=Application.runInBackground;Application.runInBackground=true;
            listener=new TcpListener(IPAddress.Loopback,Port);
            try{listener.Start(1);}catch{Array.Clear(token,0,token.Length);token=null;Destroy(gameObject);return;}
            network=new Thread(NetworkLoop){IsBackground=true,Name="Anatomy USB loopback"};network.Start();
            Debug.Log("[AnatomyUsb] session enabled on loopback; private programmatic QA, no controller certification.");
        }
        void NetworkLoop()
        {
            try
            {
                while(!stopping&&DateTime.UtcNow.Ticks<deadlineTicks)
                {
                    if(!listener.Pending()){Thread.Sleep(50);continue;}
                    try{using var client=listener.AcceptTcpClient();ServeClient(client);}
                    catch(IOException){}catch(SocketException){}catch(ObjectDisposedException){if(stopping)break;}
                }
            }
            catch { /* Explicit closure or unsupported platform ends this private session. */ }
            finally{UnsubscribeOpaqueGuard();stopping=true;try{listener?.Stop();}catch{}}
        }
        void ServeClient(TcpClient client)
        {
            client.ReceiveTimeout=5000;client.SendTimeout=10000;
            if(!(client.Client.RemoteEndPoint is IPEndPoint peer)||!IPAddress.IsLoopback(peer.Address))return;
            using var stream=client.GetStream();using var reader=new StreamReader(stream,new UTF8Encoding(false,true),false,1024,true);
            using var writer=new StreamWriter(stream,new UTF8Encoding(false),4096,true){AutoFlush=true};UsbRequest request;
            try
            {
                var line=new StringBuilder();int c;
                while((c=reader.Read())>=0&&c!='\n'){if(line.Length>=MaxRequestBytes)throw new FormatException();if(c!='\r')line.Append((char)c);}
                string raw=line.ToString();if(Encoding.UTF8.GetByteCount(raw)>MaxRequestBytes)throw new FormatException();request=Parse(raw);
            }
            catch {writer.WriteLine("{\"ok\":false,\"phase\":\"rejected\",\"error\":\"invalid_or_unauthorized_request\"}");return;}
            if(requestIds.Count>=MaxRequests||!requestIds.Add(request.id)){writer.WriteLine("{\"ok\":false,\"phase\":\"rejected\",\"error\":\"request_limit_or_duplicate_id\"}");return;}
            var job=new Job{request=request};jobs.Enqueue(job);
            if(!job.done.Wait(25000))
            {
                bool cancelled=Interlocked.CompareExchange(ref job.phase,3,0)==0;
                writer.WriteLine("{\"ok\":false,\"phase\":\""+(cancelled?"cancelled_before_main_thread":"outcome_unknown")+"\",\"error\":\"main_thread_timeout_do_not_retry_mutation\"}");
            }
            else writer.WriteLine(job.response);
        }
        UsbRequest Parse(string raw)
        {
            using var source=new StringReader(raw);using var reader=new JsonTextReader(source){MaxDepth=4,DateParseHandling=DateParseHandling.None};
            var obj=JObject.Load(reader,new JsonLoadSettings{DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error});
            if(reader.Read())throw new FormatException();
            var allowed=new HashSet<string>{"id","token","command","topic","part","control_id","page","capture_mode","value","distance","motion","width","height","enabled","render_scale","msaa"};
            foreach(var p in obj.Properties())if(!allowed.Contains(p.Name))throw new FormatException();
            string provided=(string)obj["token"];if(!ValidToken(provided)||token==null)throw new FormatException();
            int difference=0;for(int i=0;i<64;i++)difference|=provided[i]^token[i];if(difference!=0)throw new FormatException();
            string id=(string)obj["id"],command=(string)obj["command"];
            if(string.IsNullOrEmpty(id)||id.Length>48)throw new FormatException();
            foreach(char c in id)if(!(char.IsLetterOrDigit(c)||c=='-'||c=='_'))throw new FormatException();
            if(command==null||!(new HashSet<string>{"state","perf","show_menu","control","topic","select_part","motion","motion_angle","motion_play","opacity","preview_pose","capture","shader_reference","raster_probe","opaque_no_discard","stop"}).Contains(command))throw new FormatException();
            var request=new UsbRequest{id=id,command=command,topic=Text(obj,"topic"),part=Text(obj,"part"),control_id=Text(obj,"control_id"),page=Text(obj,"page"),capture_mode=Text(obj,"capture_mode"),motion=Number(obj,"motion",-1),width=Number(obj,"width",1024),height=Number(obj,"height",1024),distance=Scalar(obj,"distance",.8f),hasValue=obj["value"]!=null,value=Scalar(obj,"value",0),hasEnabled=obj["enabled"]!=null,enabled=Boolean(obj,"enabled",false),hasRenderScale=obj["render_scale"]!=null,hasMsaa=obj["msaa"]!=null,render_scale=Scalar(obj,"render_scale",1),msaa=Number(obj,"msaa",4)};
            return request;
        }
        static bool Boolean(JObject obj,string key,bool fallback)
        {var t=obj[key];if(t==null)return fallback;if(t.Type!=JTokenType.Boolean)throw new FormatException();return (bool)t;}
        static string Text(JObject obj,string key){var t=obj[key];if(t==null)return null;if(t.Type!=JTokenType.String)throw new FormatException();var value=(string)t;if(value.Length>96||value.IndexOf('\n')>=0||value.IndexOf('\r')>=0)throw new FormatException();return value;}
        static int Number(JObject obj,string key,int fallback){var t=obj[key];if(t==null)return fallback;if(t.Type!=JTokenType.Integer)throw new FormatException();long n=(long)t;if(n< -10000||n>10000)throw new FormatException();return (int)n;}
        static float Scalar(JObject obj,string key,float fallback){var t=obj[key];if(t==null)return fallback;if(t.Type!=JTokenType.Integer&&t.Type!=JTokenType.Float)throw new FormatException();float n=(float)t;if(!float.IsFinite(n))throw new FormatException();return n;}
        void OnApplicationPause(bool value){paused=value;}
        void Update()
        {
            if(stopping||DateTime.UtcNow.Ticks>=deadlineTicks){StopSession();return;}
            if(viewer==null){viewer=FindFirstObjectByType<AnatomyViewer>();if(viewer!=null)menu=viewer.GetComponent<AnatomyWristMenu>();}
            if(viewer!=null&&viewer.UsbMaintainShaderReference())ResetPerf();
            if(viewer!=null&&viewer.UsbMaintainRasterProbe())ResetPerf();
            float dt=Time.unscaledDeltaTime;if(!capturing&&Time.frameCount>=ignorePerfUntil&&dt>0&&dt<2){frameTimes[frameCursor]=dt;frameCursor=(frameCursor+1)%frameTimes.Length;frameCount=Mathf.Min(frameCount+1,frameTimes.Length);}
            if(jobs.TryDequeue(out var job)&&Interlocked.CompareExchange(ref job.phase,1,0)==0)
            {
                Debug.Log("[AnatomyUsb] request id="+job.request.id+" command="+job.request.command+" phase=main_thread");
                if(job.request.command=="capture")
                {
                    if(capturing)CompleteWithSnapshot(job,new UsbResponse{id=job.request.id,phase="failed",error="capture_busy"});
                    else StartCoroutine(Capture(job));
                }
                else Execute(job);
            }
            if(viewer!=null&&Time.unscaledTime>=lastPhaseTime)
            {
                lastPhaseTime=Time.unscaledTime+.5f;
                string phase=viewer.LearningMode+"|"+viewer.RegionKey+"|"+viewer.NavigationBusy+"|"+viewer.NavigationError+"|"+viewer.MovementActive;
                if(phase!=lastPhase){lastPhase=phase;ResetPerf();Debug.Log("[AnatomyUsb] observed topic="+viewer.LearningMode+" region="+viewer.RegionKey+" busy="+viewer.NavigationBusy+" movement="+viewer.MovementActive+" triangles="+viewer.VisibleTriangleCount+" error="+viewer.NavigationError);}
            }
        }
        void Execute(Job job)
        {
            var response=new UsbResponse{id=job.request.id,phase="observed",ok=false};
            bool mutation=job.request.command!="state"&&job.request.command!="perf";
            try
            {
                if(viewer==null||menu==null)throw new InvalidOperationException("viewer_not_ready");
                var request=job.request;
                if(capturing&&request.command!="state"&&request.command!="perf"&&request.command!="stop")throw new InvalidOperationException("capture_busy");
                if(mutation&&request.command!="opaque_no_discard")viewer.UsbRestoreOpaqueNoDiscard();
                if(mutation){response.action_attempted=true;response.do_not_retry_mutation=true;}
                switch(request.command)
                {
                    case "state":case "perf":break;
                    case "show_menu":menu.UsbShowMenu(request.page??"main");break;
                    case "preview_pose":viewer.UsbPreviewPose(Mathf.Clamp(request.distance,.4f,2));break;
                    case "topic":_=viewer.SelectLearningModeAsync(Topic(request.topic));response.phase="requested";break;
                    case "select_part":viewer.UsbSelectPart(request.part);response.phase="requested";break;
                    case "motion":case "motion_angle":case "motion_play":
                        throw new InvalidOperationException("motion_topic_removed");
                    case "opaque_no_discard":if(!request.hasEnabled)throw new InvalidOperationException("opaque_probe_boolean_required");viewer.UsbSetOpaqueNoDiscard(request.enabled);break;
                    case "raster_probe":if(!request.hasRenderScale||!request.hasMsaa)throw new InvalidOperationException("raster_probe_values_required");viewer.UsbSetRasterProbe(request.render_scale,request.msaa);break;
                    case "shader_reference":if(!request.hasEnabled)throw new InvalidOperationException("shader_reference_boolean_required");viewer.UsbSetShaderReference(request.enabled);break;
                    case "opacity":if(!request.hasValue||request.value<0||request.value>1)throw new InvalidOperationException("opacity_range");viewer.SetSurfaceOpacity(request.value);break;
                    case "control":response.ray=controls.Activate(viewer,menu,request);break;
                    case "stop":response.phase="stopped";stopping=true;break;
                }
                viewer.UsbMaintainShaderReference();viewer.UsbMaintainRasterProbe();response.ok=true;response.action_issued=mutation;if(mutation)ResetPerf();
            }
            catch(Exception e){response.error=BriefError(e);response.phase=response.action_attempted?"action_failed_outcome_unknown":"failed";}
            CompleteWithSnapshot(job,response);
        }
        static AnatomyLearningMode Topic(string name)=>name switch{"adult"=>AnatomyLearningMode.AdultAnatomy,"fetal"=>AnatomyLearningMode.FetalBrain,_=>throw new InvalidOperationException("unknown_topic")};
        UsbSnapshot Snapshot()
        {
            if(viewer==null)return new UsbSnapshot{frame=Time.frameCount,paused=paused};
            var state=viewer.UsbSnapshot(controls.Observe(menu));state.opaque_no_discard=viewer.UsbOpaqueNoDiscardSnapshot();state.paused=paused;state.capture_busy=capturing;state.app_focused=Application.isFocused;state.frame=Time.frameCount;state.graphics_api=SystemInfo.graphicsDeviceType.ToString();
            float sum=0,worst=0;for(int i=0;i<frameCount;i++){sum+=frameTimes[i];worst=Mathf.Max(worst,frameTimes[i]);}
            state.perf_settling=Time.frameCount<ignorePerfUntil;state.perf_samples=frameCount;state.mean_frame_ms=frameCount>0?sum/frameCount*1000:0;state.worst_frame_ms=worst*1000;state.app_loop_fps=sum>0?frameCount/sum:0;
            SubsystemManager.GetSubsystems(displays);foreach(var display in displays)if(display.running)
            {state.xr_running=true;if(!state.perf_settling&&display.TryGetAppGPUTimeLastFrame(out float gpu)&&float.IsFinite(gpu)&&gpu>0){state.gpu_time_available=true;state.xr_app_gpu_ms=gpu*1000;}if(display.TryGetDisplayRefreshRate(out float hz)&&float.IsFinite(hz)&&hz>0){state.refresh_rate_available=true;state.display_refresh_hz=hz;}break;}
            state.quality_level=QualitySettings.GetQualityLevel();state.quality_msaa=QualitySettings.antiAliasing;
            state.screen_width=Screen.width;state.screen_height=Screen.height;
            var pipeline=UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline;state.render_pipeline=pipeline!=null?pipeline.name:"Builtin";
            try
            {
                foreach(var display in displays)if(display.running)
                {
                    int count=Mathf.Min(display.GetRenderPassCount(),8);
                    for(int i=0;i<count;i++)
                    {
                        display.GetRenderPass(i,out var pass);var desc=pass.renderTargetDesc;
                        state.xr_render_targets.Add(new UsbXrRenderTarget{pass=i,width=desc.width,height=desc.height,msaa_samples=desc.msaaSamples,volume_depth=desc.volumeDepth,dimension=desc.dimension.ToString(),graphics_format=desc.graphicsFormat.ToString(),dynamic_scale=desc.useDynamicScale,parameters=pass.GetRenderParameterCount()});
                    }
                    break;
                }
            }
            catch(Exception exception){state.xr_render_descriptor_error=exception.GetType().Name;}
            return state;
        }
        void ResetPerf(){frameCount=0;frameCursor=0;ignorePerfUntil=Time.frameCount+4;}
        IEnumerator Capture(Job job)
        {
            var response=new UsbResponse{id=job.request.id,phase="capture",ok=false};Texture2D image=null;bool scene=job.request.capture_mode=="scene";
            try
            {
                if(viewer==null)throw new InvalidOperationException("viewer_not_ready");
                if(!scene&&job.request.capture_mode!=null&&job.request.capture_mode!="xr_frame")throw new InvalidOperationException("unknown_capture_mode");
                if(!scene&&(Screen.width<=0||Screen.height<=0||(long)Screen.width*Screen.height>16000000))throw new InvalidOperationException("frame_resolution_limit");
            }
            catch(Exception exception){response.error=exception.GetType().Name+": "+exception.Message;response.phase="capture_failed";}
            if(response.error!=null){CompleteWithSnapshot(job,response);yield break;}
            capturing=true;
            if(!scene)yield return new WaitForEndOfFrame();
            try
            {
                image=scene?viewer.UsbCaptureScene(job.request.width,job.request.height):ScreenCapture.CaptureScreenshotAsTexture();
                if(image==null)throw new InvalidOperationException("frame_unavailable");
                byte[] bytes=image.EncodeToPNG();if(bytes.Length>8*1024*1024)throw new InvalidOperationException("png_size_limit");
                using var sha=System.Security.Cryptography.SHA256.Create();string digest=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
                response.capture=new UsbCapture{kind=scene?"offscreen_debug_scene_render":"Unity_framebuffer_capture",width=image.width,height=image.height,bytes=bytes.Length,sha256=digest,png_base64=Convert.ToBase64String(bytes),frame=Time.frameCount};response.ok=true;
            }
            catch(Exception exception){response.error=BriefError(exception);response.phase="capture_failed";}
            finally
            {
                try{if(image!=null)Destroy(image);}
                catch(Exception exception){response.ok=false;response.error=BriefError(exception);response.phase="capture_cleanup_failed";}
                finally{capturing=false;ResetPerf();CompleteWithSnapshot(job,response);}
            }
        }
        static string BriefError(Exception exception)
        {
            string message=exception.Message??"";message=message.Replace('\r',' ').Replace('\n',' ');
            if(message.Length>256)message=message.Substring(0,256);
            return exception.GetType().Name+": "+message;
        }
        void CompleteWithSnapshot(Job job,UsbResponse response)
        {
            try{response.state=Snapshot();}
            catch(Exception exception)
            {
                response.snapshot_error=BriefError(exception);response.ok=false;
                if(response.error==null)response.error="state_observation_failed";
                response.phase=response.action_issued?"action_issued_state_failed":response.action_attempted?"action_outcome_unknown_state_failed":"state_failed";
            }
            Complete(job,response);
        }
        void Complete(Job job,UsbResponse response)
        {
            try{job.response=JsonUtility.ToJson(response);}
            catch(Exception exception)
            {
                // Validated IDs contain only letters/digits/_/-. Never serialize the request/token.
                job.response="{\"id\":\""+response.id+"\",\"ok\":false,\"phase\":\"serialization_failed\",\"error\":\""+exception.GetType().Name+"\",\"action_attempted\":"+(response.action_attempted?"true":"false")+",\"action_issued\":"+(response.action_issued?"true":"false")+",\"do_not_retry_mutation\":"+(response.do_not_retry_mutation?"true":"false")+"}";
            }
            finally{Interlocked.Exchange(ref job.phase,2);job.done.Set();}
            Debug.Log("[AnatomyUsb] result id="+response.id+" phase="+response.phase+" ok="+response.ok+" action_issued="+response.action_issued+" error="+response.error);
        }
        [BeforeRenderOrder(10000)]
        void OpaqueBeforeRenderGuard(){if(viewer==null)return;bool changed=viewer.UsbValidateOpaqueNoDiscardBeforeRender();changed|=viewer.UsbConsumeOpaqueRevocation();if(changed)ResetPerf();}
        void OpaqueCameraGuard(UnityEngine.Rendering.ScriptableRenderContext context,Camera camera)=>OpaqueBeforeRenderGuard();
        void OpaqueBuiltinGuard(Camera camera)=>OpaqueBeforeRenderGuard();
        void UnsubscribeOpaqueGuard()
        {
            UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering-=OpaqueCameraGuard;
            Application.onBeforeRender-=OpaqueBeforeRenderGuard;
            Camera.onPreCull-=OpaqueBuiltinGuard;
        }
        void StopSession()
        {
            UnsubscribeOpaqueGuard();stopping=true;try{listener?.Stop();}catch{};if(token!=null){Array.Clear(token,0,token.Length);token=null;}
            if(viewer!=null){viewer.UsbRestoreOpaqueNoDiscard();viewer.UsbRestoreShaderReference();viewer.UsbRestoreRasterProbe();viewer.UsbRestorePreviewPose();}if(menu!=null)menu.UsbRestoreMenu();Application.runInBackground=previousBackground;
            while(jobs.TryDequeue(out var job)){job.response="{\"ok\":false,\"phase\":\"stopped\"}";Interlocked.Exchange(ref job.phase,2);job.done.Set();}
            Destroy(gameObject);
        }
        void OnDestroy(){UnsubscribeOpaqueGuard();stopping=true;try{listener?.Stop();}catch{};if(token!=null){Array.Clear(token,0,token.Length);token=null;}if(viewer!=null){viewer.UsbRestoreOpaqueNoDiscard();viewer.UsbRestoreShaderReference();viewer.UsbRestoreRasterProbe();viewer.UsbRestorePreviewPose();}if(menu!=null)menu.UsbRestoreMenu();Application.runInBackground=previousBackground;}
    }
}
#endif
