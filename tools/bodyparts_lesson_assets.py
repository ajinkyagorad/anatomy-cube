"""Generate BodyParts3D lesson surfaces and outline directly from the DBCLS archive."""
import argparse
import importlib.util
from pathlib import Path
import re
import zipfile
import subprocess
import json
import numpy as np
from check_atlas_lock import verify, ROOT
from bodyparts_migration import routing

SOURCE = 'ac7d9ab0b3d75b4c75445f0f39e3782f309bbb321d2191f449773107ae504793'


def extract(source, path):
    raw = source.read(path).decode()
    vertices = np.fromstring(raw.split('\nv ', 1)[1].split('\nvn ', 1)[0].replace('\nv ', ' '),
                             sep=' ').reshape(-1, 3)
    faces = np.fromstring(re.sub(r'//\d+', '', raw.split('\nf ', 1)[1].replace('\nf ', ' ')),
                          dtype=np.int32, sep=' ').reshape(-1, 3) - 1
    # Match bodyparts_atlas.py. No registration against another atlas.
    vertices = (vertices[:, [0, 2, 1]] * [1, 1, -1] + [0, 78.1112, -100]) * .001
    return vertices, faces


def simplify(vertices, faces, count, optimizer):
    # Duplicate positions split for OBJ normals must not pin artificial seams.
    points, back = np.unique(vertices, axis=0, return_inverse=True)
    data = [points.ravel().tolist(), back.ravel()[faces].ravel().tolist(), count]
    proc = subprocess.run(['node', str(Path(__file__).with_name('bodyparts_reduce.mjs')), optimizer],
                          input=json.dumps(data), text=True, capture_output=True, check=True)
    triangles = np.array(json.loads(proc.stdout), dtype=np.int32).reshape(-1, 3)
    used, compact = np.unique(triangles, return_inverse=True)
    return points[used], compact.reshape(-1, 3)


def build(archive, writer, out, optimizer):
    verify(archive, SOURCE)
    spec = importlib.util.spec_from_file_location('cube', writer)
    cube = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(cube)
    cube.MAX_TRIS = 6000
    out.mkdir(exist_ok=True, parents=True)
    _, groups, _ = routing()
    if not groups or len(groups['Liver']) != 9:
        raise ValueError('Missing BodyParts3D lesson bindings')
    with zipfile.ZipFile(archive) as source:
        objects = sorted(p for p in source.namelist() if p.endswith('.obj'))
        table = {Path(p).stem: (i, p) for i, p in enumerate(objects, 1)}
        for name, mapping in [('story-skin', {'Skin': ['FJ2810']}), ('lesson', groups)]:
            target = out / (name + '.chk')
            if target.exists():
                raise FileExistsError(target)
            verts, faces, ids = [], [], []
            offset = 0
            for region, keys in mapping.items():
                for key in keys:
                    part_id, path = table[key]
                    v, f = extract(source, path)
                    if region in ('Skin', 'Liver'):
                        # The nine hepatic surfaces contain many internal partitions.
                        # Keep each segment and its own ID for the narrated views.
                        count = 24000 if region == 'Skin' else max(800, round(len(f) * .36))
                        v, f = simplify(v, f, count, optimizer)
                    verts.append(v.astype('f'))
                    faces.append(f + offset)
                    ids.append(np.full(len(v), part_id, '<u2'))
                    offset += len(v)
            arrays = np.vstack(verts), np.concatenate(ids), np.vstack(faces)
            cube.load_glb = lambda _: arrays
            print(cube.run((name, str(target)))[:4])


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('archive', type=Path)
    parser.add_argument('out', type=Path)
    parser.add_argument('--writer', type=Path, default=Path(__file__).with_name('build_cube_chunks.py'))
    parser.add_argument('--optimizer', type=Path, default=ROOT / 'data/films-port/tools/node_modules/meshoptimizer/index.js')
    args = parser.parse_args()
    build(args.archive, args.writer, args.out, args.optimizer)
