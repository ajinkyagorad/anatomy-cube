# Anatomy Cube model sources and rights review

Reviewed on 12 December 2026 for the private development version. Only the retained 7 August 2026 Z-Anatomy export is permitted.

> Anatomy models: Z-Anatomy (Gauthier Kervyn and contributors), CC BY-SA 4.0, https://www.z-anatomy.com. BodyParts3D, The Database Center for Life Science, CC BY 4.0.

## Which body is which?

| Source | Role in Anatomy Cube | Source and terms |
| --- | --- | --- |
| [Z-Anatomy](https://github.com/Z-Anatomy/Models-of-human-anatomy) | Default adult male atlas. The organ locations, selection IDs and guided lessons depend on this body. | [Retained model revision](https://github.com/Z-Anatomy/Models-of-human-anatomy/tree/ee50ea9f12948538e88a5ec9828036d487a7449d) · [Retained licence](https://github.com/Z-Anatomy/Models-of-human-anatomy/blob/ee50ea9f12948538e88a5ec9828036d487a7449d/License.txt) · [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/) with component exceptions |
| [BodyParts3D](https://dbarchive.biosciencedbc.jp/en/bodyparts3d/) | Independent 2,234-part comparison view. The build tool reads the DBCLS archive directly. | [Publisher terms](https://dbarchive.biosciencedbc.jp/en/bodyparts3d/lic.html) · [Licence update](https://dbarchive.biosciencedbc.jp/update_histories/180) · [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) |
| [Human Atlas](https://github.com/ashemag/human-atlas) | Separate viewer of BodyParts3D. Useful for comparing selection and grouping. | Its viewer code and its model data have separate terms. The Unity comparison view uses the publisher's dataset. |
| [HuBMAP Human Reference Atlas](https://github.com/hubmapconsortium/ccf-3d-reference-object-library) | 71 adapted urinary tract structures in the primary atlas, including kidneys, renal pelves and ureters. | Visible Human male v1.2. Kristen Browne, NIAID 3D Printing and Biovisualization, and the HuBMAP Consortium. CC BY 4.0. |

BodyParts3D, © The Database Center for Life Science licensed under CC Attribution 4.0 International.

The retained Z-Anatomy text credits Kousaku Okubo and records the earlier BodyParts3D CC BY-SA 2.1 Japan notice. Preserve that historical attribution alongside the current DBCLS terms. The independent archive used by [the importer](../tools/bodyparts_atlas.py) has SHA-256 `ac7d9ab0b3d75b4c75445f0f39e3782f309bbb321d2191f449773107ae504793`.

## What changed upstream

On 11 December 2026 [commit 5b56752](https://github.com/Z-Anatomy/Models-of-human-anatomy/commit/5b56752b37bd62a13b7743882cf0d6052ba7de1e) replaced the licence text with [a link](https://github.com/Z-Anatomy/Models-of-human-anatomy/blob/master/License.txt) to the editable [Z-LICENSE](https://docs.google.com/document/d/1peWW_7IiVgTTAwcI_auv38YSJ6qGWRuTMxzzhkRpXIk/edit?tab=t.0).

The version checked on 12 December describes CC BY-SA 4.0 for material shared before 2027 and [CC BY-NC-SA 4.0](https://creativecommons.org/licenses/by-nc-sa/4.0/) for models and code shared from 2027. **Never import any different Z-Anatomy revision, even if published during 2026.** Check licence documents separately from model files. The transition concerns when upstream shares the material. The release date of an APK alone does not determine the licence of its inputs.

| Evidence | SHA-256 |
| --- | --- |
| Retained `Z-Anatomy.zip` | `e029688545627bd0214b269e1063143abb580aad72b2c2445d6d8a9a0d9da736` |
| [Companion guide](https://docs.google.com/document/d/1vEr0rKQdBe8EoU-WrbZ06LeP9Zig0FhvkxwH-zSGHoM/edit) at review | `c0ec07126687d4fd774634a9405181a15b6284d31a4e03da9e4a917b2181ec89` |
| Retained `Startup.blend` | `9f08a17ea0115fed80b2a73ecdf0a1bc2ab2f6956f37c593ce23d513ea35afcd` |
| Retained `License.txt` | `196b66b56551a862e59872f7cdb70e6d9a6ad84e9105962fca8ec28c14e97520` |
| [Live document text export](https://docs.google.com/document/d/1peWW_7IiVgTTAwcI_auv38YSJ6qGWRuTMxzzhkRpXIk/export?format=txt) at review | `f461410aaaa55bff70435154eb474eec0d39484aa84d9f8a533e7820296138e8` |

The maintainer's FAQ says a reader app integrating the model must share both the modified model and the app code. Keeping this source private and sharing selected data does **not** establish compliance. The application of that interpretation to this retained revision and the scope of any code release are unresolved. Obtain clarification or legal review before relying on commercial clearance. Switching the visible body in a build that still contains Z-Anatomy leaves those assets in the package.

## Checking the model freeze

The editable licence changed between two checks on 12 December. The later export above explicitly dates the transition. Keep both dated records and the [historical licence](https://github.com/Z-Anatomy/Models-of-human-anatomy/blob/ee50ea9f12948538e88a5ec9828036d487a7449d/License.txt) with the source archive.

The [Blender input check](../tools/check_atlas_lock.py) runs before the body exporters. The [Unity build check](../unity/Assets/ServerBuild/Editor/CubeAtlasLock.cs) verifies 37 staged files by name and SHA-256, including 28 primary mesh banks, three indexes, two imaging volumes and four independent comparison files. It also rejects additional mesh banks and raw model imports in the Cube folder. It runs in the editor without adding work to headset frames. Run the same audit offline with the retained inputs mounted locally.

```sh
python3 tools/check_atlas_lock.py --source "$SOURCE_DIR" --blend "$SOURCE_DIR/z-anatomy-blend/Z-Anatomy/Startup.blend"
python3 tools/bodyparts_migration.py
```

On 12 December all 33 primary files matched the retained Cube project. The per-vertex exclusion check found none of the 32 prohibited source IDs among 9,051,983 vertices across the 28 primary banks. BodyParts3D uses its own ID space. These checks cover known atlas files. They cannot establish rights in arbitrary new film assets or clear every component in the existing data.

## Migration to direct BodyParts3D

The independent comparison and isolated viewer share 2,234 parts with matching IDs, tissue groups, names and triangle counts per part. Preserve the [DBCLS attribution and licence](https://dbarchive.biosciencedbc.jp/en/bodyparts3d/lic.html) and identify adaptations. Keep the earlier [CC BY-SA 2.1 Japan](https://creativecommons.org/licenses/by-sa/2.1/jp/) notice with Z-Anatomy.

The [lesson audit](../tools/bodyparts_migration.py) found 15 of 37 distinct targets with unique matching labels after expanding side suffixes. Only 30 of 110 cues in the 12 hormone and 10 treatment lessons use solely such labels. The hypothalamus has two candidates. Liver and renal cortex need manual review. A name match alone cannot establish geometry or coverage.

1. Review the pancreas, diaphragm and trachea in the independent viewer first. Confirm orientation, landmarks and the exact DBCLS part identifiers.
2. Rebuild lesson anchors in the independent body's coordinates. Check interaction, narrated timing and visual detail against the retained version. Keep unsupported targets out of the independent viewer until equivalent anatomy is available.
3. Validate complete scenes at 72 Hz on Quest, including the 13.89 ms frame budget. Audit embedded body meshes in films, imaging volumes, skin, labels and notices before treating any full build as free of Z-Anatomy. The current isolated viewer has no guided lessons.

## Changes and exclusions

The pipeline meshes 42 curves, splits surfaces into chunks, quantises positions, rebuilds normals, creates reduced views and a closed skin, and assigns groups and colours. It fits reduced HuBMAP surfaces to the primary atlas. The independent DBCLS view has its own coordinate conversion, normals, grouping, colours and overview.

Keep the 32 excluded source IDs out of the commercial bank. The exclusions include inner and middle ear material and original kidney-related structures. Preserve the University of Dundee CAHID credit for Cranial Nerves and Foramina (CC BY 4.0). See the [mapping and exclusions](https://huggingface.co/datasets/triton7777/anatomy-cube-anatomy-data/blob/main/data/ids.tsv) and [component notices](https://huggingface.co/datasets/triton7777/anatomy-cube-anatomy-data/blob/main/NOTICE.md).

Outstanding provenance checks include vestibulocochlear nerve trunks 3933 and 3934, renal vessel trunks 3013, 3014, 3433 and 3435, and the brain surfaces credited to Brainder. See [kidney provenance](https://github.com/Z-Anatomy/Models-of-human-anatomy/issues/5) and [brain attribution](https://github.com/Z-Anatomy/Models-of-human-anatomy/issues/7). Preserve the source ID namespace when checking these records.

## What can be reconstructed?

The [Hugging Face data release](https://huggingface.co/datasets/triton7777/anatomy-cube-anatomy-data/tree/36ff87c3939ac99fb6d774b652f5e995feb5b451) provides the changes, notices and reconstruction tools. The local Blender 5.2 proof matched geometry for 3,618 of 3,639 primary structures. The remaining 21 differed by one to four triangles. None of the eight primary chunks matched byte for byte. The HuBMAP replacement step matched exactly. Other detail tiers, shell, skin and imaging volumes remain outside that proof.

The repository grants no new licence for first-party code. Keep existing third-party notices, including [LibTessDotNet](../unity/Assets/Anatomy/ThirdParty/LibTessDotNet/LICENSE.txt). Check the original terms for each additional model, recording, dataset and SDK before distribution.
