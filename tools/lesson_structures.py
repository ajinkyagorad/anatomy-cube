"""Bake the compact in-body lesson models from wwPDB coordinates into Unity Resources.
Inputs in argv[1]: RCSB PDB downloads 3I40, 4NEF, 7WSM, 5I6X, 1P2B (.pdb),
and chemical component ideal SDF downloads SRO and HSM (save as ID.sdf).
The BGC reference is the project's existing beta-D-glucopyranose conformer.
"""
import sys
import struct
from pathlib import Path
import numpy as np

def small(path):
    lines=path.read_text().splitlines()
    n,m=map(int,lines[3].split()[:2])
    atoms=[s.split() for s in lines[4:4+n]]
    xyz=np.array([p[:3] for p in atoms],float)
    types=['CHON'.index(p[3]) for p in atoms]
    edges=[tuple(int(i)-1 for i in s.split()[:2]) for s in lines[4+n:4+n+m]]
    return xyz-xyz.mean(axis=0),types,edges

def trace(path):
    lines=path.read_text().splitlines()
    points={}
    edges=[]
    for s in lines:
        if s[:6]!='ATOM  ' or s[12:16].strip()!='CA' or s[16] not in ' A':continue
        if s[21]!='A' and not (path.stem=='3I40' and s[21]=='B'):continue
        points[(s[21],int(s[22:26]))]=np.array([float(s[i:i+8]) for i in (30,38,46)])
    xyz=np.stack(list(points.values()))
    types=[int(k[0]=='B') for k in points]
    for i,dist in enumerate(np.linalg.norm(np.diff(xyz,axis=0),axis=1)):
        if dist<4.4 and types[i]==types[i+1]:edges.append((i,i+1))
    xyz-=xyz.mean(axis=0)
    if path.stem!='3I40':
        axes=[]
        for s in lines:
            if not s.startswith('HELIX') or s[19]!='A':continue
            i,j=int(s[21:25]),int(s[33:37])
            if j-i<15 or ('A',i) not in points or ('A',j) not in points:continue
            axes.append(points['A',j]-points['A',i])
        # Approximate bilayer normal from the ensemble of long helix axes.
        up=np.linalg.svd(np.stack(axes),full_matrices=False)[2][0]
        if xyz[0]@up>0:up=-up
        right=np.cross(up,[0,0,1]);right/=np.linalg.norm(right)
        xyz=xyz@np.stack([right,up,np.cross(right,up)]).T
    return xyz,types,edges

def glucan(path):
    # Five resolved residues, including the deposited O4-C1 linkages.
    atoms=[s for s in path.read_text().splitlines() if s.startswith('HETATM') and s[17:22]=='GLC B']
    xyz=np.array([[float(s[i:i+8]) for i in (30,38,46)] for s in atoms])
    xyz-=xyz.mean(axis=0)
    _,_,axes=np.linalg.svd(xyz,full_matrices=False)
    if np.linalg.det(axes)<0: axes[-1]*=-1
    xyz=xyz@axes.T
    edges=[(i,j) for i in range(len(xyz)) for j in range(i) if np.linalg.norm(xyz[i]-xyz[j])<1.78]
    assert len(atoms)==56 and len(edges)==60
    return xyz,['CHON'.index(s[76:78].strip()) for s in atoms],edges

def bake(source,dest):
    models=[small(Path('data/raw/ccd-gly/BGC.sdf'))]+[small(source/(p+'.sdf')) for p in ['SRO','HSM']]
    models+=[trace(source/(p+'.pdb')) for p in ['3I40','4NEF','7WSM','5I6X']]
    models.append(glucan(source/'1P2B.pdb'))
    with dest.open('wb') as out:
        for xyz,types,edges in models:
            print(len(xyz),len(edges),np.ptp(xyz,axis=0).round(1))
            out.write(struct.pack('<ii',len(xyz),len(edges)))
            for p,k in zip(xyz,types):out.write(struct.pack('<fffB',*p,k))
            for i,j in edges:out.write(struct.pack('<HH',i,j))

if __name__=='__main__':
    bake(Path(sys.argv[1]),Path('unity/Assets/Anatomy/Resources/LessonStructures.bytes'))
