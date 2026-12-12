# Anatomy Cube model sources and rights review

Reviewed on 12 December 2026 for the private development version. Keep the revision and the licence record together whenever replacing data.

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

The version checked on 12 December describes CC BY-SA 4.0 for material shared before 2027 and [CC BY-NC-SA 4.0](https://creativecommons.org/licenses/by-nc-sa/4.0/) for models and code shared from 2027. Do not automatically refresh the commercial data pipeline from the default branch. Review each new source revision and its components. The transition concerns when upstream shares the material. The release date of an APK alone does not determine the licence of its inputs.

| Evidence | SHA-256 |
| --- | --- |
| Retained `Startup.blend` | `9f08a17ea0115fed80b2a73ecdf0a1bc2ab2f6956f37c593ce23d513ea35afcd` |
| Retained `License.txt` | `196b66b56551a862e59872f7cdb70e6d9a6ad84e9105962fca8ec28c14e97520` |
| [Live document text export](https://docs.google.com/document/d/1peWW_7IiVgTTAwcI_auv38YSJ6qGWRuTMxzzhkRpXIk/export?format=txt) at review | `f461410aaaa55bff70435154eb474eec0d39484aa84d9f8a533e7820296138e8` |

The maintainer's FAQ says a reader app integrating the model must share both the modified model and the app code. Keeping this source private and sharing selected data does **not** establish compliance. The application of that interpretation to this retained revision and the scope of any code release are unresolved. Obtain clarification or legal review before relying on commercial clearance. Switching the visible body in a build that still contains Z-Anatomy leaves those assets in the package.

## Changes and exclusions

The pipeline meshes 42 curves, splits surfaces into chunks, quantises positions, rebuilds normals, creates reduced views and a closed skin, and assigns groups and colours. It fits reduced HuBMAP surfaces to the primary atlas. The independent DBCLS view has its own coordinate conversion, normals, grouping, colours and overview.

Keep the 32 excluded source IDs out of the commercial bank. The exclusions include inner and middle ear material and original kidney-related structures. Preserve the University of Dundee CAHID credit for Cranial Nerves and Foramina (CC BY 4.0). See the [mapping and exclusions](https://huggingface.co/datasets/triton7777/anatomy-cube-anatomy-data/blob/main/data/ids.tsv) and [component notices](https://huggingface.co/datasets/triton7777/anatomy-cube-anatomy-data/blob/main/NOTICE.md).

Outstanding provenance checks include vestibulocochlear nerve trunks 3933 and 3934, renal vessel trunks 3013, 3014, 3433 and 3435, and the brain surfaces credited to Brainder. See [kidney provenance](https://github.com/Z-Anatomy/Models-of-human-anatomy/issues/5) and [brain attribution](https://github.com/Z-Anatomy/Models-of-human-anatomy/issues/7). Preserve the source ID namespace when checking these records.

## What can be reconstructed?

The [Hugging Face data release](https://huggingface.co/datasets/triton7777/anatomy-cube-anatomy-data/tree/36ff87c3939ac99fb6d774b652f5e995feb5b451) provides the changes, notices and reconstruction tools. The local Blender 5.2 proof matched geometry for 3,618 of 3,639 primary structures. The remaining 21 differed by one to four triangles. None of the eight primary chunks matched byte for byte. The HuBMAP replacement step matched exactly. Other detail tiers, shell, skin and imaging volumes remain outside that proof.

The repository grants no new licence for first-party code. Keep existing third-party notices, including [LibTessDotNet](../unity/Assets/Anatomy/ThirdParty/LibTessDotNet/LICENSE.txt). Check the original terms for each additional model, recording, dataset and SDK before distribution.
