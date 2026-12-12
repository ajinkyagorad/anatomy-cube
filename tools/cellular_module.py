#!/usr/bin/env python3
"""Packs an add-on module file (.acm) for Anatomy Cube: ADDONS.md section 4.

  tools/cellular_module.py pack <out.acm> --sku cell.mechanisms --version 1 --min-app-code 20061 [--title T] [--keep krebs]
  tools/cellular_module.py pack-group <out.acm> --sku cell.nerve-muscle-heart --version 1
  tools/cellular_module.py list <file.acm>          the manifest and a hash check of every entry

The Cellular module holds every LISTED film of the staged catalogue (catalogue.json "listedByData") except the ones
named by --keep (they stay in the APK), plus the shared packs. A .acm is a ZIP with stored (uncompressed) entries:
"module.json" first, then the files under their StreamingAssets/anatomy-cube/ paths ("cellular/<film>/...",
"cellular/packs/..."). Unity's .meta files are left out. Nothing is removed from the project.
"""
import argparse, hashlib, json, os, re, sys, tempfile, zipfile
from pathlib import Path

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "unity", "Assets", "StreamingAssets", "anatomy-cube")
FORMAT = 1


def sha(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for b in iter(lambda: f.read(1 << 20), b""):
            h.update(b)
    return h.hexdigest()


def walk(rel):
    base = os.path.join(ROOT, rel)
    for d, _, names in sorted(os.walk(base)):
        for n in sorted(names):
            if n.endswith(".meta"):
                continue
            p = os.path.join(d, n)
            yield os.path.relpath(p, ROOT).replace(os.sep, "/"), p


def pack(a):
    if a.standalone_root:
        if not a.film or a.keep or len(a.film) != len(set(a.film)):
            sys.exit("standalone mode requires distinct --film IDs and no --keep")
        entries = []
        root = Path(a.standalone_root).resolve()
        for film in a.film:
            if not film or any(c not in "abcdefghijklmnopqrstuvwxyz0123456789-" for c in film):
                sys.exit("invalid film ID: " + film)
            source = root / film
            if not (source / "film.json").is_file():
                sys.exit("missing film.json for " + film)
            for path in sorted(source.rglob("*")):
                if path.is_file() and path.suffix != ".meta":
                    entries.append(((Path("cellular") / path.relative_to(root)).as_posix(), path))
        write_module(a, a.film, entries)
        return
    if a.film:
        sys.exit("--film requires --standalone-root")
    cat = json.load(open(os.path.join(ROOT, "cellular", "catalogue.json"), encoding="utf-8"))
    keep = set(a.keep or [])
    films = [x["id"] for x in cat["films"] if x.get("listedByData") and x["id"] not in keep]
    missing = [f for f in films if not os.path.isdir(os.path.join(ROOT, "cellular", f))]
    if missing:
        sys.exit("films listed but not staged (run tools/cellular_release_films.sh restore?): " + ", ".join(missing))
    entries = []
    for rel in ["cellular/" + f for f in films] + ["cellular/packs"]:
        entries += list(walk(rel))
    write_module(a, films, entries)


def pack_group(a):
    cellular = Path(ROOT) / "cellular"
    catalogue = json.loads((cellular / "catalogue.json").read_bytes())
    group = next((g for g in catalogue["modules"] if g["sku"] == a.sku), None)
    if group is None:
        sys.exit("unknown group: " + a.sku)
    a.title = group["title"]
    a.min_app_code = group["minAppCode"]
    entries = {}
    # Namespace the staged pack references (both values and meshPick keys). Every
    # group installs independently, even alongside a different revision of a shared pack.
    reference = re.compile(r'"pack:([A-Za-z0-9._/-]+)"')
    def include_shared(match):
        name = match.group(1)
        if any(part in ("", ".", "..") for part in name.split("/")):
            sys.exit("invalid shared file path: " + name)
        source = cellular / "packs" / name
        if not source.is_file():
            sys.exit("missing shared file: " + str(source))
        entries["cellular/packs/" + a.sku + "/" + name] = source
        return '"pack:' + a.sku + "/" + name + '"'

    with tempfile.TemporaryDirectory() as work:
        for film in group["films"]:
            folder = cellular / film
            if not (folder / "film.json").is_file():
                sys.exit("film is not staged: " + film)
            for path in sorted(folder.rglob("*")):
                if not path.is_file() or path.suffix == ".meta":
                    continue
                target = "cellular/" + path.relative_to(cellular).as_posix()
                source = path
                if path.suffix == ".json":
                    content = path.read_text(encoding="utf-8")
                    if '"pack:' in content:
                        source = Path(work) / target
                        source.parent.mkdir(parents=True, exist_ok=True)
                        source.write_text(reference.sub(include_shared, content), encoding="utf-8")
                        os.utime(source, (path.stat().st_mtime, path.stat().st_mtime))
                entries[target] = source
        write_module(a, group["films"], sorted(entries.items()))


def write_module(a, films, entries):
    files = [{"path": r, "bytes": os.path.getsize(p), "sha256": sha(p)} for r, p in entries]
    man = {"formatVersion": FORMAT, "sku": a.sku, "title": a.title or a.sku, "version": a.version,
           "minAppCode": a.min_app_code, "items": films, "bytes": sum(f["bytes"] for f in files), "files": files}
    tmp = a.out + ".part"
    with zipfile.ZipFile(tmp, "w", zipfile.ZIP_STORED, allowZip64=True) as z:
        z.writestr(zipfile.ZipInfo("module.json", (2026, 1, 1, 0, 0, 0)), json.dumps(man, indent=1))
        for r, p in entries:
            z.write(p, r)
    os.replace(tmp, a.out)
    print(f"{a.out}: {len(films)} films, {len(files)} files, {man['bytes'] / 1e6:.1f} MB of data, file {os.path.getsize(a.out) / 1e6:.1f} MB")
    print("films: " + ", ".join(films))


def listing(a):
    with zipfile.ZipFile(a.file) as z:
        man = json.loads(z.read("module.json"))
        files = man["files"]
        names = [entry["path"] for entry in files]
        archive_names = z.namelist()
        if (archive_names[:1] != ["module.json"] or len(set(names)) != len(names)
                or len(archive_names) != len(names) + 1
                or set(archive_names) != {"module.json", *names}):
            sys.exit("manifest and archive entries differ or contain duplicates")
        if sum(entry["bytes"] for entry in files) != man["bytes"]:
            sys.exit("module.json payload size does not match the listed files")
        bad = 0
        for f in files:
            if z.getinfo(f["path"]).file_size != f["bytes"]:
                sys.exit("size mismatch: " + f["path"])
            h = hashlib.sha256()
            with z.open(f["path"]) as content:
                for block in iter(lambda: content.read(1 << 20), b""):
                    h.update(block)
            if h.hexdigest() != f["sha256"]:
                bad += 1
                print("HASH MISMATCH " + f["path"])
        stored = all(i.compress_type == zipfile.ZIP_STORED for i in z.infolist())
    print(json.dumps({k: man[k] for k in man if k != "files"}, indent=1))
    print(f"{len(man['files'])} files, {bad} hash mismatches, all stored: {stored}")
    sys.exit(1 if bad or not stored else 0)


ap = argparse.ArgumentParser()
sub = ap.add_subparsers(dest="cmd", required=True)
p = sub.add_parser("pack"); p.add_argument("out"); p.add_argument("--sku", required=True); p.add_argument("--version", type=int, required=True)
p.add_argument("--min-app-code", type=int, required=True); p.add_argument("--title"); p.add_argument("--keep", action="append"); p.set_defaults(fn=pack)
p.add_argument("--standalone-root", help="folder holding self-contained generated film directories")
p.add_argument("--film", action="append", help="standalone film ID to include (repeat for each film)")
p = sub.add_parser("pack-group", help="pack an independently installable film group from the staged catalogue")
p.add_argument("out"); p.add_argument("--sku", required=True); p.add_argument("--version", type=int, required=True); p.set_defaults(fn=pack_group)
p = sub.add_parser("list"); p.add_argument("file"); p.set_defaults(fn=listing)
a = ap.parse_args(); a.fn(a)
