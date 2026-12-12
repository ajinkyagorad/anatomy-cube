"""Create a new, private BodyParts3D-only Unity source tree. No signing or deployment."""
import argparse
import hashlib
from pathlib import Path
import shutil

TOOLS = Path(__file__).resolve().parent
UNITY = TOOLS.parent / 'unity'
MANIFEST = TOOLS / 'bodyparts_viewer.sha256'


def sha(path):
    with path.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()


def stage(bank, out):
    if out.exists() or out.resolve().is_relative_to(UNITY):
        raise ValueError('Choose an unused path outside the Unity source tree')
    files = {}
    for row in MANIFEST.read_text().splitlines():
        digest, name = row.split('  ')
        source = (UNITY / 'Assets/StreamingAssets/anatomy-cube' if name.startswith('world/') else bank) / name
        if sha(source) != digest:
            raise ValueError(f'Unrecognised BodyParts3D viewer input: {name}')
        files[name] = source
    # Copy code and XR configuration only. No caches, original atlas, shared
    # StreamingAssets, lesson audio, thumbnails, expansion files or old APKs.
    def ignore(directory, names):
        rel = Path(directory).relative_to(UNITY)
        reject = set()
        for name in names:
            stem = name.removesuffix('.meta')
            if rel == Path('Assets') and stem == 'StreamingAssets':
                reject.add(name)
            if rel in (Path('Assets/Anatomy/Resources'), Path('Assets/Resources')):
                if stem.endswith(('.json', '.jpg', '.png')) or stem in ('UI-PREVIEW-NOTICE.txt','TourHand','BodyPartsOnly.txt'):
                    reject.add(name)
        return reject
    out.mkdir(parents=True, exist_ok=False)
    for folder in ('Assets', 'Packages', 'ProjectSettings'):
        shutil.copytree(UNITY / folder, out / folder, ignore=ignore)
    root = out / 'Assets/StreamingAssets/anatomy-cube'
    for name, source in files.items():
        dest = root / name
        dest.parent.mkdir(exist_ok=True, parents=True)
        shutil.copyfile(source, dest)
    shutil.copyfile(root / 'parts.tsv', out / 'Assets/Resources/BodyPartsOnly.txt')
    shutil.copyfile(MANIFEST, out / MANIFEST.name)
    print(f'{out} • {len(files)} verified inputs • {sum(f.stat().st_size for f in files.values()):,} bytes')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('bank', type=Path, help='bodyparts_atlas.py --primary output')
    parser.add_argument('out', type=Path)
    args = parser.parse_args()
    stage(args.bank, args.out)
