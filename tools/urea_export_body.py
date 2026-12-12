# Blender: Z-Anatomy skeleton (decimated) + the Z-Anatomy 'Liver' mesh (BodyParts3D-derived), same frame as body2.glb (glTF frame, metres). Read-only on the .blend.
import bpy, re, sys, bmesh, json
from pathlib import Path
sys.path.insert(0, str(Path(__file__).resolve().parent))
from check_atlas_lock import require_blend
require_blend(bpy.data.filepath)
out_glb, out_json = sys.argv[-2], sys.argv[-1]
objs = [o for o in bpy.data.objects if o.type == 'MESH' and len(o.data.polygons) > 0 and re.search(r'\.(l|r)$|^[^.]+$', o.name)]
def tree(prefix):
    root = next(c for c in bpy.data.collections if c.name.startswith(prefix))
    def walk(c):
        yield c
        for ch in c.children: yield from walk(ch)
    return set(c.name for c in walk(root)) - {'Bonus collection'}
SK, MU = tree('1: Skeletal'), tree('4: Muscular')
inset = lambda o, S: any(c.name in S for c in o.users_collection)
skel = [o for o in objs if inset(o, SK)]
musc = [o for o in objs if inset(o, MU) and not re.search(r'(bursa|fascia|septum|sheath|retinacul|aponeuros|tendon)', o.name, re.I)]
liver = [o for o in bpy.data.objects if o.name == 'Liver']
dg = bpy.context.evaluated_depsgraph_get(); sc = bpy.data.scenes.new('export')
def merged(name, group, ratio):
    me = bpy.data.meshes.new(name); bm = bmesh.new()
    for o in group:
        e = o.evaluated_get(dg); m = e.to_mesh(); m.transform(o.matrix_world); bm.from_mesh(m); e.to_mesh_clear()
    bm.to_mesh(me); bm.free(); ob = bpy.data.objects.new(name, me); sc.collection.objects.link(ob)
    if ratio < 1: d = ob.modifiers.new('dec', 'DECIMATE'); d.ratio = ratio
    return ob
obs = [merged('skeleton', skel, 0.10)]   # muscles are left out: the liver must stay visible
lv = merged('liver', liver, 1); obs.append(lv)
print('LIVER polys', len(lv.data.polygons), [(m.type) for m in liver[0].modifiers])
V = [(v.co.x, v.co.z, -v.co.y) for v in lv.data.vertices]   # glTF frame
mn = [min(p[i] for p in V) for i in range(3)]; mx = [max(p[i] for p in V) for i in range(3)]
json.dump(dict(liver_min=mn, liver_max=mx), open(out_json, 'w'), indent=1)
bpy.context.window.scene = sc
for o in bpy.data.objects: o.select_set(o in obs)
bpy.ops.export_scene.gltf(filepath=out_glb, use_selection=True, export_apply=True, export_materials='NONE', export_yup=True)
print("DONE", mn, mx)
