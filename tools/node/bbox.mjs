import { NodeIO } from '@gltf-transform/core';
import { ALL_EXTENSIONS } from '@gltf-transform/extensions';
import { getBounds } from '@gltf-transform/functions';
import { MeshoptDecoder } from 'meshoptimizer';
await MeshoptDecoder.ready;
const io = new NodeIO().registerExtensions(ALL_EXTENSIONS).registerDependencies({ 'meshopt.decoder': MeshoptDecoder });
for (const f of process.argv.slice(2)) { const d = await io.read(f); for (const n of d.getRoot().listNodes()) { const b = getBounds(n); console.log(f.split('/').pop(), n.getName(), b.min.map(v => v.toFixed(3)).join(','), '|', b.max.map(v => v.toFixed(3)).join(',')); } }
