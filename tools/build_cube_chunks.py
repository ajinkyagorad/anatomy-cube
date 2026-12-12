#!/usr/bin/env python3
"""Split the full-resolution Z-Anatomy GLBs into spatial chunks for the cube-section viewer.

Per system writes <out>/NN-name.chk plus <out>/cube-index.json.

.chk layout (little endian):
  header  : 'ACHK' u32 version=2, u32 nChunks, u32 reserved
  index   : nChunks * 48 bytes: f32 min[3], f32 max[3], u32 verts, u32 tris, u64 vertOff, u64 idxOff
  blobs   : vertices 12 B each (u16 x,y,z UNORM inside the chunk AABB, u16 structure id,
            i8 nx,ny,nz SNORM smooth normal in body space, u8 0), indices u16 local.
Version 1 (until 0.2.2) had 8-byte vertices without normals; the app was flat-shaded from
screen derivatives, which the owner found ugly (round 2 feedback). Normals are area-weighted
over each structure's own triangles (structures never share vertices in the source).
Positions are written in Unity's left-handed space: glTF X is negated and every triangle's
winding reversed, so the person faces +Z with their left at -X and front faces stay front.
(Z-Anatomy's own data faces +Z with '.l' structures at +X.) Offsets are absolute file offsets. Chunks are leaves of a spatial kd split on triangle centroids,
so triangles are never cut; AABBs are tight over the vertices actually used.
"""
import json, struct, sys, os, glob
import numpy as np
from multiprocessing import Pool

MAX_TRIS = int(os.environ.get('CHUNK_TRIS', 6000))
MIN_EXTENT = 0.004

def load_glb(p):
    d = open(p, 'rb').read()
    jl = struct.unpack('<I', d[12:16])[0]
    j = json.loads(d[20:20 + jl])
    off = 20 + jl + 8
    def acc(i, dt, n):
        a = j['accessors'][i]; bv = j['bufferViews'][a['bufferView']]
        o = off + bv.get('byteOffset', 0) + a.get('byteOffset', 0)
        return np.frombuffer(d, dtype=dt, count=a['count'] * n, offset=o).reshape(-1, n) if n > 1 else np.frombuffer(d, dtype=dt, count=a['count'], offset=o)
    pr = j['meshes'][0]['primitives'][0]
    pos = acc(pr['attributes']['POSITION'], '<f4', 3)
    uv = acc(pr['attributes']['TEXCOORD_0'], '<f4', 2)
    idx = acc(pr['indices'], '<u4', 1).reshape(-1, 3)
    return pos, uv[:, 0].astype(np.uint16), idx

def split(cent, tris, out):
    # Bounds are recomputed from the centroids of THIS set at every level. Reusing the
    # parent cell's bounds after a lopsided split kept cutting the same axis and produced
    # 20 cm slabs only millimetres thick, which every cube in the head overlapped.
    if len(tris) <= MAX_TRIS:
        out.append(tris); return
    c = cent[tris]; lo = c.min(0); hi = c.max(0)
    if (hi - lo).max() < MIN_EXTENT:
        out.append(tris); return
    ax = int(np.argmax(hi - lo)); mid = (lo[ax] + hi[ax]) * 0.5
    m = c[:, ax] < mid
    if m.all() or (~m).all():
        o = np.argsort(c[:, ax]); h = len(o) // 2
        a, b = tris[o[:h]], tris[o[h:]]
    else:
        a, b = tris[m], tris[~m]
    split(cent, a, out); split(cent, b, out)

def run(args):
    src, dst = args
    pos, sid, idx = load_glb(src)
    # Structures that may not ship (EXCLUDE_IDS: comma-separated global ids) are dropped here, so their
    # geometry is not in the app at all - e.g. the non-commercial inner-ear and kidney meshes in a paid build.
    ex = [int(x) for x in os.environ.get("EXCLUDE_IDS", "").split(",") if x.strip()]
    if ex:
        keep = ~np.isin(sid[idx[:, 0]].astype(np.int64), ex)
        if not keep.all(): print(os.path.basename(src), "excluded", int((~keep).sum()), "triangles", flush=True)
        idx = idx[keep]
    pos = pos * np.array([-1.0, 1.0, 1.0], dtype=np.float32)   # glTF right-handed -> Unity
    idx = np.ascontiguousarray(idx[:, ::-1])                    # keep front faces front
    cent = pos[idx].mean(axis=1)
    # Smooth normals: area-weighted face normals summed per vertex (after the flip, so they
    # are in Unity space and point out of front faces).
    tri = pos[idx]
    fn = np.cross(tri[:, 1] - tri[:, 0], tri[:, 2] - tri[:, 0])
    vn = np.zeros_like(pos, dtype=np.float64)
    for k in range(3): np.add.at(vn, idx[:, k], fn)
    ln = np.linalg.norm(vn, axis=1, keepdims=True); vn = vn / np.maximum(ln, 1e-20)
    nq = np.clip(np.round(vn * 127), -127, 127).astype(np.int8)
    leaves = []
    split(cent, np.arange(len(idx)), leaves)
    entries, vb, ib = [], [], []
    for t in leaves:
        tv = idx[t]
        uniq, inv = np.unique(tv.ravel(), return_inverse=True)
        if len(uniq) > 65535:
            raise RuntimeError('chunk exceeds 16-bit verts: %d' % len(uniq))
        p = pos[uniq]; mn = p.min(0); mx = p.max(0); ext = np.maximum(mx - mn, 1e-6)
        q = np.clip(np.round((p - mn) / ext * 65535), 0, 65535).astype('<u2')
        v = np.zeros(len(uniq), dtype=[('p', '<u2', 3), ('id', '<u2'), ('n', 'i1', 3), ('pad', 'u1')])
        v['p'] = q; v['id'] = sid[uniq]; v['n'] = nq[uniq]
        vb.append(v.tobytes()); ib.append(inv.astype('<u2').tobytes())
        entries.append((mn, mx, len(uniq), len(t)))
    n = len(entries); base = 16 + n * 48
    vo = base; io = vo + sum(len(b) for b in vb)
    with open(dst, 'wb') as f:
        f.write(b'ACHK' + struct.pack('<III', 2, n, 0))
        for (mn, mx, nv, nt), b1, b2 in zip(entries, vb, ib):
            f.write(struct.pack('<6f2I2Q', *mn, *mx, nv, nt, vo, io)); vo += len(b1); io += len(b2)
        for b in vb: f.write(b)
        for b in ib: f.write(b)
    return os.path.basename(dst), len(idx), n, os.path.getsize(dst), [
        [*map(float, e[0]), *map(float, e[1]), e[2], e[3]] for e in entries]

if __name__ == '__main__':
    srcdir, outdir = sys.argv[1], sys.argv[2]
    os.makedirs(outdir, exist_ok=True)
    jobs = [(p, os.path.join(outdir, os.path.basename(p)[:-4] + '.chk')) for p in sorted(glob.glob(srcdir + '/*.glb'))]
    with Pool(4) as pool: res = pool.map(run, jobs)
    summary = {'maxTris': MAX_TRIS, 'systems': [{'file': r[0], 'tris': r[1], 'chunks': r[2], 'bytes': r[3]} for r in res]}
    json.dump(summary, open(os.path.join(outdir, 'cube-index.json'), 'w'), indent=1)
    json.dump({r[0]: r[4] for r in res}, open(os.path.join(outdir, 'chunk-boxes.json'), 'w'))
    for s in summary['systems']: print(s)
    # The organ lens names what it isolates: "id TAB name" from the source atlas.
    atlas = os.path.join(srcdir, 'atlas.json')
    if os.path.isfile(atlas):
        with open(os.path.join(outdir, 'names.tsv'), 'w', encoding='utf-8') as f:
            for st in json.load(open(atlas, encoding='utf-8'))['structures']:
                f.write('%d\t%s\n' % (st['id'], st['name'].replace('\t', ' ').replace('\n', ' ')))
