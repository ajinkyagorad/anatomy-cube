#!/usr/bin/env python3
"""Build clean BodyParts3D right lower-limb bone surfaces for the Gait10dof18musc knee display.

Run on Hetzner with the existing anatomy-region-review environment. Inputs are
read-only. Registration uses estimated surface landmarks and a rigid rotation
plus uniform scale; it is a display fit, not measured Gait10dof18musc specimen geometry.
No Z-Anatomy geometry or attachment data is used.
"""
from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path
import zipfile

import numpy as np
import trimesh

ARCHIVE_SHA256 = "40665852c49f218326590e204db91064a1ecfc3c6f8cbd7bbbcaac62c7cd409e"
SOURCE_URL = "https://dbarchive.biosciencedbc.jp/data/bodyparts3d/LATEST/isa_BP3D_4.0_obj_99.zip"
DOWNLOAD_URL = "https://dbarchive.biosciencedbc.jp/en/bodyparts3d/download.html"
LICENSE_URL = "https://dbarchive.biosciencedbc.jp/en/bodyparts3d/lic.html"
ATTRIBUTION = "BodyParts3D, © The Database Center for Life Science licensed under CC Attribution 4.0 International"
GAIT10_URL = "https://raw.githubusercontent.com/opensim-org/opensim-models/d9b05d470b1a481c222372c85b75772faf8f7792/Models/Gait10dof18musc/gait10dof18musc.osim"
GAIT10_SHA256 = "5131d69cd1fc934ab367bf5984b374acdb8a7d50e043ae21701019bab0f0222e"
BONES = [
    ("right_femur", "femur_r", "FJ3365", "FMA24474", "right femur"),
    ("right_tibia", "tibia_r", "FJ3387", "FMA24477", "right tibia"),
    ("right_fibula", "tibia_r", "FJ3366", "FMA24480", "right fibula"),
    ("right_hip_bone", "pelvis", "FJ3152", "FMA16586", "right hip bone"),
]
DISTAL_FEMUR_M = np.array([-0.0045, -0.395821, 0.0], dtype=np.float64)
DISTAL_TIBIA_M = np.array([0.0, -0.43, 0.0], dtype=np.float64)
SOURCE_ANTERIOR = np.array([0.0, -1.0, 0.0], dtype=np.float64)


def digest_file(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for data in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(data)
    return digest.hexdigest()


def read_obj(raw: bytes):
    vertices, faces = [], []
    for line in raw.decode("utf-8").splitlines():
        fields = line.split()
        if not fields:
            continue
        if fields[0] == "v":
            vertices.append([float(v) for v in fields[1:4]])
        elif fields[0] == "f":
            corners = []
            for token in fields[1:]:
                index = int(token.split("/")[0])
                corners.append(index - 1 if index > 0 else len(vertices) + index)
            for i in range(1, len(corners) - 1):
                faces.append([corners[0], corners[i], corners[i + 1]])
    points = np.asarray(vertices, dtype=np.float64)
    triangles = np.asarray(faces, dtype=np.int64)
    if points.ndim != 2 or points.shape[1] != 3 or not np.isfinite(points).all():
        raise ValueError("Invalid source vertices")
    if triangles.ndim != 2 or triangles.shape[1] != 3 or triangles.min() < 0 or triangles.max() >= len(points):
        raise ValueError("Invalid source triangle indices")
    return points, triangles


def connected_face_components(mesh):
    parents = list(range(len(mesh.faces)))

    def root(index):
        while parents[index] != index:
            parents[index] = parents[parents[index]]
            index = parents[index]
        return index

    for first, second in mesh.face_adjacency:
        a, b = root(int(first)), root(int(second))
        if a != b:
            parents[b] = a
    return len({root(i) for i in range(len(parents))})


def topology(points, faces):
    mesh = trimesh.Trimesh(vertices=points, faces=faces, process=True)
    return {
        "closedAfterCoordinateMerge": bool(mesh.is_watertight),
        "windingConsistent": bool(mesh.is_winding_consistent),
        "components": connected_face_components(mesh),
        "eulerNumber": int(mesh.euler_number),
        "surfaceArea": float(mesh.area),
    }


def shaft_landmarks(points, band_fraction=0.08):
    centre = points.mean(axis=0)
    _, _, basis = np.linalg.svd(points - centre, full_matrices=False)
    superior = basis[0]
    if superior[2] < 0:
        superior = -superior
    projected = (points - centre) @ superior
    span = float(np.ptp(projected))
    proximal = points[projected >= projected.max() - span * band_fraction]
    distal = points[projected <= projected.min() + span * band_fraction]
    return {
        "proximalMm": proximal.mean(axis=0),
        "distalMm": distal.mean(axis=0),
        "pcaSuperiorAxis": superior,
        "endBandFractionOfAxisExtent": band_fraction,
        "proximalSampleVertices": int(len(proximal)),
        "distalSampleVertices": int(len(distal)),
    }


def frame_basis(proximal, distal, anterior):
    superior = proximal - distal
    superior /= np.linalg.norm(superior)
    front = anterior - np.dot(anterior, superior) * superior
    front /= np.linalg.norm(front)
    lateral = np.cross(front, superior)
    lateral /= np.linalg.norm(lateral)
    return np.column_stack((front, superior, lateral))


def fit_transform(source_prox, source_dist, target_prox_m, target_dist_m):
    source_frame = frame_basis(source_prox, source_dist, SOURCE_ANTERIOR)
    target_frame = frame_basis(target_prox_m, target_dist_m, np.array([1.0, 0.0, 0.0]))
    rotation = target_frame @ source_frame.T
    uniform_scale = float(
        np.linalg.norm(target_dist_m - target_prox_m) / (np.linalg.norm(source_dist - source_prox) * 0.001)
    )
    translation = target_prox_m - rotation @ (source_prox * uniform_scale * 0.001)
    matrix = np.eye(4)
    matrix[:3, :3] = rotation * uniform_scale * 0.001
    matrix[:3, 3] = translation
    residuals = [
        rotation @ (source_prox * uniform_scale * 0.001) + translation - target_prox_m,
        rotation @ (source_dist * uniform_scale * 0.001) + translation - target_dist_m,
    ]
    return {
        "matrixSourceMillimetresToBodyMetres": matrix,
        "rotationRightHanded": rotation,
        "rotationDeterminant": float(np.linalg.det(rotation)),
        "uniformScale": uniform_scale,
        "translationMetres": translation,
        "anchorFitRmsMetres": float(np.sqrt(np.mean(np.square(np.asarray(residuals))))),
        "sourceProximalMm": source_prox,
        "sourceDistalMm": source_dist,
        "targetProximalMetres": target_prox_m,
        "targetDistalMetres": target_dist_m,
    }


def apply_transform(points, transform):
    matrix = transform["matrixSourceMillimetresToBodyMetres"]
    return points @ matrix[:3, :3].T + matrix[:3, 3]


def json_safe(value):
    if isinstance(value, np.ndarray):
        return value.tolist()
    if isinstance(value, dict):
        return {key: json_safe(item) for key, item in value.items()}
    if isinstance(value, (list, tuple)):
        return [json_safe(item) for item in value]
    return value


def main():
    root = Path(__file__).resolve().parents[1]
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--source",
        type=Path,
        default=Path("/home/triton/projects/ResonanceQuest/SourceData/isa_BP3D_4.0_obj_99.zip"),
    )
    parser.add_argument(
        "--parts",
        type=Path,
        default=Path("/home/triton/projects/ResonanceQuest/SourceData/isa_element_parts.txt"),
    )
    parser.add_argument("--output", type=Path, default=root / "Assets/Anatomy/Resources/AnatomyKneeBones.json")
    parser.add_argument(
        "--report",
        type=Path,
        default=Path(
            "/srv/storage/argon/coding-jobs/z-anatomy-20261014T173725Z-5abf2f64/knee-validation/knee-geometry-report.json"
        ),
    )
    parser.add_argument("--triangle-budget", type=int, default=20000)
    args = parser.parse_args()

    actual_hash = digest_file(args.source)
    if actual_hash != ARCHIVE_SHA256:
        raise RuntimeError("BodyParts3D archive hash differs from the reviewed source")

    part_rows = {tuple(line.rstrip("\n").split("\t")) for line in args.parts.read_text().splitlines()[1:]}
    source = {}
    with zipfile.ZipFile(args.source) as archive:
        for name, body, element, fma, label in BONES:
            if (fma, label, element) not in part_rows:
                raise RuntimeError(f"Source identity mapping is absent: {label}")
            file = f"isa_BP3D_4.0_obj_99/{element}.obj"
            raw = archive.read(file)
            points, faces = read_obj(raw)
            source[name] = {
                "name": name,
                "body": body,
                "element": element,
                "fma": fma,
                "label": label,
                "sourceFile": file,
                "sha256": hashlib.sha256(raw).hexdigest(),
                "points": points,
                "faces": faces,
                "topology": topology(points, faces),
                "landmarks": shaft_landmarks(points) if name != "right_hip_bone" else None,
            }

    femoral = source["right_femur"]["landmarks"]
    femur_fit = fit_transform(femoral["proximalMm"], femoral["distalMm"], np.zeros(3), DISTAL_FEMUR_M)

    # Keep tibia and fibula in one source frame with one shared rigid+uniform transform
    # spanning from the knee origin (0,0,0) in tibia_r to the talus_r ankle origin (0,-0.43,0).
    shank_prox = source["right_tibia"]["landmarks"]["proximalMm"]
    shank_dist = 0.5 * (
        source["right_tibia"]["landmarks"]["distalMm"] + source["right_fibula"]["landmarks"]["distalMm"]
    )
    shank_fit = fit_transform(shank_prox, shank_dist, np.zeros(3), DISTAL_TIBIA_M)

    meshes, mesh_reports = [], []
    for name, body, element, fma, label in BONES:
        item = source[name]
        fit = shank_fit if body == "tibia_r" else femur_fit
        original_m = apply_transform(item["points"], fit)
        points = np.asarray(original_m, dtype=np.float32)
        faces = np.asarray(item["faces"], dtype=np.int32)
        if not np.isfinite(points).all() or faces.min() < 0 or faces.max() >= len(points):
            raise ValueError(f"Invalid output mesh: {name}")
        vertices = np.round(points.astype(np.float64), decimals=6)
        bounds_min, bounds_max = vertices.min(axis=0), vertices.max(axis=0)
        meshes.append(
            {
                "name": name,
                "body": body,
                "file": f"{element}.obj",
                "sourceFile": item["sourceFile"],
                "element": element,
                "fma": fma,
                "label": label,
                "units": "metres",
                "vertices": vertices.ravel().tolist(),
                "indices": faces.ravel().tolist(),
                "boundsMin": bounds_min.tolist(),
                "boundsMax": bounds_max.tolist(),
            }
        )
        mesh_reports.append(
            {
                "name": name,
                "body": body,
                "element": element,
                "fma": fma,
                "label": label,
                "sourceFile": item["sourceFile"],
                "sourceMeshSha256": item["sha256"],
                "sourceVertices": int(len(item["points"])),
                "sourceTriangles": int(len(item["faces"])),
                "outputVertices": int(len(vertices)),
                "outputTriangles": int(len(faces)),
                "sourceBoundsMm": [item["points"].min(axis=0), item["points"].max(axis=0)],
                "bodyBoundsMetres": [bounds_min, bounds_max],
                "sourceTopology": item["topology"],
                "outputTopology": topology(vertices, faces),
                "simplified": False,
                "simplificationRejection": None,
                "simplificationSurfaceError": None,
                "sourceSurfaceAreaUnits": "square millimetres",
                "outputSurfaceAreaUnits": "square metres",
                "transform": fit,
                "estimatedLandmarks": item["landmarks"],
            }
        )

    notice = {
        "dataset": "BodyParts3D 4.0",
        "downloadedDate": "2026-09-22",
        "archivePath": str(args.source),
        "archiveSha256": actual_hash,
        "sourceUrl": SOURCE_URL,
        "downloadUrl": DOWNLOAD_URL,
        "license": "CC BY 4.0",
        "licenseUrl": LICENSE_URL,
        "attribution": ATTRIBUTION,
        "sourceResolution": "Official archive labelled Polygon reduction rate = 99% IS-A Tree; no unreduced source claim.",
        "partsTablePath": str(args.parts),
        "partsTableSha256": digest_file(args.parts),
        "changes": (
            "Selected four right lower-limb bones (right hip bone, right femur, right tibia, right fibula); "
            "estimated joint landmarks; rigid rotation and uniform scale to Gait10dof18musc femur_r and tibia_r "
            "display frames; unreduced archive meshes retained (8,282 triangles total); positions rounded to 1 micrometre. "
            "Recalculate normals on import."
        ),
    }
    registration = {
        "method": "PCA shaft axis and mean surface endpoint bands spanning 8% of the axis extent; two-anchor rigid rotation and uniform scale.",
        "accuracy": "Approximate display fit; not measured Gait10dof18musc specimen registration, validated joint centres, physiological geometry or clinical accuracy.",
        "sourceAnteriorDirection": [0, -1, 0],
        "outputAnteriorDirection": "+X projected perpendicular to each shaft",
        "coordinateConvention": "Right-handed numeric Gait10dof18musc coordinates in metres. No Unity handedness conversion is performed.",
        "normalHandling": "No source normals included; recalculate Unity mesh normals after import.",
        "tibiaFibulaAlignment": "One shared rigid/uniform transform preserves their mutual source placement.",
        "femurFrame": "femur_r: estimated hip=(0,0,0); estimated distal knee anchor=(-0.0045,-0.395821,0.0).",
        "shankFrame": "tibia_r: estimated knee=(0,0,0); ankle midpoint mapped to talus_r=(0.0,-0.43,0.0).",
        "hipBoneFrame": "pelvis: same transform as femur_r so the source acetabular hip relationship is retained.",
        "gait10SourceUrl": GAIT10_URL,
        "gait10SourceSha256": GAIT10_SHA256,
        "gait10FrameLicense": "CC BY 3.0",
        "gait10FrameAttribution": "OpenSim Gait10dof18musc model (Delp, Anderson, Darryl Thelen, Ajay Seth, Ayman Habib, Chand T. John), CC BY 3.0.",
        "anchorFitRmsMeaning": "Residual on the two fitted display anchors only; near zero does not measure anatomical accuracy.",
        "femurTransform": femur_fit,
        "shankTransform": shank_fit,
    }
    resource = json_safe(
        {"version": 1, "units": "metres", "source": notice, "registration": registration, "meshes": meshes}
    )
    encoded = json.dumps(resource, separators=(",", ":"), ensure_ascii=False).encode("utf-8")
    report = json_safe(
        {
            "version": 1,
            "source": notice,
            "registration": registration,
            "meshes": mesh_reports,
            "triangleBudget": args.triangle_budget,
            "outputTriangles": sum(r["outputTriangles"] for r in mesh_reports),
            "resourceBytes": len(encoded),
            "resourceSha256": hashlib.sha256(encoded).hexdigest(),
            "verification": {
                "sourceArchiveHashVerified": True,
                "allIdentitiesVerifiedAgainstSourceTable": True,
                "allIndicesValid": True,
                "allPositionsFinite": True,
                "tibiaFibulaShareIdenticalTransform": True,
                "positiveRotationDeterminants": all(
                    abs(r["transform"]["rotationDeterminant"] - 1.0) < 1e-8 for r in mesh_reports
                ),
                "closedSourcesRemainClosed": all(
                    not r["sourceTopology"]["closedAfterCoordinateMerge"]
                    or r["outputTopology"]["closedAfterCoordinateMerge"]
                    for r in mesh_reports
                ),
            },
        }
    )
    if not report["verification"]["closedSourcesRemainClosed"]:
        raise ValueError("Closed source topology was not preserved in the final rounded output")

    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.report.parent.mkdir(parents=True, exist_ok=True)
    doc_dir = root / "Docs/Movement-2026-10-11"
    doc_dir.mkdir(parents=True, exist_ok=True)

    args.output.write_bytes(encoded)
    args.report.write_text(json.dumps(report, indent=2, ensure_ascii=False) + "\n")
    (doc_dir / "knee-geometry-report.json").write_text(json.dumps(report, indent=2, ensure_ascii=False) + "\n")

    print(
        json.dumps(
            {
                "resource": str(args.output),
                "report": str(args.report),
                "triangles": report["outputTriangles"],
                "bytes": len(encoded),
                "resourceSha256": report["resourceSha256"],
                "femurScale": femur_fit["uniformScale"],
                "shankScale": shank_fit["uniformScale"],
                "verification": report["verification"],
                "bounds": [
                    {"name": mesh["name"], "body": mesh["body"], "min": mesh["boundsMin"], "max": mesh["boundsMax"]}
                    for mesh in meshes
                ],
            }
        )
    )


if __name__ == "__main__":
    main()
