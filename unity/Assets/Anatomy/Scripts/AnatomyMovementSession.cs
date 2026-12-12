using System;
using UnityEngine;

namespace Anatomy
{
    public partial class AnatomyViewer
    {
        AnatomyMovementBodyView m_MovementBody;
        MovementBodyRegion m_MovementRegion=MovementBodyRegion.WholeBody;
        int m_MovementMotion=-1;
        float m_MovementDegrees,m_MovementPhase,m_MovementSpeed=1f;
        bool m_MovementMuscleLesson,m_MovementKneeLesson;
        public AnatomyMovementBodyView MovementBodyView=>m_MovementBody;
        public MovementBodyRegion SelectedMovementRegion=>m_MovementRegion;
        public int SelectedMovementMotion=>m_MovementMotion;
        public float MovementMotionDegrees=>m_MovementMuscleLesson?(m_MovementDynamics?.AngleRad??0)*Mathf.Rad2Deg:
            m_MovementKneeLesson?(m_KneeDynamics?.AngleRad??0)*Mathf.Rad2Deg:m_MovementDegrees;
        public float MovementSpeed=>m_MovementSpeed;
        public bool MovementMuscleLessonActive=>MovementActive&&m_MovementMuscleLesson;
        public bool MovementKneeLessonActive=>MovementActive&&m_MovementKneeLesson;
        public bool MovementAnyLessonActive=>MovementActive&&(m_MovementMuscleLesson||m_MovementKneeLesson);
        public string MovementMotionId=>m_MovementMotion>=0&&m_MovementMotion<AnatomyMovementBodyView.Motions.Length?AnatomyMovementBodyView.Motions[m_MovementMotion].Id:null;
        public static string MovementRegionName(MovementBodyRegion region)=>region switch
        {
            MovementBodyRegion.Neck=>"Neck",MovementBodyRegion.Torso=>"Torso",
            MovementBodyRegion.RightArm=>"Right arm",MovementBodyRegion.LeftArm=>"Left arm",
            MovementBodyRegion.RightLeg=>"Right leg",MovementBodyRegion.LeftLeg=>"Left leg",_=>"Whole body"
        };
        internal bool TryActivateMovementFigureTarget(WristRowTag tag)
        {
            if(!MovementActive||NavigationBusy||tag==null)return false;
            if(m_MovementBody.TryGetRegionTarget(tag,out var region))
            {SelectMovementRegion(region);return true;}
            int muscle=MovementMuscleLessonActive?m_MovementView.MuscleTargetIndex(tag):
                MovementKneeLessonActive?m_KneeView.MuscleTargetIndex(tag):-1;
            if(muscle<0)return false;
            SelectMovementMuscle(muscle);return true;
        }
        internal void BindMovementRegionTargets(WristRow[] rows){m_MovementBody?.BindRegionTargets(rows);}
        void UpdateMovementRegion()
        {
            RegionKey="movement-"+m_MovementRegion.ToString().ToLowerInvariant();
            CurrentRegion=new AnatomyRegion{key=RegionKey,name=MovementRegionName(m_MovementRegion)+" movement",children=Array.Empty<AnatomyRegionLink>()};
            RegionRevision++;
        }
        public void SelectMovementOnGuide(string key)
        {
            if(!MovementActive||key==null)return;
            var region=AnatomyMovementBodyView.RegionFromGuideKey(key);
            SelectMovementRegion(region==m_MovementRegion?MovementBodyRegion.WholeBody:region);
        }
        public void SelectMovementRegion(MovementBodyRegion region)
        {
            if(!MovementActive||RegionLoading||(int)region<0||(int)region>6)return;
            m_MovementRegion=region;m_MovementMotion=-1;m_MovementDegrees=0;m_MovementPhase=0;
            m_MovementPaused=true;m_MovementMuscleLesson=false;m_MovementKneeLesson=false;
            m_MovementBody.SetElbowDetailVisible(false);m_MovementBody.SetKneeDetailVisible(false);
            m_MovementBody.ResetPose();m_MovementBody.SelectRegion(region);
            m_MovementView?.Root.gameObject.SetActive(false);m_KneeView?.Root.gameObject.SetActive(false);
            UpdateMovementRegion();
        }
        public void SelectMovementMotion(int index)
        {
            if(!MovementActive||RegionLoading||index<0||index>=AnatomyMovementBodyView.Motions.Length)return;
            var motion=AnatomyMovementBodyView.Motions[index];
            m_MovementMuscleLesson=false;m_MovementKneeLesson=false;m_MovementPaused=true;
            m_MovementRegion=motion.Region;m_MovementMotion=index;
            m_MovementDegrees=Mathf.Clamp(0,motion.MinDegrees,motion.MaxDegrees);
            SyncMovementPhase();
            m_MovementBody.SetElbowDetailVisible(false);m_MovementBody.SetKneeDetailVisible(false);
            m_MovementBody.ResetPose();m_MovementBody.SelectRegion(motion.Region);
            m_MovementBody.SetPose(index,m_MovementDegrees);
            m_MovementView?.Root.gameObject.SetActive(false);m_KneeView?.Root.gameObject.SetActive(false);
            UpdateMovementRegion();
        }
        void SyncMovementPhase()
        {
            if(m_MovementMotion<0)return;
            var motion=AnatomyMovementBodyView.Motions[m_MovementMotion];
            float unit=Mathf.InverseLerp(motion.MinDegrees,motion.MaxDegrees,m_MovementDegrees);
            m_MovementPhase=Mathf.Acos(Mathf.Clamp(1-2*unit,-1,1));
        }
        public void SetMovementMotionDegrees(float degrees)
        {
            if(!MovementActive||m_MovementMotion<0||!float.IsFinite(degrees))return;
            if(m_MovementMuscleLesson||m_MovementKneeLesson)return; // source muscle forces own that angle
            var motion=AnatomyMovementBodyView.Motions[m_MovementMotion];
            m_MovementPaused=true;m_MovementDegrees=Mathf.Clamp(degrees,motion.MinDegrees,motion.MaxDegrees);
            SyncMovementPhase();m_MovementBody.SetPose(m_MovementMotion,m_MovementDegrees);
        }
        /// <summary>Direct manual joint pose scrub/drag across kinematic motions and both explicit muscle lessons.</summary>
        public void SetMovementManualPoseDegrees(float degrees)
        {
            if(!MovementActive||RegionLoading||!float.IsFinite(degrees))return;
            if(m_MovementMuscleLesson&&m_MovementDynamics!=null)
            {
                m_MovementPaused=true;
                float clamped=Mathf.Clamp(degrees,0f,130f);
                m_MovementDynamics.Reset(clamped*Mathf.Deg2Rad);
                m_MovementView?.Refresh(true);
                m_MovementBody?.SetArm26Elbow(m_MovementDynamics.AngleRad*Mathf.Rad2Deg);
                return;
            }
            if(m_MovementKneeLesson&&m_KneeDynamics!=null)
            {
                m_MovementPaused=true;
                float clamped=Mathf.Clamp(degrees,0f,115f);
                m_KneeDynamics.Reset(clamped*Mathf.Deg2Rad);
                m_KneeView?.Refresh(true);
                m_MovementBody?.SetGaitKnee(m_KneeDynamics.AngleRad*Mathf.Rad2Deg);
                return;
            }
            if(m_MovementMotion<0&&m_MovementRegion!=MovementBodyRegion.WholeBody)
            {
                for(int i=0;i<AnatomyMovementBodyView.Motions.Length;i++)
                    if(AnatomyMovementBodyView.Motions[i].Region==m_MovementRegion){SelectMovementMotion(i);break;}
            }
            if(m_MovementMotion>=0)SetMovementMotionDegrees(degrees);
        }
        public bool TryGetActiveJointWorldPose(out Vector3 pivotWorld,out Vector3 axisWorld,out Vector3 distalWorld,out float currentDegrees,out float minDegrees,out float maxDegrees)
        {
            pivotWorld=axisWorld=distalWorld=Vector3.zero;currentDegrees=minDegrees=maxDegrees=0f;
            if(!MovementActive||RegionLoading||m_MovementBody==null)return false;
            int motionIdx=m_MovementMuscleLesson?AnatomyMovementBodyView.RightElbowMotionIndex:
                m_MovementKneeLesson?AnatomyMovementBodyView.RightKneeMotionIndex:m_MovementMotion;
            if(motionIdx<0||motionIdx>=AnatomyMovementBodyView.Motions.Length)return false;
            if(!m_MovementBody.GetMotionJointWorldPose(motionIdx,out pivotWorld,out axisWorld,out distalWorld))return false;
            var motion=AnatomyMovementBodyView.Motions[motionIdx];
            currentDegrees=MovementMotionDegrees;
            minDegrees=m_MovementMuscleLesson?0f:m_MovementKneeLesson?0f:motion.MinDegrees;
            maxDegrees=m_MovementMuscleLesson?130f:m_MovementKneeLesson?115f:motion.MaxDegrees;
            return true;
        }
        public void SetMovementSpeed(float speed)
        {if(float.IsFinite(speed))m_MovementSpeed=Mathf.Clamp(speed,.25f,2f);}
        public void SetMovementMuscleLesson(bool active)
        {
            if(!MovementActive||RegionLoading||m_MovementView==null||m_MovementDynamics==null)return;
            if(active==m_MovementMuscleLesson&&!m_MovementKneeLesson)return;
            m_MovementPaused=true;m_MovementMuscleLesson=active;
            if(active){m_MovementKneeLesson=false;m_KneeView?.Root.gameObject.SetActive(false);m_MovementBody.SetKneeDetailVisible(false);}
            m_MovementRegion=MovementBodyRegion.RightArm;
            m_MovementMotion=AnatomyMovementBodyView.RightElbowMotionIndex;
            m_MovementDegrees=0;m_MovementPhase=0;m_MovementBody.ResetPose();m_MovementBody.SelectRegion(m_MovementRegion);
            m_MovementDynamics.Reset();m_MovementBody.SetElbowDetailVisible(active);
            m_MovementView.Root.gameObject.SetActive(active);
            m_MovementView.Visibility(m_MovementBonesVisible,m_MovementMusclesVisible,m_MovementPathsVisible);
            if(active){m_MovementView.Refresh(true);m_MovementBody.SetArm26Elbow(m_MovementDynamics.AngleRad*Mathf.Rad2Deg);}
            else m_MovementBody.SetPose(m_MovementMotion,0);
            UpdateMovementRegion();
        }
        public void SetMovementKneeLesson(bool active)
        {
            if(!MovementActive||RegionLoading||m_KneeView==null||m_KneeDynamics==null)return;
            if(active==m_MovementKneeLesson&&!m_MovementMuscleLesson)return;
            m_MovementPaused=true;m_MovementKneeLesson=active;
            if(active){m_MovementMuscleLesson=false;m_MovementView?.Root.gameObject.SetActive(false);m_MovementBody.SetElbowDetailVisible(false);}
            m_MovementRegion=MovementBodyRegion.RightLeg;
            m_MovementMotion=AnatomyMovementBodyView.RightKneeMotionIndex;
            m_MovementDegrees=0;m_MovementPhase=0;m_MovementBody.ResetPose();m_MovementBody.SelectRegion(m_MovementRegion);
            m_KneeDynamics.Reset();m_MovementBody.SetKneeDetailVisible(active);
            m_KneeView.Root.gameObject.SetActive(active);
            m_KneeView.Visibility(m_MovementBonesVisible,m_MovementMusclesVisible,m_MovementPathsVisible);
            if(active){m_KneeView.Refresh(true);m_MovementBody.SetGaitKnee(m_KneeDynamics.AngleRad*Mathf.Rad2Deg);}
            else m_MovementBody.SetPose(m_MovementMotion,0);
            UpdateMovementRegion();
        }
        void ResetFullBodyMovement()
        {
            if(!MovementActive)return;
            m_MovementDynamics?.Reset();
            m_KneeDynamics?.Reset();
            SelectMovementRegion(MovementBodyRegion.WholeBody);
        }
        void RefreshFullBodyMovement()
        {
            if(!MovementActive)return;
            bool advance=!m_MovementPaused&&!RegionLoading&&m_Hands!=null&&m_Hands.HasInputFocus;
            m_MovementBody.ApplyStyle(Coloring,EffectiveOpacity);
            if(m_MovementMuscleLesson)
            {
                if(advance)m_MovementDynamics.Step(Mathf.Min(Time.unscaledDeltaTime,.1f));
                m_MovementView.ApplyStyle(Coloring,EffectiveOpacity);m_MovementView.Refresh(false);
                m_MovementBody.SetArm26Elbow(m_MovementDynamics.AngleRad*Mathf.Rad2Deg);
            }
            else if(m_MovementKneeLesson)
            {
                if(advance)m_KneeDynamics.Step(Mathf.Min(Time.unscaledDeltaTime,.1f));
                m_KneeView.ApplyStyle(Coloring,EffectiveOpacity);m_KneeView.Refresh(false);
                m_MovementBody.SetGaitKnee(m_KneeDynamics.AngleRad*Mathf.Rad2Deg);
            }
            else if(advance&&m_MovementMotion>=0)
            {
                var motion=AnatomyMovementBodyView.Motions[m_MovementMotion];
                // A four-second eased teaching cycle at 1x; hitch time is bounded.
                m_MovementPhase=Mathf.Repeat(m_MovementPhase+Mathf.Min(Time.unscaledDeltaTime,.1f)*Mathf.PI*.5f*m_MovementSpeed,Mathf.PI*2);
                m_MovementDegrees=Mathf.Lerp(motion.MinDegrees,motion.MaxDegrees,.5f*(1-Mathf.Cos(m_MovementPhase)));
                m_MovementBody.SetPose(m_MovementMotion,m_MovementDegrees);
            }
        }
        internal void RestoreMovementSession(int format,int region,string motionId,int motionIndex,float degrees,float speed,bool muscleLesson,bool kneeLesson=false)
        {
            if(!MovementActive)return;
            if(format<2){SetMovementMuscleLesson(true);return;} // legacy elbow-only inspection
            region=Mathf.Clamp(region,0,6);SelectMovementRegion((MovementBodyRegion)region);
            int resolved=-1;
            if(!string.IsNullOrEmpty(motionId))
                for(int i=0;i<AnatomyMovementBodyView.Motions.Length;i++)
                    if(AnatomyMovementBodyView.Motions[i].Id==motionId){resolved=i;break;}
            // Index is retained only for older v2 saves without an identity string.
            if(string.IsNullOrEmpty(motionId)&&motionIndex>=0&&motionIndex<AnatomyMovementBodyView.Motions.Length)resolved=motionIndex;
            if(resolved>=0&&AnatomyMovementBodyView.Motions[resolved].Region==(MovementBodyRegion)region)
            {SelectMovementMotion(resolved);SetMovementMotionDegrees(float.IsFinite(degrees)?degrees:0);}
            SetMovementSpeed(float.IsFinite(speed)&&speed>0?speed:1);
            if(muscleLesson&&region==(int)MovementBodyRegion.RightArm)SetMovementMuscleLesson(true);
            else if((kneeLesson||muscleLesson)&&region==(int)MovementBodyRegion.RightLeg)SetMovementKneeLesson(true);
        }
    }
}
