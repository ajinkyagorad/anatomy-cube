# Z-Anatomy export for the true-scale zoom: skeleton, all muscles (context), right thigh muscles, right vastus lateralis.
# Writes GLB (Y-up, metres) + JSON with VL centroid / principal axis computed in the same (glTF) frame. Read-only on the .blend.
import bpy, re, sys, bmesh, json, mathutils
from pathlib import Path
sys.path.insert(0, str(Path(__file__).resolve().parent.parent))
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
THIGH = re.compile(r'^(Rectus femoris muscle|Vastus (medialis|intermedius) muscle|Sartorius muscle|Gracilis muscle|Tensor fasciae latae.*|Adductor (longus|brevis|magnus)|Semitendinosus muscle|Semimembranosus muscle|Long head of biceps femoris|Short head of biceps femoris.*)\.r$')
vl = [o for o in objs if o.name == 'Vastus lateralis muscle.r']
thigh = [o for o in objs if THIGH.match(o.name)]
skel = [o for o in objs if inset(o, SK)]
musc = [o for o in objs if inset(o, MU) and o not in thigh and o not in vl and not re.search(r'(bursa|fascia|septum|sheath|retinacul|aponeuros|tendon)', o.name, re.I)]
print("VL", [o.name for o in vl], "THIGH", len(thigh), "SKEL", len(skel), "MUSC", len(musc))
dg = bpy.context.evaluated_depsgraph_get(); sc = bpy.data.scenes.new('export')
def merged(name, group, ratio):
    me = bpy.data.meshes.new(name); bm = bmesh.new()
    for o in group:
        e = o.evaluated_get(dg); m = e.to_mesh(); m.transform(o.matrix_world); bm.from_mesh(m); e.to_mesh_clear()
    bm.to_mesh(me); bm.free(); ob = bpy.data.objects.new(name, me); sc.collection.objects.link(ob)
    if ratio < 1: d = ob.modifiers.new('dec', 'DECIMATE'); d.ratio = ratio
    return ob
obs = [merged('skeleton', skel, 0.10), merged('muscles_context', musc, 0.035), merged('thigh_r', thigh, 0.25), merged('vastus_lateralis_r', vl, 0.7)]
# VL stats in glTF frame: (x, y, z)_blender -> (x, z, -y)_gltf
V = [mathutils.Vector((v.co.x, v.co.z, -v.co.y)) for v in obs[3].data.vertices]
c = sum(V, mathutils.Vector()) / len(V)
C = [[sum((v - c)[i] * (v - c)[j] for v in V) / len(V) for j in range(3)] for i in range(3)]
import numpy as np
w, E = np.linalg.eigh(np.array(C)); axis = E[:, 2]; axis = axis if axis[1] > 0 else -axis
ext = [float(x) for x in np.ptp(np.array([list(v) for v in V]) @ E, axis=0)]
json.dump(dict(vl_centroid=list(c), vl_long_axis_up=axis.tolist(), vl_extents_m=ext), open(out_json, 'w'), indent=1)
bpy.context.window.scene = sc
for o in bpy.data.objects: o.select_set(o in obs)
bpy.ops.export_scene.gltf(filepath=out_glb, use_selection=True, export_apply=True, export_materials='NONE', export_yup=True)
print("DONE")
