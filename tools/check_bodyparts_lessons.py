"""Audit packed DBCLS lesson surfaces against the full independent lens, in millimetres."""
import struct
import numpy as np
from scipy.spatial import cKDTree
from bodyparts_migration import routing
from check_atlas_lock import CUBE, manifest, verify


def meshes(path, selected):
    data = path.read_bytes()
    pieces = {}
    for k in range(struct.unpack_from('<I', data, 8)[0]):
        *box, nv, nt, vo, io = struct.unpack_from('<6f2I2Q', data, 16+48*k)
        vertices = np.ndarray((nv, 4), '<u2', data, vo, (12, 2))
        if selected is not None and not any(i in selected for i in np.unique(vertices[:, 3])):
            continue
        faces = np.frombuffer(data, '<u2', nt*3, io).reshape(-1, 3)
        labels = vertices[faces, 3]
        if (labels != labels[:, :1]).any():
            raise ValueError(f'Mixed IDs in {path} chunk {k}')
        xyz = 1000 * (box[:3] + vertices[:, :3] * (np.array(box[3:]) - box[:3]) / 65535)
        for part in np.unique(labels):
            if selected is None or part in selected:
                pieces.setdefault(part, []).append(xyz[faces[labels[:, 0] == part]])
    return {i: np.concatenate(v) for i, v in pieces.items()}


def dot(a, b):
    return np.sum(a * b, axis=-1)


def distances(source, target):
    # Bound nearest-surface distance by testing nearby triangles. Refine the
    # tail using each triangle's enclosing radius to include all possible hits.
    pts = np.unique(source.reshape(-1, 3), axis=0)
    centres = target.mean(axis=1)
    tree = cKDTree(centres)
    radii = np.linalg.norm(target - centres[:, None, :], axis=2).max(axis=1)
    maximum = radii.max()

    def compare(tris, p):
        a, b, c = np.moveaxis(tris, -2, 0)
        normal = np.cross(b-a, c-a)
        n2 = dot(normal, normal)
        inside = n2 > 1e-20
        best = np.full(n2.shape, np.inf)
        for x, y in ((a, b), (b, c), (c, a)):
            edge, diff = y-x, p-x
            inside &= dot(np.cross(edge, diff), normal) >= 0
            frac = np.clip(dot(diff, edge) / np.maximum(dot(edge, edge), 1e-20), 0, 1)
            delta = diff - edge * frac[..., None]
            best = np.minimum(best, dot(delta, delta))
        d2 = np.where(inside, dot(p-a, normal)**2 / np.maximum(n2, 1e-20), best)
        return np.sqrt(d2)

    for j in range(0, len(pts), 2048):
        batch = pts[j:j+2048]
        idx = tree.query(batch, k=24)[1]
        best = compare(target[idx], batch[:, None, :]).min(axis=1)
        for i in np.flatnonzero(best > .3):
            candidates = np.asarray(tree.query_ball_point(batch[i], maximum + best[i]))
            good = np.linalg.norm(centres[candidates] - batch[i], axis=1) <= radii[candidates] + best[i]
            if good.any():
                best[i] = min(best[i], compare(target[candidates[good]], batch[i]).min())
        yield best



def main():
    bank = CUBE / 'bodyparts'
    pins = manifest()
    for name in ('detail.chk', 'lesson.chk', 'parts.tsv', 'story-skin.chk'):
        verify(bank / name, pins['bodyparts/' + name])
    names = {int(i): (fj, name) for i, _, fj, name in
             (x.split('\t') for x in (bank/'parts.tsv').read_text().splitlines())}
    reduced = meshes(bank/'lesson.chk', None)
    skin = meshes(bank/'story-skin.chk', None)
    _, groups, _ = routing()
    expected = {key for group in groups.values() for key in group}
    if {names[i][0] for i in reduced} != expected:
        raise ValueError('Lesson mesh IDs differ from the Unity bindings')
    if {names[i][0] for i in skin} != {'FJ2810'} or set(skin) & set(reduced):
        raise ValueError('Wrong skin ID')
    reduced.update(skin)
    full = meshes(bank/'detail.chk', set(reduced))
    print('DBCLS,part,full_triangles,lesson_triangles,mean_mm,p95_mm,max_mm')
    for i, target in sorted(reduced.items()):
        source = full[i]
        key, name = names[i]
        if key not in groups['Liver'] and i not in skin and len(source) != len(target):
            raise ValueError('Unexpected triangle reduction in ' + key)
        # Verify the same frame and side, independently of labels.
        for axis in (np.min, np.max):
            if np.max(abs(axis(source, axis=(0, 1)) - axis(target, axis=(0, 1)))) > 4:
                raise ValueError('Misaligned ' + key)
        delta = np.concatenate([*distances(source, target), *distances(target, source)])
        print(f'{key},{name},{len(source)},{len(target)},{delta.mean():.5f},'
              f'{np.percentile(delta,95):.5f},{delta.max():.5f}', flush=True)


if __name__ == '__main__':
    main()
