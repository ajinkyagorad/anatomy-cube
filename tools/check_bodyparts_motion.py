"""Read-only rig inventory and rigid segment sanity test on retained DBCLS geometry.

Run with the same isa_BP3D_4.0_obj_99.zip used by bodyparts_atlas.py. No
landmarks or IDs are read from the other atlas. This is a feasibility test.
"""
import argparse
from hashlib import sha256
from pathlib import Path
import zipfile

import numpy as np
from scipy.spatial import cKDTree

PIN = "ac7d9ab0b3d75b4c75445f0f39e3782f309bbb321d2191f449773107ae504793"
NAMES = Path(__file__).resolve().parents[1] / "unity/Assets/StreamingAssets/anatomy-cube/bodyparts/parts.tsv"


def inventory(archive):
    digest = sha256()
    with archive.open('rb') as stream:
        while buf := stream.read(1024 * 1024):
            digest.update(buf)
    assert digest.hexdigest() == PIN, "Unrecognized DBCLS archive"
    with zipfile.ZipFile(archive) as source:
        files = {Path(p).stem: p for p in source.namelist() if not p.endswith('/')}
        assert len(files) == 2234 and all(p.endswith('.obj') for p in files.values())
        bones = {}
        for row in NAMES.read_text().splitlines():
            _, category, fj, name = row.split('\t')
            if category != '1':
                continue
            raw = source.read(files[fj]).decode()
            points = raw.split('\nv ', 1)[1].split('\nvn ', 1)[0].replace('\nv ', ' ')
            xyz = np.fromstring(points, sep=' ').reshape(-1, 3)
            # Same transform as the body writer, including the reflection. Units here are mm.
            xyz = xyz[:, [0, 2, 1]] * [-1, 1, -1] + [0, 78.1112, -100]
            if xyz[:, 0].mean() > 0 and xyz[:, 1].min() < 140 or name in ('Right femur', 'Right patella'):
                assert 'right' in name.lower()
                bones[fj] = xyz
        print(len(files), 'OBJ surfaces. No separate animation, rig or skin-weight files.')
        return bones


def test_segment(bones):
    femur, tibia = bones['FJ3365'], bones['FJ3387']
    condyles = femur[femur[:, 1] < femur[:, 1].min()+20]
    plateau = tibia[tibia[:, 1] > tibia[:, 1].max()-17]
    # Provisional rigid hinge. This does not model sliding contact or cartilage.
    pivot = .5 * (np.median(condyles, axis=0) + np.median(plateau, axis=0))
    foot = {k: v for k, v in bones.items() if k not in ('FJ3365', 'FJ3381', 'FJ3366', 'FJ3387')}
    assert len(foot) == 28 and all(max(v[:, 1]) < 100 for v in foot.values())
    print('Right foot', len(foot), 'parts, including two separate sesamoids')
    segment = np.vstack([tibia, bones['FJ3366'], *foot.values()])
    # Verify that both endpoints and all child vertices share one pose.
    radius = np.linalg.norm(segment-pivot, axis=1)
    ankle = cKDTree(tibia).query(foot['FJ3385'])[0]
    print('Trial hinge (mm)', pivot.round(2))
    for angle in np.linspace(0, .16, 9):
        c, s = np.cos(angle), np.sin(angle)
        rotation = np.array([[1, 0, 0], [0, c, -s], [0, s, c]])

        def turn(x):
            return (x-pivot) @ rotation.T+pivot
        error = abs(np.linalg.norm(turn(segment)-pivot, axis=1)-radius).max()
        drift = abs(cKDTree(turn(tibia)).query(turn(foot['FJ3385']))[0]-ankle).max()
        assert max(error, drift) < 1e-8
        print(f'{angle:.2f} rad, ankle distance drift {drift:.2g} mm')
    print('PASS rigid child transforms. Meniscus, cartilage and joint kinematics still need review.')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('archive', type=Path)
    test_segment(inventory(parser.parse_args().archive))
