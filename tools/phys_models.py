"""Body physiology mechanisms (not in Reactome) as Quest content: the first three, each a published model run here,
checked against the figures it is known for, and written as data for the app (StreamingAssets/.../cellular/mech/phys/).

  1. action-potential  Hodgkin & Huxley 1952 (J Physiol 117:500): the space-clamped action potential at 6.3 C, and the
                       propagated one along the squid giant axon (radius 238 um, axoplasm 35.4 ohm cm) at 18.5 C; their
                       computed velocity was 18.8 m/s (measured 21.2 m/s). Our run must land near 18.8 m/s.
  2. cardiac-cycle     closed-loop lumped circulation with time-varying elastance chambers (Suga & Sagawa 1974) and
                       diode valves; parameters tuned so the left heart matches textbook adult resting values (HR 75/min,
                       EDV ~120 mL, ESV ~50 mL, aortic 120/80 mmHg; right ventricle ~25/4, pulmonary artery ~25/10 mmHg).
  3. breathing         single-compartment respiratory mechanics (equation of motion): Pmus = dV/C_rs + R_aw * flow,
                       lung and chest-wall compliance 0.2 L/cmH2O each, airway resistance 2 cmH2O/(L/s), 12 breaths/min,
                       tidal volume 0.5 L; pleural pressure about -5 at FRC (textbook values: West, Respiratory Physiology).

Every output says which values are model results (SIMULATED) and which are the reference figures it was checked against.
usage: tools/venv/bin/python -I tools/phys_models.py
"""
import os, json, math
import numpy as np

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, 'mech/unity/Assets/StreamingAssets/anatomy-cube/cellular/mech/phys')

# ------------------------------------------------------------------------------------------------ 1. Hodgkin-Huxley
def hh_rates(V, phi):
    an = 0.01 * (V + 55) / (1 - np.exp(-(V + 55) / 10)); bn = 0.125 * np.exp(-(V + 65) / 80)
    am = 0.1 * (V + 40) / (1 - np.exp(-(V + 40) / 10)); bm = 4.0 * np.exp(-(V + 65) / 18)
    ah = 0.07 * np.exp(-(V + 65) / 20); bh = 1.0 / (1 + np.exp(-(V + 35) / 10))
    return phi * an, phi * bn, phi * am, phi * bm, phi * ah, phi * bh

G_NA, G_K, G_L, E_NA, E_K, E_L, CM = 120.0, 36.0, 0.3, 50.0, -77.0, -54.387, 1.0   # mS/cm2, mV, uF/cm2 (modern sign convention, rest -65 mV)

def hh_point(T=6.3, dt=0.005, tmax=12.0, stim=(1.0, 1.5, 15.0)):
    phi = 3 ** ((T - 6.3) / 10); V = -65.0
    an, bn, am, bm, ah, bh = hh_rates(np.array(V), phi); n, m, h = an / (an + bn), am / (am + bm), ah / (ah + bh)
    out = []; qna = 0.0
    for k in range(int(tmax / dt) + 1):
        t = k * dt; I = stim[2] if stim[0] <= t < stim[1] else 0.0
        an, bn, am, bm, ah, bh = hh_rates(np.array(V), phi)
        gna, gk = G_NA * m ** 3 * h, G_K * n ** 4; ina, ik, il = gna * (V - E_NA), gk * (V - E_K), G_L * (V - E_L)
        if k % 10 == 0: out.append([round(t, 3), round(float(V), 2), round(float(m), 4), round(float(h), 4), round(float(n), 4), round(float(gna), 3), round(float(gk), 3), round(float(ina), 2), round(float(ik), 2)])
        qna += -min(0.0, float(ina)) * dt                     # uA/cm2 * ms = nC/cm2 of Na+ inward
        V += dt * (I - ina - ik - il) / CM
        m += dt * (am * (1 - m) - bm * m); h += dt * (ah * (1 - h) - bh * h); n += dt * (an * (1 - n) - bn * n)
    na_per_um2 = qna * 1e-9 / 1.602e-19 / 1e8                 # nC/cm2 -> ions per um2
    return out, na_per_um2

def hh_cable(T=18.5, a_cm=0.0238, Ri=35.4, L=6.0, dx=0.02, dt=0.0005, tmax=6.0):
    phi = 3 ** ((T - 6.3) / 10); N = int(L / dx) + 1; V = np.full(N, -65.0)
    an, bn, am, bm, ah, bh = hh_rates(V, phi); n, m, h = an / (an + bn), am / (am + bm), ah / (ah + bh)
    D = a_cm / (2 * Ri) / (CM * 1e-6) / 1e3                   # cm2/ms
    cross = {}; snaps = []; xs = [round(x, 3) for x in np.arange(N) * dx]
    for k in range(int(tmax / dt) + 1):
        t = k * dt
        an, bn, am, bm, ah, bh = hh_rates(V, phi)
        Iion = G_NA * m ** 3 * h * (V - E_NA) + G_K * n ** 4 * (V - E_K) + G_L * (V - E_L)
        stim = np.zeros(N); stim[:10] = 4000.0 if t < 0.25 else 0.0   # a brief strong current into the first 2 mm (the giant axon is a heavy load)
        lap = np.empty(N); lap[1:-1] = V[2:] - 2 * V[1:-1] + V[:-2]; lap[0] = V[1] - V[0]; lap[-1] = V[-2] - V[-1]
        Vn = V + dt * (D * lap / dx ** 2 * CM + stim - Iion) / CM
        for x_cm in (2.0, 4.0):
            i = int(round(x_cm / dx))
            if x_cm not in cross and V[i] < 0 <= Vn[i]: cross[x_cm] = t
        V = Vn; m += dt * (am * (1 - m) - bm * m); h += dt * (ah * (1 - h) - bh * h); n += dt * (an * (1 - n) - bn * n)
        if k % 100 == 0: snaps.append([round(t, 3), [round(float(v), 1) for v in V[::5]]])
    cv = (4.0 - 2.0) / (cross[4.0] - cross[2.0]) * 10 if len(cross) == 2 else None   # cm/ms -> m/s
    return cv, snaps, xs[::5]

# ------------------------------------------------------------------------------------------------ 2. cardiac cycle
def elastance(t, T, emin, emax, tc, tr, delay=0.0):
    """Normalised activation: rises over tc (half cosine), relaxes over tr, from the beat's start + delay (s)."""
    u = (t - delay) % T
    if u < tc: a = 0.5 * (1 - math.cos(math.pi * u / tc))
    elif u < tc + tr: a = 0.5 * (1 + math.cos(math.pi * (u - tc) / tr))
    else: a = 0.0
    return emin + (emax - emin) * a, a

def heart(p, beats=12, dt=0.0002, keep=True):
    """Closed loop: LA -> mitral -> LV -> aortic -> systemic arteries -> systemic veins -> RA -> tricuspid -> RV -> pulmonary
    -> pulmonary arteries -> pulmonary veins -> LA. Chambers: time-varying elastance P = E(t) (V - V0). Valves: ideal diodes with
    a small resistance. Units: mL, mmHg, s."""
    T = 60.0 / p['hr']; V = dict(LA=p['vla'], LV=p['vlv'], SA=p['vsa'], SV=p['vsv'], RA=p['vra'], RV=p['vrv'], PA=p['vpa'], PV=p['vpv'])
    rows = []; t = 0.0; steps = int(beats * T / dt)
    for k in range(steps):
        Elv, alv = elastance(t, T, p['lv_emin'], p['lv_emax'], 0.30 * T / 0.8, 0.15 * T / 0.8)
        Erv, _ = elastance(t, T, p['rv_emin'], p['rv_emax'], 0.30 * T / 0.8, 0.15 * T / 0.8)
        Ela, ala = elastance(t, T, p['la_emin'], p['la_emax'], 0.10 * T / 0.8, 0.10 * T / 0.8, delay=T - 0.16)
        Era, _ = elastance(t, T, p['ra_emin'], p['ra_emax'], 0.10 * T / 0.8, 0.10 * T / 0.8, delay=T - 0.16)
        P = dict(LV=Elv * (V['LV'] - p['lv_v0']), RV=Erv * (V['RV'] - p['rv_v0']), LA=Ela * (V['LA'] - p['la_v0']), RA=Era * (V['RA'] - p['ra_v0']),
                 SA=(V['SA'] - p['sa_v0']) / p['c_sa'], SV=(V['SV'] - p['sv_v0']) / p['c_sv'], PA=(V['PA'] - p['pa_v0']) / p['c_pa'], PV=(V['PV'] - p['pv_v0']) / p['c_pv'])
        q_mv = max(0.0, (P['LA'] - P['LV']) / p['r_mv']); q_av = max(0.0, (P['LV'] - P['SA']) / p['r_av'])
        q_tv = max(0.0, (P['RA'] - P['RV']) / p['r_tv']); q_pv = max(0.0, (P['RV'] - P['PA']) / p['r_pvv'])
        q_sys = (P['SA'] - P['SV']) / p['r_sys']; q_ven = (P['SV'] - P['RA']) / p['r_ven']; q_pul = (P['PA'] - P['PV']) / p['r_pul']; q_pven = (P['PV'] - P['LA']) / p['r_pven']
        if keep and k % 25 == 0 and t >= (beats - 1) * T:
            rows.append([round(t - (beats - 1) * T, 4), round(P['LV'], 1), round(P['LA'], 1), round(P['SA'], 1), round(V['LV'], 1), round(V['LA'], 1),
                         round(P['RV'], 1), round(P['RA'], 1), round(P['PA'], 1), round(V['RV'], 1), round(V['RA'], 1), int(q_mv > 0), int(q_av > 0), int(q_tv > 0), int(q_pv > 0), round(q_av, 1)])
        V['LA'] += dt * (q_pven - q_mv); V['LV'] += dt * (q_mv - q_av); V['SA'] += dt * (q_av - q_sys); V['SV'] += dt * (q_sys - q_ven)
        V['RA'] += dt * (q_ven - q_tv); V['RV'] += dt * (q_tv - q_pv); V['PA'] += dt * (q_pv - q_pul); V['PV'] += dt * (q_pul - q_pven)
        t += dt
    return rows

HEART = dict(hr=75, lv_emin=0.08, lv_emax=2.3, lv_v0=10, rv_emin=0.05, rv_emax=0.55, rv_v0=10, la_emin=0.15, la_emax=0.25, la_v0=4, ra_emin=0.1, ra_emax=0.2, ra_v0=4,
             c_sa=1.35, sa_v0=0, c_sv=50, sv_v0=0, c_pa=4.0, pa_v0=0, c_pv=12, pv_v0=0, r_mv=0.006, r_av=0.004, r_tv=0.006, r_pvv=0.004,
             r_sys=1.05, r_ven=0.035, r_pul=0.08, r_pven=0.012, vla=60, vlv=120, vsa=130, vsv=330, vra=60, vrv=120, vpa=70, vpv=110)

def summarise_heart(rows):
    a = np.array(rows, float)
    return dict(lv_edv=round(a[:, 4].max(), 1), lv_esv=round(a[:, 4].min(), 1), sv=round(a[:, 4].max() - a[:, 4].min(), 1), ef=round((a[:, 4].max() - a[:, 4].min()) / a[:, 4].max(), 3),
                lv_sys=round(a[:, 1].max(), 1), lv_edp=round(a[a[:, 4].argmax(), 1], 1), ao_sys=round(a[:, 3].max(), 1), ao_dia=round(a[:, 3].min(), 1), la_mean=round(a[:, 2].mean(), 1),
                rv_sys=round(a[:, 6].max(), 1), pa_sys=round(a[:, 8].max(), 1), pa_dia=round(a[:, 8].min(), 1), rv_sv=round(a[:, 9].max() - a[:, 9].min(), 1))

def tune_heart():
    """Coarse search on a few parameters until the left heart lands on the textbook targets."""
    target = dict(lv_edv=120, lv_esv=50, ao_sys=120, ao_dia=80, pa_sys=25, pa_dia=10)
    best, bp = 1e9, dict(HEART)
    for emax in (2.4, 2.8, 3.2):
        for rs in (1.0, 1.1, 1.2):
            for csa in (1.0, 1.15, 1.3):
                for vsv in (330, 370, 410):
                    for rv in (0.6, 0.75):
                        p = dict(HEART, lv_emax=emax, r_sys=rs, c_sa=csa, vsv=vsv, rv_emax=rv, r_pul=0.1); s = summarise_heart(heart(p, beats=8))
                    err = sum(((s[k] - v) / v) ** 2 for k, v in target.items())
                    if err < best: best, bp = err, p
    return bp, best

# ------------------------------------------------------------------------------------------------ 3. breathing
def breathing(rr=12, ti=1.7, cl=0.2, ccw=0.2, raw=2.0, pmax=5.4, ptp_frc=5.0, dt=0.002):
    """Equation of motion of the respiratory system: Pmus = dV / C_rs + R_aw * Q (C_rs: lung and chest wall in series).
    Pmus rises as a half-sine during inspiration (Ti) and relaxes to zero in expiration (passive recoil)."""
    T = 60.0 / rr; crs = 1 / (1 / cl + 1 / ccw); V = 0.0; rows = []
    for k in range(int(3 * T / dt)):
        t = k * dt; u = t % T
        pm = pmax * math.sin(math.pi * u / ti) if u < ti else 0.0
        q = (pm - V / crs) / raw; palv = -raw * q; ppl = palv - (ptp_frc + V / cl)
        if t >= 2 * T and k % 10 == 0: rows.append([round(u, 3), round(V, 4), round(q, 3), round(palv, 2), round(ppl, 2), round(pm, 2)])
        V += dt * q
    a = np.array(rows)
    return rows, dict(tidal_l=round(a[:, 1].max() - a[:, 1].min(), 3), peak_insp_flow_l_s=round(a[:, 2].max(), 2), palv_min=round(a[:, 3].min(), 2), palv_max=round(a[:, 3].max(), 2),
                      ppl_end_exp=round(a[-1, 4], 2), ppl_end_insp=round(a[np.argmax(a[:, 1]), 4], 2), crs_l_cmh2o=round(crs, 3))

def phases_heart(rows):
    """0 isovolumic contraction, 1 ejection, 2 isovolumic relaxation, 3 filling, 4 atrial contraction (from the valve states)."""
    out = []; last_open = 'mitral'
    for r in rows:
        mv, av = r[11] > 0, r[12] > 0
        if av: ph = 1; last_open = 'aortic'
        elif mv: ph = 4 if r[2] > 12 else 3; last_open = 'mitral'
        else: ph = 0 if last_open == 'mitral' else 2
        out.append(ph)
    return out

def check(what, model, ref, tol, unit, src): return dict(what=what, model=round(float(model), 3), ref=ref, tol=tol, unit=unit, src=src, ok=bool(abs(model - ref) <= tol * abs(ref)))

if __name__ == '__main__':
    CORE = os.path.join(ROOT, 'data/phys/core'); os.makedirs(CORE, exist_ok=True)
    WEST = 'West JB, Respiratory Physiology - The Essentials'; KLAB = 'Klabunde RE, Cardiovascular Physiology Concepts; Guyton and Hall, Textbook of Medical Physiology'
    # 1. action potential
    pt, na = hh_point(); cv, snaps, xs = hh_cable()
    v = np.array(pt)[:, 1]
    doc = dict(v=1, id='action-potential', name='Action potential (Hodgkin-Huxley axon)', group='Nerve and muscle', organ='axon', where='nerve axon', show=0, time_unit='ms', speed=0.5,
               src='Hodgkin AL, Huxley AF. J Physiol 1952;117:500-544 (the equations and constants as published; modern sign convention, rest -65 mV)',
               label='SIMULATED: the HH equations solved here (Euler, 5 us step) on the squid giant axon at true thickness; time slowed 2,000x',
               human='Human axons fire by the same Na+ and K+ channels; at 37 C they are faster (about 1 ms), and myelinated fibres conduct up to about 120 m/s, thin unmyelinated C fibres 0.5-2 m/s (Kandel, Principles of Neural Science).',
               cols=['t_ms', 'V_mV', 'm', 'h', 'n', 'gNa_mS_cm2', 'gK_mS_cm2', 'INa_uA_cm2', 'IK_uA_cm2'], rows=pt,
               traces=[dict(name='membrane potential (space clamp, 6.3 C)', unit='mV', cols=['V_mV'], colours=['#66e6ff'], lo=-85, hi=50),
                       dict(name='conductance: Na+ (cyan), K+ (amber)', unit='mS/cm2', cols=['gNa_mS_cm2', 'gK_mS_cm2'], colours=['#59e0ff', '#ffb859'], lo=0, hi=40)],
               checks=[check('wave speed along the axon (18.5 C)', cv, 18.8, 0.05, 'm/s', 'Hodgkin and Huxley 1952 computed 18.8 m/s (measured 21.2 m/s)'),
                       check('peak of the action potential', float(v.max()), 40.0, 0.15, 'mV', 'about +40 mV in the HH 1952 figures'),
                       check('undershoot after it', float(v[np.argmax(v):].min()), -77.0, 0.03, 'mV', 'just above E_K = -77 mV')],
               notes=[f'Na+ entering per impulse in the model: {int(na):,} ions per um2 of membrane'],
               cable=dict(T_c=18.5, radius_um=238, Ri_ohm_cm=35.4, x_cm=xs, snaps_every_ms=0.05, snaps=snaps, shown_cm=1.5), cost_tris=4000)
    json.dump(doc, open(os.path.join(CORE, 'action-potential.json'), 'w'), separators=(',', ':')); print('action potential', [c['ok'] for c in doc['checks']], round(cv, 2))
    # 2. cardiac cycle
    p, err = tune_heart(); rows = heart(p); s = summarise_heart(rows); ph = phases_heart(rows)
    rows = [r + [x] for r, x in zip(rows, ph)]
    doc = dict(v=1, id='cardiac-cycle', name='Cardiac cycle (heart, true size)', group='Heart and circulation', organ='heart', hubmap='heart-male', where='heart', show=3.6, time_unit='s', speed=1.0,
               src='time-varying elastance (Suga H, Sagawa K. Circ Res 1974;35:117) in a closed-loop lumped circulation, tuned here; heart: HuBMAP 3D reference organ VH_M heart (CC BY 4.0)',
               label='SIMULATED: pressures and volumes from the model, tuned to textbook adult resting values; the heart is the HuBMAP reference organ (OBSERVED shape) scaled with each chamber volume (the real heart also twists and shortens); valves lit while open',
               cols=['t_s', 'P_LV', 'P_LA', 'P_Ao', 'V_LV', 'V_LA', 'P_RV', 'P_RA', 'P_PA', 'V_RV', 'V_RA', 'mitral_open', 'aortic_open', 'tricuspid_open', 'pulmonary_open', 'Q_Ao_mL_s', 'phase'], rows=rows,
               traces=[dict(name='pressure: left ventricle (red), aorta (white), left atrium (amber)', unit='mmHg', cols=['P_LV', 'P_Ao', 'P_LA'], colours=['#ff736b', '#ffffff', '#ffbf59'], lo=0, hi=140),
                       dict(name='left ventricle volume', unit='mL', cols=['V_LV'], colours=['#66e6ff'], lo=30, hi=140),
                       dict(name='pressure: right ventricle (red), pulmonary artery (white)', unit='mmHg', cols=['P_RV', 'P_PA'], colours=['#ff736b', '#ffffff'], lo=0, hi=35)],
               animate=[dict(part='heart_left_ventricle', kind='volume', col='V_LV', wall_ml=143, mean_ml=85, note='LV wall about 150 g'),
                        dict(part='heart_right_ventricle', kind='volume', col='V_RV', wall_ml=29, mean_ml=85, note='RV wall about 30 g'),
                        dict(part='left_cardiac_atrium', kind='volume', col='V_LA', wall_ml=10, mean_ml=60), dict(part='right_cardiac_atrium', kind='volume', col='V_RA', wall_ml=10, mean_ml=60),
                        dict(part='mitral_valve', kind='light', col='mitral_open'), dict(part='aortic_valve', kind='light', col='aortic_open'),
                        dict(part='tricuspid_valve', kind='light', col='tricuspid_open'), dict(part='pulmonary_valve', kind='light', col='pulmonary_open')],
               part_colours={'valve': '#ebdbc7'},
               phase_col='phase', phase_names=['ISOVOLUMIC CONTRACTION: all valves shut (first heart sound), pressure rises', 'EJECTION: the aortic valve is open, blood leaves the left ventricle',
                                               'ISOVOLUMIC RELAXATION: all valves shut (second heart sound), pressure falls', 'FILLING: the mitral valve is open, the ventricle fills', 'ATRIAL CONTRACTION: the atrium tops up the ventricle'],
               checks=[check('end-diastolic volume', s['lv_edv'], 120, 0.08, 'mL', KLAB), check('end-systolic volume', s['lv_esv'], 50, 0.12, 'mL', KLAB),
                       check('aortic systolic pressure', s['ao_sys'], 120, 0.08, 'mmHg', KLAB), check('aortic diastolic pressure', s['ao_dia'], 80, 0.08, 'mmHg', KLAB),
                       check('right ventricle systolic', s['rv_sys'], 25, 0.12, 'mmHg', KLAB), check('pulmonary artery diastolic', s['pa_dia'], 10, 0.35, 'mmHg', KLAB)],
               notes=[f"stroke volume {s['sv']} mL, ejection fraction {round(s['ef'] * 100)}%, left atrium mean {s['la_mean']} mmHg, {p['hr']} beats per minute"], params=p, cost_tris=36000)
    json.dump(doc, open(os.path.join(CORE, 'cardiac-cycle.json'), 'w'), separators=(',', ':')); print('heart', [c['ok'] for c in doc['checks']], s)
    # 3. breathing
    br, bs = breathing(); br = [r + [0 if r[2] > 0.02 else 1 if r[2] < -0.02 else 2] for r in br]
    doc = dict(v=1, id='breathing', name='Breathing mechanics (lungs, true size)', group='Lungs and breathing', organ='lung', hubmap='lung-male', where='lungs', show=1.9, time_unit='s', speed=1.0,
               src='single-compartment equation of motion of the respiratory system (lung and chest wall compliance 0.2 L/cmH2O each, airway resistance 2 cmH2O/(L/s), 12 breaths/min); values: ' + WEST + '; lungs: HuBMAP 3D reference organ VH_M lung (CC BY 4.0)',
               label='SIMULATED: volumes, flow and pressures from the model; the lungs are the HuBMAP reference organ (OBSERVED shape) stretched with the volume, mostly downward as the diaphragm descends (about 1 cm in quiet breathing, West); the diaphragm itself is not drawn',
               cols=['t_s', 'dV_L', 'flow_L_s', 'P_alv_cmH2O', 'P_pl_cmH2O', 'P_mus_cmH2O', 'phase'], rows=br,
               traces=[dict(name='lung volume above FRC', unit='L', cols=['dV_L'], colours=['#66e6ff'], lo=0, hi=0.6), dict(name='air flow (in +, out -)', unit='L/s', cols=['flow_L_s'], colours=['#ffffff'], lo=-0.9, hi=0.9),
                       dict(name='pressure: alveolar (white), pleural (amber)', unit='cmH2O', cols=['P_alv_cmH2O', 'P_pl_cmH2O'], colours=['#ffffff', '#ffbf59'], lo=-9, hi=3)],
               animate=[dict(part='*', kind='stretch', col='dV_L', ref=2.3, down=0.7, note='FRC 2.3 L (Guyton and Hall); 70% of the change downward')],
               part_colours={'bronch': '#e6d9cc', 'cartilage': '#e6d9cc'},
               phase_col='phase', phase_names=['BREATHING IN: the diaphragm contracts, pleural pressure falls, air flows in', 'BREATHING OUT: passive - the lungs recoil', 'pause at FRC'],
               checks=[check('tidal volume', bs['tidal_l'], 0.5, 0.06, 'L', WEST), check('pleural pressure at FRC', bs['ppl_end_exp'], -5.0, 0.05, 'cmH2O', WEST),
                       check('pleural pressure at the end of inspiration', bs['ppl_end_insp'], -7.5, 0.08, 'cmH2O', WEST), check('lowest alveolar pressure', bs['palv_min'], -1.0, 0.6, 'cmH2O', WEST)],
               notes=[f"peak inspiratory flow {bs['peak_insp_flow_l_s']} L/s; respiratory-system compliance {bs['crs_l_cmh2o']} L/cmH2O"], cost_tris=52000)
    json.dump(doc, open(os.path.join(CORE, 'breathing.json'), 'w'), separators=(',', ':')); print('breathing', [c['ok'] for c in doc['checks']], bs)
