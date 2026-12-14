"""Offline checks for the endocrine lessons in the full Unity project."""
import json
import re
import struct
from pathlib import Path

import numpy as np

from audit_included_films import duration
from endocrine_chapters import scripts
from hormone_lessons import speeds

assets=Path(__file__).resolve().parents[1]/'unity/Assets'
resource=assets/'Anatomy/Resources'


def check_clock():
    records=json.loads((resource/'EndocrineClock.json').read_text())['chapters']
    lookup={(r['lesson'],r['step']):r for r in records}
    assert len(lookup)==len(records)==10
    for name,chapters in scripts.items():
        key='hormone-'+name
        voice=assets/'StreamingAssets/anatomy-cube/voice'/key
        times=json.loads((voice/'durations.json').read_text())['seconds']
        assert len(times)==len(chapters)==5
        errors=[]
        for i,(chapter,seconds) in enumerate(zip(chapters,times)):
            r=lookup[key,i]
            assert chapter==r['text'] and len(chapter)==len(r['ends'])
            assert min(np.diff([0]+r['ends']))>0 and abs(r['ends'][-1]-seconds)<.0001
            for speed in speeds:
                folder=voice if speed==100 else voice/f'x{speed:03}'
                observed=duration((folder/f'{i}.ogg').read_bytes())
                errors.append(abs(observed*speed/100-seconds))
        print(name,sum(map(len,chapters)),'phrases,',round(sum(times),2),'seconds,',
              len(errors),'clips, largest duration difference at normal speed',round(max(errors),3))
        assert max(errors)<.25


def check_geometry():
    code=(assets/'Anatomy/Scripts/AnatomyCubeEndocrine.cs').read_text()
    required=set(re.findall(r'Add\("([^"]+)"',code))
    with (resource/'EndocrineDetail.bytes').open('rb') as f:
        layers={}
        for _ in range(struct.unpack('<i',f.read(4))[0]):
            key=f.read(f.read(1)[0]).decode('ascii')
            n,indices=struct.unpack('<ii',f.read(8))
            assert 0<n<65536 and indices>0 and indices%3==0 and key not in layers,key
            pos=np.fromfile(f,'<f4',n*3).reshape(n,3)
            assert np.isfinite(pos).all(),key
            colors=np.fromfile(f,'u1',n*4).reshape(n,4)
            assert np.all(colors[:,3]==255),key
            faces=np.fromfile(f,'<u2',indices)
            assert faces.size==indices and faces.max()<n,key
            layers[key]=indices//3
        assert required<=set(layers),required-set(layers)
        assert {'hepatic','lobule','duct','cell','hepatocyte','poreA','poreBCD'}<=required
        path=np.fromfile(f,'<f4',struct.unpack('<i',f.read(4))[0]*3).reshape(-1,3)
        assert len(path)==97 and not f.read(1)
        assert np.all(np.diff(path[:,1])<0) and path[0,1]>.19 and path[-1,1]<-.19
        assert np.max(np.linalg.norm(np.diff(path,axis=0),axis=1))<.008
        assert np.ptp(path[:,0])>.005 and np.ptp(path[:,2])>.005
        print(len(required),'referenced layers,',len(layers),'stored meshes,',
              len(path),'pore positions, all finite and indexed')


if __name__=='__main__':
    check_clock()
    check_geometry()
