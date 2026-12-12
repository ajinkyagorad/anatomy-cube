# Export Z-Anatomy skeleton (context) + right quadriceps (highlight) as a light GLB. Read-only on the source .blend.
import bpy, re, sys, bmesh
from pathlib import Path
sys.path.insert(0, str(Path(__file__).resolve().parent.parent))
from check_atlas_lock import require_blend
require_blend(bpy.data.filepath)
out = sys.argv[-1]
objs = [o for o in bpy.data.objects if o.type == 'MESH' and len(o.data.polygons) > 0]
root = next(c for c in bpy.data.collections if c.name.startswith('1: Skeletal'))
def walk(c):
    yield c
    for ch in c.children: yield from walk(ch)
skc = set(c.name for c in walk(root)) - {'Bonus collection'}
skel = [o for o in objs if any(c.name in skc for c in o.users_collection) and re.search(r'\.(l|r)$|^[^.]+$', o.name)]
quad = [o for o in objs if re.match(r'(Rectus femoris|Vastus lateralis|Vastus medialis|Vastus intermedius)( muscle)?\.r$', o.name, re.I)]
print("QUAD", [o.name for o in quad]); print("SKEL", len(skel), sum(len(o.data.polygons) for o in skel))
dg = bpy.context.evaluated_depsgraph_get()
def merged(name, group, ratio):
    me = bpy.data.meshes.new(name); bm = bmesh.new()
    for o in group:
        e = o.evaluated_get(dg); m = e.to_mesh(); m.transform(o.matrix_world); bm.from_mesh(m); e.to_mesh_clear()
    bm.to_mesh(me); bm.free(); ob = bpy.data.objects.new(name, me)
    sc = bpy.data.scenes.new('exp_' + name); sc.collection.objects.link(ob)
    d = ob.modifiers.new('dec', 'DECIMATE'); d.ratio = ratio
    return ob, sc
sk, s1 = merged('skeleton', skel, 0.12); q, s2 = merged('quadriceps_right', quad, 0.35)
sc = bpy.data.scenes.new('export'); sc.collection.objects.link(sk); sc.collection.objects.link(q)
bpy.context.window.scene = sc
for o in bpy.data.objects: o.select_set(False)
sk.select_set(True); q.select_set(True)
bpy.ops.export_scene.gltf(filepath=out, use_selection=True, export_apply=True, export_normals=True, export_materials='NONE', export_yup=True)
print("DONE", out)
