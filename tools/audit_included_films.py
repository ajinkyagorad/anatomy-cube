"""Audit film timelines and Ogg Vorbis durations from the actual included expansion archives."""
import csv, json, struct, sys, zipfile
from pathlib import Path

def duration(data):
    start=data.index(b'\x01vorbis')
    rate=struct.unpack_from('<I',data,start+12)[0]
    last=data.rindex(b'OggS')
    assert data[last+5]&4
    return struct.unpack_from('<Q',data,last+6)[0]/rate

def audit(d,read):
    segs=d['segs']
    groups={s['id']:s for s in segs}
    errors=[]
    if len(groups)!=len(segs): errors.append('duplicate segments')
    for s,n in zip(segs,segs[1:]+[{'start':d['total']}] ):
        if abs(s['start']+s['dur']-n['start'])>.02: errors.append('gap/overlap '+s['id'])
    cues=d['cues']
    events=[]
    for c in cues:
        s=groups.get(c['seg'])
        if not s or not s['start']-.03<=c['t']<=s['start']+s['dur']+.03 or not c['t']<=c['t1']<=d['total']+.03:
            errors.append('cue '+c['id'])
        cam=c.get('camera') or {}
        if cam.get('mode') in ('base','reframe'): events.append(cam['at'])
    events.sort()
    deltas=[]
    for speed in d['voice']['speeds']:
        path=d['voice']['base']+'-x%03d.ogg'%round(speed*100)
        deltas.append(abs(duration(read(path))*speed-d['total']))
    if max(deltas)>.25: errors.append('voice length')
    return [d['film'],len(segs),len(cues),len(events),sum(b-a<1.199 for a,b in zip(events,events[1:])),len(deltas),round(max(deltas),3),', '.join(errors)]

def run(folder):
    k=Path(__file__).resolve().parents[1]/'unity/Assets/StreamingAssets/anatomy-cube/cellular/krebs'
    rows=[audit(json.loads((k/'film.json').read_text()),lambda n:(k/n).read_bytes())]
    for archive in sorted(folder.glob('*.acm')):
        with zipfile.ZipFile(archive) as z:
            for n in z.namelist():
                if n.endswith('/film.json'):
                    rows.append(audit(json.loads(z.read(n)),lambda f:z.read(n[:-9]+f)))
    writer=csv.writer(sys.stdout)
    writer.writerow(['film','segments','cues','camera events','camera changes under 1.2s','voice files','max voice delta in film seconds','issues'])
    writer.writerows(rows)
    return len(set(r[0] for r in rows))!=26 or len(rows)!=26 or any(r[-1] for r in rows)
if __name__=='__main__': sys.exit(run(Path(sys.argv[1])))
