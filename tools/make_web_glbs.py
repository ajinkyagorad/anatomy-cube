import json, os, subprocess, sys, concurrent.futures as cf
stats = json.load(open(sys.argv[1])); outdir = sys.argv[2]; cli = sys.argv[3]
TARGET = 120000
def job(item):
    f, s = item
    f = os.path.normpath(os.path.join('tools/node', f)) if f.startswith('../') else f
    name = f.split('/')[-2]; out = os.path.join(outdir, name + '.glb')
    if os.path.exists(out): return name, 'skip'
    ratio = min(1.0, TARGET / max(1, s['tris']))
    args = [cli, 'optimize', f, out, '--compress', 'meshopt', '--texture-compress', 'webp', '--texture-size', '1024']
    args += ['--simplify', 'true', '--simplify-ratio', f'{ratio:.4f}', '--simplify-error', sys.argv[4] if len(sys.argv)>4 else '0.002'] if ratio < 1 else ['--simplify', 'false']
    r = subprocess.run(args, capture_output=True, text=True, timeout=3000)
    return name, (r.returncode, r.stderr[-300:])
with cf.ThreadPoolExecutor(8) as ex:
    for name, r in ex.map(job, stats.items()): print(name, r, flush=True)
