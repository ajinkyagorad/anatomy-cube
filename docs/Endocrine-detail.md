# Endocrine detail in the Quest viewer

Version 0.2.84 changes two of the twelve hormone lessons. Choose **Hormones → Insulin** or **Hormones → Vasopressin**. Use **One box** or the automatic zoom setting to see the tissue detail. Body-only mode deliberately hides magnification. Gripping the viewer rotates the same 3D geometry. The panel controls playback.

## What to look for

| Spoken cue | Insulin | Vasopressin |
| --- | --- | --- |
| 1 | Intestinal source of glucose, followed by a change of scale into the pancreas | Hypothalamic neuron, rough ER and Golgi |
| 2 | Islet, beta cell, ribosome-bearing ER, proinsulin and Golgi | Granules moving down an axon and release at the posterior pituitary |
| 3 | C-peptide separation, secretion and portal route toward liver | Circulation toward kidney, cortex and collecting duct |
| 4 | Cardiopulmonary passage and muscle GLUT4 recruitment | V2 binding, cAMP binding to the regulatory subunit of PKA and delivery of AQP2 |
| 5 | Revisit the beta cell as secretion falls | Water entry from the lumen and exit toward blood, followed by central feedback |

The narration clock sets both the visible layer and the anatomical location. A sentence may span two locations. For insulin cue 3 the gland stays selected through cleavage. For vasopressin cue 5 the kidney stays selected during water transport. The steps in the vessel sequences are timed highlights. They do not measure concentrations, individual particle trajectories or transit times. The 12-stage insulin sequence requires the original atlas. The independent DBCLS selection has the organ targets and the microscopic sequence. The 10-stage vasopressin route uses the original atlas on both selections because the alternate body lacks several required targets.

## Scientific scope

The [insulin reference](https://www.ncbi.nlm.nih.gov/sites/books/NBK279029/) describes biosynthesis, processing, storage and secretion. ER synthesis and release of an already stored granule take place on different timescales. The model shows a folded reference conformation, the connecting peptide and the two retained chains with their disulfides. It compresses the steps of folding, enzyme cleavage and exocytosis. Calcium triggering is narrated. There is no simulated calcium current or atomistic fusion pore.

The [vasopressin reference](https://www.ncbi.nlm.nih.gov/sites/books/NBK279157/) and [renal response review](https://pmc.ncbi.nlm.nih.gov/articles/PMC9762968/) describe the secretory and collecting-duct pathways. The axon is a reconstructed segment. The precursor and granule processing are represented as cargo, with the mature peptide visible at release and binding. AQP2 appears at the lumen-facing membrane. AQP4 represents one basolateral exit route. The model omits further intermediates, including G proteins, adenylyl cyclase and individual phosphorylation sites.

Molecular layers show selected deposited conformations. Backbone tubes follow alpha carbons, leaving gaps where coordinates are unresolved. Positions and animation between states are illustrative. Relative sizes change at each magnification. Organelles and cells are reconstructions. The viewer does not model molecular dynamics or give quantitative kinetics.

| Coordinates | Use |
| --- | --- |
| [2KQP](https://www.rcsb.org/structure/2KQP) | Proinsulin analogue, first conformer. Residues 1–30 and 66–86 remain connected. The released C-peptide spans 33–63. |
| [7KH0](https://www.rcsb.org/structure/7KH0) | V2 receptor and vasopressin. Chains R and L retain their relative positions in the bound state. |
| [1RGS](https://www.rcsb.org/structure/1RGS) | Bovine PKA regulatory fragment and two cAMP sites, used to explain binding. |
| [4NEF](https://www.rcsb.org/structure/4NEF) and [3GD8](https://www.rcsb.org/structure/3GD8) | Human AQP2 and AQP4. The latter uses deposited biological assembly transforms. |
| [7WSM](https://www.rcsb.org/structure/7WSM) and [BGC](https://www.rcsb.org/ligand/BGC) | GLUT4 and beta-D-glucopyranose. The path through a fixed transporter is schematic. |

## Reading the cutaway

At the kidney the duct lumen faces the upper membrane. A short primary cilium, sparse surface projections, folded lateral boundaries and basal organelles reflect the organization of a collecting-duct principal cell. See the [collecting duct review](https://pmc.ncbi.nlm.nih.gov/articles/PMC3516049/). The nucleus is recessed into the wall. The two membrane faces and intracellular compartment are magnified to keep the molecular route legible. The colors distinguish the displayed structures and have no quantitative meaning.

## Development

In the complete content workspace, run `python3 -B tools/endocrine_geometry.py /path/to/retained/pdb` from the project root. Provide the six PDB entries above with uppercase identifiers and lowercase `.pdb` extensions. The other inputs are the existing CCD BGC file and the project's authored pancreas lobule, beta-cell and kidney cortex meshes. The [baker](../tools/endocrine_geometry.py) writes a Unity Resources binary. Generated meshes, narration and third-party data stay out of this code mirror.

The [renderer](../unity/Assets/Anatomy/Scripts/AnatomyCubeEndocrine.cs) loads each mesh once, uses opaque depth testing and reuses material property blocks. The volume has no backing. Its empty space shows the current environment. [Play Mode checks](../tools/atlas_review/HormonePlayCheck.cs) verify narrated cues, spatial anchors, button layouts, vessel identities and geometry estimates. Only headset profiling can establish frame time, stereo comfort, hand tracking and physical passthrough.

## Independent skeleton check

The retained BodyParts3D 4.0 OBJ archive provides 2,234 surfaces without an articulated skeleton. Run `python3 -B tools/check_bodyparts_motion.py /path/to/isa_BP3D_4.0_obj_99.zip` with NumPy and SciPy to reproduce the [rigid segment check](../tools/check_bodyparts_motion.py). The right foot has 28 separate pieces, including two sesamoids. The test checks ankle distance preservation with tibia, fibula and foot moving together about a provisional hinge. Clinical joint contact, cartilage, patellar tracking and a full rig remain unvalidated. The running knee and knee-reflex lessons use the frozen primary atlas, whose two foot sesamoids share one ID. Never reuse IDs or pivot coordinates between atlases.
