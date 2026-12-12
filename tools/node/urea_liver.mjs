// HuBMAP VH male liver (CC BY 4.0): keep only the liver capsule surface (other nodes are overlapping surface patches)
import { NodeIO } from '@gltf-transform/core';
import { ALL_EXTENSIONS } from '@gltf-transform/extensions';
import { prune, weld, normals } from '@gltf-transform/functions';
const io = new NodeIO().registerExtensions(ALL_EXTENSIONS);
const d = await io.read(process.argv[2]);
for (const n of d.getRoot().listNodes()) if (n.getName() !== 'VH_M_liver_capsule' && n.getMesh()) n.setMesh(null);
await d.transform(prune(), weld(), normals());
await io.write(process.argv[3], d);
