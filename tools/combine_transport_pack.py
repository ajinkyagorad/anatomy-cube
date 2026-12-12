"""Combine the two released v1 collections for the private 0.2.77 player."""
import argparse
import hashlib
import json
import os
import tempfile
from pathlib import Path
from zipfile import ZIP_STORED, ZipFile, ZipInfo


def build(mechanisms, pilots, output):
    inputs = ((mechanisms, "cell.mechanisms"), (pilots, "cell.molecular-pilots"))
    files = {}
    films = []
    for path, sku in inputs:
        with ZipFile(path) as archive:
            part = json.loads(archive.read("module.json"))
            if (part["sku"], part["formatVersion"], part["version"]) != (sku, 1, 1):
                raise ValueError(f"{path.name} is not the expected version 1 package")
            for film in part["items"]:
                if film in films:
                    raise ValueError(f"Duplicate film {film}")
                films.append(film)
            for record in part["files"]:
                name = record["path"]
                if name in files or not name.startswith("cellular/") or ".." in name.split("/"):
                    raise ValueError(f"Invalid or duplicate member {name}")
                files[name] = record
    manifest = dict(formatVersion=1, sku="cell.mechanisms", title="Cellular Metabolism and Transport",
                    version=2, minAppCode=20078, items=films, files=list(files.values()),
                    bytes=sum(f["bytes"] for f in files.values()))
    with tempfile.NamedTemporaryFile(dir=output.parent, delete=False) as pending:
        temp = Path(pending.name)
    try:
        with ZipFile(temp, "w", ZIP_STORED) as target:
            target.writestr(ZipInfo("module.json", (2026, 12, 6, 0, 0, 0)), json.dumps(manifest, indent=1))
            for path, _ in inputs:
                with ZipFile(path) as archive:
                    for record in json.loads(archive.read("module.json"))["files"]:
                        name = record["path"]
                        data = archive.read(name)
                        if len(data) != record["bytes"] or hashlib.sha256(data).hexdigest() != record["sha256"]:
                            raise ValueError(f"{path.name}: failed payload verification for {name}")
                        target.writestr(ZipInfo(name, archive.getinfo(name).date_time), data)
        os.replace(temp, output)
    finally:
        temp.unlink(missing_ok=True)
    print(f"{output.name}: {len(films)} films, {len(files)} verified files, {output.stat().st_size} download bytes")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("mechanisms", "pilots", "output"):
        parser.add_argument(name, type=Path)
    args = parser.parse_args()
    build(args.mechanisms, args.pilots, args.output)
