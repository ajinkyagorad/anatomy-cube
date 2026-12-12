using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace Anatomy
{
    [DefaultExecutionOrder(110)]
    public sealed class AnatomyControllerGuide : MonoBehaviour
    {
        public Transform LeftModel, RightModel;
        public bool HelpVisible { get; private set; }
        /// <summary>Optional label provider (side 0 left / 1 right; control 0 trigger, 1 grip, 2 stick, 3 X/A, 4 Y/B).
        /// The Anatomy Cube app sets it; the store app's atlas labels are used when it is null.</summary>
        public Func<int, int, string> LabelSource;
        /// <summary>Optional icon provider (round 11, Anatomy Cube: "use proper icons with meanings instead of text labels"):
        /// an AnatomyCubeIcons name per control, or "" for none. When set, icons replace the text labels.</summary>
        public Func<int, int, string> IconSource;
        /// <summary>Optional word under each icon (round 16, Anatomy Cube: icons alone were not understood - "what the empty cubes are,
        /// the diamond, the blue yellow stuff").</summary>
        public Func<int, int, string> WordSource;
        /// <summary>Optional live preview for an icon named "swatch": a mesh (unit cube space) and the material that draws it.</summary>
        public Func<int, int, (Mesh mesh, Material mat)> SwatchSource;
        /// <summary>Optional material for the controller models (Anatomy Cube: an ivory, bone-like skin). Set before Start.</summary>
        public Material SkinOverride;
        readonly MeshFilter[,] iconFilters = new MeshFilter[2,5];
        readonly string[,] iconNames = new string[2,5];
        XrHands hands;
        AnatomyViewer viewer;
        AnatomyGrab grab;
        readonly Animator[] animators = new Animator[2];
        readonly Transform[,] bones = new Transform[2,5];
        readonly TextMeshPro[,] labels = new TextMeshPro[2,5];
        readonly List<Renderer> templateControllers = new List<Renderer>();
        readonly List<(Renderer renderer,int side)> templateHands = new List<(Renderer,int)>();
        // SDK 205 OVRInput.GetLocalControllerPosition/Rotation converts the OpenXR
        // grip frame to the VRAPI frame expected by OVRControllerPrefab meshes.
        // Apply to visuals only: aim rays and grabbed-object poses stay OpenXR.
        public static Matrix4x4 GripToModel => Matrix4x4.TRS(new Vector3(0,-.03f,-.04f),
            new Quaternion(-.5f,0,0,.86603f),Vector3.one).inverse;
        public static void AlignModel(Transform model, Transform grip)
        {
            model.SetParent(grip,false);
            var offset=GripToModel;
            model.localPosition=offset.GetPosition();
            model.localRotation=offset.rotation;
        }
        public static Transform FindControl(Transform model,int side,int control)
        {
            string suffix = control switch { 0 => "b_trigger_front", 1 => "b_trigger_grip",
                2 => "b_thumbstick", 3 => side == 0 ? "b_button_x" : "b_button_a",
                _ => side == 0 ? "b_button_y" : "b_button_b" };
            foreach (var node in model.GetComponentsInChildren<Transform>(true))
                if (node.name.EndsWith(suffix,StringComparison.Ordinal)) return node;
            return null;
        }
        public static void Animate(Animator animator,XrHands.HandState state)
        {
            if (animator == null || !animator.isActiveAndEnabled || !animator.isInitialized ||
                animator.runtimeAnimatorController == null) return;
            animator.SetFloat("Button 1",state.Primary ? 1 : 0);
            animator.SetFloat("Button 2",state.Secondary ? 1 : 0);
            animator.SetFloat("Button 3",0); // System-reserved input is never synthesized.
            animator.SetFloat("Trigger",Mathf.Clamp01(state.Trigger));
            animator.SetFloat("Grip",Mathf.Clamp01(state.Grip));
            animator.SetFloat("Joy X",state.Stick.x);
            animator.SetFloat("Joy Y",state.Stick.y);
        }
        public void SetHelpVisible(bool visible)
        {
            HelpVisible = visible;
            if (!visible) foreach (var label in labels) if (label != null) label.gameObject.SetActive(false);
        }
        void Start()
        {
            hands = GetComponent<XrHands>(); viewer = GetComponent<AnatomyViewer>(); grab = GetComponent<AnatomyGrab>();
            foreach (var component in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include))
            {
                if (component == null) continue;
                string type = component.GetType().Name;
                if (type == "ControllerAnimator")
                    templateControllers.AddRange(component.GetComponentsInChildren<Renderer>(true));
                if (type == "XRHandMeshController" || type == "XRHandSkeletonDriver")
                {
                    int side = -1;
                    for (var node = component.transform; node != null; node = node.parent)
                    {
                        if (node.name.IndexOf("Left",StringComparison.OrdinalIgnoreCase)>=0) { side=0; break; }
                        if (node.name.IndexOf("Right",StringComparison.OrdinalIgnoreCase)>=0) { side=1; break; }
                    }
                    foreach (var renderer in component.GetComponentsInChildren<Renderer>(true))
                        templateHands.Add((renderer,side));
                }
            }
            for (int side=0;side<2;side++)
            {
                var model=side==0 ? LeftModel : RightModel;
                var anchor=side==0 ? hands.LeftAnchor : hands.RightAnchor;
                if (model==null) continue;
                AlignModel(model,anchor);
                animators[side]=model.GetComponentInChildren<Animator>(true);
                if (animators[side]!=null) animators[side].cullingMode=AnimatorCullingMode.AlwaysAnimate;
                for (int control=0;control<5;control++)
                {
                    bones[side,control]=FindControl(model,side,control);
                    var label=HoloFactory.Label(anchor,"",Vector3.zero,.005f,Color.white,TextAlignmentOptions.Center);
                    label.gameObject.SetActive(false); labels[side,control]=label;
                    var icon=new GameObject("Guide icon "+side+"."+control);
                    icon.transform.SetParent(anchor,false);
                    iconFilters[side,control]=icon.AddComponent<MeshFilter>();
                    var ir=icon.AddComponent<MeshRenderer>(); ir.sharedMaterial=AnatomyCubeIcons.Material;
                    ir.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
                    icon.SetActive(false);
                }
                if (SkinOverride!=null)
                    foreach (var r in model.GetComponentsInChildren<Renderer>(true))
                    {
                        var mats=new Material[r.sharedMaterials.Length];
                        for (int m=0;m<mats.Length;m++) mats[m]=SkinOverride;
                        r.sharedMaterials=mats;
                    }
                model.gameObject.SetActive(false);
            }
        }
        string Available(int side,int control)
        {
            if (LabelSource!=null) return hands.Armed ? LabelSource(side,control) ?? "" : "";
            if (viewer==null || viewer.SystemCount==0 || !hands.Armed) return "";
            bool holding=grab!=null && grab.IsHolding;
            bool hover=viewer.HoveredEntry!=null;
            if(control==0)return viewer.Pick.WristRow?"Select":holding?"Hold / size part":hover?(viewer.RegionNavigation?"Open region":"Pull part"):"Select";
            if(control==1)return holding||viewer.Pick.Piece!=null?"Move part":"Move whole region";
            if(control==2)return side==0?(holding?"Move part":"Move body"):(holding?"Turn / size part":"Turn / size body");
            if(side==0)return control==3?"Panel":"";
            return control==3?"Hand palette":hover||viewer.LabelPinned?"Pin label":"";

        }
        void LateUpdate()
        {
            if (hands==null) return;
            bool focus=hands.HasInputFocus;
            foreach (var renderer in templateControllers) if (renderer!=null) renderer.forceRenderingOff=true;
            foreach (var item in templateHands) if (item.renderer!=null)
            {
                var state=item.side==0 ? hands.Left : hands.Right;
                item.renderer.forceRenderingOff=!focus || item.side<0 || !state.Tracked || state.Source!=HandSource.Hand;
            }
            var head=HeadRig.FindHeadCamera();
            for (int side=0;side<2;side++)
            {
                var state=side==0 ? hands.Left : hands.Right;
                var model=side==0 ? LeftModel : RightModel;
                bool visible=focus && state.Tracked && state.Source==HandSource.Controller;
                if (model!=null)
                {
                    if (visible)
                    {
                        if (!model.gameObject.activeSelf) model.gameObject.SetActive(true);
                        Animate(animators[side],state);
                    }
                    else if (model.gameObject.activeSelf)
                    {
                        // Reset once while active, then stop touching the Animator.
                        // SetFloat on inactive controller models logs warnings every
                        // frame during hand tracking and while input focus is lost.
                        Animate(animators[side],default);
                        model.gameObject.SetActive(false);
                    }
                }
                for (int control=0;control<5;control++)
                {
                    var label=labels[side,control]; var bone=bones[side,control];
                    if (label==null) continue;
                    var iconF=iconFilters[side,control];
                    if (IconSource!=null && iconF!=null)
                    {
                        string icon=visible && HelpVisible && bone!=null && head!=null && hands.Armed ? IconSource(side,control) ?? "" : "";
                        if (iconF.gameObject.activeSelf!=(icon.Length>0)) iconF.gameObject.SetActive(icon.Length>0);
                        if (icon.Length==0) { label.gameObject.SetActive(false); continue; }
                        bool swatch=icon=="swatch" && SwatchSource!=null;
                        var ir=iconF.GetComponent<MeshRenderer>();
                        if (swatch)
                        {
                            var (sm,mat)=SwatchSource(side,control);
                            if (iconF.sharedMesh!=sm) iconF.sharedMesh=sm;
                            if (ir.sharedMaterial!=mat) ir.sharedMaterial=mat;
                            iconF.transform.localScale=Vector3.one*.016f; iconNames[side,control]=icon;
                        }
                        else if (iconNames[side,control]!=icon || ir.sharedMaterial!=AnatomyCubeIcons.Material)
                        {
                            iconNames[side,control]=icon; iconF.sharedMesh=AnatomyCubeIcons.Single(icon,.016f,AnatomyCubeMenu.PolyProvider,true);
                            ir.sharedMaterial=AnatomyCubeIcons.Material; iconF.transform.localScale=Vector3.one;
                        }
                        float o=side==0 ? -1 : 1;
                        Vector3 off=control switch {
                            0=>new Vector3(0,.008f,.034f),1=>new Vector3(-o*.04f,-.018f,0),
                            2=>new Vector3(-o*.034f,.022f,.014f),3=>new Vector3(o*.041f,.004f,-.018f),
                            _=>new Vector3(o*.041f,.018f,.012f) };
                        Vector3 at=bone.position+model.TransformDirection(off);
                        // Round 16c (owner: "the grab symbol is on the wrong side ... mirrored ... match it with the controller"): the grip
                        // and face-button icons are placed from the model's own geometry, not a guessed side - the grip icon straight out
                        // from the handle through the grip button, a face button's beyond that button as seen from the thumbstick - so
                        // each sits beside its real button on Meta's Touch Plus model, left or right.
                        var stickBone=bones[side,2];
                        if (control==1)
                        {
                            Vector3 d=Vector3.ProjectOnPlane(bone.position-model.position,stickBone!=null ? (stickBone.position-model.position).normalized : model.up);
                            if (d.sqrMagnitude>1e-8f) at=bone.position+d.normalized*.032f;
                        }
                        else if (control==2 && stickBone!=null && bones[side,3]!=null && bones[side,4]!=null)
                        {
                            // The stick's icon beyond the stick, away from the face buttons (on Touch Plus the stick is on the outer side).
                            Vector3 d=Vector3.ProjectOnPlane(bone.position-(bones[side,3].position+bones[side,4].position)*.5f,model.up);
                            if (d.sqrMagnitude>1e-8f) at=bone.position+d.normalized*.026f+Vector3.up*.012f;
                        }
                        else if ((control==3||control==4) && stickBone!=null)
                        {
                            Vector3 d=bone.position-stickBone.position;
                            if (d.sqrMagnitude>1e-8f) at=bone.position+d.normalized*.022f+(head.transform.position-bone.position).normalized*.004f;
                        }
                        var rot=Quaternion.LookRotation(at-head.transform.position,head.transform.up);
                        iconF.transform.rotation=rot;
                        // A provided mesh is centred on the icon's place from its own bounds (a swatch spans the unit cube, a lens wire is centred).
                        iconF.transform.position=swatch && iconF.sharedMesh!=null ? at-rot*(iconF.sharedMesh.bounds.center*.016f) : at;
                        string word=WordSource!=null ? WordSource(side,control) ?? "" : "";
                        label.gameObject.SetActive(word.Length>0);
                        if (word.Length>0)
                        {
                            if (label.text!=word) label.text=word;
                            label.fontSize=4.2f;   // a 4 mm line under the 16 mm icon
                            label.transform.position=at-head.transform.up*.0125f;
                            label.transform.rotation=rot;
                        }
                        continue;
                    }
                    string text=visible && HelpVisible && bone!=null && head!=null ? Available(side,control) : "";
                    label.gameObject.SetActive(text.Length>0);
                    if (text.Length==0) continue;
                    if (label.text!=text) label.text=text;
                    float outward=side==0 ? -1 : 1;
                    Vector3 offset=control switch {
                        0=>new Vector3(0,.008f,.034f),1=>new Vector3(-outward*.042f,-.018f,0),
                        2=>new Vector3(-outward*.036f,.022f,.014f),3=>new Vector3(outward*.043f,.004f,-.018f),
                        _=>new Vector3(outward*.043f,.018f,.012f) };
                    var anchor=side==0 ? hands.LeftAnchor : hands.RightAnchor;
                    label.transform.position=bone.position+model.TransformDirection(offset);
                    label.transform.rotation=Quaternion.LookRotation(label.transform.position-head.transform.position,head.transform.up);
                }
            }
        }
        void OnDisable()
        {
            SetHelpVisible(false);
            if (LeftModel!=null) LeftModel.gameObject.SetActive(false);
            if (RightModel!=null) RightModel.gameObject.SetActive(false);
            foreach (var item in templateHands) if(item.renderer!=null) item.renderer.forceRenderingOff=true;
        }
        void OnDestroy()
        {
            if (LeftModel!=null) Destroy(LeftModel.gameObject);
            if (RightModel!=null) Destroy(RightModel.gameObject);
            foreach (var label in labels) if (label!=null) Destroy(label.gameObject);
        }
    }
}
