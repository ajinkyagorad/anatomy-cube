"""Generate solid molecular envelopes from retained coordinate data.
Gaussian densities approximate the exterior at viewer scale. They are neither
electron-density reconstructions nor quantitative solvent-accessibility models.
"""
import gzip
from pathlib import Path
import numpy as np
from scipy import ndimage
from skimage.measure import marching_cubes
from fast_simplification import simplify


def emit(add, src, atoms, unit, bead, tube):
    def shell(key, points, color, budget=6000, width=.018, pitch=.008):
        lo = points.min(0)-4*width
        vox = np.rint((points-lo)/pitch).astype(int)
        field = np.zeros(vox.max(0)+int(4*width/pitch)+1,'f')
        np.add.at(field,tuple(vox.T),1)
        field=ndimage.gaussian_filter(field,width*.65/pitch)
        # Density at one projected atom radius away from a single centre.
        level=.016/(width*.65/pitch)**3
        v, f, _, _=marching_cubes(field,level,allow_degenerate=False)
        if len(f)>budget:
            v,f=simplify(v.astype('d'),f.astype('i'),target_count=budget)
        add(key,v*pitch+lo,f,color)

    def basis(up):
        up=unit(up)
        right=unit(np.cross(up,[0,0,1] if abs(up[2])<.9 else [1,0,0]))
        return np.stack([right,up,-np.cross(right,up)]).T

    def orientation(p,raw,ch,cytoplasm):
        axes=[]
        for l in (src/(p+'.pdb')).read_text().splitlines():
            if not l.startswith('HELIX') or l[19]!=ch:continue
            i,j=int(l[21:25]),int(l[33:37])
            if j-i>=(14 if p=='7KH0' else 15) and (ch,i,'CA') in raw and (ch,j,'CA') in raw:
                axes.append(raw[ch,j,'CA']-raw[ch,i,'CA'])
        up=np.linalg.svd(axes,full_matrices=False)[2][0]
        if cytoplasm@up<0:up=-up
        return np.stack([unit(np.cross(up,[0,0,1])),up,-np.cross(unit(np.cross(up,[0,0,1])),up)]).T if p=='7KH0' else basis(up)

    def xyz(raw,chains):
        return np.array([v for (k,i,a),v in raw.items() if k in chains and not a.startswith('H')])
    # Keep together the pieces from a single coordinate frame. Translate only
    # actors that have to move. A magenta regulatory fragment is not a full kinase.
    for p,key,chains,col in [
            ('1V4S','gck','A','52aa9b'),('1I09','gsk','A','58a8bf'),
            ('1IR3','irK','A','9477bf'),('1O6K','akt','A','b979a6'),
            ('7MLK','pi3k','A','52b3a5'),('1MKJ','motor','A','f5ae47'),
            ('1SFC','snare','ABCD','67c3c6'),('3I40','ins','AB','f9af4c')]:
        raw=atoms(p); pts=xyz(raw,chains)
        pts=(pts-(pts.max(0)+pts.min(0))/2)*[1,1,-1]
        shell(key,pts*(.68/np.ptp(pts,axis=0).max()),col,6800 if key!='ins' else 2800,.023)
    # Bound extracellular insulin receptor domain and the four resolved ligands.
    raw=atoms('6PXV')
    pts=xyz(raw,'AC')
    axis=unit(pts.mean(0)-np.mean([raw[k] for k in raw if k[0] in 'AC' and k[1]>875],axis=0))
    rot=basis(axis)
    q=pts@rot
    offset=(q.max(0)+q.min(0))*.5
    scale=.68/np.ptp(q,axis=0).max()
    for c,tint in [('A','359eaf'),('C','487ec3'),('DEFG','ffc45e')]:
        shell('bound' if c=='DEFG' else 'ir',(xyz(raw,c)@rot-offset)*scale,tint,8000,.010,.005)
    # Transport proteins aligned by the bundle of membrane helices.
    for p,key,chains,side in [('7SL8','sglt','A',1),('4PYP','glut1','A',-1),
                            ('7WSM','glut4','A',-1),('6BAA','katp','ABCDEFGH',-1),
                            ('8WE6','cav','A',-1),('3WGU','pump','ABG',-1)]:
        raw=atoms(p);pts=xyz(raw,chains)
        ref=xyz(raw,chains[0])
        rot=orientation(p,raw,chains[0],side*(ref[:12].mean(0)-ref.mean(0)))
        q=pts@rot
        offset=(q.max(0)+q.min(0))*.5
        scale=.65/np.ptp(q,axis=0).max()
        shell(key,(q-offset)*scale,'599bc7' if key in ['pump','katp'] else '48b3a9',9000,.015,.006)
    raw=atoms('7KH0')
    center=np.array([v for (k,i,a),v in raw.items() if k=='R' and a=='CA']).mean(0)
    rot=orientation('7KH0',raw,'R',center-xyz(raw,'L').mean(0))
    for k,ch,tint in [('v2s','R','43b5ba'),('gs','A','9883d4'),('gb','BG','5e8bb0')]:
        shell(k,(xyz(raw,ch)-center)@rot*.0054,tint,7700,.012,.005)
    raw=atoms('6R3Q')
    center=xyz(raw,'A').mean(0)
    rot=orientation('6R3Q',raw,'A',xyz(raw,'B').mean(0)-center)
    for k,ch,tint in [('ac','A','549cb5'),('ga','B','9883d4')]:
        shell(k,(xyz(raw,ch)-center)@rot*.004,tint,8400,.014,.006)
    raw=atoms('1RGS')
    ca=np.array([v for (c,i,a),v in raw.items() if a=='CA' and c=='A'])
    shell('pkas',(xyz(raw,'A')-ca.mean(0))*[.009,.009,-.009],'ae79b5',8000,.021)
    # Orient the four independent AQP2 pores as deposited. The constriction
    # residue and both NPA residues share the same transform as the envelope.
    raw=atoms('4NEF')
    ca=np.array([v for (c,i,a),v in raw.items() if a=='CA' and c=='A'])
    center=(raw['A',68,'ND2']+raw['A',184,'ND2'])/2
    rot=orientation('4NEF',raw,'A',center-ca[0])
    def aq(v):return (v-center)@rot*.0073
    for ch,tint in zip('ABCD',['40bba9','4285b2','5998bd','657bbb']):
        shell('poreA' if ch=='A' else 'poreBCD',aq(xyz(raw,ch)),tint,6700,.016,.006)
    for n in [68,184,187]:
        group='arginine' if n==187 else 'asn'
        pts=[(a,aq(v))for (ch,i,a),v in raw.items() if ch=='A' and i==n]
        for j,(a,x) in enumerate(pts):
            bead(group,x,.0048,dict(C='ffb543',O='e74b34',N='697def')[a[0]])
            for _,y in pts[:j]:
                if np.linalg.norm(x-y)<.013:tube(group,[x,y],.002,'e2cc95',5)
    # Pore axis sampled from the accessible core of chain A using the deposited
    # heavy atoms. A constrained search avoids jumps into adjacent cavities.
    from scipy.spatial import cKDTree
    tree=cKDTree(aq(xyz(raw,'A')))
    plane=np.mgrid[-.044:.044:.002,-.044:.044:.002].reshape(2,-1).T
    path=[];prev=np.zeros(2)
    for y in np.arange(.192,-.194,-.004):
        samples=np.column_stack((plane[:,0],np.full(len(plane),y),plane[:,1]))
        free=tree.query(samples)[0]
        score=np.minimum(free,.023)-.36*np.linalg.norm(plane,axis=1)-.39*np.linalg.norm(plane-prev,axis=1)
        score[np.linalg.norm(plane-prev,axis=1)>.006]=-1
        best=score.argmax();prev=plane[best];path.append(samples[best])
    return np.array(path)


def extra(add,src,unit):
    import json
    from scipy import ndimage
    from skimage.measure import marching_cubes
    def shape(key,v,color,budget=9000,w=.013,pitch=.006):
        lo=v.min(0)-4*w
        xyz=np.rint((v-lo)/pitch).astype(int)
        f=np.zeros(xyz.max(0)+int(4*w/pitch)+1,'f')
        np.add.at(f,tuple(xyz.T),1)
        f=ndimage.gaussian_filter(f,w*.66/pitch)
        p,i,_,_=marching_cubes(f,.016/(w*.66/pitch)**3,allow_degenerate=False)
        if len(i)>budget:p,i=simplify(p.astype('d'),i.astype('i'),target_count=budget)
        add(key,p*pitch+lo,i,color)
    # Original AlphaFold DB v6 entries only. These are predicted structures.
    for uid,key,tint in [('P11168','glut2','52b398'),('P01185','precursor','de9354'),('P54840','gys','559acf')]:
        path=Path('data/raw/mech-af')/(uid+'.cif.gz')
        meta=json.loads(Path(str(path)+'.json').read_text())
        assert meta['latestVersion']==6 and meta['modelEntityId']=='AF-'+uid+'-F1'
        rows=[l.split() for l in gzip.open(path,'rt') if l.startswith('ATOM ')]
        if uid=='P01185':rows=[l for l in rows if int(l[8])>19]
        if uid=='P11168':rows=[l for l in rows if float(l[14])>=60]
        v=np.array([l[10:13] for l in rows],float)
        if uid=='P11168':
            ca=np.array([l[10:13] for l in rows if l[3]=='CA'],float)
            d=ca[17:]-ca[:-17]
            axis=np.linalg.svd(d[(np.linalg.norm(d,axis=1)>21)&(np.linalg.norm(d,axis=1)<29)],full_matrices=False)[2][0]
            if (ca[0]-ca.mean(0))@axis>0:axis=-axis
            x=unit(np.cross(axis,[0,0,1]));v=v@np.stack([x,axis,np.cross(x,axis)]).T
        v=(v-(v.max(0)+v.min(0))*.5)*[1,1,-1]
        v*=.66/np.ptp(v,axis=0).max()
        if uid=='P01185':
            ids=np.array([int(l[8]) for l in rows])
            for sel,c in [(ids<=31,'ffbb50'),((ids>=32)&(ids<=124),'68b3b0'),(ids>124,'ae79bd')]:
                shape(key,v[sel],c,3500,.021)
        else:shape(key,v,tint)
    records=[l.split() for l in gzip.open(src/'3J7R.cif.gz','rt') if l.startswith('ATOM ')]
    pts=np.array([l[10:13] for l in records],float)
    channel=np.array([l[7] in ['47','48','49'] for l in records])
    origin=pts[channel].mean(0)
    y=unit(pts.mean(0)-origin)
    x=unit(np.cross(y,[0,0,1]))
    pts=(pts-origin)@np.stack([x,y,-np.cross(x,y)]).T*.00235
    for sel,c in [(channel,'55a6a2'),(~channel,'9878a8')]:
        shape('translation',pts[sel],c,5500 if sel is channel else 16500,.009,.0045)
