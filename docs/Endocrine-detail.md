# Endocrine detail in the Quest viewer

Version 0.2.85 expands **Hormones → Insulin** and **Hormones → Vasopressin**. Choose **One box** or automatic zoom to see the tissue detail. Body-only mode hides magnification. Grip the cube to turn the tissue and inspect the cut surface from the side.

Each lesson has five chapter buttons. The full script contains [36 insulin and 31 vasopressin segments](../tools/endocrine_chapters.py). Displayed captions, magnification changes and anatomical anchors follow the measured phrase boundaries. There are eight audio speeds. Pausing, replay and seeking use the same timeline.

| Chapter | Insulin | Vasopressin |
| --- | --- | --- |
| 1 | Jejunal villus, enterocyte brush border, SGLT1, sodium pump, GLUT2 and capillary | Magnocellular neuron, RNA export, rough ER, precursor and Golgi |
| 2 | Islet, beta cell, synthesis and processing of proinsulin, glucose sensing, potassium and calcium channels | Axonal transport, mature peptide, nerve ending and release into pituitary blood |
| 3 | Exocytosis, portal route, liver lobule, sinusoid, space of Disse, hepatocyte, receptor signalling and glycogen | Heart, lungs, renal circulation, collecting duct and principal cell |
| 4 | Hepatic venous drainage, cardiopulmonary passage, vastus lateralis, receptor, GLUT4 insertion and glucose entry | V2, Gs, cyclase, cAMP, protein kinase A and delivery of AQP2 to the apical membrane |
| 5 | Revisit the islet as secretion falls | AQP2 tetramer, single pore, net water movement, AQP4 exit, nearby blood and retrieval of channels |

The 12-stage insulin vessel route needs the original atlas. With BodyParts3D selected, insulin still has organ targets and microscopic views. Vasopressin uses the original atlas on both selections because the alternative lacks required targets. The other ten hormones and the separate cellular films retain their previous mechanisms.

## What to inspect

At the kidney the lumen is above the cut cell. The cilium faces that lumen. A vessel runs below the basal membrane. Keep the two compartments distinct. Vasopressin arrives on the blood side. The vesicles insert AQP2 on the opposite face. The same cell returns after the pore view so the user can follow net water transfer through the epithelium. See the [principal cell review](https://pmc.ncbi.nlm.nih.gov/articles/PMC4284417/), [vasopressin physiology](https://www.ncbi.nlm.nih.gov/sites/books/NBK279157/), [AQP2 trafficking](https://pmc.ncbi.nlm.nih.gov/articles/PMC5243240/) and [phosphorylation review](https://pmc.ncbi.nlm.nih.gov/articles/PMC9762968/).

In the insulin lesson follow the two cell types that respond differently to insulin. The hepatic view shows GLUT2, glucokinase and glycogen storage. The muscle view shows movement of GLUT4 to the surface. Islet biosynthesis is compressed into the same timeline as secretion of previously stored granules. See [intestinal transport](https://pmc.ncbi.nlm.nih.gov/articles/PMC7462918/), [insulin synthesis and release](https://www.ncbi.nlm.nih.gov/sites/books/NBK279029/), [hepatic glucose metabolism](https://pmc.ncbi.nlm.nih.gov/articles/PMC7773347/) and [insulin action](https://pmc.ncbi.nlm.nih.gov/articles/PMC4701542/).

## Evidence and limits

The tissue is reconstructed from project-authored geometry, including the CC0 journey models for pancreatic lobule, beta cell, renal cortex, hepatocyte and muscle fibre. Intracellular spaces are opened for visibility. Colours identify structures. Sizes, relative positions, concentrations, rates and particle counts are illustrative. The scene changes scale between reconstructed fields. A vessel highlight denotes a route. The viewer does not track a measured molecule through one continuous anatomical dataset.

| Source coordinates | Representation and limits |
| --- | --- |
| [3J7R](https://www.rcsb.org/structure/3J7R), [2KQP](https://www.rcsb.org/structure/2KQP), [3I40](https://www.rcsb.org/structure/3I40) | Mammalian ribosome with Sec61, first conformer of an engineered proinsulin analogue, mature insulin. The C-peptide separates schematically. |
| [7SL8](https://www.rcsb.org/structure/7SL8), [3WGU](https://www.rcsb.org/structure/3WGU), [4PYP](https://www.rcsb.org/structure/4PYP), [7WSM](https://www.rcsb.org/structure/7WSM) | SGLT1, sodium pump, GLUT1 and GLUT4. The passage through fixed protein conformations is illustrative. |
| [1V4S](https://www.rcsb.org/structure/1V4S), [6BAA](https://www.rcsb.org/structure/6BAA), [8WE6](https://www.rcsb.org/structure/8WE6) | Glucokinase and representative KATP and calcium channels. Particle motion represents flux. No simulated current or gating trajectory. |
| [6PXV](https://www.rcsb.org/structure/6PXV), [1IR3](https://www.rcsb.org/structure/1IR3), [7MLK](https://www.rcsb.org/structure/7MLK), [1O6K](https://www.rcsb.org/structure/1O6K), [1I09](https://www.rcsb.org/structure/1I09), [1P2B](https://www.rcsb.org/structure/1P2B) | Bound receptor, separate kinase domain, PI3K, Akt, GSK3 and a short glucan fragment. Association, phosphorylation and chain growth are compressed. |
| [1MKJ](https://www.rcsb.org/structure/1MKJ), [1SFC](https://www.rcsb.org/structure/1SFC) | Representative kinesin motor and neuronal SNARE core. Trafficking and membrane fusion are schematic. |
| [7KH0](https://www.rcsb.org/structure/7KH0), [6R3Q](https://www.rcsb.org/structure/6R3Q), [1RGS](https://www.rcsb.org/structure/1RGS) | V2, vasopressin and engineered G protein complex, AC9 as a structural example, bovine PKA regulatory fragment and two cAMP sites. AC9 illustrates cyclase organization and does not specify the principal cell isoform. |
| [4NEF](https://www.rcsb.org/structure/4NEF), [3GD8](https://www.rcsb.org/structure/3GD8) | Human AQP2 and AQP4. Chain A coordinates guide an illustrative 97-position path. The section exposes Asn68, Asn184 and Arg187. Ser256 is outside the resolved chain. No docking site is assigned to it. |

The [wwPDB archive and chemical components](https://www.rcsb.org/pages/usage-policy) are CC0. CCD entries include BGC, ATP, GDP, GTP and G6P. The [standard AlphaFold DB](https://alphafold.ebi.ac.uk/faq) v6 predictions for [GLUT2](https://alphafold.ebi.ac.uk/entry/P11168), [vasopressin precursor](https://alphafold.ebi.ac.uk/entry/P01185) and [liver glycogen synthase](https://alphafold.ebi.ac.uk/entry/P54840) are from Google DeepMind and EMBL-EBI under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). The precursor excludes its signal peptide. The GLUT2 display filters low confidence atoms. The models were reoriented, surfaced, simplified and coloured. See [Jumper et al.](https://doi.org/10.1038/s41586-021-03819-2) and [Varadi et al.](https://doi.org/10.1093/nar/gkad1011).

### Remaining gaps

The narration covers additional intermediates. Authored molecular states are still needed for convertase cleavage, IRS recruitment, phosphoinositide conversion, TBC1D4 and Rab, glycogen branching, vesicle fusion, and catalytic activation of PKA. The pore animation is a geometric illustration. Quantitative energetics, molecular dynamics and an expert-reviewed account of every intermediate remain open.

## Development

From the full content workspace run `python3 -B tools/endocrine_geometry.py /path/to/retained/coordinates`. The directory contains the entries above in uppercase PDB filenames with .pdb suffix, except 3J7R.cif.gz, plus ATP, GDP, GTP and G6P SDFs. The project provides BGC, the three prediction inputs with their metadata, and the five GLBs. The generator needs NumPy, SciPy, scikit-image and fast-simplification. Rebuild voice and clock together using tools/hormone_lessons.py with a private audio work directory. Generated resources and third-party data stay out of the code mirror.

Run `python3 -B tools/check_endocrine_detail.py` to check geometry indices, two distinct lobules, the pore path, phrase boundaries and all 80 revised Ogg clips. The [renderer](../unity/Assets/Anatomy/Scripts/AnatomyCubeEndocrine.cs) loads each mesh once, uses opaque depth testing and reuses material property blocks. [Play Mode checks](../tools/atlas_review/HormonePlayCheck.cs) verify cues, spatial anchors, button layouts, vessel identities and geometry estimates. Only a physical Quest can verify frame time, stereo comfort, hand tracking and passthrough.

## Independent skeleton check

The retained BodyParts3D 4.0 OBJ archive provides 2,234 surfaces without an articulated skeleton. Run `python3 -B tools/check_bodyparts_motion.py /path/to/isa_BP3D_4.0_obj_99.zip` with NumPy and SciPy to reproduce the [rigid segment check](../tools/check_bodyparts_motion.py). The right foot has 28 separate pieces, including two sesamoids. The test checks ankle distance preservation with tibia, fibula and foot moving together about a provisional hinge. Clinical joint contact, cartilage, patellar tracking and a full rig remain unvalidated. The running knee and knee-reflex lessons use the frozen primary atlas, whose two foot sesamoids share one ID. Never reuse IDs or pivot coordinates between atlases.
