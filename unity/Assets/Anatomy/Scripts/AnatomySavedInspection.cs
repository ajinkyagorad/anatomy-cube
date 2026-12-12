using System;
using System.Threading.Tasks;
using UnityEngine;
namespace Anatomy
{
    public partial class AnatomyViewer
    {
        [Serializable] sealed class Inspection
        {
            public bool development; public int developmentStage; public float developmentWeek;
            public bool movement,movementPaused,movementBones,movementMuscles,movementPaths;
            public float movementAngle,movementFlexor,movementExtensor;public int movementSelection;
            public float kneeAngle,kneeFlexor,kneeExtensor;public int kneeSelection;
            public int movementFormat,movementRegion,movementMotion;
            public string movementMotionId;public float movementDegrees,movementSpeed;public bool movementMuscleLesson,movementKneeLesson;
            public bool wholeParts; public string region; public int style, surface; public float opacity, height, explode;
            public Vector3 position; public Quaternion rotation; public int[] layers;
        }
        public void SaveInspection()
        {
            if(RegionLoading||m_Root==null)return;
            var head=HeadRig.FindHeadCamera();var item=new Inspection
            {
                development=DevelopmentActive,developmentStage=DevelopmentStage,developmentWeek=DevelopmentWeek,
                movement=MovementActive,movementPaused=m_MovementPaused,movementBones=m_MovementBonesVisible,
                movementFormat=2,movementRegion=(int)m_MovementRegion,movementMotion=m_MovementMotion,movementMotionId=MovementMotionId,
                movementDegrees=MovementMotionDegrees,movementSpeed=m_MovementSpeed,
                movementMuscleLesson=m_MovementMuscleLesson,movementKneeLesson=m_MovementKneeLesson,
                movementMuscles=m_MovementMusclesVisible,movementPaths=m_MovementPathsVisible,
                movementAngle=m_MovementDynamics?.AngleRad??0,movementFlexor=m_MovementDynamics?.FlexorExcitation??0,
                movementExtensor=m_MovementDynamics?.ExtensorExcitation??0,movementSelection=m_SelectedMovementMuscle,
                kneeAngle=m_KneeDynamics?.AngleRad??0,kneeFlexor=m_KneeDynamics?.FlexorExcitation??0,
                kneeExtensor=m_KneeDynamics?.ExtensorExcitation??0,kneeSelection=m_SelectedKneeMuscle,
                wholeParts=WholeParts,region=RegionKey,style=(int)Coloring,surface=(int)Surface,opacity=SurfaceOpacity,
                height=BodyHeight,explode=BurstAmount,layers=new int[SystemCount],
                position=head!=null?head.transform.InverseTransformPoint(m_Root.position):m_Root.position,
                rotation=head!=null?Quaternion.Inverse(head.transform.rotation)*m_Root.rotation:m_Root.rotation
            };
            for(int i=0;i<SystemCount;i++)item.layers[i]=(int)LayerState(i);
            PlayerPrefs.SetString("AnatomyXR.Inspection.v1",JsonUtility.ToJson(item));PlayerPrefs.Save();
        }
        public void RestoreInspection(){_ = RestoreInspectionAsync();}
        public async Task RestoreInspectionAsync()
        {
            if(RegionLoading||!PlayerPrefs.HasKey("AnatomyXR.Inspection.v1"))return;
            try
            {
                var item=JsonUtility.FromJson<Inspection>(PlayerPrefs.GetString("AnatomyXR.Inspection.v1"));
                if(item==null)return;
                if(item.movement)
                {
                    // Old motion saves contain an unsupported pose, not anatomical structure data.
                    // Migrate to genuine adult anatomy without restoring simulation or layer indices.
                    item.movement=false;item.development=false;
                    item.region="overview";
                    item.layers=Array.Empty<int>();item.explode=0;
                }
                if(!item.development&&FindRegion(item.region)==null)return;
                DevelopmentPlaying=false;
                bool changed=WholeParts!=item.wholeParts;WholeParts=item.wholeParts;
                if(item.development){await OpenDevelopmentAgeAsync(item.developmentWeek>=21?item.developmentWeek:21+item.developmentStage);if(!DevelopmentActive)return;}
                else await OpenRegionAsync(item.region,true,changed);
                if(this==null)return;
                ResetAll();
                float deadline=Time.realtimeSinceStartup+30;
                while(!GeometryReady){if(this==null||Time.realtimeSinceStartup>deadline)return;await Task.Yield();}
                SetColorMode((ColorMode)Mathf.Clamp(item.style,0,3));SetSurfaceOpacity(item.opacity);SetSurfaceMode((SurfaceMode)Mathf.Clamp(item.surface,0,1));
                SetBodyHeight(item.height);
                var head=HeadRig.FindHeadCamera();SetBodyPose(head!=null?head.transform.TransformPoint(item.position):item.position,head!=null?head.transform.rotation*item.rotation:item.rotation);
                for(int i=0;i<SystemCount && i<(item.layers?.Length??0);i++)SetLayerState(i,(AnatomyLayerState)Mathf.Clamp(item.layers[i],0,2));
                deadline=Time.realtimeSinceStartup+30;
                while(!GeometryReady){if(this==null||Time.realtimeSinceStartup>deadline)return;await Task.Yield();}
                SetRegionExplosion(item.explode);
            }
            catch(Exception e){Debug.LogError("[Anatomy] Saved view could not restore: "+e.Message);}
        }
    }
}
