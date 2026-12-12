using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
namespace Anatomy
{
    /// <summary>The one panel look: the original transparent Holo/Glass, a cool smoky tint
    /// that keeps white labels readable over a bright room without turning the dock into
    /// an opaque card. Replaces the light and dark themes (0.1.67-0.1.78), whose 78-84%
    /// fills hid the room behind the panel.</summary>
    public static class PanelGlass
    {
        public static readonly Color Fill = new Color(.07f, .10f, .14f);      // backdrop, bottom of the gradient
        public static readonly Color Tint = new Color(.03f, .045f, .07f);      // backdrop, top
        public static readonly Color Edge = new Color(.62f, .84f, .92f);      // rim and sheen
        public static readonly Color Ink = Color.white;
        public static readonly Color Arrow = new Color(.80f, .90f, .96f);
        public const float BackdropAlpha = .52f;   // ~3:1 for white text over a bright room, the room still shows through
        // Rows: clear glass when off, lit teal when on.
        public static readonly Color RowOff = new Color(.16f, .21f, .27f);
        public static readonly Color RowOn = new Color(.14f, .50f, .48f);
        public static readonly Color RowSlider = new Color(.20f, .27f, .33f);
        public const float RowOffAlpha = .34f, RowOnAlpha = .66f, RowHoverAlpha = .78f, RowUnavailableAlpha = .16f;
        public static readonly Color ChipTint = new Color(.06f, .09f, .12f);
        public static readonly Color ChipEdge = new Color(.55f, .86f, .92f);
    }

    /// <summary>One shared translucent control surface, one original glass backdrop,
    /// and one draw per font atlas. Labels rebuild on data/visibility changes, with bounded readiness retries.</summary>
    public sealed class AnatomyPanelBatch : MonoBehaviour
    {
        public const int TextSortingOrder=20;
        HoloPanel backdrop;HoloPanel[] panels;TMP_Text[] texts;string[] lastText;Color[] lastInk;
        Mesh surface;Material material;Material[] ownedGlass;float next;
        bool textPending;int textRetryBudget;bool[] lastVisible,sourceBatched;
        readonly List<Mesh> fontMeshes=new List<Mesh>();
        readonly List<GameObject> fontObjects=new List<GameObject>();
        Color[] lastColors; Vector4[] shape, state;
        public void Build()
        {
            foreach(var text in GetComponentsInChildren<TextMeshPro>(true))text.sortingOrder=TextSortingOrder;
            var visiblePanels=new List<HoloPanel>();
            foreach(var panel in GetComponentsInChildren<HoloPanel>(true))if(LocallyVisible(panel.transform))visiblePanels.Add(panel);
            var allPanels=visiblePanels.ToArray();
            ownedGlass=new Material[allPanels.Length];for(int i=0;i<allPanels.Length;i++)ownedGlass[i]=allPanels[i].GlassMaterial;
            if(allPanels.Length>0){backdrop=allPanels[0];ConfigureGlass(backdrop.GlassMaterial,true);}
            panels=allPanels.Length>1?new System.Collections.Generic.List<HoloPanel>(allPanels).GetRange(1,allPanels.Length-1).ToArray():new HoloPanel[0];var staticTexts=new List<TMP_Text>();foreach(var text in GetComponentsInChildren<TMP_Text>(true))if(text.GetComponent<AnatomyLiveLabel>()==null)staticTexts.Add(text);texts=staticTexts.ToArray();
            lastText=new string[texts.Length];lastInk=new Color[texts.Length];lastVisible=new bool[texts.Length];sourceBatched=new bool[texts.Length];textPending=true;textRetryBudget=8;
            material=new Material(HoloTheme.Glass);
            material.EnableKeyword("HOLO_BATCHED");
            ConfigureGlass(material,false);
            material.SetColor("_TintColor",PanelGlass.ChipTint);
            material.SetColor("_EdgeColor",PanelGlass.ChipEdge);
            material.SetFloat("_HaloSpread",1.5f);material.SetFloat("_HaloStrength",.035f);
            material.SetFloat("_EdgeWidth",.012f);material.SetFloat("_SheenWidth",.035f);material.SetFloat("_SheenIntensity",.015f);
            surface=new Mesh{name="Original glass batched buttons"};
            var go=new GameObject("Batched panel surfaces");go.transform.SetParent(transform,false);
            go.AddComponent<MeshFilter>().sharedMesh=surface;Configure(go.AddComponent<MeshRenderer>(),material);
            var vertices=new List<Vector3>();var triangles=new List<int>();var uvs=new List<Vector2>();
            shape=new Vector4[panels.Length*4];state=new Vector4[panels.Length*4];
            foreach(var panel in panels)
            {
                var old=panel.transform.Find("Glass")?.GetComponent<MeshRenderer>();if(old!=null)old.enabled=false;
                int first=vertices.Count;var glass=panel.GlassMaterial;
                var size=panel.Size;
                var corners=new[]{new Vector2(0,0),new Vector2(1,0),new Vector2(1,1),new Vector2(0,1)};
                foreach(var uv in corners)
                {
                    vertices.Add(transform.InverseTransformPoint(panel.transform.TransformPoint(new Vector3((uv.x-.5f)*size.x,(uv.y-.5f)*size.y,0))));
                    uvs.Add(uv);
                }
                triangles.AddRange(new[]{first,first+2,first+1,first,first+3,first+2});
            }
            surface.SetVertices(vertices);surface.SetUVs(0,uvs);surface.SetTriangles(triangles,0);surface.RecalculateBounds();
            lastColors=new Color[vertices.Count];RefreshSurfaces();RefreshText(true);
        }
        void ConfigureGlass(Material glass,bool isBackdrop)
        {
            // Readable soft glass: no animated bands or grain behind labels.
            glass.SetFloat("_ScanIntensity",0f);glass.SetFloat("_Grain",0f);
            glass.SetFloat("_SheenIntensity",.035f);glass.SetFloat("_SheenSpeed",0f);
            glass.SetFloat("_HaloSpread",1.5f);glass.SetFloat("_HaloStrength",.035f);
            glass.SetFloat("_EdgeWidth",.012f);
            if(isBackdrop)
            {
                glass.SetFloat(HoloTheme.FillAlphaId,PanelGlass.BackdropAlpha);
                glass.SetFloat(HoloTheme.EdgeIntensityId,.7f);
            }
        }
        static void Configure(MeshRenderer r,Material m,int sortingOrder=0)
        {r.sharedMaterial=m;r.sortingOrder=sortingOrder;r.shadowCastingMode=ShadowCastingMode.Off;r.receiveShadows=false;r.lightProbeUsage=LightProbeUsage.Off;r.reflectionProbeUsage=ReflectionProbeUsage.Off;}
        void LateUpdate()
        {
            if(surface==null)return;
            RefreshSurfaces();
            if(Time.unscaledTime<next)return;next=Time.unscaledTime+.1f;
            RefreshText(false);
        }
        void RefreshSurfaces()
        {
            bool dirty=false;
            for(int i=0;i<panels.Length;i++)
            {
                var glass=panels[i].GlassMaterial;Color color=glass.GetColor(HoloTheme.BaseColorId);
                color.a=glass.GetFloat(HoloTheme.FillAlphaId);
                var sh=new Vector4(glass.GetFloat(HoloTheme.AspectId),glass.GetFloat(HoloTheme.RadiusId),glass.GetFloat(HoloTheme.PhaseId),glass.GetFloat(HoloTheme.RevealId));
                var st=new Vector4(glass.GetFloat(HoloTheme.EdgeIntensityId),0,0,0);
                if(lastColors[i*4]!=color||shape[i*4]!=sh||state[i*4]!=st)dirty=true;
                for(int k=0;k<4;k++){int v=i*4+k;lastColors[v]=color;shape[v]=sh;state[v]=st;}
            }
            if(dirty){surface.colors=lastColors;surface.SetUVs(1,shape);surface.SetUVs(2,state);}
        }
        bool LocallyVisible(Transform item)
        {
            // Parent dock inactivity is temporary; an inactive child below this batch is an intentional hidden label/chip.
            for(var current=item;current!=null&&current!=transform;current=current.parent)
                if(!current.gameObject.activeSelf)return false;
            return true;
        }
        bool VisibleText(TMP_Text text)=>text!=null&&text.enabled&&LocallyVisible(text.transform);
        void OnEnable()
        {
            TMPro_EventManager.TEXT_CHANGED_EVENT.Add(OnTextChanged);
            textPending=true;textRetryBudget=8;next=0;
        }
        void OnDisable(){TMPro_EventManager.TEXT_CHANGED_EVENT.Remove(OnTextChanged);}
        void OnTextChanged(Object changed)
        {
            // Live labels and newly generated fallback submeshes must sort after the shared glass.
            if(changed is TextMeshPro text&&text.transform.IsChildOf(transform))text.sortingOrder=TextSortingOrder;
        }
        void RestoreSources()
        {
            if(texts==null)return;
            for(int i=0;i<texts.Length;i++)
            {
                if(!sourceBatched[i]||texts[i]==null)continue;
                foreach(var r in texts[i].GetComponentsInChildren<MeshRenderer>(true))r.enabled=true;
                sourceBatched[i]=false;
            }
        }
        void RefreshText(bool force)
        {
            if(texts==null)return;
            if(!gameObject.activeInHierarchy){textPending=true;return;}
            bool changed=force;
            for(int i=0;i<texts.Length;i++)
            {
                var text=texts[i];
                if(text==null){if(lastVisible[i])changed=true;continue;}
                if(lastVisible[i]!=VisibleText(text)||lastText[i]!=text.text||lastInk[i]!=text.color)changed=true;
            }
            if(!changed&&!textPending)return;
            // New data/visibility is an event; readiness retries are limited to eight forced updates per event/enable.
            // Thereafter originals remain live and their normal TMP update can make meshes ready for passive collection.
            if(changed&&!textPending)textRetryBudget=8;
            bool regenerate=force||textRetryBudget>0;
            if(regenerate&&textRetryBudget>0)textRetryBudget--;
            var groups=new Dictionary<Material,List<CombineInstance>>();
            bool ready=true;
            for(int i=0;i<texts.Length;i++)
            {
                var text=texts[i];if(!VisibleText(text))continue;
                if(regenerate)text.ForceMeshUpdate(true);
                if(text is TextMeshPro worldText)worldText.sortingOrder=TextSortingOrder;
                bool glyphs=false;
                for(int m=0;m<text.textInfo.meshInfo.Length;m++)
                {
                    var info=text.textInfo.meshInfo[m];if(info.mesh==null||info.vertexCount==0||info.mesh.vertexCount==0)continue;
                    var font=info.material;if(font==null)font=text.fontSharedMaterial;
                    if(font==null){ready=false;continue;}
                    glyphs=true;
                    if(!groups.TryGetValue(font,out var list)){list=new List<CombineInstance>();groups.Add(font,list);}
                    list.Add(new CombineInstance{mesh=info.mesh,transform=transform.worldToLocalMatrix*text.transform.localToWorldMatrix});
                }
                if(!string.IsNullOrWhiteSpace(text.text)&&!glyphs)ready=false;
            }
            if(!ready)
            {
                // Do not commit text/color cache or disable originals while a first glyph mesh is missing.
                // Hide an obsolete batch so intentionally hidden labels cannot leak through it.
                foreach(var go in fontObjects)if(go!=null)go.SetActive(false);
                RestoreSources();textPending=true;return;
            }
            foreach(var go in fontObjects){go.SetActive(false);Destroy(go);}fontObjects.Clear();
            foreach(var mesh in fontMeshes)Destroy(mesh);fontMeshes.Clear();
            foreach(var group in groups)
            {
                var mesh=new Mesh{name="Workbench batched labels",indexFormat=IndexFormat.UInt32};mesh.CombineMeshes(group.Value.ToArray(),true,true);fontMeshes.Add(mesh);
                var go=new GameObject("Batched labels");go.transform.SetParent(transform,false);fontObjects.Add(go);
                go.AddComponent<MeshFilter>().sharedMesh=mesh;Configure(go.AddComponent<MeshRenderer>(),group.Key,TextSortingOrder);
            }
            for(int i=0;i<texts.Length;i++)
            {
                var text=texts[i];bool visible=VisibleText(text);
                lastVisible[i]=visible;lastText[i]=text==null?null:text.text;lastInk[i]=text==null?default:text.color;
                if(!visible)continue;
                foreach(var r in text.GetComponentsInChildren<MeshRenderer>(true))r.enabled=false;
                sourceBatched[i]=true;
            }
            textPending=false;
        }
        void OnDestroy()
        {
            if(ownedGlass!=null)foreach(var glass in ownedGlass)if(glass!=null)Destroy(glass);
            if(surface!=null)Destroy(surface);if(material!=null)Destroy(material);
            foreach(var mesh in fontMeshes)if(mesh!=null)Destroy(mesh);
            // HoloFactory creates one private material per surface; the workbench owns them.
            
        }
    }
}
