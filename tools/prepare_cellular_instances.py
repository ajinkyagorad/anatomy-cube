"""Restore authored red-cell transforms and remove repeated focus captions.

Run after film export in the full workspace. Pass --write to update only the
affected film files. Source coordinates are in micrometres. Unity animates z
from the stored phase, so the file contains the transforms at time zero.
"""
import argparse
import gzip
import json
import math
from pathlib import Path
import struct

ROOT=Path(__file__).resolve().parents[1]/'unity/Assets/StreamingAssets/anatomy-cube/cellular'


def instances(behaviour):
    length=behaviour["LEN"]
    per=behaviour["perCapillary"]
    sx,sy,sz=behaviour["scale"]
    assert length>0 and per>0 and behaviour['rotation']=='k rad about +z, then 1.2 rad about +x'
    pitch=math.cos(1.2)
    tilt=math.sin(1.2)
    out=bytearray()
    for i,(x,y,_) in enumerate(behaviour["capillaries"]):
        for k in range(per):
            z=(i*37+k*length/per)%length-length/2
            c,s=math.cos(k),math.sin(k)
            # Column-major Rz(k) Rx(1.2) S, as in CellularFilm.MoveRedCells.
            out.extend(struct.pack('<16f',
                sx*c,sx*s,0,0,
                -sy*s*pitch,sy*c*pitch,sy*tilt,0,
                sz*s*tilt,-sz*c*tilt,sz*pitch,0,
                x,y,z,1))
    return bytes(out)


def prepare(root):
    pending={}
    routes={}
    for path in sorted(root.glob('*/film.json')):
        film=json.loads(path.read_bytes())
        if film['film']=='krebs':  # Generated at runtime by CellularFilm.
            continue
        r=film.get('behaviours',{}).get('redCells')
        if r:
            d=next(d for d in film['draws'] if d['id']==r['draw'])
            spec=d['instances']
            name=spec['file']
            block=root/'packs'/name[5:] if name.startswith('pack:') else path.parent/name
            assert root.resolve() in block.resolve().parents and block.suffix=='.gz'
            offset=spec['offset']
            payload=instances(r)
            assert len(payload)==spec['bytes']==d['count']*64
            old=routes.setdefault((block,offset),payload)
            if old!=payload:
                raise ValueError(f'Inconsistent capillary positions in shared pack {block.name}')
        # A focus group already has a label at its landmark. Keep that label
        # and its cue metadata, drop only the repeated floating text copy.
        if 'focusText' in film:
            labels=film.get('labels',[])
            keep=[l for l in labels if not (l.get('focus') in film['halos'] and
                film['focusText'].get(l.get('focus'))==l['text'])]
            if len(keep)!=len(labels):
                film['labels']=keep
                pending[path]=json.dumps(film,separators=(',',':'),ensure_ascii=False,allow_nan=False).encode()
        # Look across the capillary from outside the muscle. The original
        # end-on view stacked the section plane and near wall over the cells.
        if film['film']=='glycolysis':
            key=film['keys']['g3']
            assert key['frame']=='cell' and key['point']=='cap'
            basis=next(f['toBody'] for f in film['frames'] if f['id']==key['frame'])
            def unit(v):
                length=math.sqrt(sum(x*x for x in v))
                return [x/length for x in v]
            # Keep the 41 um field of view behind the z=1250 um section
            # cap. The cell frame starts at z=1190 um in tissue coordinates.
            cell=next(f for f in film['frames'] if f['id']=='cell')
            assert cell['parent']=='tissue' and cell['position']==[0,0,1190]
            key['t'][2]=20
            key['tWorld']=[basis[12+i]+sum(basis[i+4*j]*key['t'][j] for j in range(3)) for i in range(3)]
            focus=film['halos']['caps']
            assert focus['frame']=='tissue'
            focus['pos'][2]=1210
            key['dir']=unit([-.22,.92,.32])
            key['dirWorld']=unit([sum(basis[i+4*j]*key['dir'][j] for j in range(3)) for i in range(3)])
            wall=next(d['material'] for d in film['draws'] if d['frame']=='tissue' and
                      'caps' in d.get('glowGroups',[]) and d['mesh'].endswith('-CylinderGeometry'))
            wall['userData']['base']=wall['opacity']=.24
            rendered=json.dumps(film,separators=(',',':'),ensure_ascii=False,allow_nan=False).encode()
            if rendered!=path.read_bytes():
                pending[path]=rendered
    for (block,offset),payload in routes.items():
        raw=gzip.decompress(pending.get(block,block.read_bytes()))
        old=raw[offset:offset+len(payload)]
        if old==payload:
            continue
        if old!=struct.pack('<16f',*(1 if i%5==0 else 0 for i in range(16)))*(len(payload)//64):
            raise ValueError(f'Refusing to overwrite authored matrices in {block.name}')
        pending[block]=gzip.compress(raw[:offset]+payload+raw[offset+len(payload):],mtime=0)
    return pending


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--write',action='store_true')
    args=parser.parse_args()
    changes=prepare(ROOT)
    for file,content in changes.items():
        print(file.relative_to(ROOT))
        if args.write:
            file.write_bytes(content)
    if changes and not args.write:
        raise SystemExit('Missing transforms or duplicate labels. Re-run with --write to repair the film exports.')
    assert not prepare(ROOT)
