// For heavy HuBMAP GLBs: fold COLOR_0 into material colour, drop split normals, weld, simplify, recompute normals.
import { NodeIO } from '@gltf-transform/core';
import { ALL_EXTENSIONS } from '@gltf-transform/extensions';
import { weld, simplify, normals, dedup, prune } from '@gltf-transform/functions';
import { MeshoptSimplifier, MeshoptDecoder } from 'meshoptimizer';
await MeshoptSimplifier.ready; await MeshoptDecoder.ready;
const [inp, out, target] = process.argv.slice(2);
const io = new NodeIO().registerExtensions(ALL_EXTENSIONS).registerDependencies({ 'meshopt.decoder': MeshoptDecoder });
const doc = await io.read(inp);
let tris = 0;
for (const m of doc.getRoot().listMeshes()) for (const p of m.listPrimitives()) {
  const c = p.getAttribute('COLOR_0');
  if (c) {
    const n = c.getCount(), el = c.getElementSize(), t = [0, 0, 0]; const v = [];
    for (let i = 0; i < n; i += Math.max(1, (n / 2000) | 0)) { c.getElement(i, v); t[0] += v[0]; t[1] += v[1]; t[2] += v[2]; t.n = (t.n || 0) + 1; }
    let mat = p.getMaterial(); if (!mat) { mat = doc.createMaterial(); p.setMaterial(mat); }
    const f = mat.getBaseColorFactor(); mat.setBaseColorFactor([f[0] * t[0] / t.n, f[1] * t[1] / t.n, f[2] * t[2] / t.n, f[3]]);
    p.setAttribute('COLOR_0', null);
  }
  p.setAttribute('NORMAL', null);
  tris += p.getIndices() ? p.getIndices().getCount() / 3 : p.getAttribute('POSITION').getCount() / 3;
}
const ratio = Math.min(1, Number(target) / tris);
await doc.transform(dedup(), weld(), simplify({ simplifier: MeshoptSimplifier, ratio, error: 0.01, lockBorder: false }), normals({ overwrite: true }), prune());
await io.write(out, doc);
