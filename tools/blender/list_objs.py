import bpy, re, sys
pat = re.compile(sys.argv[-1], re.I)
for o in bpy.data.objects:
    if o.type == 'MESH' and pat.search(o.name):
        print("OBJ", repr(o.name), len(o.data.polygons), [c.name for c in o.users_collection][:2])
