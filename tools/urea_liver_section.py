"""Coronal cut through the Z-Anatomy liver mesh at the zoom point (right lobe); outline in the tissue frame (µm):
x = body x (the body's left is +x), y = up, z = anterior. Also liver size/volume for the size audit."""
import json, sys, numpy as np, trimesh
from shapely.geometry import Point, Polygon
glb, out = sys.argv[1:3]
sc = trimesh.load(glb); name = next(n for n in sc.graph.nodes_geometry if 'liver' in sc.graph[n][1].lower())
T, g = sc.graph.get(name); m = sc.geometry[g].copy(); m.apply_transform(T); m.merge_vertices(merge_norm=True, merge_tex=True)
lo, hi = m.bounds; best = None
for z in np.linspace(lo[2] + .03, hi[2] - .03, 9):          # candidate coronal planes
    sec = m.section(plane_origin=[0, 0, z], plane_normal=[0, 0, 1])
    if sec is None or not len(sec.discrete): continue
    loop = max([np.array(e) for e in sec.discrete], key=lambda L: Polygon(L[:, :2]).area); poly = Polygon(loop[:, :2]).buffer(0)
    if poly.geom_type != 'Polygon': poly = max(poly.geoms, key=lambda q: q.area)
    for x in np.linspace(lo[0] + .02, -0.03, 12):            # right lobe only (body right = -x)
        for y in np.linspace(lo[1] + .02, hi[1] - .02, 12):
            if poly.contains(Point(x, y)):
                d = poly.exterior.distance(Point(x, y))
                if best is None or d > best[0]: best = (d, np.array([x, y, z]), poly)
d, p, poly = best; poly = poly.simplify(.0004); P = (np.array(poly.exterior.coords)[:-1] - p[:2]) * 1e6
json.dump(dict(point_body=p.round(5).tolist(), outline_um=np.round(P, 0).tolist(), area_cm2=round(poly.area * 1e4, 1), depth_from_surface_mm=round(d * 1e3, 1),
               liver_size_m=(hi - lo).round(4).tolist(), liver_volume_l=round(abs(m.volume) * 1e3, 3), watertight=bool(m.is_watertight)), open(out, 'w'))
print('point', p.round(4), 'section cm2', round(poly.area * 1e4, 1), 'depth mm', round(d * 1e3, 1), 'size', (hi - lo).round(3), 'volume L', round(abs(m.volume) * 1e3, 3), 'watertight', m.is_watertight, 'pts', len(P))
