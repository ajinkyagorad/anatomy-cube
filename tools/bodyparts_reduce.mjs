// Meshoptimizer 1.2.0. Preserve original vertices and constrain the geometric error.
import fs from 'node:fs';
import { pathToFileURL } from 'node:url';
const { MeshoptSimplifier } = await import(pathToFileURL(process.argv[2]).href);
await MeshoptSimplifier.ready;
const [pos, faces, target] = JSON.parse(fs.readFileSync(0, 'utf8'));
const [kept] = MeshoptSimplifier.simplify(
  Uint32Array.from(faces), Float32Array.from(pos), 3, target * 3, 0.02, ['LockBorder']);
process.stdout.write(JSON.stringify(Array.from(kept)));
