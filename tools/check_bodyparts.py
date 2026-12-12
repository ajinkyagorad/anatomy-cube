"""Check packed geometry, IDs, orientation and spatial cost of the independent atlas."""
from pathlib import Path
import argparse
import struct
import numpy as np

def inspect(file,parts):
    b=file.read_bytes()
    magic,version,n,_=struct.unpack_from('<4sIII',b)
    assert magic==b'ACHK' and version==2 and (n>0 or file.stem=='02-muscular-insertions')
    per_id=np.zeros(len(parts)+1,dtype=np.int64)
    bounds=[]; counts=[]; ids=set(); sides={}
    for i in range(n):
        *box,nv,nt,vo,io=struct.unpack_from('<6f2I2Q',b,16+i*48)
        assert nv and nt and vo>=16+48*n and vo+nv*12<=io and io+6*nt<=len(b)
        verts=np.ndarray(nv,'<u2',b,vo+6,(12,))
        faces=np.frombuffer(b,'<u2',nt*3,io).reshape(-1,3)
        assert faces.max()<nv and verts.min()>0 and verts.max()<=len(parts)
        assert (verts[faces]==verts[faces[:,0:1]]).all()
        per_id+=np.bincount(verts[faces[:,0]],minlength=len(per_id))
        ids.update(np.unique(verts))
        bounds.append(box);counts.append(nt)
        for key in ('Left kidney','Right kidney'):
            target=next((k for k,v in parts.items() if v[3]==key),None)
            if target in verts:
                xs=np.ndarray(nv,'<u2',b,vo,(12,))[verts==target]
                sides.setdefault(key,[]).extend(box[0]+xs.astype(float)*(box[3]-box[0])/65535.)
    print(file.name,len(b),'bytes',n,'chunks',sum(counts),'triangles',len(ids),'parts')
    if file.stem in ('overview','shell-skeleton'):
        assert all(parts[i][1]=='1' for i in ids) and sum(counts)<80000
        return per_id
    if file.stem!='detail':return per_id
    assert len(ids)==len(parts) and max(sides['Left kidney'])<0<min(sides['Right kidney'])
    box=np.array(bounds);counts=np.array(counts)
    # AABB broad phase for the unrotated 18 cm lens. No timing inference.
    for name,p in [('torso',[0,1.15,0]),('thigh',[.10,.60,0]),('head',[0,1.59,0])]:
        visible=((box[:,:3]<=np.array(p)+.09)&(box[:,3:]>=np.array(p)-.09)).all(axis=1)
        print(name,visible.sum(),'candidate draws',counts[visible].sum(),'candidate triangles')
    return per_id

if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('--primary',type=Path,help='Compare each standalone part against its comparison-view mesh')
    primary=parser.parse_args().primary
    d=Path(__file__).resolve().parents[1]/'unity/Assets/StreamingAssets/anatomy-cube/bodyparts'
    parts={i:row.split('\t') for i,row in enumerate((d/'parts.tsv').read_text().splitlines(),1)}
    assert len(parts)==2234 and all(int(v[0])==k and 0<=int(v[1])<23 and v[3] for k,v in parts.items())
    overview=inspect(d/'overview.chk',parts)
    detail=inspect(d/'detail.chk',parts)
    if primary:
        assert (primary/'parts.tsv').read_bytes()==(d/'parts.tsv').read_bytes()
        assert (primary/'names.tsv').read_text().splitlines()==[v[0]+'\t'+v[3] for v in parts.values()]
        assert np.array_equal(overview,inspect(primary/'shell-skeleton.chk',parts))
        banks=sorted(primary.glob('0?-*.chk'))+[primary/'shell-skin.chk']
        assert len(banks)==9
        counts=np.stack([inspect(file,parts) for file in banks])
        assert (np.count_nonzero(counts,axis=0)[1:]==1).all()
        assert np.array_equal(detail,counts.sum(axis=0))
        print('PASS identical IDs, groups, names and triangle counts per part')
