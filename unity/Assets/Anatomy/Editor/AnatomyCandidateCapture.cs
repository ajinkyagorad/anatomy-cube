using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using TMPro;
using UnityEditor;
using UnityEngine;

namespace Anatomy.EditorTools
{
    /// <summary>Actual app renderers from an arranged Editor inspection camera.
    /// Does not move, rotate or resize the app's panel or anatomy.</summary>
    public static class AnatomyCandidateCapture
    {
        const int Width=1920, Height=1200;
        const string Method="Single orthographic Editor inspection camera, framed to visible app panel and anatomy bounds; app transforms unchanged; solid neutral background; no added geometry, annotations or copied headset post-processing.";

        [Serializable] sealed class Pose
        {
            public Vector3 position,localScale,lossyScale;
            public Quaternion rotation;
            public Pose(Transform t){position=t.position;rotation=t.rotation;localScale=t.localScale;lossyScale=t.lossyScale;}
        }
        [Serializable] sealed class Metadata
        {
            public string capturedUtc,applicationVersion,packageIdentifier,unityVersion;
            public int androidVersionCode,width,height,visibleRendererCount,visibleAnatomyRenderers;
            public string method,evidenceLimitations,sourceFreezeSha256,sourceFreezeOrigin,pngSha256;
            public bool physicalQuestTested,hardwareFpsMeasured,appTransformsRepositioned,annotationsAdded;
            public string learningMode,regionKey,regionTitle,colorMode,surfaceMode,themeControlLabel;
            public bool adultSelectionPending,movementActive,geometryReady,panelInteracting;
            public float panelScale,bodyHeight,opacity,cameraOrthographicSize;
            public string[] layerNames,layerStates;
            public int naturalFramesSettled;
            public float naturalSecondsSettled;
            public TextState[] textReadiness;
            public RenderState[] panelDrawOrder;
            public Pose panel,body,camera;
        }
        [Serializable] sealed class TextState
        {
            public string text;
            public bool active,componentEnabled,rendererEnabled,live;
            public int visibleGlyphs,meshVertices,sortingLayerID,sortingOrder,renderQueue;
        }
        [Serializable] sealed class RenderState
        {
            public string name,shader;
            public int sortingLayerID,sortingOrder,renderQueue;
        }

        public static async Task CaptureSettledAsync(AnatomyViewer viewer,AnatomyWristMenu menu,string directory,string name)
        {
            // Allow normal TMP generation and the existing panel batch LateUpdate to finish.
            // Never manufacture readiness by enabling intentionally hidden source renderers.
            int first=Time.frameCount;float started=Time.realtimeSinceStartup;
            while(Time.frameCount<first+3||Time.realtimeSinceStartup-started<.15f)
            {
                if(Time.realtimeSinceStartup-started>10f)throw new TimeoutException("Unity frames did not settle for capture.");
                await Task.Yield();
            }
            CaptureNow(viewer,menu,directory,name,Time.frameCount-first,Time.realtimeSinceStartup-started);
        }

        public static void Capture(AnatomyViewer viewer,AnatomyWristMenu menu,string directory,string name)
            => CaptureNow(viewer,menu,directory,name,0,0f);

        static void CaptureNow(AnatomyViewer viewer,AnatomyWristMenu menu,string directory,string name,int settledFrames,float settledSeconds)
        {
            if(viewer==null||menu==null)throw new ArgumentNullException("Actual viewer and menu are required.");
            if(string.IsNullOrWhiteSpace(directory)||string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Unique evidence directory and file name are required.");
            if(name!=Path.GetFileName(name))throw new ArgumentException("Capture name must be a file name, not a path.");
            string source=Environment.GetEnvironmentVariable("ANATOMY_CANDIDATE_SOURCE_SHA")??"";
            if(source.Length!=64||!IsHex(source))throw new InvalidOperationException("ANATOMY_CANDIDATE_SOURCE_SHA must identify the supplied source freeze with 64 hex characters.");
            string stem=Path.GetFileNameWithoutExtension(name);
            string path=Path.Combine(Path.GetFullPath(directory),stem+".png");
            string metadataPath=Path.Combine(Path.GetDirectoryName(path),stem+".json");
            if(File.Exists(path)||File.Exists(metadataPath))throw new IOException("Refusing to overwrite existing capture evidence: "+stem);
            var panel=menu.PanelTransform;
            if(panel==null||!panel.gameObject.activeInHierarchy)
                throw new InvalidOperationException("Caller must settle an actual visible panel before capture.");

            foreach(var text in panel.GetComponentsInChildren<TMP_Text>(true))
                if(text.gameObject.activeInHierarchy&&text.enabled)
                    text.ForceMeshUpdate(true,true);
            if(viewer.Body!=null)
                foreach(var text in viewer.Body.GetComponentsInChildren<TMP_Text>(true))
                    if(text.gameObject.activeInHierarchy&&text.enabled)
                        text.ForceMeshUpdate(true,true);
            // TMP can create submesh renderers during generation; collect the actual renderers afterward.
            var renderers=new List<Renderer>();var seen=new HashSet<Renderer>();
            AddVisible(panel,renderers,seen);
            int panelCount=renderers.Count;
            AddVisible(viewer.Body,renderers,seen);
            if(panelCount==0)throw new InvalidOperationException("No visible panel renderers; refusing an empty capture.");
            foreach(var r in renderers)foreach(var material in r.sharedMaterials)
                if(material!=null&&material.shader!=null&&ShaderUtil.ShaderHasError(material.shader))
                    throw new InvalidOperationException("A visible app shader has errors: "+material.shader.name);

            int layer=UnusedLayer();var layers=new Dictionary<GameObject,int>();
            var head=HeadRig.FindHeadCamera();
            Quaternion rotation=head!=null?head.transform.rotation:panel.rotation;
            Quaternion inverse=Quaternion.Inverse(rotation);
            Vector3 minimum=new Vector3(float.PositiveInfinity,float.PositiveInfinity,float.PositiveInfinity);
            Vector3 maximum=new Vector3(float.NegativeInfinity,float.NegativeInfinity,float.NegativeInfinity);
            foreach(var renderer in renderers)
            {
                Bounds bounds=renderer.bounds;
                if(!Finite(bounds.center)||!Finite(bounds.extents))
                    throw new InvalidOperationException("Nonfinite actual renderer bounds: "+renderer.name);
                for(int x=-1;x<=1;x+=2)for(int y=-1;y<=1;y+=2)for(int z=-1;z<=1;z+=2)
                {
                    Vector3 corner=bounds.center+Vector3.Scale(bounds.extents,new Vector3(x,y,z));
                    Vector3 projected=inverse*corner;
                    minimum=Vector3.Min(minimum,projected);maximum=Vector3.Max(maximum,projected);
                }
            }
            Vector3 size=maximum-minimum,center=(minimum+maximum)*.5f;
            float distance=Mathf.Max(1f,size.z+.25f),aspect=(float)Width/Height;
            float halfHeight=Mathf.Max(.15f,Mathf.Max(size.y,size.x/aspect)*.54f+.01f);
            var cameraObject=new GameObject("Candidate evidence inspection camera");
            var camera=cameraObject.AddComponent<Camera>();camera.enabled=false;
            camera.orthographic=true;camera.orthographicSize=halfHeight;camera.aspect=aspect;
            camera.nearClipPlane=.01f;camera.farClipPlane=distance+size.z+1f;
            camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=new Color(.035f,.05f,.07f,1f);
            camera.cullingMask=1<<layer;camera.stereoTargetEye=StereoTargetEyeMask.None;
            camera.allowHDR=true;camera.allowMSAA=false;
            cameraObject.transform.SetPositionAndRotation(rotation*new Vector3(center.x,center.y,minimum.z-distance),rotation);
            var target=new RenderTexture(Width,Height,24,RenderTextureFormat.ARGB32){name="Candidate evidence target"};
            var prior=RenderTexture.active;Texture2D image=null;
            try
            {
                foreach(var renderer in renderers)
                {
                    var go=renderer.gameObject;
                    if(!layers.ContainsKey(go)){layers.Add(go,go.layer);go.layer=layer;}
                }
                if(!target.Create())throw new InvalidOperationException("Could not allocate evidence render target.");
                camera.targetTexture=target;camera.Render();RenderTexture.active=target;
                image=new Texture2D(Width,Height,TextureFormat.RGB24,false);
                image.ReadPixels(new Rect(0,0,Width,Height),0,0);image.Apply(false,false);
                byte[] png=image.EncodeToPNG();
                var metadata=new Metadata
                {
                    capturedUtc=DateTime.UtcNow.ToString("o"),applicationVersion=Application.version,
                    androidVersionCode=PlayerSettings.Android.bundleVersionCode,
                    packageIdentifier=PlayerSettings.GetApplicationIdentifier(BuildTargetGroup.Android),unityVersion=Application.unityVersion,
                    width=Width,height=Height,visibleRendererCount=renderers.Count,visibleAnatomyRenderers=renderers.Count-panelCount,
                    method=Method,evidenceLimitations="Editor inspection view, not an APK/headset screenshot or performance/alignment acceptance. Camera projection and background are arranged for inspection. App placement and scale are preserved.",
                    sourceFreezeSha256=source.ToLowerInvariant(),sourceFreezeOrigin="ANATOMY_CANDIDATE_SOURCE_SHA supplied by build owner; helper does not independently attest source-to-APK coupling.",
                    pngSha256=Hash(png),physicalQuestTested=false,hardwareFpsMeasured=false,
                    appTransformsRepositioned=false,annotationsAdded=false,
                    learningMode=viewer.LearningMode.ToString(),regionKey=viewer.RegionKey,regionTitle=viewer.RegionTitle,
                    colorMode=viewer.Coloring.ToString(),surfaceMode=viewer.Surface.ToString(),
                    adultSelectionPending=viewer.AdultSelectionPending,movementActive=viewer.MovementActive,
                    geometryReady=viewer.GeometryReady,panelInteracting=menu.IsInteractingWithPanel,
                    panelScale=menu.PanelScale,bodyHeight=viewer.BodyHeight,opacity=viewer.EffectiveOpacity,
                    naturalFramesSettled=settledFrames,naturalSecondsSettled=settledSeconds,
                    textReadiness=ReadText(panel),panelDrawOrder=ReadDrawOrder(panel),
                    cameraOrthographicSize=camera.orthographicSize,panel=new Pose(panel),
                    body=viewer.Body!=null?new Pose(viewer.Body):null,camera=new Pose(cameraObject.transform),
                    layerNames=new string[viewer.SystemCount],layerStates=new string[viewer.SystemCount]
                };
                foreach(var text in panel.GetComponentsInChildren<TMP_Text>(true))
                    if(text.text=="LIGHT"||text.text=="DARK")metadata.themeControlLabel=text.text;
                for(int i=0;i<viewer.SystemCount;i++)
                {metadata.layerNames[i]=viewer.SystemAt(i).SystemName;metadata.layerStates[i]=viewer.LayerState(i).ToString();}
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using(var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))stream.Write(png,0,png.Length);
                using(var stream=new FileStream(metadataPath,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                using(var writer=new StreamWriter(stream,new UTF8Encoding(false)))writer.Write(JsonUtility.ToJson(metadata,true)+"\n");
                Debug.Log("[AnatomyCandidateCapture] "+Width+"x"+Height+" actual app renderers: "+path);
            }
            finally
            {
                RenderTexture.active=prior;camera.targetTexture=null;
                foreach(var pair in layers)if(pair.Key!=null)pair.Key.layer=pair.Value;
                if(image!=null)UnityEngine.Object.DestroyImmediate(image);
                target.Release();UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(cameraObject);
            }
        }

        static void AddVisible(Transform root,List<Renderer> renderers,HashSet<Renderer> seen)
        {
            if(root==null)return;
            foreach(var renderer in root.GetComponentsInChildren<Renderer>(true))
                if(renderer.enabled&&renderer.gameObject.activeInHierarchy&&seen.Add(renderer))renderers.Add(renderer);
        }
        static TextState[] ReadText(Transform panel)
        {
            var result=new List<TextState>();
            foreach(var text in panel.GetComponentsInChildren<TMP_Text>(true))
            {
                if(string.IsNullOrWhiteSpace(text.text))continue;
                var renderer=text.GetComponent<MeshRenderer>();int glyphs=0,vertices=0;
                for(int i=0;i<text.textInfo.characterCount;i++)if(text.textInfo.characterInfo[i].isVisible)glyphs++;
                foreach(var mesh in text.textInfo.meshInfo)vertices+=mesh.vertexCount;
                result.Add(new TextState{text=text.text,active=text.gameObject.activeInHierarchy,
                    componentEnabled=text.enabled,rendererEnabled=renderer!=null&&renderer.enabled,
                    live=text.GetComponent<AnatomyLiveLabel>()!=null,visibleGlyphs=glyphs,meshVertices=vertices,
                    sortingLayerID=renderer!=null?renderer.sortingLayerID:0,
                    sortingOrder=renderer!=null?renderer.sortingOrder:0,
                    renderQueue=renderer!=null&&renderer.sharedMaterial!=null?renderer.sharedMaterial.renderQueue:-1});
            }
            return result.ToArray();
        }
        static RenderState[] ReadDrawOrder(Transform panel)
        {
            var result=new List<RenderState>();
            foreach(var renderer in panel.GetComponentsInChildren<Renderer>(true))
            {
                if(!renderer.enabled||!renderer.gameObject.activeInHierarchy)continue;
                var material=renderer.sharedMaterial;
                result.Add(new RenderState{name=renderer.name,sortingLayerID=renderer.sortingLayerID,
                    sortingOrder=renderer.sortingOrder,renderQueue=material!=null?material.renderQueue:-1,
                    shader=material!=null&&material.shader!=null?material.shader.name:""});
            }
            return result.ToArray();
        }
        static int UnusedLayer()
        {
            var occupied=new HashSet<int>();
            foreach(var renderer in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
                if(renderer.enabled&&renderer.gameObject.activeInHierarchy)occupied.Add(renderer.gameObject.layer);
            for(int layer=30;layer>=8;layer--)if(!occupied.Contains(layer))return layer;
            throw new InvalidOperationException("No unused capture layer; refusing to include unrelated scene renderers.");
        }
        static bool Finite(Vector3 value)=>float.IsFinite(value.x)&&float.IsFinite(value.y)&&float.IsFinite(value.z);
        static bool IsHex(string value)
        {foreach(char c in value)if(!((c>='0'&&c<='9')||(c>='a'&&c<='f')||(c>='A'&&c<='F')))return false;return true;}
        static string Hash(byte[] bytes)
        {using(var sha=SHA256.Create()){var result=new StringBuilder(64);foreach(byte b in sha.ComputeHash(bytes))result.Append(b.ToString("x2"));return result.ToString();}}
    }
}
