# BodyParts3D migration · 12 December 2026

**Integrated app, opt-in preview.** Under **Explore → Body → BP3D**, wait for the comparison body to load, then open Hormones or Treatments. The lesson title identifies the atlas. Press BP3D again in Explore to return. The primary body remains the default. The separate isolated viewer has no guided lessons.

## Which scenes use which body?

| Content | Direct DBCLS while selected | Still on the original atlas |
| --- | --- | --- |
| Hormones | Insulin, glucagon, adrenaline, melatonin | Cortisol, vasopressin, aldosterone, calcium, thyroid, growth, testosterone, erythropoietin |
| Treatments | Influenza, coronary disease, diabetes, depression, anxiety | Cold, asthma, rhinitis, blood pressure, knee |
| Other active guided scenes | None | 55 across senses, normal physiology, conditions, implants, surgery, sensors and imaging |
| Held outside the normal menu | None | Hearing and digestion, excluded from the 77 active scenes |

Nine complete lessons cover 45 of 110 hormone and treatment cues. The remaining 68 active scenes use the original body. The [runtime mapping](../unity/Assets/Anatomy/Scripts/AnatomyCubePartsLessons.cs) lists 48 DBCLS components for 15 target groups. Every cue in a lesson must resolve before playback begins on BP3D. Missing components, incomplete cues and unsupported lessons use the primary body for the whole sequence. Each atlas retains its own IDs, labels, bounds and selection texture. Stopping a lesson restores the selected exploration view.

- Preserve paired targets and distinctions between parts. Examples include both hypothalamic components, both optic retinae, the right atrial wall, the right coronary trunk, 23 jejunal components and nine hepatic segments. Group the liver as one target. Two segment records share a source name. Do not infer individual segment numbering from that label.
- Next priorities include distinguishing the pituitary lobes, verifying renal cortex and medulla, and validating lung lobes, nasal lining and meniscus geometry. The whole pituitary cannot stand in for its anterior lobe. Review exact side, moving landmarks, instruments and image registration before changing additional routes.
- **Cellular films are counted separately.** 23 of 26 contain meshes named `body/…`. Aquaporin, haemoglobin binding and chromatin have no such names. Check their other assets before claiming independence. The shared entry map still has original thigh, liver, pancreas, hip and abdominal wall surfaces and site coordinates. Film mesh names indicate review work and do not establish provenance.
- Keep the 7 August 2026 [frozen primary model, HuBMAP replacements and credits](Model-sources.md), including overview, skin, volumes, labels and all 32 exclusions. No newer Z-Anatomy data is permitted.

## Detail and validation

The full 2,234-part inspection bank is unchanged. The new lesson bank has 227,468 triangles across all targets. 39 parts retain their original triangle counts. The nine hepatic parts use about 36% of their full triangles for playback. The reference skin uses 24,000 triangles. Both files together add 3,179,492 uncompressed bytes.

Bidirectional vertex-to-surface sampling against the packed full meshes gave a maximum per-segment 95th percentile of 0.088 mm for the liver, with a worst sample of 1.055 mm. The outline measured 0.704 mm and 1.725 mm respectively, rounded up. These estimates measure packing and simplification error against the same source. Anatomical accuracy and animation still require review. Liver partition seams are visible. A cross-section test filled 140 closed contours and left 165 open chains hollow.

Unity Play Mode exercised the 22 lessons with BP3D selected and again on the default atlas. The highest sampled BP3D scene estimate was 220,918 of 300,000 budgeted triangles, including context. This is the app's geometry estimate at cue samples. Test continuous playback, transitions, selection and cuts on Quest at 72 Hz (13.89 ms per frame) before changing any default. Desktop Play Mode has no headset or working OpenXR runtime.

## Regenerate and review

In the complete workspace, run the following from the project root. Supply the pinned independent DBCLS ZIP, a fresh output directory, NumPy, SciPy, Node, meshoptimizer 1.2.0 and the [chunk writer](../tools/build_cube_chunks.py) from the private source checkout. The full server project can use its retained DataPipeline/cube writer via the same argument. Check output against approved pins before use. Never derive new pins from staging.

```sh
python3 -B tools/bodyparts_lesson_assets.py "$DBCLS_ZIP" "$NEW_DIRECTORY" --writer "$CHUNK_WRITER" --optimizer "$MESHOPTIMIZER_INDEX_JS"
python3 -B tools/check_cube_source.py
python3 -B tools/check_atlas_lock.py
python3 -B tools/check_bodyparts_lessons.py
python3 -B tools/bodyparts_migration.py --out migration.csv
```

The CSV is generated from the packaged catalogue, film manifests, target groups and runtime allowlist. It requires a new output filename. Unmapped names describe pending bindings, not a finding that a given organ is unavailable in DBCLS. The source-only checkout supports the source check independently.

For Play Mode, use a separate complete Unity project copy. Copy [AnatomicalReview.cs](../tools/atlas_review/AnatomicalReview.cs) into `Assets/Anatomy/Scripts` and [HormonePlayCheck.cs](../tools/atlas_review/HormonePlayCheck.cs) into `Assets/ServerBuild/Editor`. Run Unity with graphics enabled and `-executeMethod HormonePlayCheck.Run`, setting `CUBE_AUDIT_DIR` to a new directory and `CUBE_AUDIT_BP=1`. Repeat with a separate directory and `CUBE_AUDIT_BP=0`. Preserve the logs and compare routes, IDs, captured surfaces, cues and geometry counts. Keep test scripts out of the shipped project.

BodyParts3D, © The Database Center for Life Science licensed under CC Attribution 4.0 International.

[Source and attribution](https://dbarchive.biosciencedbc.jp/en/bodyparts3d/lic.html) · [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). Direct DBCLS data has been transformed to Unity coordinates, grouped, selected, simplified in part, packed, coloured and rendered.
