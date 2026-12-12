#!/usr/bin/env python3
"""Export and verify a right-knee musculoskeletal surrogate from the pinned CC BY 3.0 Gait10dof18musc model.

OpenSim 4.6 computes custom-joint spline kinematics, moving/conditional path points,
moment arms and constrained single-DOF Simbody effective inertia offline; no OpenSim
or Simbody runtime binaries ship in the APK.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import math
import xml.etree.ElementTree as ET
from pathlib import Path

import numpy as np
import opensim as o

PIN = "d9b05d470b1a481c222372c85b75772faf8f7792"
SOURCE_URL = f"https://raw.githubusercontent.com/opensim-org/opensim-models/{PIN}/Models/Gait10dof18musc/gait10dof18musc.osim"
HASH = "5131d69cd1fc934ab367bf5984b374acdb8a7d50e043ae21701019bab0f0222e"
NAMES = {
    "hamstrings_r": "Hamstrings (biarticular)",
    "bifemsh_r": "Biceps femoris short",
    "gastroc_r": "Gastrocnemius",
    "rect_fem_r": "Rectus femoris",
    "vasti_r": "Vasti",
}
ALL_RIGHT_MUSCLES = [
    "hamstrings_r",
    "bifemsh_r",
    "glut_max_r",
    "iliopsoas_r",
    "rect_fem_r",
    "vasti_r",
    "gastroc_r",
    "soleus_r",
    "tib_ant_r",
]
ACTIVE_KNEE_MUSCLES = [
    "hamstrings_r",
    "bifemsh_r",
    "gastroc_r",
    "rect_fem_r",
    "vasti_r",
]
CONDITIONAL_THRESHOLDS_FLEX_RAD = {
    "rect_fem_r": 1.45996,
    "vasti_r": 1.41999,
    "gastroc_r": 0.785408,
}


def vec(v) -> np.ndarray:
    return np.array([v.get(i) for i in range(3)], dtype=np.float64)


def resample(points: np.ndarray, n: int) -> np.ndarray:
    p = np.asarray(points, dtype=np.float64)
    ds = np.linalg.norm(np.diff(p, axis=0), axis=1)
    a = np.r_[0.0, np.cumsum(ds)]
    keep = np.r_[True, np.diff(a) > 1e-10]
    p = p[keep]
    a = a[keep]
    return np.array([np.interp(np.linspace(0.0, a[-1], n), a, p[:, i]) for i in range(3)]).T


def extract_current_path(state, g, femur_origin: np.ndarray) -> np.ndarray:
    cp = g.getCurrentPath(state)
    points = []
    for j in range(cp.getSize()):
        pt = cp.get(j)
        wrap = o.PathWrapPoint.safeDownCast(pt)
        if wrap:
            wp = wrap.getWrapPath(state)
            for k in range(wp.getSize()):
                world = pt.getParentFrame().findStationLocationInGround(state, wp.get(k))
                points.append(vec(world) - femur_origin)
        points.append(vec(pt.getLocationInGround(state)) - femur_origin)
    return np.asarray(points, dtype=np.float64)


def eval_hermite_length(
    q: float,
    max_angle: float,
    samples: int,
    lengths: list[float],
    arms: list[float],
    cond_thresh: float,
    cond_l_left: float,
    cond_l_right: float,
    cond_r_left: float,
    cond_r_right: float,
) -> float:
    q = float(np.clip(q, 0.0, max_angle))
    step = max_angle / (samples - 1)
    at = np.clip(q / step, 0.0, samples - 1.0)
    i = min(int(math.floor(at)), samples - 2)
    q0 = i * step
    q1 = (i + 1) * step
    if cond_thresh > 0.0 and q0 < cond_thresh < q1:
        if q < cond_thresh:
            h = cond_thresh - q0
            t = (q - q0) / h if h > 1e-9 else 0.0
            l0, l1 = lengths[i], cond_l_left
            m0, m1 = -arms[i] * h, -cond_r_left * h
        else:
            h = q1 - cond_thresh
            t = (q - cond_thresh) / h if h > 1e-9 else 0.0
            l0, l1 = cond_l_right, lengths[i + 1]
            m0, m1 = -cond_r_right * h, -arms[i + 1] * h
    else:
        h = step
        t = at - i
        l0, l1 = lengths[i], lengths[i + 1]
        m0, m1 = -arms[i] * h, -arms[i + 1] * h
    t2 = t * t
    t3 = t2 * t
    return float(
        (2.0 * t3 - 3.0 * t2 + 1.0) * l0
        + (t3 - 2.0 * t2 + t) * m0
        + (-2.0 * t3 + 3.0 * t2) * l1
        + (t3 - t2) * m1
    )


def eval_virtual_work_arm(
    q: float,
    max_angle: float,
    samples: int,
    lengths: list[float],
    arms: list[float],
    cond_thresh: float,
    cond_l_left: float,
    cond_l_right: float,
    cond_r_left: float,
    cond_r_right: float,
    eps: float = 0.001,
) -> float:
    q = float(np.clip(q, 0.0, max_angle))
    lo = max(0.0, q - eps)
    hi = min(max_angle, q + eps)
    if cond_thresh > 0.0:
        if q < cond_thresh and hi >= cond_thresh:
            hi = max(lo + 1e-5, cond_thresh - 1e-5)
            lo = max(0.0, hi - 2.0 * eps)
        elif q >= cond_thresh and lo < cond_thresh:
            lo = min(hi - 1e-5, cond_thresh + 1e-5)
            hi = min(max_angle, lo + 2.0 * eps)
    l_hi = eval_hermite_length(
        hi, max_angle, samples, lengths, arms, cond_thresh, cond_l_left, cond_l_right, cond_r_left, cond_r_right
    )
    l_lo = eval_hermite_length(
        lo, max_angle, samples, lengths, arms, cond_thresh, cond_l_left, cond_l_right, cond_r_left, cond_r_right
    )
    return float(-(l_hi - l_lo) / (hi - lo))


def simulate_trajectory(
    muscles: list[dict],
    inertia_curve: list[float],
    coriolis_curve: list[float],
    max_angle: float,
    reset_angle: float,
    flex_exc: float,
    ext_exc: float,
    steps: int = 300,
    dt: float = 0.001,
    damping: float = 1.5,
) -> dict:
    q = float(reset_angle)
    v = 0.0
    act = [0.0 for _ in muscles]
    samples = len(inertia_curve)
    trace = []
    for s in range(steps):
        for i, m in enumerate(muscles):
            u = flex_exc if m["flexor"] else ext_exc
            tau = 0.01 if u > act[i] else 0.04
            act[i] = float(u + (act[i] - u) * math.exp(-dt / tau))
        net_muscle_torque = 0.0
        for i, m in enumerate(muscles):
            length = m["eval_length"](q)
            arm = m["eval_arm"](q)
            c = math.cos(m["pennation"])
            avail = length - m["tendonSlackLength"]
            norm_fiber = avail / (c * m["optimalFiberLength"])
            offset = (norm_fiber - 1.0) / 0.45
            cap = math.exp(-offset * offset) if avail > 0.0 else 0.0
            force = act[i] * m["maxForce"] * cap * c
            net_muscle_torque += force * arm
        at = np.clip(q / max_angle * (samples - 1), 0.0, samples - 1.0)
        idx = min(int(math.floor(at)), samples - 2)
        frac = at - idx
        eff_inertia = (1.0 - frac) * inertia_curve[idx] + frac * inertia_curve[idx + 1]
        coriolis_coeff = (1.0 - frac) * coriolis_curve[idx] + frac * coriolis_curve[idx + 1]
        coriolis_torque = coriolis_coeff * (v ** 2)
        net_torque = net_muscle_torque + coriolis_torque - damping * v
        v = float(np.clip(v + (net_torque / eff_inertia) * dt, -6.0, 6.0))
        q += v * dt
        if q <= 0.0:
            q = 0.0
            if v < 0.0:
                v = 0.0
        if q >= max_angle:
            q = max_angle
            if v > 0.0:
                v = 0.0
        if (s + 1) % 50 == 0 or s == 0:
            trace.append(
                {
                    "step": s + 1,
                    "timeSeconds": round((s + 1) * dt, 4),
                    "angleRad": round(q, 7),
                    "angleDeg": round(math.degrees(q), 5),
                    "velocityRadPerSec": round(v, 7),
                    "netMuscleTorqueNm": round(net_muscle_torque, 6),
                    "coriolisTorqueNm": round(coriolis_torque, 7),
                    "effectiveInertiaKgM2": round(eff_inertia, 6),
                }
            )
    return {
        "initialAngleRad": round(reset_angle, 7),
        "flexorExcitation": round(flex_exc, 6),
        "extensorExcitation": round(ext_exc, 6),
        "finalAngleRad": round(q, 7),
        "finalAngleDeg": round(math.degrees(q), 5),
        "finalVelocityRadPerSec": round(v, 7),
        "trace": trace,
    }


def simulate_opensim_live_reduced_trajectory(
    source_path: Path,
    muscles_meta: list[dict],
    max_angle: float,
    reset_angle: float,
    flex_exc: float,
    ext_exc: float,
    steps: int = 300,
    dt: float = 0.001,
    damping: float = 1.5,
) -> dict:
    """Independent OpenSim 4.6 forward-dynamics verification of the reduced educational law.

    At every step, OpenSim evaluates exact GeometryPath lengths and moment arms from the live
    CustomJoint/MovingPathPoint/ConditionalPathPoint state and Simbody computes the constrained
    multibody acceleration q_ddot via realizeAcceleration(state) on the 4-body distal chain
    (tibia_r, talus_r, calcn_r, toes_r) with gravity set to zero.
    """
    fd_model = o.Model(str(source_path))
    fd_model.setUseVisualizer(False)
    fd_model.setGravity(o.Vec3(0.0, 0.0, 0.0))
    act_force = o.CoordinateActuator("knee_angle_r")
    act_force.setName("knee_reduced_torque")
    act_force.setOptimalForce(1.0)
    fd_model.addForce(act_force)
    fd_state = fd_model.initSystem()
    cs = fd_model.getCoordinateSet()
    for i in range(cs.getSize()):
        cs.get(i).setValue(fd_state, 0.0)
        cs.get(i).setSpeedValue(fd_state, 0.0)
        if cs.get(i).getName() != "knee_angle_r":
            cs.get(i).setLocked(fd_state, True)
    for i in range(fd_model.getMuscles().getSize()):
        fd_model.getMuscles().get(i).setAppliesForce(fd_state, False)
    act_force.setAppliesForce(fd_state, True)
    q_coord = cs.get("knee_angle_r")

    q = float(reset_angle)
    v = 0.0
    act = [0.0 for _ in muscles_meta]
    trace = []
    for s in range(steps):
        for i, m in enumerate(muscles_meta):
            u = flex_exc if m["flexor"] else ext_exc
            tau = 0.01 if u > act[i] else 0.04
            act[i] = float(u + (act[i] - u) * math.exp(-dt / tau))
        q_coord.setValue(fd_state, -q)
        q_coord.setSpeedValue(fd_state, -v)
        fd_model.realizeVelocity(fd_state)
        net_muscle_torque = 0.0
        for i, m in enumerate(muscles_meta):
            g = fd_model.getMuscles().get(m["id"]).getGeometryPath()
            length = float(g.getLength(fd_state))
            arm = float(-g.computeMomentArm(fd_state, q_coord))
            c = math.cos(m["pennation"])
            avail = length - m["tendonSlackLength"]
            norm_fiber = avail / (c * m["optimalFiberLength"])
            offset = (norm_fiber - 1.0) / 0.45
            cap = math.exp(-offset * offset) if avail > 0.0 else 0.0
            force = act[i] * m["maxForce"] * cap * c
            net_muscle_torque += force * arm
        tau_applied_flex = net_muscle_torque - damping * v
        act_force.overrideActuation(fd_state, True)
        act_force.setOverrideActuation(fd_state, -tau_applied_flex)
        fd_model.realizeAcceleration(fd_state)
        acc_flex = -float(q_coord.getAccelerationValue(fd_state))
        v = float(np.clip(v + acc_flex * dt, -6.0, 6.0))
        q += v * dt
        if q <= 0.0:
            q = 0.0
            if v < 0.0:
                v = 0.0
        if q >= max_angle:
            q = max_angle
            if v > 0.0:
                v = 0.0
        if (s + 1) % 50 == 0 or s == 0:
            trace.append(
                {
                    "step": s + 1,
                    "timeSeconds": round((s + 1) * dt, 4),
                    "angleRad": round(q, 7),
                    "angleDeg": round(math.degrees(q), 5),
                    "velocityRadPerSec": round(v, 7),
                    "netMuscleTorqueNm": round(net_muscle_torque, 6),
                    "simbodyAccelerationRadPerSec2": round(acc_flex, 6),
                }
            )
    return {
        "initialAngleRad": round(reset_angle, 7),
        "flexorExcitation": round(flex_exc, 6),
        "extensorExcitation": round(ext_exc, 6),
        "finalAngleRad": round(q, 7),
        "finalAngleDeg": round(math.degrees(q), 5),
        "finalVelocityRadPerSec": round(v, 7),
        "trace": trace,
    }


def main():
    root = Path(__file__).resolve().parents[1]
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument(
        "--source",
        type=Path,
        default=Path(
            "/srv/storage/artifacts/anatomy-cleared-knee-20261011/20261011T201119238329Z/gait10dof18musc-original.osim"
        ),
    )
    ap.add_argument("--output", type=Path, default=root / "Assets/Anatomy/Resources/AnatomyKneePaths.json")
    ap.add_argument("--heldout", type=Path, default=root / "Docs/Movement-2026-10-11/heldout-knee-paths.json")
    ap.add_argument(
        "--report",
        type=Path,
        default=Path(
            "/srv/storage/argon/coding-jobs/z-anatomy-20261017T115943Z-4c1f73a4/knee-validation/opensim-knee-verification.json"
        ),
    )
    args = ap.parse_args()

    data = args.source.read_bytes()
    actual_sha = hashlib.sha256(data).hexdigest()
    if actual_sha != HASH:
        raise RuntimeError(f"Gait10dof18musc SHA-256 mismatch: {actual_sha} != {HASH}")

    xml = ET.fromstring(data)
    model = o.Model(str(args.source))
    model.setUseVisualizer(False)
    state = model.initSystem()

    cs = model.getCoordinateSet()
    for i in range(cs.getSize()):
        cs.get(i).setValue(state, 0.0)
        cs.get(i).setSpeedValue(state, 0.0)
        if cs.get(i).getName() != "knee_angle_r":
            cs.get(i).setLocked(state, True)
    q_coord = cs.get("knee_angle_r")
    q_coord.setSpeedValue(state, 1.0)
    u_vec = state.getU()
    knee_idx = -1
    for i in range(state.getNU()):
        if abs(u_vec.get(i) - 1.0) < 1e-9:
            knee_idx = i
            break
    q_coord.setSpeedValue(state, 0.0)
    assert knee_idx == 6, f"Expected Simbody UIndex 6 for knee_angle_r, got {knee_idx}"
    for i in range(model.getMuscles().getSize()):
        model.getMuscles().get(i).setAppliesForce(state, False)

    pelvis = model.getBodySet().get("pelvis")
    femur = model.getBodySet().get("femur_r")
    tibia = model.getBodySet().get("tibia_r")
    talus = model.getBodySet().get("talus_r")
    calcn = model.getBodySet().get("calcn_r")
    toes = model.getBodySet().get("toes_r")

    model.realizePosition(state)
    femur_origin = vec(femur.getTransformInGround(state).p())
    tibia_origin_0 = vec(tibia.getTransformInGround(state).p()) - femur_origin
    talus_in_tibia = vec(talus.findTransformBetween(state, tibia).p())

    count = 261
    max_flex_deg = 115.0
    max_angle = float(math.radians(max_flex_deg))
    default_reset_angle = float(math.radians(45.0))
    path_count = 32
    flex_grid = np.linspace(0.0, max_angle, count)

    # 1. Inspect all 9 right-limb muscles across full XML range [-120, +10] deg and lesson range [0, 115] deg
    xml_angles = np.linspace(q_coord.getRangeMin(), q_coord.getRangeMax(), 261)
    all_muscle_inspection = []
    xml_muscles = {m.attrib["name"]: m for m in xml.findall(".//Millard2012EquilibriumMuscle")}
    for ident in ALL_RIGHT_MUSCLES:
        m_xml = xml_muscles[ident]
        m_obj = model.getMuscles().get(ident)
        g = m_obj.getGeometryPath()
        xml_arms = []
        xml_lengths = []
        for q_osim in xml_angles:
            q_coord.setValue(state, float(q_osim))
            model.realizePosition(state)
            xml_lengths.append(float(g.getLength(state)))
            xml_arms.append(float(g.computeMomentArm(state, q_coord)))
        lesson_arms = []
        for q_flex in flex_grid:
            q_coord.setValue(state, float(-q_flex))
            model.realizePosition(state)
            lesson_arms.append(float(-g.computeMomentArm(state, q_coord)))
        max_abs_arm = float(np.max(np.abs(lesson_arms)))
        spans_knee = max_abs_arm > 1e-6
        all_muscle_inspection.append(
            {
                "id": ident,
                "spansKneeWhenHipAndAnkleLocked": spans_knee,
                "includedInKneeLesson": ident in ACTIVE_KNEE_MUSCLES,
                "maxIsometricForceN": float(m_xml.findtext("max_isometric_force")),
                "optimalFiberLengthM": float(m_xml.findtext("optimal_fiber_length")),
                "tendonSlackLengthM": float(m_xml.findtext("tendon_slack_length")),
                "pennationAngleAtOptimalRad": float(m_xml.findtext("pennation_angle_at_optimal")),
                "xmlRangeLengthMinM": round(float(min(xml_lengths)), 6),
                "xmlRangeLengthMaxM": round(float(max(xml_lengths)), 6),
                "xmlRangeOsimMomentArmMinM": round(float(min(xml_arms)), 6),
                "xmlRangeOsimMomentArmMaxM": round(float(max(xml_arms)), 6),
                "lessonFlexionMomentArmMinM": round(float(min(lesson_arms)), 6),
                "lessonFlexionMomentArmMaxM": round(float(max(lesson_arms)), 6),
            }
        )

    # 2. Sample CustomJoint (knee_r) SimmSpline translation and Simbody single-DOF dynamics across 261 poses
    matter = model.getMatterSubsystem()
    tibia_origins = []
    inertia_curve = []
    coriolis_curve = []
    gravity_torque_curve = []

    for q_flex in flex_grid:
        q_osim = -float(q_flex)
        q_coord.setValue(state, q_osim)
        q_coord.setSpeedValue(state, 0.0)
        model.realizeVelocity(state)
        x_ft = tibia.findTransformBetween(state, femur)
        tibia_origins.extend([round(float(x_ft.p().get(k)), 7) for k in range(3)])

        # Exact Simbody M(q) column for knee_angle_r
        v_in = o.Vector(cs.getSize(), 0.0)
        v_in.set(knee_idx, 1.0)
        mv_out = o.Vector()
        matter.multiplyByM(state, v_in, mv_out)
        eff_i = float(mv_out.get(knee_idx))
        inertia_curve.append(round(eff_i, 7))

        # Exact gravitational torque tau_g along positive flexion
        model.realizeAcceleration(state)
        udot0 = float(q_coord.getAccelerationValue(state))
        # In OpenSim q_osim: I * udot0 = tau_g_osim => tau_g_flex = -I * udot0
        tau_g_flex = -eff_i * udot0
        gravity_torque_curve.append(round(float(tau_g_flex), 7))

        # Exact Coriolis/centrifugal coefficient in flexion coordinate: I*udot1 - tau_g_flex at qdot_flex = 1 (qdot_osim = -1)
        q_coord.setSpeedValue(state, -1.0)
        model.realizeAcceleration(state)
        udot1_flex = -float(q_coord.getAccelerationValue(state))
        coriolis_flex = eff_i * udot1_flex - tau_g_flex
        coriolis_curve.append(round(float(coriolis_flex), 7))
        q_coord.setSpeedValue(state, 0.0)

    mean_inertia = round(float(np.mean(inertia_curve)), 7)

    # 3. Export the 5 active knee muscles
    muscles = []
    muscle_evaluators = []
    for ident in ACTIVE_KNEE_MUSCLES:
        m_xml = xml_muscles[ident]
        m_obj = model.getMuscles().get(ident)
        g = m_obj.getGeometryPath()
        lengths = []
        arms = []
        samples = []
        poly_errors = []

        for q_flex in flex_grid:
            q_coord.setValue(state, float(-q_flex))
            model.realizePosition(state)
            points = extract_current_path(state, g, femur_origin)
            length = float(g.getLength(state))
            arm_flex = float(-g.computeMomentArm(state, q_coord))
            poly = float(np.linalg.norm(np.diff(points, axis=0), axis=1).sum())
            poly_errors.append(abs(poly - length))
            samples.extend(resample(points, path_count).flatten().round(7).tolist())
            lengths.append(round(length, 7))
            arms.append(round(arm_flex, 7))

        cond_thresh = float(CONDITIONAL_THRESHOLDS_FLEX_RAD.get(ident, -1.0))
        if cond_thresh > 0.0:
            q_coord.setValue(state, float(-(cond_thresh - 1e-6)))
            model.realizePosition(state)
            cond_l_left = round(float(g.getLength(state)), 7)
            cond_r_left = round(float(-g.computeMomentArm(state, q_coord)), 7)

            q_coord.setValue(state, float(-(cond_thresh + 1e-6)))
            model.realizePosition(state)
            cond_l_right = round(float(g.getLength(state)), 7)
            cond_r_right = round(float(-g.computeMomentArm(state, q_coord)), 7)
        else:
            cond_l_left = cond_l_right = 0.0
            cond_r_left = cond_r_right = 0.0

        is_flexor = ident in ("hamstrings_r", "bifemsh_r", "gastroc_r")
        expected_sign = 1.0 if is_flexor else -1.0
        assert np.min(np.asarray(arms) * expected_sign) > 0.0, f"{ident} moment-arm sign reversal in [0, 115] deg"

        params = {
            key: float(m_xml.findtext(key))
            for key in [
                "max_isometric_force",
                "optimal_fiber_length",
                "tendon_slack_length",
                "pennation_angle_at_optimal",
            ]
        }
        entry = {
            "id": ident,
            "name": NAMES[ident],
            "flexor": is_flexor,
            "maxForce": params["max_isometric_force"],
            "optimalFiberLength": params["optimal_fiber_length"],
            "tendonSlackLength": params["tendon_slack_length"],
            "pennation": params["pennation_angle_at_optimal"],
            "conditionalThresholdRad": cond_thresh,
            "conditionalLengthLeft": cond_l_left,
            "conditionalLengthRight": cond_l_right,
            "conditionalArmLeft": cond_r_left,
            "conditionalArmRight": cond_r_right,
            "lengths": lengths,
            "momentArms": arms,
            "paths": samples,
            "sourcePolylineErrorMax": round(float(max(poly_errors)), 8),
        }
        muscles.append(entry)

        def make_evals(e):
            return (
                lambda q: eval_hermite_length(
                    q,
                    max_angle,
                    count,
                    e["lengths"],
                    e["momentArms"],
                    e["conditionalThresholdRad"],
                    e["conditionalLengthLeft"],
                    e["conditionalLengthRight"],
                    e["conditionalArmLeft"],
                    e["conditionalArmRight"],
                ),
                lambda q: eval_virtual_work_arm(
                    q,
                    max_angle,
                    count,
                    e["lengths"],
                    e["momentArms"],
                    e["conditionalThresholdRad"],
                    e["conditionalLengthLeft"],
                    e["conditionalLengthRight"],
                    e["conditionalArmLeft"],
                    e["conditionalArmRight"],
                ),
            )

        ev_l, ev_r = make_evals(entry)
        muscle_evaluators.append({**entry, "eval_length": ev_l, "eval_arm": ev_r})

    # 4. Held-out off-grid OpenSim verification samples (29 poses with fractional grid index offset >= 0.23)
    # Also prepare a zero-gravity + CoordinateActuator model for direct Simbody off-grid acceleration checks
    acc_model_nograv = o.Model(str(args.source))
    acc_model_nograv.setUseVisualizer(False)
    acc_model_nograv.setGravity(o.Vec3(0.0, 0.0, 0.0))
    act_nograv = o.CoordinateActuator("knee_angle_r")
    act_nograv.setName("knee_torque_nograv")
    act_nograv.setOptimalForce(1.0)
    acc_model_nograv.addForce(act_nograv)
    state_nograv = acc_model_nograv.initSystem()
    cs_nograv = acc_model_nograv.getCoordinateSet()
    for i in range(cs_nograv.getSize()):
        cs_nograv.get(i).setValue(state_nograv, 0.0)
        cs_nograv.get(i).setSpeedValue(state_nograv, 0.0)
        if cs_nograv.get(i).getName() != "knee_angle_r":
            cs_nograv.get(i).setLocked(state_nograv, True)
    for i in range(acc_model_nograv.getMuscles().getSize()):
        acc_model_nograv.getMuscles().get(i).setAppliesForce(state_nograv, False)
    act_nograv.setAppliesForce(state_nograv, True)
    q_coord_nograv = cs_nograv.get("knee_angle_r")

    acc_model_grav = o.Model(str(args.source))
    acc_model_grav.setUseVisualizer(False)
    act_grav = o.CoordinateActuator("knee_angle_r")
    act_grav.setName("knee_torque_grav")
    act_grav.setOptimalForce(1.0)
    acc_model_grav.addForce(act_grav)
    state_grav = acc_model_grav.initSystem()
    cs_grav = acc_model_grav.getCoordinateSet()
    for i in range(cs_grav.getSize()):
        cs_grav.get(i).setValue(state_grav, 0.0)
        cs_grav.get(i).setSpeedValue(state_grav, 0.0)
        if cs_grav.get(i).getName() != "knee_angle_r":
            cs_grav.get(i).setLocked(state_grav, True)
    for i in range(acc_model_grav.getMuscles().getSize()):
        acc_model_grav.getMuscles().get(i).setAppliesForce(state_grav, False)
    act_grav.setAppliesForce(state_grav, True)
    q_coord_grav = cs_grav.get("knee_angle_r")

    heldout_samples = []
    max_heldout_l_err = 0.0
    max_heldout_r_err = 0.0
    max_heldout_tib_err = 0.0
    max_heldout_acc_with_coriolis_err = 0.0
    max_heldout_acc_without_coriolis_err = 0.0
    max_heldout_acc_full_gravity_err = 0.0

    for k in range(29):
        grid_pos = (k * 8.73 + 3.37) % (count - 2)
        if abs(grid_pos - round(grid_pos)) < 0.25:
            grid_pos = math.floor(grid_pos) + 0.37
        q_flex = float(grid_pos / (count - 1) * max_angle)
        q_coord.setValue(state, float(-q_flex))
        model.realizePosition(state)
        x_ft = tibia.findTransformBetween(state, femur)
        tib_true = [round(float(x_ft.p().get(j)), 7) for j in range(3)]
        idx = min(int(math.floor(grid_pos)), count - 2)
        frac = grid_pos - idx
        tib_interp = [
            (1.0 - frac) * tibia_origins[idx * 3 + j] + frac * tibia_origins[(idx + 1) * 3 + j]
            for j in range(3)
        ]
        max_heldout_tib_err = max(
            max_heldout_tib_err, float(np.linalg.norm(np.array(tib_true) - np.array(tib_interp)))
        )
        s_lengths = []
        s_arms = []
        for m_idx, ident in enumerate(ACTIVE_KNEE_MUSCLES):
            g = model.getMuscles().get(ident).getGeometryPath()
            l_true = float(g.getLength(state))
            r_true = float(-g.computeMomentArm(state, q_coord))
            s_lengths.append(round(l_true, 7))
            s_arms.append(round(r_true, 7))
            l_est = muscle_evaluators[m_idx]["eval_length"](q_flex)
            r_est = muscle_evaluators[m_idx]["eval_arm"](q_flex)
            max_heldout_l_err = max(max_heldout_l_err, abs(l_true - l_est))
            max_heldout_r_err = max(max_heldout_r_err, abs(r_true - r_est))

        eff_i_interp = (1.0 - frac) * inertia_curve[idx] + frac * inertia_curve[idx + 1]
        c_cor_interp = (1.0 - frac) * coriolis_curve[idx] + frac * coriolis_curve[idx + 1]
        tau_g_interp = (1.0 - frac) * gravity_torque_curve[idx] + frac * gravity_torque_curve[idx + 1]

        def simbody_acc(sim_model, sim_state, sim_q_coord, sim_act, w_flex: float, tau_flex: float) -> float:
            sim_q_coord.setValue(sim_state, -q_flex)
            sim_q_coord.setSpeedValue(sim_state, -w_flex)
            sim_act.overrideActuation(sim_state, True)
            sim_act.setOverrideActuation(sim_state, -tau_flex)
            sim_model.realizeAcceleration(sim_state)
            return -float(sim_q_coord.getAccelerationValue(sim_state))

        for w_test in (-4.0, -2.0, 0.0, 2.0, 4.0):
            tau_test = 12.5 - 1.5 * w_test
            acc_true_nograv = simbody_acc(acc_model_nograv, state_nograv, q_coord_nograv, act_nograv, w_test, tau_test)
            acc_est_with = (tau_test + c_cor_interp * (w_test ** 2)) / eff_i_interp
            acc_est_without = tau_test / eff_i_interp
            max_heldout_acc_with_coriolis_err = max(
                max_heldout_acc_with_coriolis_err, abs(acc_true_nograv - acc_est_with)
            )
            max_heldout_acc_without_coriolis_err = max(
                max_heldout_acc_without_coriolis_err, abs(acc_true_nograv - acc_est_without)
            )
            acc_true_grav = simbody_acc(acc_model_grav, state_grav, q_coord_grav, act_grav, w_test, tau_test)
            acc_est_grav = (tau_test + c_cor_interp * (w_test ** 2) + tau_g_interp) / eff_i_interp
            max_heldout_acc_full_gravity_err = max(
                max_heldout_acc_full_gravity_err, abs(acc_true_grav - acc_est_grav)
            )

        acc_pos35 = simbody_acc(acc_model_nograv, state_nograv, q_coord_nograv, act_nograv, 3.5, 7.25)
        acc_neg35 = simbody_acc(acc_model_nograv, state_nograv, q_coord_nograv, act_nograv, -3.5, 17.75)
        acc_grav_pos35 = simbody_acc(acc_model_grav, state_grav, q_coord_grav, act_grav, 3.5, 7.25)

        heldout_samples.append(
            {
                "angle": round(q_flex, 7),
                "tibiaOrigin": tib_true,
                "lengths": s_lengths,
                "momentArms": s_arms,
                "simbodyReducedAccPos3p5": round(acc_pos35, 7),
                "simbodyReducedAccNeg3p5": round(acc_neg35, 7),
                "simbodyFullGravityAccPos3p5": round(acc_grav_pos35, 7),
            }
        )

    # 5. Reference forward trajectories (flexion, extension, balanced coactivation)
    flex_cap = 0.0
    ext_cap = 0.0
    for m in muscle_evaluators:
        l0 = m["eval_length"](default_reset_angle)
        r0 = abs(m["eval_arm"](default_reset_angle))
        c = math.cos(m["pennation"])
        fib = (l0 - m["tendonSlackLength"]) / (c * m["optimalFiberLength"])
        strength = m["maxForce"] * math.exp(-(((fib - 1.0) / 0.45) ** 2)) * c * r0
        if m["flexor"]:
            flex_cap += strength
        else:
            ext_cap += strength
    common = min(flex_cap, ext_cap) * 0.12
    bal_flex = common / flex_cap
    bal_ext = common / ext_cap

    trajectories = {
        "flexionPreset": simulate_trajectory(
            muscle_evaluators, inertia_curve, coriolis_curve, max_angle, default_reset_angle, 0.12, 0.0
        ),
        "extensionPreset": simulate_trajectory(
            muscle_evaluators, inertia_curve, coriolis_curve, max_angle, default_reset_angle, 0.0, 0.12
        ),
        "balancedOpposingPreset": simulate_trajectory(
            muscle_evaluators, inertia_curve, coriolis_curve, max_angle, default_reset_angle, bal_flex, bal_ext
        ),
    }

    opensim_live_trajectories = {
        "flexionPreset": simulate_opensim_live_reduced_trajectory(
            args.source, muscles, max_angle, default_reset_angle, 0.12, 0.0
        ),
        "extensionPreset": simulate_opensim_live_reduced_trajectory(
            args.source, muscles, max_angle, default_reset_angle, 0.0, 0.12
        ),
        "balancedOpposingPreset": simulate_opensim_live_reduced_trajectory(
            args.source, muscles, max_angle, default_reset_angle, bal_flex, bal_ext
        ),
    }

    max_traj_angle_diff = 0.0
    max_traj_vel_diff = 0.0
    for key in ("flexionPreset", "extensionPreset", "balancedOpposingPreset"):
        t_tab = trajectories[key]
        t_osim = opensim_live_trajectories[key]
        max_traj_angle_diff = max(max_traj_angle_diff, abs(t_tab["finalAngleRad"] - t_osim["finalAngleRad"]))
        max_traj_vel_diff = max(max_traj_vel_diff, abs(t_tab["finalVelocityRadPerSec"] - t_osim["finalVelocityRadPerSec"]))
        for s_tab, s_osim in zip(t_tab["trace"], t_osim["trace"]):
            max_traj_angle_diff = max(max_traj_angle_diff, abs(s_tab["angleRad"] - s_osim["angleRad"]))
            max_traj_vel_diff = max(max_traj_vel_diff, abs(s_tab["velocityRadPerSec"] - s_osim["velocityRadPerSec"]))

    result = {
        "version": 1,
        "modelName": "Gait10dof18musc",
        "sourceUrl": SOURCE_URL,
        "sourceSha256": HASH,
        "license": "CC-BY-3.0",
        "opensimVersion": o.GetVersionAndDate(),
        "coordinateName": "knee_angle_r",
        "coordinateSign": -1,
        "sourceMinAngleRad": round(float(q_coord.getRangeMin()), 7),
        "sourceMaxAngleRad": round(float(q_coord.getRangeMax()), 7),
        "samples": count,
        "pathPoints": path_count,
        "maxAngle": round(max_angle, 8),
        "defaultResetAngle": round(default_reset_angle, 8),
        "hipOffset": [round(float(x), 6) for x in femur_origin],
        "kneePivot": [round(float(x), 6) for x in tibia_origin_0],
        "ankleOffset": [round(float(x), 6) for x in talus_in_tibia],
        "axis": [0.0, 0.0, -1.0],
        "inertia": mean_inertia,
        "tibiaOrigins": tibia_origins,
        "inertiaCurve": inertia_curve,
        "coriolisCurve": coriolis_curve,
        "gravityTorqueCurve": gravity_torque_curve,
        "muscles": muscles,
        "changes": (
            "Hip and ankle locked at zero; 5 knee-spanning right-leg actuators exported across 0-115 deg flexion "
            "(4 hip-only/ankle-only actuators have zero knee moment arm and are documented in verification report). "
            "CustomJoint SimmSpline tibial translation, MovingPathPoint patellar splines, ConditionalPathPoint "
            "branch limits, and Simbody pose-dependent effective inertia exported offline. Display muscle bellies are schematic."
        ),
    }

    heldout_payload = {
        "sourceSha256": HASH,
        "coordinateName": "knee_angle_r",
        "coordinateSign": -1,
        "maxAngle": round(max_angle, 8),
        "defaultResetAngle": round(default_reset_angle, 8),
        "samples": heldout_samples,
        "referenceTrajectories": trajectories,
        "opensimLiveReducedTrajectories": opensim_live_trajectories,
    }

    encoded_resource = json.dumps(result, separators=(",", ":")).encode("utf-8")
    resource_sha = hashlib.sha256(encoded_resource).hexdigest()

    verification_report = {
        "schemaVersion": 2,
        "modelName": "Gait10dof18musc",
        "sourceFile": str(args.source),
        "sourceUrl": SOURCE_URL,
        "sourceSha256": HASH,
        "license": "CC-BY-3.0",
        "opensimVersion": o.GetVersionAndDate(),
        "coordinate": {
            "name": "knee_angle_r",
            "xmlRangeRad": [round(float(q_coord.getRangeMin()), 7), round(float(q_coord.getRangeMax()), 7)],
            "xmlRangeDeg": [-120.0, 10.0],
            "lessonFlexionRangeRad": [0.0, round(max_angle, 8)],
            "lessonFlexionRangeDeg": [0.0, max_flex_deg],
            "signConvention": "OpenSim knee_angle_r is negative in flexion; exported runtime flexion angle qFlex = -knee_angle_r in [0, 2.00712864] rad (0..115 deg).",
            "xmlExtremeNote": "With hip_flexion_r locked at 0 rad, hamstrings_r passes slightly anterior to the moving knee center beyond -117.11 deg (-2.0439 rad). Restricting the lesson to the figure's [0, 115] deg range keeps all 5 knee muscles strictly sign-consistent.",
        },
        "customJointKinematics": {
            "jointName": "knee_r",
            "parentFrame": "femur_r",
            "childFrame": "tibia_r",
            "rotationAxisInFemur": [0.0, 0.0, 1.0],
            "flexionAxisInFemur": [0.0, 0.0, -1.0],
            "tibiaOriginAt0DegMetres": tibia_origins[:3],
            "tibiaOriginAt60DegMetres": tibia_origins[int(round(60.0 / 115.0 * (count - 1))) * 3 : int(round(60.0 / 115.0 * (count - 1))) * 3 + 3],
            "tibiaOriginAt115DegMetres": tibia_origins[-3:],
            "heldoutTibiaOriginMaxInterpErrorMetres": round(max_heldout_tib_err, 8),
        },
        "pathFeatures": {
            "wrapObjectsCount": 0,
            "movingPathPoints": [
                {"muscle": "rect_fem_r", "point": "rect_fem_r-P3", "body": "tibia_r", "coordinate": "knee_angle_r"},
                {"muscle": "vasti_r", "point": "vas_int_r-P4", "body": "tibia_r", "coordinate": "knee_angle_r"},
            ],
            "conditionalPathPoints": [
                {"muscle": "rect_fem_r", "point": "rect_fem_r-P2", "body": "femur_r", "osimRangeRad": [-2.0944, -1.45996], "flexionThresholdRad": 1.45996},
                {"muscle": "vasti_r", "point": "vas_int_r-P3", "body": "femur_r", "osimRangeRad": [-2.0944, -1.41999], "flexionThresholdRad": 1.41999},
                {"muscle": "gastroc_r", "point": "med_gas_r-P2", "body": "femur_r", "osimRangeRad": [-0.785408, 0.174533], "flexionThresholdRad": 0.785408},
            ],
        },
        "singleDofConstrainedDynamics": {
            "distalRigidChainBodies": ["tibia_r", "talus_r", "calcn_r", "toes_r"],
            "lockedCoordinates": ["pelvis_tilt", "pelvis_tx", "pelvis_ty", "hip_flexion_r", "ankle_angle_r"],
            "effectiveInertiaMinKgM2": round(float(min(inertia_curve)), 7),
            "effectiveInertiaMaxKgM2": round(float(max(inertia_curve)), 7),
            "effectiveInertiaMeanKgM2": mean_inertia,
            "coriolisTermMinKgM2PerRad": round(float(min(coriolis_curve)), 7),
            "coriolisTermMaxKgM2PerRad": round(float(max(coriolis_curve)), 7),
            "gravityTorqueFlexMinNm": round(float(min(gravity_torque_curve)), 7),
            "gravityTorqueFlexMaxNm": round(float(max(gravity_torque_curve)), 7),
            "runtimeEquation": (
                "I(q) * q_ddot = sum_i(F_i(q, a_i) * r_i(q)) + c_coriolis(q) * q_dot^2 - b * q_dot, "
                "with pose-dependent Simbody effective inertia I(q) and spline centrifugal/Coriolis "
                "velocity coefficient c_coriolis(q) = -0.5 * dI/dq, Gaussian active force-length, "
                "rigid tendon, constant pennation, and first-order activation dynamics (tau_act=0.01s, tau_deact=0.04s). "
                "Gravity, passive fiber force, force-velocity and tendon compliance are omitted in the interactive "
                "educational lesson so zero excitation remains stationary at any selected inspection angle."
            ),
        },
        "allRightLimbMuscles": all_muscle_inspection,
        "interpolationAccuracy": {
            "heldoutSampleCount": len(heldout_samples),
            "heldoutMaxLengthErrorMetres": max_heldout_l_err,
            "heldoutMaxMomentArmErrorMetres": max_heldout_r_err,
            "heldoutTibiaOriginMaxErrorMetres": max_heldout_tib_err,
            "heldoutMaxReducedAccelerationErrorWithCoriolisRadPerSec2": round(max_heldout_acc_with_coriolis_err, 8),
            "heldoutMaxReducedAccelerationErrorWithoutCoriolisRadPerSec2": round(max_heldout_acc_without_coriolis_err, 8),
            "heldoutMaxFullGravityAccelerationErrorRadPerSec2": round(max_heldout_acc_full_gravity_err, 8),
            "opensimLiveReducedTrajectoryMaxAngleDiffRad": round(max_traj_angle_diff, 8),
            "opensimLiveReducedTrajectoryMaxVelocityDiffRadPerSec": round(max_traj_vel_diff, 8),
        },
        "referenceTrajectories": trajectories,
        "opensimLiveReducedTrajectories": opensim_live_trajectories,
        "outputResource": {
            "path": str(args.output),
            "bytes": len(encoded_resource),
            "sha256": resource_sha,
        },
    }

    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.heldout.parent.mkdir(parents=True, exist_ok=True)
    args.report.parent.mkdir(parents=True, exist_ok=True)

    args.output.write_bytes(encoded_resource)
    args.heldout.write_text(json.dumps(heldout_payload, indent=2) + "\n")
    args.report.write_text(json.dumps(verification_report, indent=2) + "\n")
    (args.heldout.parent / "opensim-knee-verification.json").write_text(
        json.dumps(verification_report, indent=2) + "\n"
    )

    print(
        json.dumps(
            {
                "output": str(args.output),
                "bytes": len(encoded_resource),
                "sha256": resource_sha,
                "activeMuscles": len(muscles),
                "heldoutMaxLengthErrorMetres": max_heldout_l_err,
                "heldoutMaxMomentArmErrorMetres": max_heldout_r_err,
                "heldoutTibiaOriginMaxErrorMetres": max_heldout_tib_err,
                "heldoutMaxReducedAccelerationErrorWithCoriolisRadPerSec2": round(max_heldout_acc_with_coriolis_err, 8),
                "heldoutMaxFullGravityAccelerationErrorRadPerSec2": round(max_heldout_acc_full_gravity_err, 8),
                "opensimLiveReducedTrajectoryMaxAngleDiffRad": round(max_traj_angle_diff, 8),
                "effectiveInertiaRangeKgM2": [min(inertia_curve), max(inertia_curve)],
            }
        )
    )


if __name__ == "__main__":
    main()
