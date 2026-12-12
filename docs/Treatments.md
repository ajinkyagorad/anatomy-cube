# Treatments in Anatomy Cube

The [HumanBody condition table](https://github.com/ajinkyagorad/HumanBody/blob/main/human_diseases_cure_info.py) supplied ten topics. Anatomy Cube follows one person in each lesson. Each sequence asks five questions.

1. What changes in the body, and what might the person notice?
2. What can supportive care, prevention, rehabilitation or psychological therapy do?
3. Where does an example medicine act?
4. Which step changes and what benefit might follow?
5. What can remain unchanged, and what limits the interpretation?

**Educational scope.** The examples illustrate possible mechanisms. They give no dosing, diagnosis or individual treatment recommendations. The steps form a teaching sequence. They do not specify a treatment order or imply everyone needs medicine. The project makes no prediction of cure, treatment success or personal risk.

## Lesson map

| Condition and symptom | Support or prevention | Medicine and visible response | Evidence |
| --- | --- | --- | --- |
| Common cold · congestion | Saline loosens and washes away mucus | A nasal decongestant reduces swelling. The opening widens temporarily while infection can persist. | [CDC](https://www.cdc.gov/common-cold/treatment/index.html) · [Nasal congestion](https://my.clevelandclinic.org/health/diseases/17980-nasal-congestion) · [NHS](https://www.nhs.uk/medicines/decongestants/) |
| Influenza · cough and fever | Rest and fluids support recovery | Oseltamivir interferes with release of new particles. The airway-cell model shows fewer particles escaping. | [CDC treatment](https://www.cdc.gov/flu/treatment/index.html) · [Antiviral mechanisms](https://www.cdc.gov/flu/hcp/antivirals/summary-clinicians.html) |
| Asthma · wheezing | Avoiding known triggers can reduce exposure | Salbutamol relaxes airway muscle. Airway calibre increases while inflammation can persist. Reliever-only treatment is insufficient. | [NHS asthma](https://www.nhs.uk/conditions/asthma/) · [Salbutamol](https://www.nhs.uk/medicines/salbutamol-inhaler/about-salbutamol-inhalers/) |
| Allergic rhinitis · itching and sneezing | Reduce pollen exposure and clear the nasal surface | Receptor occupancy illustrates how antihistamines can reduce signalling. Sensitisation remains. | [NHS rhinitis](https://www.nhs.uk/conditions/allergic-rhinitis/) · [Antihistamines](https://www.nhs.uk/medicines/antihistamines/) |
| High blood pressure · often silent | Activity and reduced salt intake can help over time | Amlodipine relaxes vascular muscle. The arm is a measurement site. The separate model shows a small resistance vessel. | [NHS high blood pressure](https://www.nhs.uk/conditions/high-blood-pressure-hypertension/) · [Amlodipine](https://www.nhs.uk/medicines/amlodipine/about-amlodipine/) |
| Coronary disease · exertional discomfort | Smoking cessation and suitable activity can reduce risk | Statins reduce cholesterol synthesis. Liver cells increase LDL uptake. Risk reduction takes time. | [NHS coronary disease](https://www.nhs.uk/conditions/coronary-heart-disease/treatment/) · [Atorvastatin pharmacology](https://dailymed.nlm.nih.gov/dailymed/drugInfo.cfm?setid=a60cc18b-0631-4cf0-b021-9f52224ece65) |
| Type 2 diabetes · thirst | Working muscle can increase glucose uptake | Metformin can reduce liver glucose output. The animation separates these two routes. | [American Diabetes Association](https://diabetes.org/health-wellness/fitness/blood-glucose-and-exercise) · [MedlinePlus](https://medlineplus.gov/druginfo/meds/a696005.html) |
| Knee osteoarthritis · stiffness and pain | Strengthening supports joint control | Topical diclofenac can reduce pain. The joint can move more comfortably while surface damage persists. | [NHS osteoarthritis](https://www.nhs.uk/conditions/osteoarthritis/treatment/) · [MedlinePlus](https://medlineplus.gov/druginfo/meds/a611002.html) |
| Depression · low mood or loss of interest | Psychological therapy can help change patterns of thought and behaviour | A serotonin reuptake inhibitor slows clearance at a model synapse. Clinical improvement can take weeks. | [NHS depression](https://www.nhs.uk/mental-health/conditions/clinical-depression/treatment/) · [Mayo Clinic](https://www.mayoclinic.org/diseases-conditions/depression/in-depth/ssris/art-20044825) |
| Generalised anxiety · persistent worry | Breathing exercises and cognitive behavioural therapy can help | The synapse illustrates one possible medication mechanism. Treatment outcomes depend on daily functioning and distress. | [NHS anxiety](https://www.nhs.uk/mental-health/conditions/generalised-anxiety-disorder/treatment/) · [Antidepressants](https://www.nhs.uk/medicines/antidepressants/) |

## How to read the animation

Choose **Treatments**, then a condition. Watch the body in the anatomy cube. Seek through **Symptom**, **Care**, **Medicine**, **Effect** and **Limits** to revisit each explanation. Closing the controls leaves the mechanism in the body. The existing zoom controls magnify the same anatomy.

The right main bronchus changes calibre within the bronchial tree. The knee example rotates the lower leg around the joint. Other lessons use local tissue illustrations for events too small to see at organ scale, including synaptic transport, LDL uptake and histamine signalling. The depression and anxiety examples share a synaptic model. The selected gyrus is a location reference, without implying a single cause for either condition.

The [authoring script](../tools/treatment_lessons.py) holds captions, targets and sources. [Menu controls](../unity/Assets/Anatomy/Scripts/AnatomyCubeTreatments.cs) select a scenario. The [story player](../unity/Assets/Anatomy/Scripts/AnatomyCubeStory.cs) shares the timing path used by heartbeat and breathing. The [anatomy shader](../unity/Assets/Anatomy/Shaders/CubeSection.shader) animates the selected meshes. [Tissue detail](../unity/Assets/Anatomy/Scripts/TreatmentCutaway.cs) uses a site on the active structure, the body's transform and the existing zoom transforms. The panel contains no anatomy mesh.

The hormone lessons use the same path. Colour and moving bands identify sensing, release, target response and feedback. Local membrane illustrations accompany insulin secretion, glucose uptake and vasopressin-driven water transport. Movement, sizes and timing are illustrative. The animation does not track individual hormones through every vessel, quantify blood levels or reproduce atomically resolved binding.

## Content workflow

The [sequence schema](anatomy-sequence-1.schema.json) describes the authored steps. Keep the matching schema under `StreamingAssets/anatomy-cube/` in the complete project. Regenerate the hormone definitions as well as the new treatment stories so the shader receives each endocrine phase.

Use the private generation environment with the pinned Kokoro-82M voice cache, `bm_george`, FFmpeg and the project speech environment at `~/venvs/tts`. The command below uses a separate staging directory. Supply a fresh cache path when changing the script.

```sh
python3 tools/treatment_lessons.py "$SPEECH_CACHE" --output "$STAGED_CONTENT"
```

Stage into a copy of the complete content tree to preserve all other entries in `phenomena/index.json`. Keep the `phenomena/care-*.json` definitions, corresponding `voice/care-*/` directories, timing files and Unity metadata together. Validate with the [repository checks](../README.md#validate-a-content-build) before packaging.

Remaining work includes independent clinical review, headset readability and timing checks, and structure-specific molecular representations. The current tissue models use illustrative geometry. Unrelated projects, simulation of populations and reuse of third-party imagery are outside this update.

## Verification on 12 December 2026

Unity 6000.5.5f1 Play Mode invoked both libraries from the shared controls. The test selected every lesson, sought to each narrated step, hid the controls during step three of every lesson, and checked replay, stop and return to Cellular. The main and wrist menus share the same callbacks. Controller and hand tracking still require a device test.

| Library | Steps sampled | Steps with additional tissue geometry | Highest weighted geometry count | Story triangles dropped |
| --- | --- | --- | --- | --- |
| Hormones | 60 | 4 | 212,534 | 0 |
| Treatments | 50 | 27 | 224,276 | 0 |

All 110 steps used the primary anatomy tier. The tissue count covers additional local geometry only. Other steps use the organ surfaces and story shader. All 880 audio clips were checked against timing metadata across eight speeds. These are paused Editor samples and content checks. They do not measure sustained Quest performance or constitute clinical review.
