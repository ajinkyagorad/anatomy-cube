import { NodeIO } from '@gltf-transform/core';
import { ALL_EXTENSIONS } from '@gltf-transform/extensions';
import fs from 'fs';
import { MeshoptDecoder } from 'meshoptimizer';
await MeshoptDecoder.ready;
const io = new NodeIO().registerExtensions(ALL_EXTENSIONS).registerDependencies({ 'meshopt.decoder': MeshoptDecoder });
const out = {};
for (const f of process.argv.slice(2)) {
  try {
    const doc = await io.read(f); let tris = 0, verts = 0, prims = 0;
    for (const m of doc.getRoot().listMeshes()) for (const p of m.listPrimitives()) {
      prims++; const idx = p.getIndices(), pos = p.getAttribute('POSITION');
      verts += pos ? pos.getCount() : 0; tris += idx ? idx.getCount() / 3 : (pos ? pos.getCount() / 3 : 0);
    }
    out[f] = { tris, verts, prims, nodes: doc.getRoot().listNodes().length, bytes: fs.statSync(f).size };
  } catch (e) { out[f] = { error: String(e) }; }
}
console.log(JSON.stringify(out));
