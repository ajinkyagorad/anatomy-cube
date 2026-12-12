using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
namespace Anatomy.EditorTools
{
    public static class AnatomyInitialSelectionValidation
    {
        const BindingFlags F = BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
        [Serializable] sealed class CheckRow { public string name; public bool passed; }
        [Serializable] sealed class Report { public bool passed,physicalQuestTested; public string error; public List<CheckRow> checks=new List<CheckRow>(); }
        static void Check(Report r,bool value,string name){r.checks.Add(new CheckRow{name=name,passed=value});if(!value)throw new InvalidOperationException(name);}
        static async Task Frames(int count){for(int i=0;i<count;i++)await Task.Yield();}
        static async Task Ready(AnatomyViewer v)
        {
            float end=Time.realtimeSinceStartup+120;
            while(v.RegionLoading||!v.GeometryReady||v.DevelopmentGenerating){if(Time.realtimeSinceStartup>end)throw new TimeoutException("Initial-selection viewer readiness");await Task.Yield();}
            await Frames(6);
        }
        static bool HasRow(AnatomyWristMenu menu,string text)
        {
            foreach(var row in (IList)typeof(AnatomyWristMenu).GetField("m_Rows",F).GetValue(menu))
                if((string)row.GetType().GetField("Text",F).GetValue(row)==text)return true;
            return false;
        }
        static bool DetailSliders(AnatomyWristMenu menu)
        {
            if(menu.PanelTransform==null)return false;
            foreach(var label in menu.PanelTransform.GetComponentsInChildren<TextMeshPro>(true))
                if(label.gameObject.activeInHierarchy&&(label.text.StartsWith("Opacity")||label.text.StartsWith("Explode")||label.text.StartsWith("Size")))return true;
            return false;
        }
        static void Pending(Report r,AnatomyViewer v,AnatomyWristMenu menu,string scope)
        {
            Check(r,v.LearningMode==AnatomyLearningMode.AdultAnatomy&&v.RegionKey=="overview"&&v.SelectedRegions.Length==0,scope+": no chosen adult part");
            Check(r,v.Body!=null&&!v.Body.gameObject.activeInHierarchy,scope+": main adult figure is not displayed");
            var guide=menu.PanelTransform==null?null:menu.PanelTransform.Find("Pick a body region");
            Check(r,guide!=null&&guide.gameObject.activeInHierarchy,scope+": existing body-part guide is available");
            Check(r,!HasRow(menu,"REASSEMBLE")&&!HasRow(menu,"CLEAR SELECTION")&&!HasRow(menu,"ALL")&&!DetailSliders(menu),scope+": adult detail controls deferred");
        }
        public static async Task Run(AnatomyViewer viewer,string evidenceDirectory)
        {
            var report=new Report();
            try
            {
                var menu=viewer.GetComponent<AnatomyWristMenu>();
                if(menu==null)throw new InvalidOperationException("Initial-selection menu missing");
                await Ready(viewer);Pending(report,viewer,menu,"Cold startup");
                var dock=menu.PanelTransform;menu.ToggleQuickPalette();await Frames(3);
                Check(report,!menu.QuickPaletteVisible&&menu.PanelTransform==dock&&dock.gameObject.activeInHierarchy,"A recalls one existing selector instead of adult detail palette");
                Pending(report,viewer,menu,"Selector recall");
                foreach(string key in new[]{"right-elbow","system-urinary","brain-complete"})
                {
                    await viewer.OpenRegionAsync(key);await Ready(viewer);
                    Check(report,viewer.RegionKey==key&&!viewer.AdultSelectionPending,key+": explicit adult choice");
                    Check(report,viewer.Body.gameObject.activeInHierarchy,key+": adult geometry displayed");
                    Check(report,HasRow(menu,"REASSEMBLE")&&HasRow(menu,"CLEAR SELECTION")&&DetailSliders(menu),key+": dock gains detail controls");
                    viewer.ClearRegionSelection();await Ready(viewer);Pending(report,viewer,menu,"Clear "+key);
                }
                await viewer.SelectLearningModeAsync(AnatomyLearningMode.Movement);await Ready(viewer);
                Check(report,viewer.MovementActive&&!viewer.AdultSelectionPending&&viewer.Body.gameObject.activeInHierarchy,"Movement keeps complete body visible");
                await viewer.SelectLearningModeAsync(AnatomyLearningMode.FetalBrain);await Ready(viewer);
                Check(report,viewer.DevelopmentActive&&!viewer.AdultSelectionPending&&viewer.Body.gameObject.activeInHierarchy,"Fetal brain remains visible");
                await viewer.SelectLearningModeAsync(AnatomyLearningMode.AdultAnatomy);await Ready(viewer);
                Pending(report,viewer,menu,"Adult reentry");
                report.passed=true;
            }
            catch(Exception error){report.error=error.ToString();throw;}
            finally
            {
                if(!string.IsNullOrEmpty(evidenceDirectory))
                {
                    Directory.CreateDirectory(evidenceDirectory);
                    string file=Path.Combine(evidenceDirectory,"initial-selection-"+DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffffffZ")+".json");
                    using var stream=new FileStream(file,FileMode.CreateNew,FileAccess.Write);
                    using var writer=new StreamWriter(stream);writer.Write(JsonUtility.ToJson(report,true));
                }
            }
        }
    }
}
