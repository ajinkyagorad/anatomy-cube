using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

namespace Anatomy
{
    // Keep numeric IDs for saved-view compatibility. Movement=2 is retired and unavailable.
    public enum AnatomyLearningMode { AdultAnatomy, FetalBrain, Movement }
    [Serializable] public sealed class MovementMuscleData
    {
        public string id,name;public bool flexor;
        public float maxForce,optimalFiberLength,tendonSlackLength,pennation;
        public float[] lengths,momentArms,paths;
    }
    [Serializable] public sealed class MovementPathData
    {
        public int version,samples,pathPoints;public string license,sourceSha256;
        public float maxAngle,inertia;public float[] elbowPivot,axis,shoulderOffset;
        public MovementMuscleData[] muscles;
        public static Vector3 Vector(float[] a)=>new Vector3(a[0],a[1],a[2]);
        public float Length(int muscle,float q)
        {
            var a=muscles[muscle].lengths;float at=Mathf.Clamp(q/maxAngle*(samples-1),0,samples-1);
            int i=Mathf.Min(Mathf.FloorToInt(at),samples-2);float t=at-i;
            // Cubic Hermite preserves continuous derivative and endpoint slopes.
            float m0=i==0?a[1]-a[0]:(a[i+1]-a[i-1])*.5f;
            float m1=i+1==samples-1?a[i+1]-a[i]:(a[i+2]-a[i])*.5f;
            float t2=t*t,t3=t2*t;
            return (2*t3-3*t2+1)*a[i]+(t3-2*t2+t)*m0+(-2*t3+3*t2)*a[i+1]+(t3-t2)*m1;
        }
        public void Path(int muscle,float q,Vector3[] output)
        {
            float at=Mathf.Clamp(q/maxAngle*(samples-1),0,samples-1);
            int i=Mathf.Min(Mathf.FloorToInt(at),samples-2);float t=at-i;var a=muscles[muscle].paths;
            for(int j=0;j<pathPoints;j++){int p=(i*pathPoints+j)*3,n=p+pathPoints*3;
                output[j]=new Vector3(Mathf.Lerp(a[p],a[n],t),Mathf.Lerp(a[p+1],a[n+1],t),Mathf.Lerp(a[p+2],a[n+2],t));}
        }
        public void Validate()
        {
            if(version!=1||samples!=261||pathPoints!=32||muscles?.Length!=6||license!="CC-BY-3.0"||
                sourceSha256!="e2224d0044eb393b05d64926c3fa1682c451a9adc7f510e5517ef9958d3d41b9"||
                elbowPivot?.Length!=3||axis?.Length!=3||shoulderOffset?.Length!=3||inertia<=0||maxAngle<2.26f||maxAngle>2.27f)
                throw new InvalidOperationException("Unsupported movement model.");
            foreach(var m in muscles)
            {
                if(m.lengths?.Length!=samples||m.paths?.Length!=samples*pathPoints*3||m.momentArms?.Length!=samples)
                    throw new InvalidOperationException("Movement path dimensions differ.");
                foreach(float v in m.paths)if(!float.IsFinite(v))throw new InvalidOperationException("Nonfinite movement path.");
                foreach(float v in m.lengths)if(!float.IsFinite(v)||v<=0)throw new InvalidOperationException("Invalid movement length.");
            }
        }
    }
    [Serializable] public sealed class MovementBoneData {public string name,body;public float[] vertices;public int[] indices;}
    [Serializable] public sealed class MovementBoneSet {public int version;public MovementBoneData[] meshes;}
    /// <summary>Excluded from static font batching because the readout changes during simulation.</summary>
    public sealed class AnatomyLiveLabel : MonoBehaviour {}
    public sealed class AnatomyMovementTarget : MonoBehaviour {}

    public partial class AnatomyViewer
    {
        MovementPathData m_MovementData;MovementBoneSet m_MovementBones;AnatomyMovementView m_MovementView;
        AnatomyElbowDynamics m_MovementDynamics;
        KneePathData m_KneeData;MovementBoneSet m_KneeBones;AnatomyKneeView m_KneeView;
        AnatomyKneeDynamics m_KneeDynamics;
        bool m_MovementPaused=true;int m_SelectedMovementMuscle=3,m_SelectedKneeMuscle=0;
        bool m_MovementBonesVisible=true,m_MovementMusclesVisible=true,m_MovementPathsVisible;
        public static bool IsLearningModeAvailable(AnatomyLearningMode mode) =>
            mode == AnatomyLearningMode.AdultAnatomy || mode == AnatomyLearningMode.FetalBrain;
        public bool MovementActive=>IsLearningModeAvailable(AnatomyLearningMode.Movement)&&m_MovementBody!=null;
        public AnatomyLearningMode LearningMode=>MovementActive?AnatomyLearningMode.Movement:
            DevelopmentActive?AnatomyLearningMode.FetalBrain:AnatomyLearningMode.AdultAnatomy;
        public AnatomyElbowDynamics MovementDynamics=>m_MovementDynamics;
        public MovementPathData MovementData=>m_MovementData;
        public AnatomyKneeDynamics KneeDynamics=>m_KneeDynamics;
        public KneePathData KneeData=>m_KneeData;
        public MovementBoneSet KneeBones=>m_KneeBones;
        public AnatomyKneeView KneeView=>m_KneeView;
        public bool MovementPaused=>m_MovementPaused;
        public int SelectedMovementMuscle=>MovementKneeLessonActive?m_SelectedKneeMuscle:m_SelectedMovementMuscle;
        public int SelectedKneeMuscle=>m_SelectedKneeMuscle;
        public bool MovementBonesVisible=>m_MovementBonesVisible;
        public bool MovementMusclesVisible=>m_MovementMusclesVisible;
        public bool MovementPathsVisible=>m_MovementPathsVisible;
        public string SelectedMovementName=>MovementKneeLessonActive?(m_KneeData?.muscles[m_SelectedKneeMuscle].name??""):(m_MovementData?.muscles[m_SelectedMovementMuscle].name??"");
        public void SelectMovementMuscle(int index)
        {
            if(MovementKneeLessonActive)
            {
                if(index>=0&&index<5){m_SelectedKneeMuscle=index;m_KneeView?.Select(index);}
                return;
            }
            if(index>=0&&index<6){m_SelectedMovementMuscle=index;m_MovementView?.Select(index);}
        }
        public void SelectKneeMuscle(int index){if(index>=0&&index<5){m_SelectedKneeMuscle=index;m_KneeView?.Select(index);}}
        public void SetMovementExcitation(bool flexor,float value)
        {
            if(!float.IsFinite(value))return;value=Mathf.Clamp01(value);
            if(MovementKneeLessonActive)
            {
                if(flexor)m_KneeDynamics.SetFlexorExcitation(value);else m_KneeDynamics.SetExtensorExcitation(value);
                return;
            }
            if(!MovementMuscleLessonActive)return;
            if(flexor)m_MovementDynamics.SetFlexorExcitation(value);else m_MovementDynamics.SetExtensorExcitation(value);
        }
        public void MovementPreset(int preset)
        {
            if(MovementKneeLessonActive)
            {
                if(preset==0)m_KneeDynamics.SetGroupExcitation(.12f,0);
                else if(preset==1)m_KneeDynamics.SetGroupExcitation(0,.12f);
                else if(preset==2)
                {
                    float f=0,e=0;
                    for(int i=0;i<5;i++)
                    {var d=m_KneeData.muscles[i];float fiber=(m_KneeDynamics.Length[i]-d.tendonSlackLength)/(Mathf.Cos(d.pennation)*d.optimalFiberLength);
                        float strength=d.maxForce*Mathf.Exp(-Mathf.Pow((fiber-1)/.45f,2))*Mathf.Cos(d.pennation)*Mathf.Abs(m_KneeDynamics.MomentArm[i]);
                        if(d.flexor)f+=strength;else e+=strength;}
                    float common=Mathf.Min(f,e)*.12f;
                    m_KneeDynamics.SetGroupExcitation(f>0?common/f:0,e>0?common/e:0);
                }
                else m_KneeDynamics.SetGroupExcitation(0,0);
                m_MovementPaused=false;
                return;
            }
            if(!MovementMuscleLessonActive)return;
            if(preset==0)m_MovementDynamics.SetGroupExcitation(.12f,0);
            else if(preset==1)m_MovementDynamics.SetGroupExcitation(0,.12f);
            else if(preset==2)
            {
                // Match opposing torque capacity at the current angle. Both groups remain active.
                float f=0,e=0;
                for(int i=0;i<6;i++)
                {var d=m_MovementData.muscles[i];float fiber=(m_MovementDynamics.Length[i]-d.tendonSlackLength)/(Mathf.Cos(d.pennation)*d.optimalFiberLength);
                    float strength=d.maxForce*Mathf.Exp(-Mathf.Pow((fiber-1)/.45f,2))*Mathf.Cos(d.pennation)*Mathf.Abs(m_MovementDynamics.MomentArm[i]);
                    if(d.flexor)f+=strength;else e+=strength;}
                float common=Mathf.Min(f,e)*.12f;
                m_MovementDynamics.SetGroupExcitation(f>0?common/f:0,e>0?common/e:0);
            }
            else m_MovementDynamics.SetGroupExcitation(0,0);
            m_MovementPaused=false;
        }
        public void ToggleMovementPause(){if(MovementActive&&(m_MovementMuscleLesson||m_MovementKneeLesson||m_MovementMotion>=0))m_MovementPaused=!m_MovementPaused;}
        public void ResetMovement(){if(MovementActive)ResetFullBodyMovement();else{m_MovementDynamics?.Reset();m_KneeDynamics?.Reset();m_MovementPaused=true;}}
        public void ToggleMovementVisibility(int layer)
        {
            if(layer==0)m_MovementBonesVisible=!m_MovementBonesVisible;
            if(layer==1)m_MovementMusclesVisible=!m_MovementMusclesVisible;
            if(layer==2)m_MovementPathsVisible=!m_MovementPathsVisible;
            m_MovementView?.Visibility(m_MovementBonesVisible,m_MovementMusclesVisible,m_MovementPathsVisible);
            m_KneeView?.Visibility(m_MovementBonesVisible,m_MovementMusclesVisible,m_MovementPathsVisible);
        }
        public static AnatomyLearningMode AdjacentLearningMode(AnatomyLearningMode current,int direction)
        {
            // Cycle supported topics only; retired saved IDs normalize to adult anatomy.
            int index=current==AnatomyLearningMode.FetalBrain?1:0;
            if(direction!=0)index=1-index;
            return (AnatomyLearningMode)index;
        }
        public void CycleLearningMode(int direction)
        {
            _=SelectLearningModeAsync(AdjacentLearningMode(RequestedLearningMode??LearningMode,direction));
        }
        async Task SelectLearningModeImmediateAsync(AnatomyLearningMode mode)
        {
            if(!IsLearningModeAvailable(mode)||m_Root==null||mode==LearningMode)return;
            var position=m_Root.position;var rotation=m_Root.rotation;float height=BodyHeight,yaw=Yaw;
            var color=Coloring;float opacity=EffectiveOpacity;
            if(mode==AnatomyLearningMode.FetalBrain)await OpenDevelopmentAgeAsync(DevelopmentWeek);
            else await OpenRegionAsync(m_AdultRegion,false);
            if(this==null||LearningMode!=mode)return;
            Yaw=yaw;SetBodyPose(position,rotation);SetBodyHeight(height);SetColorMode(color);SetSurfaceOpacity(opacity);
        }
        public Task OpenMovementAsync()
        {
            // Do not construct the rejected skin rig or source-path demonstration views.
            // Keeping this entry point rejects legacy callers without reactivating deformation.
            if(!TopicNavigationBusy)ReportLearningNavigationError("Motion has been removed. Choose Human anatomy or Fetal brain.");
            return Task.CompletedTask;
        }
        void DisposeMovement(){m_MovementPaused=true;m_MovementView?.Dispose();m_MovementView=null;m_KneeView?.Dispose();m_KneeView=null;m_MovementBody?.Dispose();m_MovementBody=null;m_MovementMuscleLesson=false;m_MovementKneeLesson=false;}
        void UpdateMovement()
        {
            // Dispose any old in-memory view after an Editor domain transition; never animate it.
            if(m_MovementBody!=null)DisposeMovement();
        }
        void NormaliseMovement()
        {
            m_Root.localScale=Vector3.one*(Mathf.Max(BodyHeight,.05f)/m_MovementBody.ReferenceExtent);
            m_MovementBody.Root.localPosition=-m_MovementBody.ReferenceBounds.center;
        }
        internal void BindMovementTargets(WristRow[] rows){if(MovementKneeLessonActive)m_KneeView?.BindTargets(rows);else m_MovementView?.BindTargets(rows);}
        internal void BindKneeTargets(WristRow[] rows){m_KneeView?.BindTargets(rows);}
        public int MovementTriangleCount=>(m_MovementBody?.VisibleTriangles??0)+(MovementMuscleLessonActive?(m_MovementView?.VisibleTriangles??0):0)+(MovementKneeLessonActive?(m_KneeView?.VisibleTriangles??0):0);
        public int MovementRendererCount=>(m_MovementBody?.VisibleRenderers??0)+(MovementMuscleLessonActive?(m_MovementView?.VisibleRenderers??0):0)+(MovementKneeLessonActive?(m_KneeView?.VisibleRenderers??0):0);

        // ---- Real Z-Anatomy Origin-Insertion Biomechanical Joint Action Mode ----
        public bool BiomechanicsActive { get; private set; }
        public bool BiomechanicsTransitionBusy { get; private set; }
        public BiomechanicsJointId ActiveBiomechanicsJoint { get; private set; } = BiomechanicsJointId.Elbow;
        public BiomechanicsJointSpec CurrentBiomechanicsSpec => BiomechanicsCatalog[(int)ActiveBiomechanicsJoint];
        public float BiomechanicsPhase { get; private set; } = 0.78f;
        /// <summary>The joint angle actually shown: flexion, abduction or mouth opening from the anatomical position.</summary>
        public float BiomechanicsDegrees => ArticAngleFor(BiomechanicsPhase);
        public float BiomechanicsAgonistActivation => Mathf.Clamp01(BiomechanicsPhase);
        public float BiomechanicsAntagonistActivation => Mathf.Clamp01(1f - BiomechanicsPhase);
        public int BiomechanicsLessonStep { get; private set; }
        public bool BiomechanicsPlaying { get; private set; }
        public bool BiomechanicsVectorsVisible { get; private set; } = true;
        public int BiomechanicsMatchedAgonistCount { get; private set; }
        public int BiomechanicsMatchedAntagonistCount { get; private set; }
        public int BiomechanicsMatchedOriginCount { get; private set; }
        public int BiomechanicsMatchedInsertionCount { get; private set; }
        public Vector3 BiomechanicsPivotLocal { get; private set; }
        public Vector3 BiomechanicsAgonistOriginLocal { get; private set; }
        public Vector3 BiomechanicsAgonistBellyLocal { get; private set; }
        public Vector3 BiomechanicsAgonistInsertionLocal { get; private set; }
        public Vector3 BiomechanicsAntagonistOriginLocal { get; private set; }
        public Vector3 BiomechanicsAntagonistBellyLocal { get; private set; }
        public Vector3 BiomechanicsAntagonistInsertionLocal { get; private set; }

        Transform m_BiomechanicsOverlayRoot;
        LineRenderer m_BioPivotLine, m_BioOriginRing, m_BioInsertionRing, m_BioAntOriginRing, m_BioAntInsertionRing;
        LineRenderer m_BioAgonistVector, m_BioAgonistChevron, m_BioAntagonistVector, m_BioAntagonistChevron;
        float m_BiomechanicsPlayTimer;
        Vector3 m_BioPivotMesh, m_BioAgoOrigMesh, m_BioAgoBellyMesh, m_BioAgoInsMesh;
        Vector3 m_BioAntOrigMesh, m_BioAntBellyMesh, m_BioAntInsMesh;

        public static readonly BiomechanicsJointSpec[] BiomechanicsCatalog = new[]
        {
            new BiomechanicsJointSpec(
                BiomechanicsJointId.Elbow,
                "ELBOW",
                "Elbow Flexion / Extension",
                "right-elbow",
                "Humero-ulnar & humeroradial hinge joint (ginglymus)",
                "Flexion",
                "Extension",
                0f, 135f,
                Vector3.right,
                "Articular capsule of elbow joint",
                "Biceps brachii (long/short) & Brachialis",
                "Triceps brachii (long, lateral & medial)",
                new[] { "Humerus", "Radius", "Ulna" },
                new[] { "Articular capsule of elbow joint", "Radial collateral ligament", "Ulnar collateral ligament", "Annular ligament of radius", "Quadrate ligament" },
                new[] { "Long head of biceps brachii", "Short head of biceps brachii", "Brachialis muscle" },
                new[] { "Medial head of triceps brachii", "Lateral head of triceps brachii", "Long head of triceps brachii" },
                new[] { "Brachialis muscle.or", "Pronator teres.or" },
                new[] { "Supinator.or" },
                new[] { "Medial head of triceps brachii.or", "Anconeus muscle.or" },
                new[] { "Triceps brachii muscle.er", "Anconeus muscle.er" },
                "Anterior distal humerus (Brachialis.or) & supraglenoid/coracoid",
                "Radial tuberosity, ulnar coronoid & olecranon (Triceps.er)",
                new[]
                {
                    "STEP 1/4 · HUMERO-ULNAR HINGE PIVOT & CAPSULE",
                    "STEP 2/4 · BONY ORIGIN (.OR) & INSERTION (.ER) FOOTPRINTS",
                    "STEP 3/4 · AGONIST CONCENTRIC FLEXION (BICEPS & BRACHIALIS)",
                    "STEP 4/4 · ANTAGONIST EXTENSION & RECIPROCAL LENGTHENING"
                },
                new[]
                {
                    "The trochlea of Humerus.r articulates with the trochlear notch of Ulna.r along a transverse hinge axis stabilized by radial and ulnar collateral ligaments.",
                    "Gold footprints (.or) mark proximal fixed origins on Humerus.r; Silver footprints (.er) mark distal mobile insertions on the radial tuberosity, coronoid and olecranon.",
                    "Active contraction of Biceps brachii and Brachialis generates an anterior tension vector from radial tuberosity/coronoid toward Humerus.r, flexing the forearm.",
                    "Reciprocal contraction of Triceps brachii pulls Triceps brachii muscle.er on the olecranon posteriorly while anterior flexors undergo controlled lengthening."
                },
                new[] { 0.45f, 0.55f, 0.88f, 0.12f }),

            new BiomechanicsJointSpec(
                BiomechanicsJointId.Knee,
                "KNEE",
                "Knee Extension / Flexion",
                "right-knee",
                "Femorotibial bicondylar hinge & patellofemoral joint",
                "Extension",
                "Flexion",
                0f, 125f,
                Vector3.right,
                "Articular capsule of knee joint",
                "Quadriceps femoris (Rectus & Vasti)",
                "Hamstrings (Biceps femoris & Semimembranosus)",
                new[] { "Femur", "Tibia", "Fibula", "Patella" },
                new[] { "Articular capsule of knee joint", "Medial meniscus", "Lateral meniscus", "Anterior cruciate ligament", "Posterior cruciate ligament", "tibial collateral ligament" },
                new[] { "Rectus femoris muscle", "Vastus lateralis muscle", "Vastus medialis muscle", "Vastus intermedius muscle" },
                new[] { "Long head of biceps femoris", "Short head of biceps femoris", "Semimembranosus muscle", "Semitendinosus muscle" },
                new[] { "Vastus medialis muscle.or", "Patellar ligament.or" },
                new[] { "Quadriceps femoris muscle.er", "Patellar ligament.er" },
                new[] { "Gastrocnemius lateralis muscle.or", "Plantaris muscle.or" },
                new[] { "Biceps femoris muscle.er", "Semimembranosus muscle.er" },
                "Femoral shaft / linea aspera (Vastus.or) & patellar apex",
                "Patella base (Quadriceps.er), tibial tuberosity & fibular head",
                new[]
                {
                    "STEP 1/4 · FEMOROTIBIAL CONDYLAR PIVOT & MENISCI",
                    "STEP 2/4 · QUADRICEPS & HAMSTRING INSERTION FOOTPRINTS",
                    "STEP 3/4 · AGONIST EXTENSION VIA PATELLAR SESAMOID PULLEY",
                    "STEP 4/4 · ANTAGONIST HAMSTRING FLEXION & TIBIAL GLIDE"
                },
                new[]
                {
                    "Femoral condyles roll and glide on the tibial plateau across the menisci, guided by the anterior and posterior cruciate ligaments and collateral ligaments.",
                    "Quadriceps femoris.er inserts on Patella.r and transmits force via Patellar ligament.er to the tibial tuberosity; Biceps femoris.er inserts on Fibula.r.",
                    "Concentric Quadriceps contraction pulls Patella.r superiorly across the femoral trochlea, increasing the extensor moment arm to extend Tibia.r.",
                    "Posterior Hamstrings (Biceps femoris, Semimembranosus, Semitendinosus) pull the proximal tibia and fibula posteriorly to flex the knee while Quadriceps lengthens."
                },
                new[] { 0.45f, 0.55f, 0.88f, 0.12f }),

            new BiomechanicsJointSpec(
                BiomechanicsJointId.Shoulder,
                "SHOULDER",
                "Shoulder Abduction / Adduction",
                "right-upper-arm",
                "Glenohumeral multiaxial ball-and-socket joint",
                "Abduction",
                "Adduction",
                0f, 120f,
                Vector3.forward,
                "Articular capsule of glenohumeral joint",
                "Deltoid (acromial/clavicular/spinal) & Supraspinatus",
                "Latissimus dorsi, Pectoralis major & Subscapularis",
                new[] { "Clavicle", "Scapula", "Humerus" },
                new[] { "Articular capsule of glenohumeral joint", "Glenoid labrum", "Superior glenohumeral ligament", "Middle glenohumeral ligament", "Inferior glenohumeral ligament", "Coracohumeral ligament" },
                new[] { "Acromial part of deltoid muscle", "Clavicular part of deltoid muscle", "Scapular spinal part of deltoid muscle", "Supraspinatus muscle" },
                new[] { "Latissimus dorsi muscle", "Clavicular head of pectoralis major muscle", "Sternocostal head of pectoralis major muscle", "Subscapularis muscle" },
                new[] { "Acromial part of deltoid muscle.or", "Clavicular part of deltoid muscle.or", "Scapular spinal part of deltoid muscle.or" },
                new[] { "Supraspinatus muscle.er", "Teres minor muscle.er" },
                new[] { "Coracobrachialis.or", "Lateral head of triceps brachii.or" },
                new[] { "Pectoralis major muscle.er", "Subscapularis muscle.er" },
                "Acromion, lateral clavicle & scapular spine (Deltoid.or)",
                "Greater tubercle (Supraspinatus.er), deltoid tuberosity & Pectoralis.er",
                new[]
                {
                    "STEP 1/4 · GLENOHUMERAL HEAD PIVOT & LABRUM",
                    "STEP 2/4 · SCAPULAR/CLAVICULAR ORIGINS & HUMERAL TUBERCLES",
                    "STEP 3/4 · AGONIST ABDUCTION (SUPRASPINATUS & DELTOID)",
                    "STEP 4/4 · ANTAGONIST ADDUCTION (PECTORALIS & LATISSIMUS)"
                },
                new[]
                {
                    "The spherical head of Humerus.r rotates within the glenoid cavity of Scapula.r, deepened by the glenoid labrum and glenohumeral ligaments.",
                    "Deltoid origins (.or) wrap the lateral clavicle, acromion and scapular spine; Supraspinatus.er, Subscapularis.er and Pectoralis.er anchor on proximal Humerus.r.",
                    "Supraspinatus initiates abduction and compresses the humeral head while multipennate Acromial deltoid fibers generate high superior-medial abduction torque.",
                    "Pectoralis major and Latissimus dorsi pull the intertubercular crest of Humerus.r medially and inferiorly toward the trunk as the superior abductors lengthen."
                },
                new[] { 0.45f, 0.55f, 0.88f, 0.12f }),

            new BiomechanicsJointSpec(
                BiomechanicsJointId.Jaw,
                "JAW",
                "Jaw Elevation / Depression",
                "right-jaw-front",
                "Temporomandibular ginglymoarthrodial mandibular joint",
                "Elevation",
                "Depression",
                0f, 32f,
                Vector3.right,
                "Mandible",
                "Masseter (superficial & deep) & Medial pterygoid",
                "Suprahyoids (Digastric, Mylohyoid & Geniohyoid)",
                new[] { "Maxilla", "Palatine bone", "Mandible", "Hyoid bone" },
                new[] { "Stylohyoid ligament", "Median thyrohyoid ligament" },
                new[] { "Superficial part of masseter", "Deep part of masseter", "Medial pterygoid muscle" },
                new[] { "Anterior belly of digastric muscle", "Geniohyoid muscle", "Mylohyoid muscle" },
                new[] { "Buccinator muscle.or" },
                new[] { "Masseter.er", "Medial pterygoid muscle.er" },
                new[] { "Mylohyoid muscle.or", "Geniohyoid muscle.or", "Anterior belly of digastric muscle.er" },
                new[] { "Geniohyoid muscle.er", "Mylohyoid muscle.er" },
                "Zygomatic arch, pterygoid plate & mandibular mylohyoid line (.or)",
                "Mandibular angle/ramus (Masseter.er, Pterygoid.er) & hyoid body (.er)",
                new[]
                {
                    "STEP 1/4 · MANDIBULAR CONDYLE PIVOT & HYOID SUSPENSION",
                    "STEP 2/4 · RAMUS INSERTIONS (.ER) & SUPRAHYOID ORIGINS (.OR)",
                    "STEP 3/4 · AGONIST ELEVATION / OCCLUSION (MASSETER & PTERYGOID)",
                    "STEP 4/4 · ANTAGONIST MANDIBULAR DEPRESSION (SUPRAHYOIDS)"
                },
                new[]
                {
                    "The Mandible rotates around a transverse intercondylar axis and translates anteriorly during jaw opening, with Hyoid bone stabilized inferiorly.",
                    "Masseter.er and Medial pterygoid.er form a muscular sling on the lateral and medial mandibular angle; Mylohyoid.or and Geniohyoid.or attach along the inner mandible.",
                    "Bilateral contraction of Masseter and Medial pterygoid generates a powerful superior-anterior tension vector elevating the Mandible into dental occlusion.",
                    "With Hyoid bone anchored, Digastric, Mylohyoid and Geniohyoid pull the anterior mandibular symphysis inferiorly and posteriorly to depress the jaw."
                },
                new[] { 0.45f, 0.55f, 0.88f, 0.12f })
        };

        public void OpenBiomechanicsJoint(BiomechanicsJointId joint)
        {
            BiomechanicsTransitionBusy = true;
            _ = OpenBiomechanicsJointAsync(joint);
        }

        public async Task OpenBiomechanicsJointAsync(BiomechanicsJointId joint)
        {
            BiomechanicsTransitionBusy = true;
            try
            {
                while (this != null && (RegionLoading || TopicNavigationBusy || m_Root == null))
                    await Task.Yield();
                if (this == null) return;

                int idx = Mathf.Clamp((int)joint, 0, BiomechanicsCatalog.Length - 1);
                var spec = BiomechanicsCatalog[idx];

                if (LearningMode != AnatomyLearningMode.AdultAnatomy)
                    await SelectLearningModeAsync(AnatomyLearningMode.AdultAnatomy);
                while (this != null && (RegionLoading || TopicNavigationBusy))
                    await Task.Yield();
                if (this == null) return;

                if (RegionKey != spec.RegionKey || AdultSelectionPending || m_Slots.Count == 0)
                    await OpenRegionAsync(spec.RegionKey, remember: false, reload: false);
                while (this != null && RegionLoading)
                    await Task.Yield();
                if (this == null) return;

                ActiveBiomechanicsJoint = spec.Id;
                MacroOrganFocusActive = false;
                ActiveMacroOrgan = MacroOrganId.None;
                BiomechanicsActive = true;
                BiomechanicsPlaying = false;
                BiomechanicsLessonStep = 0;
                BiomechanicsPhase = 0.78f;
                CoveringFasciaVisible = false;

                for (int i = 0; i < m_Slots.Count; i++)
                {
                    int src = AnatomyFunction.SourceIndex(m_Slots[i].Mesh.SystemName);
                    bool show = src >= 1 && src <= 4;
                    SetLayerState(i, show ? AnatomyLayerState.Active : AnatomyLayerState.Hidden);
                }

                SetSurfaceMode(SurfaceMode.Opaque);
                ComputeBiomechanicsLandmarks();
                ApplyFunctionalFilter();
                NormaliseScale();
                ComputeBiomechanicsLandmarks();
                ApplyBiomechanicsArticulation();
                ApplyBiomechanicsPalette();
                EnsureBiomechanicsOverlay();
                RefreshBiomechanicsOverlay();

                float waitDeadline = Time.realtimeSinceStartup + 30f;
                while (this != null && !GeometryReady && Time.realtimeSinceStartup < waitDeadline)
                    await Task.Yield();
                if (this != null && BiomechanicsActive)
                {
                    ApplyBiomechanicsArticulation();
                    RefreshBiomechanicsOverlay();
                }
            }
            finally
            {
                BiomechanicsTransitionBusy = false;
            }
        }

        public void CloseBiomechanicsMode()
        {
            if (!BiomechanicsActive) return;
            BiomechanicsActive = false;
            BiomechanicsPlaying = false;
            RestoreNeutralSlotVertices();
            DisposeBiomechanicsOverlay();
            CoveringFasciaVisible = true;
            ApplyFunctionalFilter();
            NormaliseScale();
            ApplyColorMode();
        }

        void ClearBiomechanicsOnReset()
        {
            BiomechanicsActive = false;
            BiomechanicsPlaying = false;
            MacroOrganFocusActive = false;
            ActiveMacroOrgan = MacroOrganId.None;
            RestoreNeutralSlotVertices();
            DisposeBiomechanicsOverlay();
            DisposeWireframeOverlays();
        }

        public void SetBiomechanicsPhase(float phase, bool stopPlayback = true)
        {
            if (!float.IsFinite(phase)) return;
            if (stopPlayback) BiomechanicsPlaying = false;
            BiomechanicsPhase = Mathf.Clamp01(phase);
            if (!BiomechanicsActive) return;
            ApplyBiomechanicsArticulation();
            ApplyBiomechanicsPalette();
            RefreshBiomechanicsOverlay();
        }

        public void TriggerBiomechanicsAction(bool agonist)
        {
            BiomechanicsPlaying = false;
            BiomechanicsLessonStep = agonist ? 2 : 3;
            SetBiomechanicsPhase(agonist ? 0.88f : 0.12f, stopPlayback: true);
            if (Surface != SurfaceMode.Opaque && !WireframeMode) SetSurfaceMode(SurfaceMode.Opaque);
        }

        public void ToggleBiomechanicsPlay()
        {
            if (!BiomechanicsActive) return;
            BiomechanicsPlaying = !BiomechanicsPlaying;
            if (BiomechanicsPlaying)
                m_BiomechanicsPlayTimer = Mathf.Asin(Mathf.Clamp(BiomechanicsPhase * 2f - 1f, -1f, 1f));
        }

        public void SetBiomechanicsLessonStep(int step)
        {
            var spec = CurrentBiomechanicsSpec;
            BiomechanicsLessonStep = Mathf.Clamp(step, 0, spec.StepTitles.Length - 1);
            BiomechanicsPlaying = false;
            float targetPhase = spec.StepTargetPhases[BiomechanicsLessonStep];
            BiomechanicsPhase = Mathf.Clamp01(targetPhase);
            if (!BiomechanicsActive) return;
            if (!WireframeMode)
            {
                if (BiomechanicsLessonStep == 1)
                    SetSurfaceOpacity(0.42f);
                else
                    SetSurfaceMode(SurfaceMode.Opaque);
            }
            ApplyBiomechanicsArticulation();
            ApplyBiomechanicsPalette();
            RefreshBiomechanicsOverlay();
        }

        public void StepBiomechanicsLesson(int delta)
        {
            int count = CurrentBiomechanicsSpec.StepTitles.Length;
            int next = (BiomechanicsLessonStep + delta % count + count) % count;
            SetBiomechanicsLessonStep(next);
        }

        public void ToggleBiomechanicsVectors()
        {
            BiomechanicsVectorsVisible = !BiomechanicsVectorsVisible;
            RefreshBiomechanicsOverlay();
        }

        public bool FocusBiomechanicsRole(int role)
        {
            if (!BiomechanicsActive || m_Slots.Count == 0) return false;
            BiomechanicsMuscleRole wanted = role switch
            {
                0 => BiomechanicsMuscleRole.Origin,
                1 => BiomechanicsMuscleRole.Insertion,
                2 => BiomechanicsMuscleRole.Agonist,
                _ => BiomechanicsMuscleRole.Antagonist
            };
            var spec = CurrentBiomechanicsSpec;
            int bestSys = -1, bestId = -1;
            for (int s = 0; s < m_Slots.Count; s++)
            {
                var slot = m_Slots[s];
                if (slot.Presentation == AnatomyLayerState.Hidden) continue;
                int src = AnatomyFunction.SourceIndex(slot.Mesh.SystemName);
                if ((wanted == BiomechanicsMuscleRole.Origin || wanted == BiomechanicsMuscleRole.Insertion) && src != 2) continue;
                if ((wanted == BiomechanicsMuscleRole.Agonist || wanted == BiomechanicsMuscleRole.Antagonist) && src != 4) continue;
                for (int i = 0; i < slot.Count; i++)
                {
                    if (i < slot.FilteredOut.Length && slot.FilteredOut[i]) continue;
                    string sName = slot.Mesh.Structures[i].name;
                    if (ClassifyBiomechanicsStructure(slot.Mesh.SystemName, sName) != wanted) continue;
                    bestSys = s;
                    bestId = i;
                    if (wanted == BiomechanicsMuscleRole.Origin && MatchesAny(sName, spec.AgonistOriginSubstrings))
                        return SelectStructureByCentroid(bestSys, bestId, isolate: false, pin: true);
                    if (wanted == BiomechanicsMuscleRole.Insertion && (MatchesAny(sName, spec.AgonistInsertionSubstrings) || MatchesAny(sName, spec.AntagonistInsertionSubstrings)))
                        return SelectStructureByCentroid(bestSys, bestId, isolate: false, pin: true);
                    if (wanted == BiomechanicsMuscleRole.Agonist || wanted == BiomechanicsMuscleRole.Antagonist)
                        return SelectStructureByCentroid(bestSys, bestId, isolate: false, pin: true);
                }
            }
            return bestSys >= 0 && SelectStructureByCentroid(bestSys, bestId, isolate: false, pin: true);
        }

        static bool MatchesAny(string name, string[] substrings)
        {
            if (string.IsNullOrEmpty(name) || substrings == null) return false;
            for (int i = 0; i < substrings.Length; i++)
                if (!string.IsNullOrEmpty(substrings[i]) &&
                    name.IndexOf(substrings[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            return false;
        }

        public BiomechanicsMuscleRole ClassifyBiomechanicsStructure(string systemName, string structureName)
        {
            if (string.IsNullOrEmpty(systemName) || string.IsNullOrEmpty(structureName))
                return BiomechanicsMuscleRole.Unrelated;
            var spec = CurrentBiomechanicsSpec;
            int src = AnatomyFunction.SourceIndex(systemName);
            if (src == 1) return BiomechanicsMuscleRole.Bone;
            if (src == 3) return BiomechanicsMuscleRole.Capsule;
            if (src == 2)
            {
                if (MatchesAny(structureName, spec.AgonistInsertionSubstrings) ||
                    MatchesAny(structureName, spec.AntagonistInsertionSubstrings) ||
                    structureName.EndsWith(".er", StringComparison.OrdinalIgnoreCase) ||
                    structureName.EndsWith(".el", StringComparison.OrdinalIgnoreCase))
                    return BiomechanicsMuscleRole.Insertion;
                return BiomechanicsMuscleRole.Origin;
            }
            if (src == 4)
            {
                if (MatchesAny(structureName, spec.AgonistMuscleSubstrings))
                    return BiomechanicsMuscleRole.Agonist;
                if (MatchesAny(structureName, spec.AntagonistMuscleSubstrings))
                    return BiomechanicsMuscleRole.Antagonist;
                return BiomechanicsMuscleRole.Unrelated;
            }
            return BiomechanicsMuscleRole.Unrelated;
        }

        bool IsBiomechanicsFilteredOut(string systemName, string structureName)
        {
            if (!BiomechanicsActive || string.IsNullOrEmpty(systemName)) return false;
            int src = AnatomyFunction.SourceIndex(systemName);
            if (src == 4)
            {
                var role = ClassifyBiomechanicsStructure(systemName, structureName);
                return role != BiomechanicsMuscleRole.Agonist && role != BiomechanicsMuscleRole.Antagonist;
            }
            return false;
        }

        void ApplyBiomechanicsArticulation()
        {
            if (!BiomechanicsActive || m_Slots.Count == 0) return;

            // Bones turn rigidly about the hinge; muscles shorten or lengthen along their
            // lines of action (AnatomyJointArticulation). The vertex shader does the work.
            float angle = ArticAngleFor(BiomechanicsPhase);
            UpdateArticulation(angle);
            Quaternion q = Quaternion.AngleAxis(angle, m_ArticAxis);
            Vector3 pivot = m_BioPivotMesh;
            Vector3 agoIns = pivot + q * (m_BioAgoInsMesh - pivot);
            Vector3 antIns = pivot + q * (m_BioAntInsMesh - pivot);

            BiomechanicsPivotLocal = pivot + m_LayoutOffset;
            BiomechanicsAgonistOriginLocal = m_BioAgoOrigMesh + m_LayoutOffset;
            BiomechanicsAntagonistOriginLocal = m_BioAntOrigMesh + m_LayoutOffset;
            BiomechanicsAgonistInsertionLocal = agoIns + m_LayoutOffset;
            BiomechanicsAntagonistInsertionLocal = antIns + m_LayoutOffset;
            BiomechanicsAgonistBellyLocal = Vector3.Lerp(m_BioAgoOrigMesh, agoIns, .5f) + m_LayoutOffset;
            BiomechanicsAntagonistBellyLocal = Vector3.Lerp(m_BioAntOrigMesh, antIns, .5f) + m_LayoutOffset;
        }

        void RestoreNeutralSlotVertices()
        {
            DisposeArticulation(restoreColliders: true);
            for (int s = 0; s < m_Slots.Count; s++)
            {
                var slot = m_Slots[s];
                if (slot?.Mesh?.Mesh == null) continue;
                if (slot.Root != null && m_WireframeFilters.TryGetValue(slot.Root, out var wf) &&
                    wf != null && wf.sharedMesh != null && wf.sharedMesh.vertexCount == slot.Mesh.Mesh.vertexCount)
                {
                    wf.sharedMesh.vertices = slot.Mesh.Mesh.vertices;
                    wf.sharedMesh.RecalculateBounds();
                }
            }
        }

        void ApplyBiomechanicsPalette()
        {
            if (!BiomechanicsActive || m_Slots.Count == 0) return;
            float ago = BiomechanicsAgonistActivation;
            float ant = BiomechanicsAntagonistActivation;

            // Physiologically grounded contraction / lengthening colors:
            // Agonist scales from resting striated crimson to active concentric contraction vermilion-amber.
            // Antagonist scales between passive eccentric lengthening warm rose-taupe and active reverse contraction coral-amber.
            Color boneColor = new Color(0.90f, 0.86f, 0.78f, 1f);
            Color capsuleColor = new Color(0.86f, 0.87f, 0.89f, 1f);
            Color originColor = new Color(1.00f, 0.78f, 0.18f, 1f);
            Color insertionColor = new Color(0.90f, 0.91f, 0.93f, 1f);

            Color restingMuscle = new Color(0.58f, 0.22f, 0.20f, 1f);
            Color contractingColor = new Color(0.96f, 0.32f, 0.14f, 1f);
            Color lengtheningColor = new Color(0.72f, 0.50f, 0.48f, 1f);
            Color grayWhiteMesh = new Color(0.86f, 0.87f, 0.89f, 1f);

            Color agonistColor = ago >= 0.5f
                ? Color.Lerp(restingMuscle, contractingColor, Mathf.InverseLerp(0.45f, 1f, ago))
                : Color.Lerp(lengtheningColor, restingMuscle, Mathf.InverseLerp(0f, 0.45f, ago));
            Color antagonistColor = ant >= 0.5f
                ? Color.Lerp(restingMuscle, contractingColor, Mathf.InverseLerp(0.45f, 1f, ant))
                : Color.Lerp(lengtheningColor, restingMuscle, Mathf.InverseLerp(0f, 0.45f, ant));

            for (int s = 0; s < m_Slots.Count; s++)
            {
                var slot = m_Slots[s];
                var tex = slot.PaletteTex;
                if (tex == null) continue;
                var sys = slot.Mesh;
                var pixels = new Color[tex.width];
                for (int i = 0; i < pixels.Length; i++)
                {
                    if (i >= sys.Structures.Count) { pixels[i] = Color.grey; continue; }
                    var role = ClassifyBiomechanicsStructure(sys.SystemName, sys.Structures[i].name);
                    Color c = role switch
                    {
                        BiomechanicsMuscleRole.Bone => boneColor,
                        BiomechanicsMuscleRole.Capsule => capsuleColor,
                        BiomechanicsMuscleRole.Origin => originColor,
                        BiomechanicsMuscleRole.Insertion => insertionColor,
                        BiomechanicsMuscleRole.Agonist => agonistColor,
                        BiomechanicsMuscleRole.Antagonist => antagonistColor,
                        _ => AnatomyLibrary.StructureColor(sys.Structures[i], i)
                    };
                    if (WireframeMode)
                        c = Color.Lerp(c, grayWhiteMesh, 0.86f);
                    pixels[i] = c;
                }
                tex.SetPixels(pixels);
                tex.Apply(false);
                if (slot.Material != null)
                    slot.Material.SetFloat(UsePaletteProp, 1f);
            }
        }

        void ComputeBiomechanicsLandmarks()
        {
            var spec = CurrentBiomechanicsSpec;
            int agoCount = 0, antCount = 0, origCount = 0, insCount = 0;
            Bounds agoBounds = default, antBounds = default, pivotBounds = default, skelBounds = default;
            bool hasAgo = false, hasAnt = false, hasPivot = false, hasSkel = false;
            Vector3 agoSum = Vector3.zero, antSum = Vector3.zero;
            Vector3 agoOrigSum = Vector3.zero, agoInsSum = Vector3.zero;
            Vector3 antOrigSum = Vector3.zero, antInsSum = Vector3.zero;
            int agoOrigMatches = 0, agoInsMatches = 0, antOrigMatches = 0, antInsMatches = 0;

            for (int s = 0; s < m_Slots.Count; s++)
            {
                var slot = m_Slots[s];
                var sys = slot.Mesh;
                int src = AnatomyFunction.SourceIndex(sys.SystemName);
                for (int i = 0; i < sys.Structures.Count && i < sys.StructureBounds.Count; i++)
                {
                    string name = sys.Structures[i].name;
                    var b = sys.StructureBounds[i];
                    if (b.size.sqrMagnitude < 1e-10f) continue;

                    if (src == 1)
                    {
                        if (!hasSkel) { skelBounds = b; hasSkel = true; }
                        else skelBounds.Encapsulate(b);
                    }
                    if ((src == 3 || src == 1) && !string.IsNullOrEmpty(spec.PivotStructureSubstring) &&
                        name.IndexOf(spec.PivotStructureSubstring, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        if (!hasPivot) { pivotBounds = b; hasPivot = true; }
                        else pivotBounds.Encapsulate(b);
                    }
                    var role = ClassifyBiomechanicsStructure(sys.SystemName, name);
                    if (role == BiomechanicsMuscleRole.Origin)
                    {
                        origCount++;
                        if (MatchesAny(name, spec.AgonistOriginSubstrings)) { agoOrigSum += b.center; agoOrigMatches++; }
                        if (MatchesAny(name, spec.AntagonistOriginSubstrings)) { antOrigSum += b.center; antOrigMatches++; }
                    }
                    else if (role == BiomechanicsMuscleRole.Insertion)
                    {
                        insCount++;
                        if (MatchesAny(name, spec.AgonistInsertionSubstrings)) { agoInsSum += b.center; agoInsMatches++; }
                        if (MatchesAny(name, spec.AntagonistInsertionSubstrings)) { antInsSum += b.center; antInsMatches++; }
                    }
                    else if (role == BiomechanicsMuscleRole.Agonist)
                    {
                        agoCount++;
                        agoSum += b.center;
                        if (!hasAgo) { agoBounds = b; hasAgo = true; }
                        else agoBounds.Encapsulate(b);
                    }
                    else if (role == BiomechanicsMuscleRole.Antagonist)
                    {
                        antCount++;
                        antSum += b.center;
                        if (!hasAnt) { antBounds = b; hasAnt = true; }
                        else antBounds.Encapsulate(b);
                    }
                }
            }

            BiomechanicsMatchedAgonistCount = agoCount;
            BiomechanicsMatchedAntagonistCount = antCount;
            BiomechanicsMatchedOriginCount = origCount;
            BiomechanicsMatchedInsertionCount = insCount;

            Vector3 pivotMesh = hasPivot ? pivotBounds.center : (hasSkel ? skelBounds.center : Vector3.zero);
            if (spec.Id == BiomechanicsJointId.Jaw && hasPivot)
            {
                pivotMesh = new Vector3(
                    pivotBounds.center.x,
                    pivotBounds.max.y - pivotBounds.size.y * 0.16f,
                    pivotBounds.min.z + pivotBounds.size.z * 0.22f);
            }
            m_BioPivotMesh = pivotMesh;
            BiomechanicsPivotLocal = pivotMesh + m_LayoutOffset;

            Vector3 agoBellyMesh = agoCount > 0 ? agoSum / agoCount : (hasSkel ? skelBounds.center : Vector3.zero);
            Vector3 antBellyMesh = antCount > 0 ? antSum / antCount : (hasSkel ? skelBounds.center : Vector3.zero);
            m_BioAgoBellyMesh = agoBellyMesh;
            m_BioAntBellyMesh = antBellyMesh;
            BiomechanicsAgonistBellyLocal = agoBellyMesh + m_LayoutOffset;
            BiomechanicsAntagonistBellyLocal = antBellyMesh + m_LayoutOffset;

            Vector3 agoProximalMesh = hasAgo
                ? new Vector3(agoBellyMesh.x, agoBounds.max.y - agoBounds.size.y * 0.12f, agoBellyMesh.z)
                : agoBellyMesh + Vector3.up * 0.04f;
            Vector3 agoDistalMesh = hasAgo
                ? new Vector3(agoBellyMesh.x, agoBounds.min.y + agoBounds.size.y * 0.12f, agoBellyMesh.z)
                : agoBellyMesh - Vector3.up * 0.04f;

            Vector3 antProximalMesh = hasAnt
                ? new Vector3(antBellyMesh.x, antBounds.max.y - antBounds.size.y * 0.12f, antBellyMesh.z)
                : antBellyMesh + Vector3.up * 0.04f;
            Vector3 antDistalMesh = hasAnt
                ? new Vector3(antBellyMesh.x, antBounds.min.y + antBounds.size.y * 0.12f, antBellyMesh.z)
                : antBellyMesh - Vector3.up * 0.04f;

            Vector3 agoOrigMesh = agoOrigMatches > 0 ? Vector3.Lerp(agoOrigSum / agoOrigMatches, agoProximalMesh, 0.35f) : agoProximalMesh;
            Vector3 agoInsMesh = agoInsMatches > 0 ? agoInsSum / agoInsMatches : agoDistalMesh;
            if ((agoOrigMesh - agoInsMesh).sqrMagnitude < 0.0004f)
            {
                agoOrigMesh = agoProximalMesh;
                agoInsMesh = agoDistalMesh;
            }

            Vector3 antOrigMesh = antOrigMatches > 0 ? Vector3.Lerp(antOrigSum / antOrigMatches, antProximalMesh, 0.35f) : antProximalMesh;
            Vector3 antInsMesh = antInsMatches > 0 ? antInsSum / antInsMatches : antDistalMesh;
            if ((antOrigMesh - antInsMesh).sqrMagnitude < 0.0004f)
            {
                antOrigMesh = antProximalMesh;
                antInsMesh = antDistalMesh;
            }

            m_BioAgoOrigMesh = agoOrigMesh;
            m_BioAgoInsMesh = agoInsMesh;
            m_BioAntOrigMesh = antOrigMesh;
            m_BioAntInsMesh = antInsMesh;

            BiomechanicsAgonistOriginLocal = agoOrigMesh + m_LayoutOffset;
            BiomechanicsAgonistInsertionLocal = agoInsMesh + m_LayoutOffset;
            BiomechanicsAntagonistOriginLocal = antOrigMesh + m_LayoutOffset;
            BiomechanicsAntagonistInsertionLocal = antInsMesh + m_LayoutOffset;
        }

        void EnsureBiomechanicsOverlay()
        {
            if (m_Root == null) return;
            if (m_BiomechanicsOverlayRoot != null) return;

            var go = new GameObject("BiomechanicsOriginInsertionOverlay");
            m_BiomechanicsOverlayRoot = go.transform;
            m_BiomechanicsOverlayRoot.SetParent(m_Root, false);
            m_BiomechanicsOverlayRoot.localPosition = Vector3.zero;
            m_BiomechanicsOverlayRoot.localRotation = Quaternion.identity;
            m_BiomechanicsOverlayRoot.localScale = Vector3.one;

            Color gold = new Color(1.00f, 0.80f, 0.18f, 1f);
            Color silverWhite = new Color(0.88f, 0.89f, 0.91f, 1f);
            Color pivotWhite = new Color(1.00f, 0.95f, 0.72f, 1f);
            Color agoWarm = new Color(1.00f, 0.38f, 0.14f, 1f);
            Color antNeutral = new Color(0.84f, 0.85f, 0.88f, 1f);

            m_BioPivotLine = HoloFactory.Line(m_BiomechanicsOverlayRoot, "PivotAxisLine", pivotWhite, 0.0026f, 1.8f, 1.2f);
            m_BioPivotLine.positionCount = 2;

            m_BioOriginRing = HoloFactory.Line(m_BiomechanicsOverlayRoot, "AgonistOriginRing", gold, 0.0022f, 1.9f, 1.4f);
            m_BioOriginRing.loop = true; m_BioOriginRing.positionCount = 12;

            m_BioAntOriginRing = HoloFactory.Line(m_BiomechanicsOverlayRoot, "AntagonistOriginRing", gold, 0.0020f, 1.7f, 1.2f);
            m_BioAntOriginRing.loop = true; m_BioAntOriginRing.positionCount = 12;

            m_BioInsertionRing = HoloFactory.Line(m_BiomechanicsOverlayRoot, "AgonistInsertionRing", silverWhite, 0.0022f, 1.9f, 1.4f);
            m_BioInsertionRing.loop = true; m_BioInsertionRing.positionCount = 12;

            m_BioAntInsertionRing = HoloFactory.Line(m_BiomechanicsOverlayRoot, "AntagonistInsertionRing", silverWhite, 0.0020f, 1.7f, 1.2f);
            m_BioAntInsertionRing.loop = true; m_BioAntInsertionRing.positionCount = 12;

            m_BioAgonistVector = HoloFactory.Line(m_BiomechanicsOverlayRoot, "AgonistTensionVector", agoWarm, 0.0032f, 2.0f, 1.8f);
            m_BioAgonistVector.positionCount = 3;

            m_BioAgonistChevron = HoloFactory.Line(m_BiomechanicsOverlayRoot, "AgonistForceChevron", agoWarm, 0.0028f, 2.0f, 1.8f);
            m_BioAgonistChevron.positionCount = 3;

            m_BioAntagonistVector = HoloFactory.Line(m_BiomechanicsOverlayRoot, "AntagonistTensionVector", antNeutral, 0.0026f, 1.7f, 1.4f);
            m_BioAntagonistVector.positionCount = 3;

            m_BioAntagonistChevron = HoloFactory.Line(m_BiomechanicsOverlayRoot, "AntagonistForceChevron", antNeutral, 0.0024f, 1.7f, 1.4f);
            m_BioAntagonistChevron.positionCount = 3;
        }

        static void SetRingPositions(LineRenderer ring, Vector3 center, float radius)
        {
            if (ring == null) return;
            int n = ring.positionCount;
            for (int i = 0; i < n; i++)
            {
                float a = i * Mathf.PI * 2f / n;
                ring.SetPosition(i, center + new Vector3(Mathf.Cos(a) * radius, Mathf.Sin(a) * radius, 0f));
            }
        }

        static void SetChevronPositions(LineRenderer chevron, Vector3 tip, Vector3 from, float wingLen)
        {
            if (chevron == null) return;
            Vector3 dir = (tip - from);
            if (dir.sqrMagnitude < 1e-8f) dir = Vector3.up;
            else dir.Normalize();
            Vector3 side = Vector3.Cross(dir, Vector3.forward);
            if (side.sqrMagnitude < 0.01f) side = Vector3.Cross(dir, Vector3.right);
            side.Normalize();
            chevron.SetPosition(0, tip - dir * wingLen + side * (wingLen * 0.65f));
            chevron.SetPosition(1, tip);
            chevron.SetPosition(2, tip - dir * wingLen - side * (wingLen * 0.65f));
        }

        void RefreshBiomechanicsOverlay()
        {
            if (!BiomechanicsActive || m_Root == null)
            {
                if (m_BiomechanicsOverlayRoot != null) m_BiomechanicsOverlayRoot.gameObject.SetActive(false);
                return;
            }
            EnsureBiomechanicsOverlay();
            if (m_BiomechanicsOverlayRoot == null) return;
            m_BiomechanicsOverlayRoot.gameObject.SetActive(BiomechanicsVectorsVisible);
            if (!BiomechanicsVectorsVisible) return;

            var spec = CurrentBiomechanicsSpec;
            float invScale = 1f / Mathf.Max(m_Root.localScale.x, 0.1f);
            float ringR = 0.0085f * invScale;
            float axisHalfLen = 0.055f * invScale;
            float chevronLen = 0.014f * invScale;

            Vector3 axis = m_ArticAxis;
            m_BioPivotLine.SetPosition(0, BiomechanicsPivotLocal - axis * axisHalfLen);
            m_BioPivotLine.SetPosition(1, BiomechanicsPivotLocal + axis * axisHalfLen);

            SetRingPositions(m_BioOriginRing, BiomechanicsAgonistOriginLocal, ringR);
            SetRingPositions(m_BioAntOriginRing, BiomechanicsAntagonistOriginLocal, ringR * 0.88f);
            SetRingPositions(m_BioInsertionRing, BiomechanicsAgonistInsertionLocal, ringR);
            SetRingPositions(m_BioAntInsertionRing, BiomechanicsAntagonistInsertionLocal, ringR * 0.88f);

            m_BioAgonistVector.SetPosition(0, BiomechanicsAgonistOriginLocal);
            m_BioAgonistVector.SetPosition(1, BiomechanicsAgonistBellyLocal);
            m_BioAgonistVector.SetPosition(2, BiomechanicsAgonistInsertionLocal);

            Vector3 agoPullMid = Vector3.Lerp(BiomechanicsAgonistInsertionLocal, BiomechanicsAgonistBellyLocal, 0.55f);
            SetChevronPositions(m_BioAgonistChevron, agoPullMid, BiomechanicsAgonistInsertionLocal, chevronLen);

            m_BioAntagonistVector.SetPosition(0, BiomechanicsAntagonistOriginLocal);
            m_BioAntagonistVector.SetPosition(1, BiomechanicsAntagonistBellyLocal);
            m_BioAntagonistVector.SetPosition(2, BiomechanicsAntagonistInsertionLocal);

            Vector3 antPullMid = Vector3.Lerp(BiomechanicsAntagonistInsertionLocal, BiomechanicsAntagonistBellyLocal, 0.55f);
            SetChevronPositions(m_BioAntagonistChevron, antPullMid, BiomechanicsAntagonistInsertionLocal, chevronLen);

            float ago = BiomechanicsAgonistActivation;
            float ant = BiomechanicsAntagonistActivation;
            Color agoVecColor = Color.Lerp(new Color(0.84f, 0.85f, 0.88f, 1f), new Color(1.00f, 0.36f, 0.12f, 1f), ago);
            Color antVecColor = Color.Lerp(new Color(0.84f, 0.85f, 0.88f, 1f), new Color(1.00f, 0.42f, 0.16f, 1f), ant);

            m_BioAgonistVector.widthMultiplier = Mathf.Lerp(0.0018f, 0.0038f, ago);
            m_BioAgonistChevron.widthMultiplier = Mathf.Lerp(0.0018f, 0.0034f, ago);
            m_BioAgonistVector.sharedMaterial.SetColor(HoloTheme.BaseColorId, agoVecColor);
            m_BioAgonistChevron.sharedMaterial.SetColor(HoloTheme.BaseColorId, agoVecColor);

            m_BioAntagonistVector.widthMultiplier = Mathf.Lerp(0.0018f, 0.0038f, ant);
            m_BioAntagonistChevron.widthMultiplier = Mathf.Lerp(0.0018f, 0.0034f, ant);
            m_BioAntagonistVector.sharedMaterial.SetColor(HoloTheme.BaseColorId, antVecColor);
            m_BioAntagonistChevron.sharedMaterial.SetColor(HoloTheme.BaseColorId, antVecColor);
        }

        void UpdateBiomechanicsLate()
        {
            UpdateClinicalScanIntro();
            if (!BiomechanicsActive || m_Root == null) return;
            UpdateArticulationSettle();
            if (BiomechanicsPlaying && !RegionLoading)
            {
                m_BiomechanicsPlayTimer += Mathf.Min(Time.unscaledDeltaTime, 0.05f) * 1.85f;
                float phase = 0.5f + 0.40f * Mathf.Sin(m_BiomechanicsPlayTimer);
                SetBiomechanicsPhase(phase, stopPlayback: false);
            }
        }

        // ---- High-Detail Macro 3D Organ Focus Presets (Eye, Ear, Nose, Heart, Brain) ----

        public bool MacroOrganFocusActive { get; private set; }
        public MacroOrganId ActiveMacroOrgan { get; private set; } = MacroOrganId.None;
        public bool MacroOrganTransitionBusy { get; private set; }

        public static string MacroOrganTitle(MacroOrganId organ) => organ switch
        {
            MacroOrganId.Eye => "EYE 3D · Orbital & Ocular Apparatus",
            MacroOrganId.Ear => "EAR 3D · Inner Ear, Cochlea & Ossicles",
            MacroOrganId.Nose => "NOSE 3D · Nasal Cavity & Paranasal Sinuses",
            MacroOrganId.Heart => "HEART 3D · Chambers, Valves & Coronary Vessels",
            MacroOrganId.Brain => "BRAIN 3D · Complete Adult Encephalon",
            _ => ""
        };

        public static string MacroOrganRegionKey(MacroOrganId organ) => organ switch
        {
            MacroOrganId.Eye => "right-midface-front-upper",
            MacroOrganId.Ear => "system-sensory",
            MacroOrganId.Nose => "right-midface-front-upper",
            MacroOrganId.Heart => "system-circulatory",
            MacroOrganId.Brain => "brain-complete",
            _ => "overview"
        };

        public void OpenMacroOrganPreset(MacroOrganId organ)
        {
            if (organ == MacroOrganId.None) { ClearMacroOrganFocus(); return; }
            MacroOrganTransitionBusy = true;
            _ = OpenMacroOrganPresetAsync(organ);
        }

        public async Task OpenMacroOrganPresetAsync(MacroOrganId organ)
        {
            if (organ == MacroOrganId.None)
            {
                ClearMacroOrganFocus();
                return;
            }
            MacroOrganTransitionBusy = true;
            try
            {
                while (this != null && (RegionLoading || TopicNavigationBusy || m_Root == null))
                    await Task.Yield();
                if (this == null) return;

                if (BiomechanicsActive)
                {
                    BiomechanicsActive = false;
                    BiomechanicsPlaying = false;
                    RestoreNeutralSlotVertices();
                    DisposeBiomechanicsOverlay();
                }

                if (LearningMode != AnatomyLearningMode.AdultAnatomy)
                    await SelectLearningModeAsync(AnatomyLearningMode.AdultAnatomy);
                while (this != null && (RegionLoading || TopicNavigationBusy))
                    await Task.Yield();
                if (this == null) return;

                string targetRegion = MacroOrganRegionKey(organ);
                if (RegionKey != targetRegion || AdultSelectionPending || m_Slots.Count == 0)
                    await OpenRegionAsync(targetRegion, remember: false, reload: false);
                while (this != null && RegionLoading)
                    await Task.Yield();
                if (this == null) return;

                MacroOrganFocusActive = true;
                ActiveMacroOrgan = organ;
                CoveringFasciaVisible = false;
                BodyHeight = 0.36f;

                for (int i = 0; i < m_Slots.Count; i++)
                {
                    int src = AnatomyFunction.SourceIndex(m_Slots[i].Mesh.SystemName);
                    bool show = organ switch
                    {
                        MacroOrganId.Eye => src == 4 || src == 5 || src == 7 || src == 8,
                        MacroOrganId.Ear => src == 1 || src == 3 || src == 4 || src == 7 || src == 8,
                        MacroOrganId.Nose => src == 1 || src == 3 || src == 4 || src == 5 || src == 7 || src == 8,
                        MacroOrganId.Heart => src == 5 || src == 7 || src == 8,
                        MacroOrganId.Brain => src != 9 && src != 2,
                        _ => src != 9
                    };
                    SetLayerState(i, show ? AnatomyLayerState.Active : AnatomyLayerState.Hidden);
                }

                if (!WireframeMode)
                    SetSurfaceMode(SurfaceMode.Opaque);
                ApplyFunctionalFilter();
                NormaliseScale();
                ApplyColorMode();

                float waitDeadline = Time.realtimeSinceStartup + 30f;
                while (this != null && !GeometryReady && Time.realtimeSinceStartup < waitDeadline)
                    await Task.Yield();
                if (this != null && MacroOrganFocusActive)
                    NormaliseScale();
            }
            finally
            {
                MacroOrganTransitionBusy = false;
            }
        }

        public void ClearMacroOrganFocus()
        {
            if (!MacroOrganFocusActive) return;
            MacroOrganFocusActive = false;
            ActiveMacroOrgan = MacroOrganId.None;
            CoveringFasciaVisible = true;
            BodyHeight = RegionKey == "overview" ? 0.32f : 0.30f;
            for (int i = 0; i < m_Slots.Count; i++)
            {
                var st = InitialLayerState(m_Slots[i].Mesh.SystemName, RegionNavigation);
                SetLayerState(i, st);
            }
            ApplyFunctionalFilter();
            NormaliseScale();
            ApplyColorMode();
        }

        internal void ClearMacroOrganOnReset()
        {
            MacroOrganFocusActive = false;
            ActiveMacroOrgan = MacroOrganId.None;
        }

        bool IsMacroOrganFilteredOut(string systemName, string structureName)
        {
            if (!MacroOrganFocusActive || ActiveMacroOrgan == MacroOrganId.None || string.IsNullOrEmpty(structureName))
                return false;
            int src = AnatomyFunction.SourceIndex(systemName);
            if (src == 9) return true;

            switch (ActiveMacroOrgan)
            {
                case MacroOrganId.Eye:
                    if (src == 1 || src == 2 || src == 3 || src == 6) return true;
                    return !MatchesAny(structureName, new[]
                    {
                        "Cornea", "Iris", "Lens", "Sclera", "Retina", "Choroid", "Ciliary",
                        "Vitreous", "Zonular", "eyeball", "Optic", "Oculomotor", "Trochlear",
                        "Abducens", "rectus", "oblique", "palpebrae", "tendinous ring",
                        "Lacrimal", "Nasolacrimal", "Ophthalmic", "retinal", "Vorticose",
                        "Conjunctiv", "Tarsal", "Eyelid", "Pupil"
                    });
                case MacroOrganId.Ear:
                    if (structureName.EndsWith(".l", StringComparison.OrdinalIgnoreCase)) return true;
                    return !MatchesAny(structureName, new[]
                    {
                        "Malleus", "Incus", "Stapes", "Tympan", "Cochlea", "Vestibul",
                        "Semicircular", "Acoustic", "Auditory", "Auricul", "Chorda tympani",
                        "Tensor tympani", "Stapedius", "Utricle", "Saccule", "Endolymph",
                        "Perilymph", "Spiral", "Corti", "Oval window", "Round window", "Ear"
                    });
                case MacroOrganId.Nose:
                    if (src == 2 || src == 6) return true;
                    return !MatchesAny(structureName, new[]
                    {
                        "Nasal", "Nasalis", "Nasopharynx", "Septal", "Septum", "Ethmoid",
                        "Sphenoid", "Concha", "Meatus", "Sinus", "Olfactory", "Sphenopalatine",
                        "Procerus", "Levator nasolabialis", "alaeque nasi", "Lacrimal bone",
                        "Vomer", "Palatine", "Maxilla"
                    });
                case MacroOrganId.Heart:
                    return !MatchesAny(structureName, new[]
                    {
                        "atrium", "ventricle", "atrioventricular", "tricuspid", "mitral",
                        "bicuspid", "aortic valve", "pulmonary valve", "semilunar",
                        "coronary", "cardiac", "papillary", "trabeculae", "moderator",
                        "myocardium", "pericard", "endocard", "epicard", "interventricular",
                        "interatrial", "sinu-atrial", "fibrous trigone", "tendon of infundibulum",
                        "fossa ovalis", "limbus", "pectinate", "crista terminalis",
                        "Pulmonary trunk", "Ascending aorta", "Aortic arch", "Sinus of"
                    });
                case MacroOrganId.Brain:
                    return false;
                default:
                    return false;
            }
        }

        /// <summary>
        /// One-click Restore All / Reassemble action accessible from the main header and Joint Action bar.
        /// Returns all extracted muscles/bones/organs back into place without losing the active mode.
        /// </summary>
        public void RestoreAllAnatomy()
        {
            m_Grab?.AbandonAll();
            bool hadExtractedOrIsolated = m_Extracted.Count > 0 || m_IsolatedSystem >= 0;
            ReturnAllPieces();
            LabelPinned = false;
            ClearHover();
            ClearFocus();

            if (BiomechanicsActive)
            {
                BiomechanicsPlaying = false;
                BiomechanicsPhase = 0.78f;
                CoveringFasciaVisible = false;
                for (int i = 0; i < m_Slots.Count; i++)
                {
                    int src = AnatomyFunction.SourceIndex(m_Slots[i].Mesh.SystemName);
                    bool show = src >= 1 && src <= 4;
                    SetLayerState(i, show ? AnatomyLayerState.Active : AnatomyLayerState.Hidden);
                }
                ApplyFunctionalFilter();
                NormaliseScale();
                ComputeBiomechanicsLandmarks();
                ApplyBiomechanicsArticulation();
                ApplyBiomechanicsPalette();
                RefreshBiomechanicsOverlay();
                return;
            }

            if (MacroOrganFocusActive)
            {
                if (hadExtractedOrIsolated)
                {
                    ApplyFunctionalFilter();
                    NormaliseScale();
                    ApplyColorMode();
                }
                else
                {
                    ClearMacroOrganFocus();
                }
                return;
            }

            ResetAll();
        }

        // ---- Medical Wireframe & X-Ray Ghost Render Modes ----

        public bool WireframeMode { get; private set; }
        public bool IsXRayGhostMode => !WireframeMode && Surface == SurfaceMode.SeeThrough;
        readonly Dictionary<Transform, MeshFilter> m_WireframeFilters = new Dictionary<Transform, MeshFilter>();
        readonly Dictionary<Transform, MeshRenderer> m_WireframeRenderers = new Dictionary<Transform, MeshRenderer>();
        readonly Dictionary<Transform, int> m_WireframeTriCounts = new Dictionary<Transform, int>();
        Material m_WireframeMaterial;

        public void SetSolidPbrMode()
        {
            SetWireframeMode(false);
            SetSurfaceMode(SurfaceMode.Opaque);
            if (BiomechanicsActive) ApplyBiomechanicsPalette();
            else SetColorMode(ColorMode.Anatomical);
        }

        public void SetXRayGhostMode()
        {
            SetWireframeMode(false);
            SetSurfaceOpacity(0.28f);
            ApplyColorMode();
        }

        public void ToggleWireframeMode() => SetWireframeMode(!WireframeMode);

        public void SetWireframeMode(bool active)
        {
            if (WireframeMode == active)
            {
                if (active)
                {
                    ApplyColorMode();
                    for (int i = 0; i < m_Slots.Count; i++)
                        RefreshWireframeOverlay(m_Slots[i], m_Slots[i].Renderer != null && m_Slots[i].Renderer.enabled);
                }
                return;
            }
            WireframeMode = active;
            if (active)
            {
                SetSurfaceOpacity(0.22f);
                ApplyColorMode();
                for (int i = 0; i < m_Slots.Count; i++)
                    RefreshWireframeOverlay(m_Slots[i], m_Slots[i].Renderer != null && m_Slots[i].Renderer.enabled);
            }
            else
            {
                foreach (var kv in m_WireframeRenderers)
                    if (kv.Value != null) kv.Value.enabled = false;
                SetSurfaceMode(SurfaceMode.Opaque);
                ApplyColorMode();
            }
        }

        Material EnsureWireframeMaterial()
        {
            if (m_WireframeMaterial != null) return m_WireframeMaterial;
            var shader = Shader.Find("Sprites/Default") ?? Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
            m_WireframeMaterial = new Material(shader)
            {
                name = "AnatomyMedicalWireframe",
                color = new Color(0.88f, 0.89f, 0.91f, 0.24f),
                renderQueue = 3050
            };
            return m_WireframeMaterial;
        }

        void RefreshWireframeOverlay(SystemSlot slot, bool slotVisible)
        {
            if (slot == null || slot.Root == null) return;
            if (!WireframeMode || !slotVisible)
            {
                if (m_WireframeRenderers.TryGetValue(slot.Root, out var rOff) && rOff != null)
                    rOff.enabled = false;
                return;
            }

            Mesh srcMesh = slot.DisplayMesh != null ? slot.DisplayMesh : slot.Mesh?.Mesh;
            if (srcMesh == null || srcMesh.vertexCount == 0) return;

            if (!m_WireframeFilters.TryGetValue(slot.Root, out var wf) || wf == null)
            {
                var go = new GameObject("WireframeOverlay");
                go.transform.SetParent(slot.Root, false);
                go.transform.localPosition = Vector3.zero;
                go.transform.localRotation = Quaternion.identity;
                go.transform.localScale = Vector3.one;
                wf = go.AddComponent<MeshFilter>();
                var wr = go.AddComponent<MeshRenderer>();
                wr.sharedMaterial = EnsureWireframeMaterial();
                wr.shadowCastingMode = ShadowCastingMode.Off;
                wr.receiveShadows = false;
                m_WireframeFilters[slot.Root] = wf;
                m_WireframeRenderers[slot.Root] = wr;
            }

            int[] tris = srcMesh.triangles;
            int triLen = tris != null ? tris.Length : 0;
            bool rebuildIndices = wf.sharedMesh == null ||
                                  wf.sharedMesh.vertexCount != srcMesh.vertexCount ||
                                  !m_WireframeTriCounts.TryGetValue(slot.Root, out int prevTriLen) ||
                                  prevTriLen != triLen;

            if (rebuildIndices && triLen >= 3)
            {
                if (wf.sharedMesh != null) Destroy(wf.sharedMesh);
                var wMesh = new Mesh
                {
                    name = "Wire_" + srcMesh.name,
                    indexFormat = IndexFormat.UInt32
                };
                var verts = srcMesh.vertices;
                wMesh.vertices = verts;
                var vCols = new Color[verts.Length];
                Color vTint = new Color(0.90f, 0.91f, 0.93f, 1f);
                for (int v = 0; v < vCols.Length; v++) vCols[v] = vTint;
                wMesh.colors = vCols;

                int triCount = triLen / 3;
                int step = Mathf.Max(1, triCount / 2200);
                var uniqueEdges = new HashSet<long>();
                var lineList = new List<int>(Mathf.Min(triCount, 2200) * 6);
                for (int t = 0; t < triCount; t += step)
                {
                    int i0 = tris[t * 3];
                    int i1 = tris[t * 3 + 1];
                    int i2 = tris[t * 3 + 2];
                    AddUniqueEdge(uniqueEdges, lineList, i0, i1);
                    AddUniqueEdge(uniqueEdges, lineList, i1, i2);
                    AddUniqueEdge(uniqueEdges, lineList, i2, i0);
                }
                wMesh.SetIndices(lineList.ToArray(), MeshTopology.Lines, 0);
                wMesh.RecalculateBounds();
                wf.sharedMesh = wMesh;
                m_WireframeTriCounts[slot.Root] = triLen;
            }
            else if (wf.sharedMesh != null)
            {
                wf.sharedMesh.vertices = srcMesh.vertices;
                wf.sharedMesh.RecalculateBounds();
            }

            if (BiomechanicsActive && ArticulationCurrent())
            {
                var articulated = m_Artic.Find(a => a.Slot == slot);
                if (articulated != null) ArticulateWireframe(articulated);
            }
            if (m_WireframeRenderers.TryGetValue(slot.Root, out var rOn) && rOn != null)
                rOn.enabled = wf.sharedMesh != null && triLen >= 3;
        }

        static void AddUniqueEdge(HashSet<long> seen, List<int> list, int a, int b)
        {
            if (a == b) return;
            long lo = a < b ? a : b;
            long hi = a < b ? b : a;
            long key = (lo << 32) | (uint)hi;
            if (seen.Add(key))
            {
                list.Add(a);
                list.Add(b);
            }
        }

        internal void DisposeWireframeOverlays()
        {
            foreach (var kv in m_WireframeFilters)
            {
                if (kv.Value != null)
                {
                    if (kv.Value.sharedMesh != null) Destroy(kv.Value.sharedMesh);
                    if (kv.Value.gameObject != null) Destroy(kv.Value.gameObject);
                }
            }
            m_WireframeFilters.Clear();
            m_WireframeRenderers.Clear();
            m_WireframeTriCounts.Clear();
        }

        // --- Clinical Holographic Scan & RGBA Splash Intro ---

        public bool ClinicalScanActive { get; private set; }
        public float ClinicalScanProgress { get; private set; }
        Texture2D m_SplashEmblemTexture;
        public Texture2D SplashEmblemTexture => m_SplashEmblemTexture != null ? m_SplashEmblemTexture : (m_SplashEmblemTexture = Resources.Load<Texture2D>("splash"));

        Transform m_ClinicalScanRoot;
        LineRenderer m_ScanOuterRing, m_ScanInnerRing, m_ScanCrossX, m_ScanCrossZ;
        MeshRenderer m_SplashEmblemRenderer;
        Material m_SplashEmblemMaterial;
        bool m_ClinicalIntroTriggered;
        bool m_ClinicalScanShowEmblem;
        float m_ClinicalScanDuration = 1.5f;
        float m_ClinicalScanElapsed;

        public void TriggerClinicalScanSweep(bool showEmblem = false, float duration = 1.5f)
        {
            if (m_Root == null) return;
            EnsureClinicalScanIntro();
            if (m_ClinicalScanRoot == null) return;
            ClinicalScanActive = true;
            ClinicalScanProgress = 0f;
            m_ClinicalScanElapsed = 0f;
            m_ClinicalScanDuration = Mathf.Max(0.25f, duration);
            m_ClinicalScanShowEmblem = showEmblem && SplashEmblemTexture != null;
            m_ClinicalScanRoot.gameObject.SetActive(true);
            if (m_SplashEmblemRenderer != null)
                m_SplashEmblemRenderer.gameObject.SetActive(m_ClinicalScanShowEmblem);
            ApplyClinicalScanPose(0f);
        }

        public void StopClinicalScanSweep()
        {
            ClinicalScanActive = false;
            ClinicalScanProgress = 1f;
            if (m_SplashEmblemRenderer != null)
            {
                m_SplashEmblemRenderer.gameObject.SetActive(false);
                Destroy(m_SplashEmblemRenderer.gameObject);
                m_SplashEmblemRenderer = null;
            }
            if (m_ClinicalScanRoot != null)
            {
                m_ClinicalScanRoot.gameObject.SetActive(false);
                Destroy(m_ClinicalScanRoot.gameObject);
                m_ClinicalScanRoot = null;
            }
            m_ScanOuterRing = m_ScanInnerRing = m_ScanCrossX = m_ScanCrossZ = null;
        }

        void EnsureClinicalScanIntro()
        {
            if (m_Root == null || m_ClinicalScanRoot != null) return;
            var go = new GameObject("ClinicalHolographicScanRig");
            m_ClinicalScanRoot = go.transform;
            m_ClinicalScanRoot.SetParent(m_Root, false);
            m_ClinicalScanRoot.localPosition = Vector3.zero;
            m_ClinicalScanRoot.localRotation = Quaternion.identity;
            m_ClinicalScanRoot.localScale = Vector3.one;

            Color cyanScan = new Color(0.88f, 0.89f, 0.91f, 0.85f);
            Color goldScan = new Color(1.00f, 0.80f, 0.18f, 0.85f);

            m_ScanOuterRing = HoloFactory.Line(m_ClinicalScanRoot, "ClinicalScanOuterRing", cyanScan, 0.0024f, 1.9f, 1.6f);
            m_ScanOuterRing.loop = true; m_ScanOuterRing.positionCount = 24;

            m_ScanInnerRing = HoloFactory.Line(m_ClinicalScanRoot, "ClinicalScanInnerRing", goldScan, 0.0018f, 1.8f, 1.4f);
            m_ScanInnerRing.loop = true; m_ScanInnerRing.positionCount = 24;

            m_ScanCrossX = HoloFactory.Line(m_ClinicalScanRoot, "ClinicalScanAxisX", cyanScan, 0.0014f, 1.6f, 1.2f);
            m_ScanCrossX.positionCount = 2;

            m_ScanCrossZ = HoloFactory.Line(m_ClinicalScanRoot, "ClinicalScanAxisZ", goldScan, 0.0014f, 1.6f, 1.2f);
            m_ScanCrossZ.positionCount = 2;

            var tex = SplashEmblemTexture;
            if (tex != null)
            {
                var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                quad.name = "SplashEmblemBillboard";
                var col = quad.GetComponent<Collider>();
                if (col != null) Destroy(col);
                quad.transform.SetParent(m_ClinicalScanRoot, false);
                quad.transform.localPosition = new Vector3(0f, 0.22f, -0.14f);
                quad.transform.localScale = Vector3.one * 0.18f;
                var shader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Transparent") ?? Shader.Find("Universal Render Pipeline/Unlit");
                m_SplashEmblemMaterial = new Material(shader) { mainTexture = tex, color = Color.white };
                m_SplashEmblemMaterial.renderQueue = 3100;
                m_SplashEmblemRenderer = quad.GetComponent<MeshRenderer>();
                m_SplashEmblemRenderer.sharedMaterial = m_SplashEmblemMaterial;
                m_SplashEmblemRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                m_SplashEmblemRenderer.receiveShadows = false;
            }
        }

        void ApplyClinicalScanPose(float t)
        {
            if (m_ClinicalScanRoot == null || m_Root == null) return;
            float invScale = 1f / Mathf.Max(m_Root.localScale.x, 0.1f);
            float y = Mathf.Lerp(0.24f * invScale, -0.24f * invScale, Mathf.SmoothStep(0f, 1f, t));
            float outerR = (0.14f + 0.02f * Mathf.Sin(t * Mathf.PI)) * invScale;
            float innerR = outerR * 0.68f;

            for (int i = 0; i < 24; i++)
            {
                float a = i * Mathf.PI * 2f / 24f + t * 2.2f;
                m_ScanOuterRing.SetPosition(i, new Vector3(Mathf.Cos(a) * outerR, y, Mathf.Sin(a) * outerR));
                m_ScanInnerRing.SetPosition(i, new Vector3(Mathf.Cos(-a) * innerR, y, Mathf.Sin(-a) * innerR));
            }
            m_ScanCrossX.SetPosition(0, new Vector3(-outerR, y, 0f));
            m_ScanCrossX.SetPosition(1, new Vector3(outerR, y, 0f));
            m_ScanCrossZ.SetPosition(0, new Vector3(0f, y, -outerR));
            m_ScanCrossZ.SetPosition(1, new Vector3(0f, y, outerR));

            if (m_SplashEmblemRenderer != null && m_SplashEmblemRenderer.gameObject.activeSelf)
            {
                m_SplashEmblemRenderer.transform.localPosition = new Vector3(0f, 0.18f * invScale, -0.14f * invScale);
                m_SplashEmblemRenderer.transform.localScale = Vector3.one * (0.16f * invScale);
                float alpha = Mathf.Clamp01(1f - Mathf.Max(0f, (t - 0.55f) / 0.45f));
                if (m_SplashEmblemMaterial != null)
                    m_SplashEmblemMaterial.color = new Color(1f, 1f, 1f, alpha);
                var head = HeadRig.FindHeadCamera();
                if (head != null)
                {
                    Vector3 toQuad = m_SplashEmblemRenderer.transform.position - head.transform.position;
                    if (toQuad.sqrMagnitude > 1e-6f)
                        m_SplashEmblemRenderer.transform.rotation = Quaternion.LookRotation(toQuad.normalized, Vector3.up);
                }
            }
        }

        void UpdateClinicalScanIntro()
        {
            if (!m_ClinicalIntroTriggered && m_Root != null && GeometryReady)
            {
                m_ClinicalIntroTriggered = true;
                bool automatedValidation = Environment.GetEnvironmentVariable("ANATOMY_RELEASE_VALIDATE") == "1" ||
                    !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ANATOMY_RETIRED_MOTION_EVIDENCE"));
                if (!automatedValidation)
                    TriggerClinicalScanSweep(showEmblem: true, duration: 1.5f);
            }
            if (!ClinicalScanActive) return;
            m_ClinicalScanElapsed += Mathf.Max(0.008f, Mathf.Min(Time.unscaledDeltaTime, 0.05f));
            ClinicalScanProgress = Mathf.Clamp01(m_ClinicalScanElapsed / m_ClinicalScanDuration);
            ApplyClinicalScanPose(ClinicalScanProgress);
            if (ClinicalScanProgress >= 1f)
                StopClinicalScanSweep();
        }

        void DisposeBiomechanicsOverlay()
        {
            StopClinicalScanSweep();
            if (m_BiomechanicsOverlayRoot != null)
            {
                m_BiomechanicsOverlayRoot.gameObject.SetActive(false);
                Destroy(m_BiomechanicsOverlayRoot.gameObject);
                m_BiomechanicsOverlayRoot = null;
            }
            m_BioPivotLine = m_BioOriginRing = m_BioInsertionRing = m_BioAntOriginRing = m_BioAntInsertionRing = null;
            m_BioAgonistVector = m_BioAgonistChevron = m_BioAntagonistVector = m_BioAntagonistChevron = null;
        }
    }

    public enum MacroOrganId { None = 0, Eye = 1, Ear = 2, Nose = 3, Heart = 4, Brain = 5 }
    public enum BiomechanicsJointId { Elbow = 0, Knee = 1, Shoulder = 2, Jaw = 3 }
    public enum BiomechanicsMuscleRole { Unrelated = 0, Agonist = 1, Antagonist = 2, Origin = 3, Insertion = 4, Capsule = 5, Bone = 6 }

    public sealed class BiomechanicsJointSpec
    {
        public readonly BiomechanicsJointId Id;
        public readonly string ShortTitle, Title, RegionKey, JointClass;
        public readonly string PrimaryActionName, SecondaryActionName;
        public readonly float MinDegrees, MaxDegrees;
        public readonly Vector3 LocalPivotAxis;
        public readonly string PivotStructureSubstring;
        public readonly string AgonistGroupTitle, AntagonistGroupTitle;
        public readonly string[] BoneSubstrings, CapsuleSubstrings;
        public readonly string[] AgonistMuscleSubstrings, AntagonistMuscleSubstrings;
        public readonly string[] AgonistOriginSubstrings, AgonistInsertionSubstrings;
        public readonly string[] AntagonistOriginSubstrings, AntagonistInsertionSubstrings;
        public readonly string OriginSummary, InsertionSummary;
        public readonly string[] StepTitles, StepDescriptions;
        public readonly float[] StepTargetPhases;

        public BiomechanicsJointSpec(
            BiomechanicsJointId id, string shortTitle, string title, string regionKey, string jointClass,
            string primaryAction, string secondaryAction, float minDeg, float maxDeg,
            Vector3 pivotAxis, string pivotStructure, string agonistTitle, string antagonistTitle,
            string[] bones, string[] capsules, string[] agonists, string[] antagonists,
            string[] agoOrigins, string[] agoInsertions, string[] antOrigins, string[] antInsertions,
            string originSummary, string insertionSummary,
            string[] stepTitles, string[] stepDescriptions, float[] stepPhases)
        {
            Id = id; ShortTitle = shortTitle; Title = title; RegionKey = regionKey; JointClass = jointClass;
            PrimaryActionName = primaryAction; SecondaryActionName = secondaryAction;
            MinDegrees = minDeg; MaxDegrees = maxDeg;
            LocalPivotAxis = pivotAxis; PivotStructureSubstring = pivotStructure;
            AgonistGroupTitle = agonistTitle; AntagonistGroupTitle = antagonistTitle;
            BoneSubstrings = bones; CapsuleSubstrings = capsules;
            AgonistMuscleSubstrings = agonists; AntagonistMuscleSubstrings = antagonists;
            AgonistOriginSubstrings = agoOrigins; AgonistInsertionSubstrings = agoInsertions;
            AntagonistOriginSubstrings = antOrigins; AntagonistInsertionSubstrings = antInsertions;
            OriginSummary = originSummary; InsertionSummary = insertionSummary;
            StepTitles = stepTitles; StepDescriptions = stepDescriptions; StepTargetPhases = stepPhases;
        }
    }

    /// <summary>BP3D bones and schematic muscle bellies around OpenSim wrapped paths.
    /// The visual thickness is illustrative; torque always uses source path lengths.</summary>
    public sealed class AnatomyMovementView : IDisposable
    {
        public readonly Transform Root;public readonly Bounds ReferenceBounds;
        public float ReferenceExtent=>Mathf.Max(ReferenceBounds.size.x,Mathf.Max(ReferenceBounds.size.y,ReferenceBounds.size.z));
        readonly MovementPathData data;readonly AnatomyElbowDynamics dynamics;readonly Transform forearm;
        readonly Mesh[] muscles=new Mesh[6];readonly Material[] muscleMaterials=new Material[6];
        readonly Texture2D[] colors=new Texture2D[6];readonly MeshRenderer[] muscleRenderers=new MeshRenderer[6];
        readonly BoxCollider[] colliders=new BoxCollider[6];readonly LineRenderer[] paths=new LineRenderer[6];
        readonly Vector3[][] centers=new Vector3[6][],vertices=new Vector3[6][],normals=new Vector3[6][];
        readonly MeshRenderer[] bones;readonly List<Mesh> ownedMeshes=new List<Mesh>();readonly List<Material> ownedMaterials=new List<Material>();
        ColorMode style=(ColorMode)(-1);float opacity=-1,lastAngle=-100;readonly float[] lastActivation=new float[6];
        bool showBones=true,showMuscles=true,showPaths;int selected=3;const int Sides=10;
        public int TriangleCount {get;private set;}
        public int VisibleTriangles=>showBones?20000+(showMuscles?6*((data.pathPoints-1)*Sides*2+Sides*2):0)+(showPaths?6*(data.pathPoints-1)*2:0):
            (showMuscles?6*((data.pathPoints-1)*Sides*2+Sides*2):0)+(showPaths?6*(data.pathPoints-1)*2:0);
        public int VisibleRenderers=>(showBones?4:0)+(showMuscles?6:0)+(showPaths?6:0);
        public AnatomyMovementView(Transform parent,MovementPathData model,MovementBoneSet boneSet,AnatomyElbowDynamics solver)
        {
            data=model;dynamics=solver;Root=new GameObject("Movement - right elbow").transform;Root.SetParent(parent,false);Root.gameObject.AddComponent<AnatomyMovementTarget>();Root.gameObject.SetActive(false);
            forearm=new GameObject("Elbow pivot").transform;forearm.SetParent(Root,false);forearm.localPosition=MovementPathData.Vector(data.elbowPivot);
            bones=new MeshRenderer[boneSet.meshes.Length];
            Bounds bounds=new Bounds(new Vector3(0,-.2f,0),Vector3.zero);
            for(int i=0;i<boneSet.meshes.Length;i++)
            {
                var b=boneSet.meshes[i];var mesh=new Mesh{name=b.name,indexFormat=IndexFormat.UInt32};ownedMeshes.Add(mesh);
                var v=new Vector3[b.vertices.Length/3];for(int j=0;j<v.Length;j++)v[j]=new Vector3(b.vertices[j*3],b.vertices[j*3+1],b.vertices[j*3+2]);
                var vertexColors=new Color[v.Length];var ids=new Vector2[v.Length];
                for(int j=0;j<v.Length;j++){vertexColors[j]=new Color(.88f,.83f,.69f,1);ids[j]=new Vector2(0,1);}
                mesh.vertices=v;mesh.colors=vertexColors;mesh.uv2=ids;mesh.triangles=b.indices;mesh.RecalculateNormals();mesh.RecalculateBounds();
                var bone=new GameObject(b.name);bone.transform.SetParent(b.body=="r_ulna_radius_hand"?forearm:Root,false);
                // Converted scapula already uses the humerus frame, retaining its source shoulder relationship.
                bone.AddComponent<MeshFilter>().sharedMesh=mesh;var mat=Material(new Color(.88f,.83f,.69f));bones[i]=bone.AddComponent<MeshRenderer>();bones[i].sharedMaterial=mat;Configure(bones[i]);
                foreach(var p in v)bounds.Encapsulate(b.body=="r_ulna_radius_hand"?p+forearm.localPosition:p);
                TriangleCount+=b.indices.Length/3;
            }
            for(int i=0;i<6;i++)
            {
                centers[i]=new Vector3[data.pathPoints];vertices[i]=new Vector3[data.pathPoints*Sides+2];normals[i]=new Vector3[vertices[i].Length];
                var mesh=new Mesh{name=data.muscles[i].name};mesh.MarkDynamic();muscles[i]=mesh;ownedMeshes.Add(mesh);
                var uv=new Vector2[vertices[i].Length];for(int j=0;j<uv.Length;j++)uv[j]=new Vector2(0,1);mesh.vertices=vertices[i];mesh.uv2=uv;
                var triangles=new List<int>();
                for(int ring=0;ring<data.pathPoints-1;ring++)for(int k=0;k<Sides;k++)
                {int a=ring*Sides+k,b=ring*Sides+(k+1)%Sides,c=a+Sides,d=b+Sides;triangles.AddRange(new[]{a,b,c,b,d,c});}
                int start=vertices[i].Length-2,end=start+1;
                for(int k=0;k<Sides;k++){triangles.AddRange(new[]{start,(k+1)%Sides,k});int a=(data.pathPoints-1)*Sides;triangles.AddRange(new[]{end,a+k,a+(k+1)%Sides});}
                mesh.triangles=triangles.ToArray();TriangleCount+=triangles.Count/3;
                var go=new GameObject(data.muscles[i].name);go.transform.SetParent(Root,false);go.AddComponent<MeshFilter>().sharedMesh=mesh;
                var mat=Material(new Color(.62f,.18f,.12f));muscleMaterials[i]=mat;
                var tex=new Texture2D(1,1,TextureFormat.RGBA32,false){filterMode=FilterMode.Point};colors[i]=tex;mat.SetTexture("_PaletteTex",tex);mat.SetFloat("_UsePalette",1);
                muscleRenderers[i]=go.AddComponent<MeshRenderer>();muscleRenderers[i].sharedMaterial=mat;Configure(muscleRenderers[i]);
                colliders[i]=go.AddComponent<BoxCollider>();colliders[i].enabled=false;
                var pathGo=new GameObject("Force path "+data.muscles[i].name);pathGo.transform.SetParent(Root,false);var line=pathGo.AddComponent<LineRenderer>();paths[i]=line;
                line.useWorldSpace=false;line.positionCount=data.pathPoints;line.widthMultiplier=.0015f;line.numCapVertices=0;
                line.sharedMaterial=Material(new Color(.97f,.72f,.23f));line.startColor=line.endColor=new Color(.97f,.72f,.23f);Configure(line);
                for(int pose=0;pose<data.samples;pose++)for(int j=0;j<data.pathPoints;j++){int p=(pose*data.pathPoints+j)*3;bounds.Encapsulate(new Vector3(data.muscles[i].paths[p],data.muscles[i].paths[p+1],data.muscles[i].paths[p+2]));}
            }
            ReferenceBounds=bounds;Refresh(true);Visibility(true,true,false);
        }
        public Transform DistalPivot=>forearm;
        Material Material(Color color)
        {
            var m=AnatomyStylePreview.Material(ColorMode.Solid);ownedMaterials.Add(m);
            m.SetFloat("_Cull",0);m.SetFloat("_UsePalette",0);return m;
        }
        static void Configure(Renderer renderer){renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;renderer.lightProbeUsage=LightProbeUsage.Off;renderer.reflectionProbeUsage=ReflectionProbeUsage.Off;}
        public void ApplyStyle(ColorMode mode,float alpha)
        {
            if(style==mode&&Mathf.Abs(opacity-alpha)<.001f)return;style=mode;opacity=alpha;bool solid=alpha>=.999f;
            foreach(var m in ownedMaterials){m.SetFloat("_Alpha",alpha);m.SetFloat("_Solid",solid?1:0);m.SetFloat("_ZWrite",solid?1:0);
                m.SetFloat("_SrcBlend",solid?1:5);m.SetFloat("_DstBlend",solid?0:10);m.SetFloat("_RimStrength",mode==ColorMode.Anatomical?.35f:.18f);m.renderQueue=solid?3001:3002;}
            Refresh(true);
        }
        public void Select(int index){selected=index;Refresh(true);}
        public void Visibility(bool bone,bool muscle,bool path)
        {showBones=bone;showMuscles=muscle;showPaths=path;foreach(var r in bones)r.enabled=bone;for(int i=0;i<6;i++){muscleRenderers[i].enabled=muscle;colliders[i].enabled=muscle&&colliders[i].GetComponent<WristRowTag>()!=null;paths[i].enabled=path;}}
        internal int MuscleTargetIndex(WristRowTag tag)
        {
            if(tag==null||!Root.gameObject.activeInHierarchy)return -1;
            for(int i=0;i<colliders.Length;i++)
                if(colliders[i].enabled&&tag.gameObject==colliders[i].gameObject)return i;
            return -1;
        }
        internal void BindTargets(WristRow[] rows)
        {for(int i=0;i<6;i++){var tag=colliders[i].GetComponent<WristRowTag>()??colliders[i].gameObject.AddComponent<WristRowTag>();tag.Row=rows[i];colliders[i].enabled=showMuscles;}}
        public void Refresh(bool force)
        {
            float q=dynamics.AngleRad;bool moved=force||Mathf.Abs(q-lastAngle)>.00005f;
            if(moved){lastAngle=q;forearm.localRotation=Quaternion.AngleAxis(q*Mathf.Rad2Deg,MovementPathData.Vector(data.axis));}
            for(int i=0;i<6;i++)
            {
                if(moved)
                {
                    var center=centers[i];data.Path(i,q,center);
                    for(int j=0;j<data.pathPoints;j++)
                    {
                        float t=j/(float)(data.pathPoints-1);
                        var tangent=(center[Mathf.Min(j+1,data.pathPoints-1)]-center[Mathf.Max(j-1,0)]).normalized;
                        var radial=Vector3.Cross(tangent,Vector3.forward);if(radial.sqrMagnitude<.01f)radial=Vector3.Cross(tangent,Vector3.right);radial.Normalize();var other=Vector3.Cross(tangent,radial).normalized;
                        // Schematic bellies conserve approximate volume as their modeled path shortens.
                        float ratio=Mathf.Clamp(Mathf.Sqrt(data.muscles[i].lengths[120]/dynamics.Length[i]),.8f,1.3f);
                        float radius=.0016f+Mathf.Pow(Mathf.Sin(Mathf.PI*t),2)*(.008f+(i==5?.003f:0))*ratio;
                        // A small belly-only offset separates heads visually; attachment endpoints and gold force paths remain unchanged.
                        float separation=(i%3-1)*.009f*Mathf.Sin(Mathf.PI*t);
                        for(int k=0;k<Sides;k++){float angle=k*Mathf.PI*2/Sides;var n=radial*Mathf.Cos(angle)+other*Mathf.Sin(angle);int v=j*Sides+k;vertices[i][v]=center[j]+Vector3.forward*separation+n*radius;normals[i][v]=n;}
                    }
                    int a=vertices[i].Length-2;vertices[i][a]=center[0];vertices[i][a+1]=center[data.pathPoints-1];normals[i][a]=(center[0]-center[1]).normalized;normals[i][a+1]=(center[data.pathPoints-1]-center[data.pathPoints-2]).normalized;
                    muscles[i].vertices=vertices[i];muscles[i].normals=normals[i];muscles[i].RecalculateBounds();
                    var b=muscles[i].bounds;colliders[i].center=b.center;colliders[i].size=b.size+Vector3.one*.004f;paths[i].SetPositions(center);
                }
                if(force||moved||Mathf.Abs(lastActivation[i]-dynamics.Activation[i])>.015f)
                {
                    lastActivation[i]=dynamics.Activation[i];
                    var size=muscles[i].bounds.size;
                    float neutralLen=data.muscles[i].lengths[120];
                    float deltaLen=dynamics.Length[i]-neutralLen;
                    float shortenCue=Mathf.Clamp(-deltaLen/.028f,-1f,1f);
                    Color passiveAnatomy=shortenCue>=0f
                        ?Color.Lerp(new Color(.52f,.18f,.16f),new Color(.74f,.24f,.14f),shortenCue)
                        :Color.Lerp(new Color(.52f,.18f,.16f),new Color(.22f,.38f,.64f),-shortenCue);
                    Color baseColor=style==ColorMode.Vibrant?AnatomyPalette.Vibrant(i,3):style==ColorMode.Density?
                        AnatomyPalette.Density(640/Mathf.Max(size.x*size.y*size.z,1e-9f),5,8):passiveAnatomy;
                    float act=Mathf.Clamp01(dynamics.Activation[i]);
                    Color tint=Color.Lerp(baseColor,new Color(1f,.52f,.12f),Mathf.Sqrt(act));
                    colors[i].SetPixel(0,0,tint);colors[i].Apply(false);
                    Color pathColor=act>.02f
                        ?Color.Lerp(new Color(.97f,.72f,.23f),new Color(1f,.32f,.12f),Mathf.Sqrt(act))
                        :(shortenCue>=0f
                            ?Color.Lerp(new Color(.97f,.72f,.23f),new Color(1f,.52f,.18f),shortenCue)
                            :Color.Lerp(new Color(.97f,.72f,.23f),new Color(.36f,.78f,.98f),-shortenCue));
                    paths[i].startColor=paths[i].endColor=pathColor;
                    muscleMaterials[i].SetFloat("_SelectedId",i==selected?0:-1);
                }
            }
        }
        public void Dispose()
        {
            if(Root!=null){Root.gameObject.SetActive(false);UnityEngine.Object.Destroy(Root.gameObject);}
            foreach(var mesh in ownedMeshes)if(mesh!=null)UnityEngine.Object.Destroy(mesh);
            foreach(var material in ownedMaterials)if(material!=null)UnityEngine.Object.Destroy(material);
            foreach(var tex in colors)if(tex!=null)UnityEngine.Object.Destroy(tex);
        }
    }
}
