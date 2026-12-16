# ![Anatomy Cube — Human anatomy in mixed reality for Meta Quest 3 and 3S](docs/images/title.svg)

**[Get Anatomy Cube on Meta Quest ↗](https://www.meta.com/experiences/anatomy-cube/1413278335201519/)**  ·  [Watch the trailer](https://nebulytic.com/apps/anatomy-cube/img/trailer.mp4)  ·  [Explore the code](unity/Assets/Anatomy/Scripts)  ·  [Model data](https://huggingface.co/datasets/triton7777/anatomy-cube-anatomy-data)  ·  [Code licence](LICENSE.md)

Pick a structure, turn it in your hands and follow a narrated process from the body down to a single molecular channel. **Anatomy Cube is a paid Meta Quest app.** This public repository contains Unity source snapshots, tools and documentation. The signed APK and complete lesson assets are distributed separately.

> [!IMPORTANT]
> **Future versions are moving to BodyParts3D.** We plan to use the direct DBCLS BodyParts3D dataset as the sole human atlas in future releases, removing the dependency on Z-Anatomy. This gives the commercial app a clearer path for licensing the atlas and the application code separately.
>
> **This repository may fall behind the Quest app.** Later code, content and store updates may not appear here. Both published snapshots still use the August 2026 Z-Anatomy atlas. Version 0.2.85 also offers BodyParts3D for exploration and nine guided lessons.

![Version 0.2.85 showing the kidneys in the body beside a magnified view of the collecting duct and its blood supply](docs/images/085-kidney.png)

*0.2.85 · Vasopressin · Z-Anatomy body with HuBMAP kidneys.* The cube beside the body shows a section of the collecting duct. You can turn the section to see where blood meets the tissue.

## 🫀 One lesson, two atlases

In **0.2.85**, choose **Explore → Body → BP3D**, then **Hormones → Insulin**. The title identifies the active atlas. Press **BP3D** again in Explore to return to the original body.

| 0.2.85 · Z-Anatomy | 0.2.85 · BodyParts3D |
| --- | --- |
| [![Insulin chapter 3 with the Z-Anatomy skeleton and liver](docs/images/085-insulin-z-anatomy.png)](docs/images/085-insulin-z-anatomy.png) | [![Insulin chapter 3 with the independent DBCLS BodyParts3D skeleton and liver](docs/images/085-insulin-bodyparts3d.png)](docs/images/085-insulin-bodyparts3d.png) |
| The default atlas has 3,639 selectable structures. | The independent DBCLS atlas has 2,234 parts. |

Both frames show the same insulin chapter. Compare the liver and skeleton on the left of each frame. The magnified liver tissue on the right comes from the same lesson in both views. The [migration register](docs/BodyParts3D-migration.md) lists the nine supported lessons and the 68 guided scenes that still use the original body.

## 🧬 From the kidney to a water channel

Why does a signal arriving from the blood change how much water the kidney returns to the body? In **Hormones → Vasopressin**, follow the signal to the blood-facing side of a collecting-duct cell. Watch vesicles bring aquaporin-2 channels to the opposite surface, where water enters from the tubular fluid.

| 0.2.85 · 2:37 · Principal cell | 0.2.85 · 4:22 · Aquaporin-2 |
| --- | --- |
| [![Collecting-duct principal cell above a capillary containing red blood cells](docs/images/085-principal-cell.png)](docs/images/085-principal-cell.png) | [![A cutaway exposes the water path through aquaporin-2 in the membrane](docs/images/085-aquaporin.png)](docs/images/085-aquaporin.png) |
| Look for the capillary below and the tubular fluid above. | Follow water through the pore in the membrane. |

Times mark the start of each passage at normal speed. Vasopressin uses the original body even when BP3D is selected. The close-ups are teaching reconstructions. The pore uses [human AQP2 coordinates, PDB 4NEF](https://www.rcsb.org/structure/4NEF). The [endocrine guide](docs/Endocrine-detail.md) explains which structures were measured and which movements are illustrative.

*All five screenshots are unedited Unity Play Mode captures of development version 0.2.85 (20086), recorded on 14 December 2026. They show the scene camera. Headset framing can differ.*

## 🗂️ Source snapshots

| Version | What the snapshot contains |
| --- | --- |
| [0.2.80 · Store source](https://github.com/ajinkyagorad/anatomy-cube/tree/store-0.2.80/unity/Assets) | Z-Anatomy with replacement urinary anatomy. All 26 cellular films are included with the app through the APK and four required Meta content files. |
| [0.2.85 · Development source](unity/Assets) | Adds the BodyParts3D option, 12 hormone lessons and 10 treatment lessons. The development build bundles both atlases, the 26 films and narration in one APK. |

The film library requires no separate add-on purchase. For the packaged experience, see the [Quest listing](https://www.meta.com/experiences/anatomy-cube/1413278335201519/). For lesson counts, packaging, playback controls and the 72 Hz performance target, see the [development guide](docs/Development.md).

### 🛠️ Work with the source

Run the offline checks from the repository root using Python 3.11 or later.

```sh
python3 -B tools/check_cube_source.py
```

- **Trace a lesson** through the [story player](unity/Assets/Anatomy/Scripts/AnatomyCubeStory.cs), [endocrine renderer](unity/Assets/Anatomy/Scripts/AnatomyCubeEndocrine.cs) and [treatment guide](docs/Treatments.md).
- **Adapt the viewer** using the [atlas integration guide](docs/Development.md#adapting-the-viewer-to-a-different-human-model) and [BodyParts3D converter](tools/bodyparts_atlas.py). You can use your own development tools or coding agents. Obtain the model separately and respect its terms.
- **Inspect the data changes** in the [Hugging Face delta](https://huggingface.co/datasets/triton7777/anatomy-cube-anatomy-data/tree/main/delta). It includes 42 curves converted into meshes and 71 adapted urinary structures. The [reconstruction guide](https://huggingface.co/datasets/triton7777/anatomy-cube-anatomy-data) describes the remaining inputs. Building the full app requires a matching Unity content workspace.

Related projects include [HumanBody](https://github.com/ajinkyagorad/HumanBody), a reference for lesson topics, and [Human Atlas](https://github.com/ashemag/human-atlas), another viewer for BodyParts3D.

## 📜 Code licence and commercial use

**Source available under a custom licence.** You may study, build and modify the original code under the [Anatomy Cube Source Licence 1.0](LICENSE.md). You may sell a substantially different product. You may not resell a copy with minor changes. For example, a new simulation that uses the viewer to teach a different task may qualify. Changing the name and swapping the atlas alone does not.

<details>
<summary><strong>Read the full code licence here</strong></summary>

# Anatomy Cube Source Licence 1.0

Copyright © 2026 the respective Anatomy Cube code authors.

**Scope.** This licence covers original Anatomy Cube application code, shaders, tools and tests in the 0.2.85 and 0.2.80 source snapshots in this repository, only to the extent their rights holders can license them independently. “You” means the person or organisation exercising these permissions.

**Study, build and share source.** You may use, copy, modify, compile and run the covered code for personal or internal use, including commercial development. You may share the source, including modified forks, free of charge under this licence. Keep the copyright notices and this licence, identify your changes and do not imply official endorsement.

**Distribute a substantially different product.** You may distribute and sell a product incorporating the covered code, in source or compiled form, without royalties under this licence if your original work substantially changes its core purpose, functionality or user experience. Use a distinct product identity. Include this licence and the copyright notices with the product, identify your changes and retain these terms for the covered code. You may choose separate terms for your own independent additions.

**No resale of copies.** You may not sell, rent, charge for access to or monetise an unchanged or superficially modified copy, including through advertising, subscriptions or a paid bundle. Renaming, changing branding or colours, translating, swapping models, fixing bugs, recompiling or porting to another platform does not by itself qualify. Combining cosmetic changes is insufficient. The test is what users can substantially do differently, regardless of how many lines changed. Distribution of compiled builds requires a substantially different product or separate permission.

**Separate rights.** This licence grants no rights to the official APK, store listing, branding, models, imagery, narration, third-party code or SDKs. Obtain the necessary rights for each separately. Nothing here restricts rights you have under applicable law or another licence, including rights under Creative Commons licences. Where ShareAlike applies, these additional restrictions do not apply to the material it covers.

**Warranty and liability.** The covered code is provided as is, without warranties of any kind. To the extent permitted by law, the authors are not liable for claims or losses arising from its use. All rights not granted here are reserved.

</details>

## 🤝 Model licences and image credits

Anatomy models: Z-Anatomy (Gauthier Kervyn and contributors), CC BY-SA 4.0, https://www.z-anatomy.com. BodyParts3D, The Database Center for Life Science, CC BY 4.0.

**[Gauthier Kervyn’s Z-Anatomy licence and FAQ](https://docs.google.com/document/d/1peWW_7IiVgTTAwcI_auv38YSJ6qGWRuTMxzzhkRpXIk/edit?tab=t.0#heading=h.dxist1y53h8t)** · [Licence at the retained revision](https://github.com/Z-Anatomy/Models-of-human-anatomy/blob/ee50ea9f12948538e88a5ec9828036d487a7449d/License.txt) · [Full app credits](https://nebulytic.com/apps/anatomy-cube/terms#anatomy-licences)

- **[Z-Anatomy](https://github.com/Z-Anatomy/Models-of-human-anatomy)** by Kousaku Okubo and Gauthier Kervyn. The project is frozen to the **7 August 2026** export. Its notice retains the historical BodyParts3D CC BY-SA 2.1 Japan credit. The Z-Anatomy adaptations and corresponding anatomy renders above are shared under [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/). Changes include meshing curves, reducing geometry, colouring structures and replacing urinary anatomy. No later Z-Anatomy model revisions are admitted.
- **[BodyParts3D](https://dbarchive.biosciencedbc.jp/en/bodyparts3d/lic.html)** supplies the independent comparison atlas. BodyParts3D, © The Database Center for Life Science licensed under CC Attribution 4.0 International. The viewer converts and groups the meshes for interactive rendering.
- **[HuBMAP Human Reference Atlas](https://github.com/hubmapconsortium/ccf-3d-reference-object-library)** supplies the adapted kidneys and urinary structures. Visible Human male v1.2, Kristen Browne, NIAID 3D Printing and Biovisualization, and the HuBMAP Consortium, [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/).

> [!WARNING]
> **Licence scope matters.** CC BY-SA 4.0 permits commercial use, including resale of covered material under its terms. Z-Anatomy’s FAQ says an app integrating its model must share both the modified model and the app code. How far ShareAlike reaches into this application remains unresolved. The custom code licence cannot restrict rights granted by another applicable licence. See the [rights review and component notices](docs/Model-sources.md) before redistributing.
