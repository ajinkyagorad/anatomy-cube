"""Validate the retained inputs and Cube atlas offline. This tool cannot update the pins."""
import argparse
import hashlib
from pathlib import Path
import re

ROOT = Path(__file__).resolve().parents[1]
CUBE = ROOT / 'unity/Assets/StreamingAssets/anatomy-cube'
LOCK = ROOT / 'unity/Assets/ServerBuild/Editor/CubeAtlasLock.cs'
REVISION = 'ee50ea9f12948538e88a5ec9828036d487a7449d'
BLEND = '9f08a17ea0115fed80b2a73ecdf0a1bc2ab2f6956f37c593ce23d513ea35afcd'
INPUTS = {
    'Z-Anatomy.zip': 'e029688545627bd0214b269e1063143abb580aad72b2c2445d6d8a9a0d9da736',
    'License.txt': '196b66b56551a862e59872f7cdb70e6d9a6ad84e9105962fca8ec28c14e97520',
    'Readme.md': '2439e8ccea759c644bbaf2f6fd48551fe054bfda30fd3d97d8384f75273466b3',
}


def verify(path, expected):
    digest = hashlib.sha256()
    with Path(path).open('rb') as f:
        for block in iter(lambda: f.read(1024 * 1024), b''):
            digest.update(block)
    if digest.hexdigest() != expected:
        raise ValueError(f'Unapproved file {path}. Restore the frozen input. Do not refresh Z-Anatomy.')


def require_blend(path):
    if not path:
        raise ValueError('Open the retained 7 Aug 2026 Startup.blend before exporting')
    verify(path, BLEND)


def manifest():
    source = LOCK.read_text()
    pairs = re.findall(r'^([0-9a-f]{64})  (\S+)$', source, re.M)
    pins = {name: digest for digest, name in pairs}
    if REVISION not in source or len(pairs) != 37 or len(pins) != 37:
        raise ValueError('Incomplete Cube atlas lock')
    return pins


def check(root):
    pins = manifest()
    for name, digest in pins.items():
        verify(root / name, digest)
    for path in root.rglob('*'):
        if not path.is_file() or path.suffix == '.meta':
            continue
        name = path.relative_to(root).as_posix()
        if name in pins:
            continue
        if name.lower().startswith('bodyparts/') or path.suffix.lower() in (
                '.chk', '.blend', '.obj', '.fbx', '.glb', '.gltf', '.zip'):
            raise ValueError(f'Unexpected model file {name}')
    print(f'PASS {len(pins)} frozen atlas files for {REVISION}')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--cube', type=Path, default=CUBE)
    parser.add_argument('--source', type=Path, help='Directory with retained ZIP, Readme.md and License.txt')
    parser.add_argument('--blend', type=Path, help='Retained Startup.blend')
    args = parser.parse_args()
    if args.source:
        for filename, sha in INPUTS.items():
            verify(args.source / filename, sha)
        print('PASS retained Z-Anatomy archive and notices')
    if args.blend:
        require_blend(args.blend)
        print('PASS retained Blender source')
    check(args.cube)
