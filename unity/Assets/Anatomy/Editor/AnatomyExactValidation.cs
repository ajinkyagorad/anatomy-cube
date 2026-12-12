using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
namespace Anatomy.EditorTools
{
    public static class AnatomyExactValidation
    {
        [Serializable] sealed class Result {public bool passed;public int checks;public List<Row> regions=new List<Row>();}
        [Serializable] sealed class Row {public string key;public int sourceTriangles,renderedTriangles,structures,capTriangles;}
        static System.Threading.Tasks.Task<int> clipTests;static Result report=new Result();static List<string> keys;static int index,stage,due;static int originalCount;static bool done;
        static string Dir=>Environment.GetEnvironmentVariable("ANATOMY_REGION_EVIDENCE");
        static void Check(bool ok,string why){if(!ok)throw new InvalidOperationException("Exact selection: "+why);report.checks++;}
        static readonly HashSet<string> images=new HashSet<string>{"left-palm","left-hand","left-hand-wrist","left-hand-elbow","abdomen-right-front-front","left-palm+left-wrist","left-palm+left-wrist+left-forearm"};
        public static bool Tick(AnatomyViewer v)
        {
            try{return TickInner(v);}catch(Exception e){File.WriteAllText(Path.Combine(Dir,"exact-error.txt"),e.ToString());Debug.LogException(e);UnityEditor.EditorApplication.Exit(1);return false;}
        }
        static bool TickInner(AnatomyViewer v)
        {
            if(done)return true;if(v==null||v.RegionLoading||!v.GeometryReady||Time.frameCount<due)return false;
            if(keys==null)
            {
                if(clipTests==null){clipTests=AnatomyClipValidation.Run();return false;}
                if(!clipTests.IsCompleted)return false;report.checks+=clipTests.GetAwaiter().GetResult();
                Check(!v.WholeParts,"Strict region is default");keys=new List<string>();
                foreach(var r in v.RegionCatalog.regions)if(r.children==null||r.children.Length==0)keys.Add(r.key);
                keys.AddRange(new[]{"left-palm+left-wrist","left-palm+left-wrist+left-forearm","left-hand+left-wrist+left-forearm+left-elbow"});
                string requested=Environment.GetEnvironmentVariable("ANATOMY_EXACT_SETS");if(!string.IsNullOrEmpty(requested))keys=new List<string>(requested.Split(';'));
                Directory.CreateDirectory(Dir);
                Check(AnatomySelectionGuide.Adjacent("left-wrist",new[]{"left-palm"}),"Wrist is offered next to palm");
                Check(!AnatomySelectionGuide.Adjacent("right-wrist",new[]{"left-palm"}),"Other-side wrist is not adjacent");
                v.OpenRegion(keys[0]);return false;
            }
            string key=index<keys.Count?keys[index]:v.RegionKey;
            if(stage==0)
            {
                Check(v.RegionKey==key,"Requested selection loaded "+key);var volumes=AnatomyRegionClip.For(key);int count=0,structures=0,capTriangles=0;
                for(int s=0;s<v.SystemCount;s++)
                {
                    var system=v.SystemAt(s);Check(system.FaceCount>0,"No empty drawable system");count+=system.FaceCount;structures+=system.Structures.Count;capTriangles+=system.RegionCapFaces;
                    foreach(var p in system.Mesh.vertices)if(!AnatomyRegionClip.Contains(p,volumes))throw new InvalidOperationException("Outside selection "+key+": "+p);
                    Check(true,"Every vertex lies inside selected union");
                    foreach(int id in system.TriangleToStructure)if(id<0||id>=system.Structures.Count)throw new InvalidOperationException("Invalid cropped structure owner");
                    Check(true,"Every triangle retains a valid source identity");
                }
                Check(count==v.VisibleTriangleCount,"All cropped geometry visible");originalCount=count;
                report.regions.Add(new Row{key=key,sourceTriangles=v.CurrentRegion.triangles,renderedTriangles=count,structures=structures,capTriangles=capTriangles});
                if(images.Contains(key)&&Environment.GetEnvironmentVariable("ANATOMY_GEOMETRY_ONLY")!="1")
                {
                    AnatomyStoreCapture.Render(v,Path.Combine(Dir,key+"-opaque.png"),1100,1100,false,false);
                    var menu=v.GetComponent<AnatomyWristMenu>();menu.ShowSources();menu.ForceVisible=true;menu.PanelTransform.root.gameObject.SetActive(true);
                    due=Time.frameCount+12;stage=1;return false;
                }
                stage=2;
            }
            if(stage==1)
            {
                var guideMenu=v.GetComponent<AnatomyWristMenu>();AnatomyWorkbenchCapture.Panel(guideMenu,key+"-guide");
                var mini=guideMenu.PanelTransform.Find("Pick a body region");var rotation=mini.localRotation;mini.localRotation*=Quaternion.Euler(0,45,0);AnatomyWorkbenchCapture.Panel(guideMenu,key+"-guide-side");mini.localRotation=rotation;
                v.SetColorMode(ColorMode.Anatomical);AnatomyStoreCapture.Render(v,Path.Combine(Dir,key+"-holo.png"),1100,1100,false,false);v.SetColorMode(ColorMode.Solid);stage=2;
            }
            if(stage==2)
            {
                if(images.Contains(key)){var piece=v.ExtractFromBody(0,0);Check(piece!=null,"Cropped part can be extracted");stage=3;return false;}
                stage=5;
            }
            if(stage==3){Check(v.VisibleTriangleCount<originalCount,"Extracted part removed once");v.ResetAll();stage=4;return false;}
            if(stage==4){Check(v.VisibleTriangleCount==originalCount&&v.ExtractedCount==0,"Reassemble returns cropped geometry exactly");stage=5;}
            if(stage==5)
            {
                File.WriteAllText(Path.Combine(Dir,"exact-progress.json"),JsonUtility.ToJson(report,true));index++;
                if(index<keys.Count){stage=0;v.OpenRegion(keys[index]);return false;}
                // Exercise actual no-text selection operations, not only direct keys.
                v.OpenRegion("left-palm");stage=6;return false;
            }
            if(stage==6){v.SelectOnGuide("left-wrist");stage=7;return false;}
            if(stage==7){Check(v.RegionKey=="left-palm+left-wrist","Touch adjacent adds volume");v.SelectOnGuide("left-wrist");stage=8;return false;}
            if(stage==8){Check(v.RegionKey=="left-palm","Touch selected neighbor removes it");v.SelectOnGuide("right-palm");stage=9;return false;}
            if(stage==9){Check(new HashSet<string>(v.SelectedRegions).SetEquals(new[]{"left-palm","right-palm"}),"Touch distant region adds to the up-to-four selection");v.OpenRegion("left-hand");stage=10;return false;}
            if(stage==10){v.SelectOnGuide("left-palm");stage=11;return false;}
            if(stage==11){Check(v.RegionKey=="left-palm","Touch palm narrows a complete hand");v.SelectOnGuide("left-wrist");stage=12;return false;}
            if(stage==12){v.SelectOnGuide("left-hand");stage=13;return false;}
            if(stage==13){Check(new HashSet<string>(v.SelectedRegions).SetEquals(new[]{"left-wrist","left-hand"}),"Touch fingers expands palm without duplicating it");v.SelectOnGuide("left-palm");stage=14;return false;}
            if(stage==14){Check(new HashSet<string>(v.SelectedRegions).SetEquals(new[]{"left-wrist","left-palm"}),"Narrow hand to palm while retaining wrist");report.passed=true;done=true;File.WriteAllText(Path.Combine(Dir,"exact-validation.json"),JsonUtility.ToJson(report,true));Debug.Log("[AnatomyExactValidation] PASS "+report.checks+" checks, "+report.regions.Count+" sets");return true;}
            return false;
        }
    }
}
