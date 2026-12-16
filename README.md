# Anatomy Cube

Anatomy Cube is an interactive anatomy viewer for Meta Quest 3 and 3S. This repository contains the application source. The signed APK, signing keys, credentials, Unity editor, third-party SDK binaries, generated scenes and large content assets are excluded.

- [Store application source for 0.2.80](https://github.com/ajinkyagorad/anatomy-cube/tree/store-0.2.80/unity/Assets) includes the Unity runtime, editor and build code, shaders and Android integration from the retained store workspace.
- [Development application source for 0.2.85](https://github.com/ajinkyagorad/anatomy-cube/tree/main/unity/Assets) includes the BodyParts3D comparison and additional lessons.
- [Anatomy model changes on Hugging Face](https://huggingface.co/datasets/triton7777/anatomy-cube-anatomy-data/tree/main/delta) include converted curves and replacement renal structures. The [dataset and reconstruction instructions](https://huggingface.co/datasets/triton7777/anatomy-cube-anatomy-data) identify the original sources and outstanding limitations. These files are a delta. A complete copy of the app data is required for a working Quest build.

## Atlas credits

Anatomy models: Z-Anatomy (Gauthier Kervyn and contributors), CC BY-SA 4.0, https://www.z-anatomy.com. BodyParts3D, The Database Center for Life Science, CC BY 4.0.

Both versions use the human model by Kousaku Okubo and Gauthier Kervyn from the [7 August 2026 export](https://github.com/Z-Anatomy/Models-of-human-anatomy/blob/ee50ea9f12948538e88a5ec9828036d487a7449d/License.txt). That export retains the BodyParts3D CC BY-SA 2.1 Japan notice. The separate BodyParts3D option in 0.2.85 comes directly from DBCLS. BodyParts3D, © The Database Center for Life Science licensed under CC Attribution 4.0 International.

See [Z-Anatomy’s licence and FAQ](https://docs.google.com/document/d/1peWW_7IiVgTTAwcI_auv38YSJ6qGWRuTMxzzhkRpXIk/edit?tab=t.0#heading=h.dxist1y53h8t), [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/), [DBCLS terms](https://dbarchive.biosciencedbc.jp/en/bodyparts3d/lic.html) and [full model credits](https://nebulytic.com/apps/anatomy-cube/terms#anatomy-licences). Third-party code and SDKs retain their own terms. Source availability alone does not establish a separate software licence or resolve the scope of ShareAlike.

## Development version

Explore a body, select an organ and follow a narrated process down to individual molecules. For example, choose **Hormones → Vasopressin**, step through the kidney response and open the aquaporin film to examine water transport. The organ view supplies the context. The cellular film has its own camera and playback controls.

[Model sources and licences](docs/Model-sources.md) · [Open anatomy data](https://huggingface.co/datasets/triton7777/anatomy-cube-anatomy-data) · [HumanBody](https://github.com/ajinkyagorad/HumanBody)

## What is in this repository?

This repository tracks the application source, shaders, package versions, selected content tools and tests. The full Unity workspace stores the scenes, project settings, 3D geometry, scans, diagrams, thumbnails, speech and delivery packages separately. A clean clone supports source review and the offline checks below. Running the experience requires a matching content workspace.

| Experience | What to try | Scope |
| --- | --- | --- |
| Explore | Inspect a system, select a structure, or switch bodies under **Explore → Body → BP3D**. Press BP3D again to return. [Guided lesson preview](docs/BodyParts3D-migration.md) | 3,639 primary structures and 2,234 independent BodyParts3D parts |
| How It Works and Devices | Follow a body process or inspect an imaging, implant or surgical explanation. | 55 sequences with 476 steps |
| Cellular | Start from the body map, choose a film and seek through its steps. | 26 narrated films at eight body sites |
| Hormones | Follow a signal from gland to target and feedback. Select an organ on the timeline to revisit a step. | 12 lessons with 60 steps and eight narration speeds |
| [Treatments](docs/Treatments.md) | Follow symptoms, care, medicine, response and limits on the body using the same viewer as How It Works. | 10 lessons with 50 steps |

The last recorded production build was **0.2.80 (20081)** on 7 December 2026. It includes all 26 cellular films. Krebs ships in the APK and four required Meta content files supply the other 25 films without a separate purchase.

**Private Quest 0.2.85 (20086)** is a single APK with both atlases, all 26 cellular films, 22 guided lessons and their audio. It ignores old external film files. The 7 August 2026 Z-Anatomy export with HuBMAP kidneys is the default. Choose **Explore → Body → BP3D** for the alternate model. Nine complete lessons support it. Check the name in the lesson title or under **About → Credits**. Cellular films use their own authored anatomy. Headset performance and hand tracking still require a physical Quest test.

- [Insulin and vasopressin](docs/Endocrine-detail.md) now use 67 timed narration segments. Follow the liver sinusoid into a hepatocyte or view a collecting-duct principal cell from blood-facing receptor to lumen-facing water pore. The guide identifies measured structures, predictions and remaining simplifications. The original atlas supplies the timed vessel sequences. Opaque backing meshes have been removed from the cellular and guided viewers.
- Hormones and Treatments share playback, style and transparency controls. Follow the ten circulation stages in Vasopressin. Compare the nasal passages in Common cold as swelling changes. The tissue animations are explanatory sections. The shared clock shows a representative route and response without simulating concentrations, flow rates or molecular dynamics.
- Cellular places short labels beside the subject. Hand zoom persists through sentences and seeks. Select GUIDED to restore the film camera. After the first viewing, common introductory and illustrative-count passages are skipped on automatic playback. Seek back to hear them.
- After exporting cellular film assets, run `python3 -B tools/prepare_cellular_instances.py` in the full workspace. If the check reports placeholder transforms, use `--write` to restore the capillary positions, orientations and initial spacing from the film metadata. The same pass removes duplicated floating captions where a matching focus label already exists and adjusts the capillary view in glycolysis. The eight affected films share three binary files. The script refuses to replace conflicting authored transforms.
- [Lesson structures](tools/lesson_structures.py) builds the separate Unity resource with NumPy in the full workspace. Glucose, serotonin and histamine use the wwPDB chemical components BGC, SRO and HSM. Protein traces follow available alpha carbons in [3I40](https://www.rcsb.org/structure/3I40), [4NEF](https://www.rcsb.org/structure/4NEF), [7WSM](https://www.rcsb.org/structure/7WSM) and [5I6X](https://www.rcsb.org/structure/5I6X). A glucan segment uses [1P2B](https://www.rcsb.org/structure/1P2B). Bound structures illustrate molecular shape. The movement in a lesson is schematic. Generated geometry stays outside this repository.

Both new libraries run in the body. The wrist and main panels contain controls and captions. The story clock drives the organ surfaces, local tissue detail and ordinary anatomy magnification, even when the controls are hidden.

Start with [the treatment guide](docs/Treatments.md) to see how the original HumanBody topics map to mechanisms and clinical sources.

## Start with the code

Run the following from the repository root with Python 3.11 or later. This check uses the standard library and runs offline.

```sh
python3 -B tools/check_cube_source.py
```

It compares the film list in C# with the authored catalogue, checks hormone and treatment lesson structure and verifies direct Unity package versions. The expected counts are 26 films, 12 hormone lessons, 10 treatment lessons, 110 cues and 880 expected audio clips. Audio content is tested separately.

| To change | Start here |
| --- | --- |
| Scene, selection and body switching | [Cube section](unity/Assets/Anatomy/Scripts/AnatomyCubeSection.cs) · [BodyParts3D](unity/Assets/Anatomy/Scripts/AnatomyCubeBodyParts.cs) |
| Main panel and wrist controls | [Shared menu](unity/Assets/Anatomy/Scripts/AnatomyCubeMenu.cs) · [Hand menu](unity/Assets/Anatomy/Scripts/AnatomyCubeHandMenu.cs) |
| Timing and narration | [Story player](unity/Assets/Anatomy/Scripts/AnatomyCubeStory.cs) · [Hormone cues](tools/hormone_lessons.py) · [Hormone menu](unity/Assets/Anatomy/Scripts/AnatomyCubeHormones.cs) |
| Cellular films | [Catalogue](tools/film_catalogue.py) · [Body map](unity/Assets/Anatomy/Scripts/AnatomyCubeCellularMap.cs) · [Film player](unity/Assets/Anatomy/Scripts/AnatomyCubeCellularFilm.cs) |
| Rendering and performance | [Shaders](unity/Assets/Anatomy/Shaders) · [Governor](unity/Assets/Anatomy/Scripts/AnatomyCubeGovernor.cs) · [Frame reporting](unity/Assets/Anatomy/Scripts/AnatomyCubeCellularFps.cs) |
| Validation | [Editor checks](unity/Assets/Anatomy/Editor) · [Play Mode checks](tools/atlas_review) |

## Adapting the viewer to a different human model

The viewer reads preprocessed anatomical mesh banks and an index. A developer can adapt the converter for a different atlas. The app does not import arbitrary anatomical files at runtime.

1. Choose a model with documented redistribution and modification rights. Record the source version, attribution, permitted uses and conversion steps. Free downloads can carry restrictions.
2. Study [the direct DBCLS converter](tools/bodyparts_atlas.py) and [the mesh writer](tools/build_cube_chunks.py). Convert units, coordinate axes and surface normals, then generate a fresh part index, tissue classes, cutaway geometry and a lower-cost overview. Keep each atlas in its own ID space.
3. For the existing independent viewer, use the converter’s primary mode and [isolated staging script](tools/stage_bodyparts_viewer.py) in a complete workspace. The independent DBCLS viewer supports anatomical exploration. The 77 guided scenes and the shared film map in the integrated build still depend on the original atlas to varying degrees.
4. For a new atlas, add a separate input manifest and validation path. Keep the existing source pins intact. Check anatomical identity, left and right sides, magnification targets, motion pivots, and every embedded film mesh before enabling a lesson. See the [migration register](docs/BodyParts3D-migration.md).
5. Obtain the Unity packages and SDKs under their own terms. Use your own app identity and signing credentials for any separate build.

## Run with the private content workspace

1. Start with an isolated copy of the complete Unity workspace matching this source revision. Preserve its scene references, asset GUIDs, project settings, XR configuration and rendering pipeline. Merge the reviewed source files and their matching `.meta` files into that copy.
2. Use [the pinned editor](unity/ProjectSettings/ProjectVersion.txt) with Android Build Support, SDK, NDK and OpenJDK. Resolve [the package manifest](unity/Packages/manifest.json) and lock file, including the Meta XR packages. Open `unity/` as the project.
3. Check that `Assets/Anatomy/AnatomyCube.unity` and `Assets/Anatomy/Resources/` are present. Restore the following content below `unity/Assets/StreamingAssets/anatomy-cube/` from the same revision.
4. Open `AnatomyCube.unity` in Play Mode. Check structure selection, switching back from BP3D, narration after seeking, entry into a related film, replay and return to the menu.

| Content path | Required material |
| --- | --- |
| Root of the content directory | Structure index, names, numbered system chunks, detail tiers, skeleton, skin and imaging volumes |
| `bodyparts/` | `parts.tsv`, `overview.chk`, `detail.chk`, `lesson.chk`, `story-skin.chk` and the DBCLS notice |
| `phenomena/` and `voice/` | Matched story definitions and Ogg clips for all playback speeds |
| `cellular/` | Film catalogue, body-map meshes, previews, film folders and molecular assets |
| `world/` | Environment assets used by the viewer |

The [sequence schema](docs/anatomy-sequence-1.schema.json) travels with the code. Copy it to the content root when updating the full workspace. Follow the [authoring workflow](docs/Treatments.md#content-workflow) for the new narrated steps.

The [Hugging Face release](https://huggingface.co/datasets/triton7777/anatomy-cube-anatomy-data) contains changed anatomy meshes and a reconstruction recipe. It covers part of the content above. The app reads prepared local files. Cloning this repository does not initiate a data download.

## Validate a content build

### Quest packaging

Use a fresh copy of the full Unity project with blank development credentials, no legacy `AnatomyCubeAddon*.json` resources, no previously generated Gradle project and no `Assets/StreamingAssets` directory. Preserve the source workspace and all former builds. For a private build, run these checks from the content workspace.

```sh
python3 -B tools/stage_quest_films.py "$ANDROID_PROJECT_COPY"
# Run ServerBuild.BuildCubeAndroid with -cubePrivateServer in that copy.
python3 -B tools/check_quest_standalone.py "$SIGNED_APK"
```

[Staging](tools/stage_quest_films.py) keeps the gzip data intact under the Android filenames. The runtime reads the gzip header and restores the original bytes. The [APK audit](tools/check_quest_standalone.py) checks film references, timing, narration, atlas pins and every packaged Cube file against the original. Check the signature, permissions and device playback separately. In Unity Play Mode, run `HormonePlayCheck.Run` with `-cubeEmbeddedFilms` and both values of `CUBE_AUDIT_BP` (0 and 1).

Meta submission uses a separately staged player with the same app identity. The recorded store layout has Krebs and the film manifest in the APK, plus four required install-time content files. Ogg is the audio format inside the content. Keep store asset delivery separate from private builds. Neither distribution requires a purchase for a film.

In the complete workspace, use a Python environment with NumPy and run `python3 tools/check_bodyparts.py`. For the story audit, copy `tools/atlas_review/AnatomicalReview.cs` into `Assets/Anatomy/Scripts/` and `HormonePlayCheck.cs` into `Assets/ServerBuild/Editor/` in a disposable Unity copy only.

Set `CUBE_AUDIT_DIR` to a fresh output directory and run `Anatomy.AnatomyCubeSection.ReviewAtlas` with graphics enabled. Check the exported timeline against the installed content.

```sh
python3 tools/check_hormones.py "$CUBE_AUDIT_DIR/stories.tsv" "$CUBE_AUDIT_DIR/cues.csv"
```

Use a separate output directory for `HormonePlayCheck.Run`. Run it in Unity batch mode without `-quit` so the Play Mode callbacks can complete. Exercise tracked hands and controllers on device separately.

**Performance target** is 72 Hz, or 13.89 ms per frame. The Editor test samples every hormone and treatment cue and checks the weighted geometry budget of 300,000, including visible tissue detail and body context. That count measures scene complexity. Confirm frame timing on Quest during playback, close-ups, panel interaction and transitions before claiming sustained 72 FPS.

## Model credits and related projects

Anatomy models: Z-Anatomy (Gauthier Kervyn and contributors), CC BY-SA 4.0, https://www.z-anatomy.com. BodyParts3D, The Database Center for Life Science, CC BY 4.0.

- [Z-Anatomy](https://github.com/Z-Anatomy/Models-of-human-anatomy) supplies the primary atlas, frozen to [7 August 2026](https://github.com/Z-Anatomy/Models-of-human-anatomy/tree/ee50ea9f12948538e88a5ec9828036d487a7449d). All Z-Anatomy model updates are blocked by project policy. [HuBMAP Human Reference Atlas](https://github.com/hubmapconsortium/ccf-3d-reference-object-library) supplies replacement urinary anatomy.
- [BodyParts3D](https://dbarchive.biosciencedbc.jp/en/bodyparts3d/lic.html) supplies the independent atlas and nine opt-in guided lessons. [Human Atlas](https://github.com/ashemag/human-atlas) is another viewer of this dataset.
- [HumanBody](https://github.com/ajinkyagorad/HumanBody) explores activities, nutrition, sensory responses, wellbeing and illness in Python. Its examples are design references. Clinical claims require independent evidence.

See [model sources and outstanding rights questions](docs/Model-sources.md) for the build checks, the BodyParts3D migration and the unresolved app-code question. See the [source policy](AGENTS.md). Keep credentials, signing files, raw data, Unity caches, media, builds and logs outside this repository.
