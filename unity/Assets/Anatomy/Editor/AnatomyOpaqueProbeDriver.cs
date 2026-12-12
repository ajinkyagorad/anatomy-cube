#if UNITY_EDITOR && ANATOMY_USB_AUTOMATION
using System;using System.Threading.Tasks;using UnityEditor;using UnityEngine;
namespace Anatomy.EditorTools { public static class AnatomyOpaqueProbeDriver {
static Task task; public static bool Tick(AnatomyViewer v){if(task==null)task=Run(v);if(!task.IsCompleted)return false;if(task.IsFaulted){Debug.LogException(task.Exception);EditorApplication.Exit(1);}return true;}
static async Task Run(AnatomyViewer v){float end=Time.realtimeSinceStartup+180;while(v.RegionCatalog==null||v.RegionLoading){if(Time.realtimeSinceStartup>end)throw new TimeoutException();await Task.Yield();}await v.OpenRegionAsync("abdomen-volume");while(v.RegionLoading||!v.GeometryReady){if(Time.realtimeSinceStartup>end)throw new TimeoutException();await Task.Yield();}string evidence=Environment.GetEnvironmentVariable("ANATOMY_OPAQUE_EVIDENCE");await AnatomyUsbOpaqueProbeValidation.Run(v,System.IO.Path.Combine(evidence,"opaque"));var oldMode=v.Surface;float oldOpacity=v.SurfaceOpacity;try{v.SetSurfaceOpacity(.55f);await AnatomyUsbOpaqueProbeValidation.RunTransparent(v,System.IO.Path.Combine(evidence,"transparent"));}finally{v.SetSurfaceOpacity(oldOpacity);v.SetSurfaceMode(oldMode);}}
} }
#endif
