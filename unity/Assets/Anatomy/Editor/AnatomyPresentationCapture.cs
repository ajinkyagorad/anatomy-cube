using System;
using System.IO;
using UnityEngine;
using UnityEditor;
namespace Anatomy.EditorTools
{
    public static class AnatomyPresentationCapture
    {
        static int stage,due;
        static bool panelBuilt;
        static string Dir=>Environment.GetEnvironmentVariable("ANATOMY_REGION_EVIDENCE");
        static void Shot(AnatomyViewer v,string name)=>AnatomyStoreCapture.Render(v,Path.Combine(Dir,name+".png"),1200,1200,false,false);
        public static bool Tick(AnatomyViewer v)
        {
            if(v==null||v.RegionLoading||!v.GeometryReady||Time.frameCount<due)return false;
            try {
                if(Environment.GetEnvironmentVariable("ANATOMY_DEVELOPMENT_VALIDATE")=="1")return AnatomyDevelopmentValidation.Tick(v);
                if(Environment.GetEnvironmentVariable("ANATOMY_OPACITY_VALIDATE")=="1")return AnatomyOpacityValidation.Tick(v);
                if(Environment.GetEnvironmentVariable("ANATOMY_WORKBENCH_CAPTURE")=="1")return AnatomyWorkbenchCapture.Tick(v);
                if(Environment.GetEnvironmentVariable("ANATOMY_DASHBOARD_VALIDATE")=="1")return AnatomyDashboardValidation.Tick(v);
                if(Environment.GetEnvironmentVariable("ANATOMY_PANEL_ONLY")=="1")
                {
                    if(stage==0){v.OpenRegion("left-hand");stage++;due=Time.frameCount+12;return false;}
                    if(!panelBuilt){v.GetComponent<AnatomyWristMenu>().ShowView();panelBuilt=true;}return true;
                }
                if(stage==0){v.OpenRegion("left-forearm");}
                if(stage==1){Shot(v,"01-forearm-real-anatomy");v.SetColorMode(ColorMode.Anatomical);}
                if(stage==2){Shot(v,"02-forearm-hologram");v.SetColorMode(ColorMode.Vibrant);}
                if(stage==3){Shot(v,"03-forearm-vibrant");v.SetColorMode(ColorMode.Density);}
                if(stage==4){Shot(v,"04-forearm-density");v.SetColorMode(ColorMode.Solid);v.OpenRegion("brain-complete");}
                if(stage==5){Shot(v,"05-complete-brain");v.SetColorMode(ColorMode.Anatomical);}
                if(stage==6){Shot(v,"06-complete-brain-hologram");v.SetColorMode(ColorMode.Solid);v.OpenRegion("abdomen-right-front-back");}
                if(stage==7){Shot(v,"07-whole-organs-soft-context");v.OpenRegion("left-hand");}
                if(stage==8){Shot(v,"08-hand-whole-anatomy");if(!panelBuilt){v.GetComponent<AnatomyWristMenu>().ShowView();panelBuilt=true;}return true;}
                stage++;due=Time.frameCount+12;return false;
            }catch(Exception e){Debug.LogException(e);EditorApplication.Exit(1);return true;}
        }
    }
}
