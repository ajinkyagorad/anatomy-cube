using System.IO;
using UnityEngine;
namespace Anatomy
{
    // Opt-in, state-change-only telemetry for correlating VrApi samples. No video capture.
    public sealed class AnatomyProfileState:MonoBehaviour
    {
        AnatomyViewer viewer;float next,nextFlag;bool enabledFlag;string last;
        void Awake(){viewer=GetComponent<AnatomyViewer>();}
        void Update()
        {
            if(Time.unscaledTime<next)return;next=Time.unscaledTime+.5f;
            if(Time.unscaledTime>=nextFlag){nextFlag=Time.unscaledTime+5;enabledFlag=File.Exists(Path.Combine(Application.persistentDataPath,"profile.flag"));}
            if(!enabledFlag||viewer==null)return;
            string state=$"region={viewer.RegionKey} loading={viewer.RegionLoading} style={viewer.Coloring} opacity={viewer.EffectiveOpacity:F2} height={viewer.BodyHeight:F2} explode={viewer.BurstAmount:F2} triangles={viewer.VisibleTriangleCount} extent={(viewer.WholeParts?"context":"strict")}";
            if(state==last)return;last=state;Debug.Log("[AnatomyProfile] "+state);
        }
    }
}
