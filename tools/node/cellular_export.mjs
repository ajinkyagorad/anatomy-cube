// Krebs film data for the Unity app (Anatomy Cube, CELLULAR section).
//   node tools/node/cellular_export.mjs <outDir>
// Reads the same files the WebXR page uses (krebs/site/assets) and writes what the app loads from
// StreamingAssets/anatomy-cube/cellular/krebs:
//   meshes.bin   every mesh, node transforms baked, in the film's frame (glTF: +Y up, right-handed; body in metres,
//                enzymes in angstrom, membrane proteins in nm - exactly as in the GLBs). Layout: "CMSH", u32 count, then per
//                mesh: u8 nameLen, name, u32 nVerts, u32 nIndices, f32 xyz[nVerts], u32 index[nIndices].
//   atoms/<key>.bin   "CATM", u32 n, u8 unit (0 = angstrom, 1 = nm), f32 xyz[n], u8 element[n] (0 C, 1 N, 2 O, 3 S, 4 P, 5 other)
// The body comes from data/raw/body2.glb (tools/blender/export_body2.py): the page's optimised copy has the right thigh
// and the vastus lateralis joined into "muscles_context", so they cannot be coloured or cut on their own there.
import { NodeIO } from '@gltf-transform/core';
import { ALL_EXTENSIONS } from '@gltf-transform/extensions';
import { MeshoptDecoder } from 'meshoptimizer';
import fs from 'fs';
import path from 'path';
await MeshoptDecoder.ready;
const io = new NodeIO().registerExtensions(ALL_EXTENSIONS).registerDependencies({ 'meshopt.decoder': MeshoptDecoder });
const root = path.resolve(path.dirname(new URL(import.meta.url).pathname), '../..');
const out = process.argv[2]; if (!out) { console.error('outDir?'); process.exit(2); }
fs.mkdirSync(path.join(out, 'atoms'), { recursive: true });
const site = path.join(root, 'krebs/site/assets');
const meshes = [];
async function glb(file, prefix) {
  const doc = await io.read(file);
  for (const n of doc.getRoot().listNodes()) {
    const m = n.getMesh(); if (!m) continue;
    const W = n.getWorldMatrix(); let k = 0;
    for (const p of m.listPrimitives()) {
      if (p.getMode() !== 4) throw new Error(file + ': not triangles');
      const pos = p.getAttribute('POSITION'), idx = p.getIndices(), nv = pos.getCount();
      const xyz = new Float32Array(nv * 3), e = [0, 0, 0];
      for (let i = 0; i < nv; i++) { pos.getElement(i, e);
        xyz[3 * i] = W[0] * e[0] + W[4] * e[1] + W[8] * e[2] + W[12];
        xyz[3 * i + 1] = W[1] * e[0] + W[5] * e[1] + W[9] * e[2] + W[13];
        xyz[3 * i + 2] = W[2] * e[0] + W[6] * e[1] + W[10] * e[2] + W[14]; }
      const ni = idx ? idx.getCount() : nv, ind = new Uint32Array(ni);
      for (let i = 0; i < ni; i++) ind[i] = idx ? idx.getScalar(i) : i;
      meshes.push({ name: prefix + (prefix.endsWith('/') ? n.getName() : '') + (k++ ? '#' + k : ''), xyz, ind });
    }
  }
}
await glb(path.join(root, 'data/raw/body2.glb'), 'body/');
const MOL = ['cs', 'aco', 'idh', 'ogdh', 'scs', 'sdh', 'fh', 'mdh', 'c1', 'c3', 'c4', 'atpase-stator', 'atpase-rotor'];
for (const k of MOL) await glb(path.join(site, 'mol', k + '.glb'), 'mol/' + k);
{ const parts = [Buffer.from('CMSH'), u32(meshes.length)];
  for (const m of meshes) { const nb = Buffer.from(m.name, 'utf8'); parts.push(Buffer.from([nb.length]), nb, u32(m.xyz.length / 3), u32(m.ind.length), Buffer.from(m.xyz.buffer), Buffer.from(m.ind.buffer)); }
  fs.writeFileSync(path.join(out, 'meshes.bin'), Buffer.concat(parts)); }
function u32(v) { const b = Buffer.alloc(4); b.writeUInt32LE(v); return b; }
for (const k of MOL) { const a = JSON.parse(fs.readFileSync(path.join(site, 'atoms', k + '.json'), 'utf8'));
  if (a.pos.length !== a.n * 3 || a.el.length !== a.n) throw new Error('atoms ' + k);
  fs.writeFileSync(path.join(out, 'atoms', k + '.bin'), Buffer.concat([Buffer.from('CATM'), u32(a.n), Buffer.from([a.unit === 'A' ? 0 : 1]), Buffer.from(new Float32Array(a.pos).buffer), Buffer.from(Uint8Array.from(a.el))])); }
for (const f of ['timeline-zoom.json', 'vl-section.json', 'membrane.json', 'proteins.json', 'ligands.json']) fs.copyFileSync(path.join(site, f), path.join(out, f));
fs.copyFileSync(path.join(root, 'data/raw/body2.json'), path.join(out, 'body2.json'));
fs.mkdirSync(path.join(out, 'img'), { recursive: true });
for (const f of fs.readdirSync(path.join(site, 'img'))) fs.copyFileSync(path.join(site, 'img', f), path.join(out, 'img', f));
console.log(JSON.stringify(meshes.map(m => [m.name, m.xyz.length / 3, m.ind.length / 3])));
