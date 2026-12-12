"""Check the staged hormone and treatment libraries against catalogue, body map, timing and mesh data."""
import ast, csv, json, re, sys, struct
from pathlib import Path
import numpy as np
from audit_included_films import duration
from hormone_lessons import lessons, speeds, ROOT
from treatment_lessons import lessons as treatments

data=ROOT/'unity/Assets/StreamingAssets/anatomy-cube'
scripts=ROOT/'unity/Assets/Anatomy/Scripts'


def site_meshes(path):
    b=path.read_bytes()
    assert b[:4]==b'CMSH'
    offset=8
    for _ in range(struct.unpack_from('<I',b,4)[0]):
        size=b[offset]
        key=b[offset+1:offset+1+size].decode()
        offset+=size+1
        verts,indices=struct.unpack_from('<II',b,offset)
        offset+=8
        xyz=np.frombuffer(b,dtype='<f4',count=verts*3,offset=offset).reshape(-1,3)
        offset+=verts*12
        faces=np.frombuffer(b,dtype='<u4',count=indices,offset=offset)
        assert np.isfinite(xyz).all() and len(faces)%3==0 and faces.max()<verts,key
        offset+=indices*4
        yield key,xyz
    assert offset==len(b)


def catalogue():
    folder=data/'cellular'
    catalog=json.loads((folder/'catalogue.json').read_text())
    films={f['id']:f for f in catalog['films']}
    listed=next(ast.literal_eval(n.value) for n in ast.parse((ROOT/'tools/film_catalogue.py').read_text()).body
                if isinstance(n,ast.Assign) and getattr(n.targets[0],'id',None)=='LISTED')
    assets=(scripts/'AnatomyCubeCellular.cs').read_text()
    table=assets.split('string[] CellListed = {')[1].split('};')[0]
    constants=assets+(scripts/'AnatomyCubeModules.cs').read_text()
    runtime={entry.strip('"') if entry.startswith('"') else re.search(r'\b'+entry+r'\s*=\s*"([^"]+)"',constants)[1]
             for part in table.split(',') if (entry:=part.strip())}
    assert runtime==listed==set(films) and all(f['listedByData'] for f in films.values())
    sites={}
    meshes={}
    for uid,f in films.items():
        assert (folder/uid/'film.json').is_file(),uid
        assert (folder/'previews'/(uid+'.jpg')).is_file(),uid
        site=f['site']
        for k in ('pos','dot'):
            assert len(site[k])==3 and all(np.isfinite(site[k])),uid
        key=site['key']
        assert sites.setdefault(key,site['dot'])==site['dot'],key
        asset=site['mesh']
        f=folder/asset['file'].replace('pack:','packs/')
        if f not in meshes:meshes[f]=dict(site_meshes(f))
        xyz=meshes[f][asset['mesh']]
        if key=='heart':assert np.linalg.norm(xyz-site['dot'],axis=1).min()<1e-6
    print(len(films),'listed films and previews at',len(sites),'body sites')


def geometry():
    counts=np.zeros((2,65536),dtype=np.int64)
    for path in sorted(data.glob('0?-*.chk')):
        b=path.read_bytes()
        for i in range(struct.unpack_from('<I',b,8)[0]):
            nv,nt,vo,io=struct.unpack_from('<IIQQ',b,40+48*i)
            v=np.ndarray(nv,'<u2',b,vo+6,(12,))
            ix=np.ndarray(nt,'<u2',b,io,(6,))
            counts[0]+=np.bincount(v,minlength=65536)
            counts[1]+=np.bincount(v[ix],minlength=65536)
    return counts


def audit(tsv, output):
    catalogue()
    counts=geometry()
    index=json.loads((data/'phenomena/index.json').read_text())['files']
    rows={}
    with tsv.open() as f:
        for cue in csv.reader(f,delimiter='\t'):
            if cue[0].startswith(('hormone-', 'care-')): rows[cue[0],int(cue[1])]=cue
    total=0;worst=0;size=0;clips=0
    with output.open('w') as stream:
        writer=csv.writer(stream)
        writer.writerow(['lesson','step','start_s','site','anatomy_ids','vertices','triangles','caption'])
        combined = [('hormones', 'hormone-'+row[0], row[-1]) for row in lessons]
        combined += [('treatments', 'care-'+row[0], row[-1]) for row in treatments]
        assert len(rows)==len(combined)*5
        for category,uid,steps in combined:
            assert index.count(uid+'.json')==1
            script=json.loads((data/'phenomena'/(uid+'.json')).read_text())
            assert script['category']==category and len(script['steps'])==5
            v=data/'voice'/uid
            times=json.loads((v/'durations.json').read_text())['seconds']
            assert len(times)==len(steps)==5
            total+=sum(times)
            for i,step in enumerate(script['steps']):
                cue=rows[uid,i]
                ids=list(map(int,cue[5].split(',')))
                assert ids and all(counts[1,j]>0 for j in ids) and cue[4]=='Endocrine'
                if category=='hormones': assert steps[i][0]==step['signal']
                assert steps[i][2]==step['say']==cue[7]
                assert abs(float(cue[6])-times[i])<.001
                writer.writerow([uid,i+1,round(float(cue[2]),3),step['state'],cue[5],*counts[:,ids].sum(axis=1),step['say']])
                for speed in speeds:
                    path=v if speed==100 else v/f'x{speed:03}'
                    clip=(path/f'{i}.ogg').read_bytes()
                    size+=len(clip);clips+=1
                    err=abs(duration(clip)*speed/100-times[i])
                    assert err<.25,(uid,i,speed,err)
                    worst=max(worst,err)
    print(len(rows),'verified cues',clips,'clips',size,'Ogg bytes',round(total,2),'seconds speech, max time delta',round(worst,3))


if __name__=='__main__': audit(Path(sys.argv[1]),Path(sys.argv[2]))
