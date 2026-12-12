"""Cut the vastus lateralis mesh perpendicular to the fibre direction at the zoom point; output the outline in the tissue frame (µm)."""
import json, sys, numpy as np, trimesh
glb, meta, out = sys.argv[1:4]
B = json.load(open(meta)); sc = trimesh.load(glb)
vl = [g for n, g in sc.geometry.items() if 'vastus' in n.lower()]
m = vl[0]; T = sc.graph.get(next(n for n in sc.graph.nodes_geometry if 'vastus' in sc.graph[n][1].lower()))[0]; m = m.copy(); m.apply_transform(T)
c = np.array(B['vl_centroid']); a = np.array(B['vl_long_axis_up']); a /= np.linalg.norm(a); lat = np.array([-1.0, 0, 0])
lp = lat - a * a.dot(lat); lp /= np.linalg.norm(lp); th = np.radians(15); fib = a * np.cos(th) + lp * np.sin(th); fib /= np.linalg.norm(fib)
ty = lat - fib * fib.dot(lat); ty /= np.linalg.norm(ty); tx = np.cross(ty, fib)
sec = m.section(plane_origin=c, plane_normal=fib)
loops = [np.array(e) for e in sec.discrete]; loop = max(loops, key=len)
P = np.stack([(loop - c) @ tx, (loop - c) @ ty], 1) * 1e6   # µm in tissue frame
area = 0.5 * abs(np.dot(P[:, 0], np.roll(P[:, 1], 1)) - np.dot(P[:, 1], np.roll(P[:, 0], 1)))
json.dump(dict(outline_um=np.round(P, 1).tolist(), area_mm2=round(area / 1e6, 1), loops=len(loops), mesh_watertight=bool(m.is_watertight)), open(out, 'w'))
print('area mm2', round(area / 1e6, 1), 'points', len(P), 'loops', len(loops), 'bbox um', P.min(0).round(), P.max(0).round(), 'watertight', m.is_watertight)
