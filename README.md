# Anatomy Cube

Anatomy Cube is an interactive anatomy viewer for Meta Quest 3 and 3S. This repository contains the application source. The signed APK, signing keys, credentials, Unity editor, third-party SDK binaries, generated scenes and large content assets are excluded.

- [Store application source for 0.2.80](https://github.com/ajinkyagorad/anatomy-cube/tree/store-0.2.80/unity/Assets) includes the Unity runtime, editor and build code, shaders and Android integration from the retained store workspace.
- [Development application source for 0.2.85](https://github.com/ajinkyagorad/anatomy-cube/tree/main/unity/Assets) includes the BodyParts3D comparison and additional lessons.
- [Anatomy model changes on Hugging Face](https://huggingface.co/datasets/triton7777/anatomy-cube-anatomy-data/tree/main/delta) include converted curves and replacement renal structures. The [dataset and reconstruction instructions](https://huggingface.co/datasets/triton7777/anatomy-cube-anatomy-data) identify the original sources and outstanding limitations. These files are a delta. A complete copy of the app data is required for a working Quest build.

## Atlas credits

Anatomy models: Z-Anatomy (Gauthier Kervyn and contributors), CC BY-SA 4.0, https://www.z-anatomy.com. BodyParts3D, The Database Center for Life Science, CC BY 4.0.

Both versions use the human model by Kousaku Okubo and Gauthier Kervyn from the [7 August 2026 export](https://github.com/Z-Anatomy/Models-of-human-anatomy/blob/ee50ea9f12948538e88a5ec9828036d487a7449d/License.txt). That export retains the BodyParts3D CC BY-SA 2.1 Japan notice. The separate BodyParts3D option in 0.2.85 comes directly from DBCLS. BodyParts3D, © The Database Center for Life Science licensed under CC Attribution 4.0 International.

See [Z-Anatomy’s licence and FAQ](https://docs.google.com/document/d/1peWW_7IiVgTTAwcI_auv38YSJ6qGWRuTMxzzhkRpXIk/edit?tab=t.0#heading=h.dxist1y53h8t), [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/), [DBCLS terms](https://dbarchive.biosciencedbc.jp/en/bodyparts3d/lic.html) and [full model credits](https://nebulytic.com/apps/anatomy-cube/terms#anatomy-licences). Third-party code and SDKs retain their own terms. Source availability alone does not establish a separate software licence or resolve the scope of ShareAlike.

## Store source snapshot

The unity directory on this branch corresponds to the retained 0.2.80 store project. The Android package code is 20081. The store delivery used four additional install-time content files. Documentation and content tools on main track the later development workspace.
