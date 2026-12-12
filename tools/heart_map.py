"""Export the cardiac film's left ventricle as a hover-only CMSH in the base app."""
import hashlib
import json
import struct
from pathlib import Path
import numpy as np

root=Path(__file__).resolve().parents[1]
source=root/'data/films-gen/cache/cardiac-excitation-contraction/body/parts.json'
folder=root/'unity/Assets/StreamingAssets/anatomy-cube/cellular'
if __name__=='__main__':
    source_bytes=source.read_bytes()
    if hashlib.sha256(source_bytes).hexdigest()!='4ee45508d65a87a5a69deb80ed4080dd649d8c84c99f1d31f541ca53884903b9':
        raise ValueError('Review the new cardiac film source before regenerating')
    lv=json.loads(source_bytes)['lv']
    assert lv['structures']==['Left ventricle']
    v=np.asarray(lv['v'],dtype='<f4').reshape(-1,3)
    ix=np.asarray(lv['i'],dtype='<u4')
    assert len(ix)%3==0 and ix.max()<len(v)
    cat=json.loads((folder/'catalogue.json').read_text())
    site=next(x['site'] for x in cat['films'] if x['site']['key']=='heart')
    delta=np.linalg.norm(v-np.array(site['pos']),axis=1).min()
    assert np.allclose(v[np.linalg.norm(v-np.array(site["pos"]),axis=1).argmin()],site["dot"],atol=1e-6)
    key=b'body-map/left-ventricle'
    record=struct.pack('<4sIB',b'CMSH',1,len(key))+key+struct.pack('<II',len(v),len(ix))
    (folder/'cardiac-map.bin').write_bytes(record+v.tobytes()+ix.tobytes())
    print(len(v),'vertices',len(ix)//3,'triangles, nearest vertex to body-map point',round(delta*1000,3),'mm')
