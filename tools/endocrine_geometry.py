"""Bake endocrine teaching geometry from authored tissue and retained structural data.
Run from project root with the PDB directory as argument. No network or atlas IDs.
All scenes use right handed PDB coordinates until reflection for Unity. Anatomical
reconstructions are teaching models. Distances reset at each magnification.
"""
import json
import struct
import sys
from pathlib import Path
import numpy as np
from lesson_structures import small

src = Path(sys.argv[1])
groups = {}
def add(group, xyz, faces, rgb):
    xyz=np.asarray(xyz).reshape(-1,3)
    faces=np.asarray(faces).reshape(-1,3)
    assert np.isfinite(xyz).all() and 0<=faces.min() and faces.max()<len(xyz)
    groups.setdefault(group,[]).append((xyz,faces,bytes.fromhex(rgb)+b'\xff'))

def grid(group, p, color, closed=True):
    n,m,_=p.shape
    a=np.arange((n-1)*m).reshape(-1,m)
    b=np.roll(a,-1,axis=1)
    if not closed: a,b=a[:,:-1],b[:,:-1]
    add(group,p,np.stack([a,b,a+m,a+m,b,b+m],axis=-1),color)

def unit(p):
    return p/np.maximum(np.linalg.norm(p,axis=-1,keepdims=True),1e-10)

def tube(group, path, r, color, n=7):
    path=np.array(path,float)
    tang=unit(np.gradient(path,axis=0))
    u=np.eye(3)[np.argmin(abs(tang[0]))]
    axes=[]
    for d in tang:
        u=unit(u-u.dot(d)*d)
        axes.append(u)
    t=np.arange(n)*np.pi*2/n
    ring=np.cos(t)[:,None]*np.array(axes)[:,None]+np.sin(t)[:,None]*np.cross(tang,axes)[:,None]
    grid(group,path[:,None]+ring*np.array(r).reshape(-1,1,1),color)

def bead(group,p,r,c):
    a=np.linspace(.001,3.1415,6)
    b=np.arange(8)*np.pi/4
    x=np.outer(np.sin(a),np.cos(b))
    grid(group,p+r*np.stack((x,np.outer(np.sin(a),np.sin(b)),np.cos(a)[:,None]+0*x),-1),c)

def tissue(key,group,center,scale,palette,suffix=""):
    raw=Path(f'data/journey/{key}/{key}{suffix}.glb').read_bytes()
    size=struct.unpack_from('<I',raw,12)[0]
    doc=json.loads(raw[20:20+size])
    def read(i):
        a=doc['accessors'][i]
        v=doc['bufferViews'][a['bufferView']]
        n=a['count']*(3 if a['type']=='VEC3' else 1)
        return np.frombuffer(raw,{5123:'<u2',5125:'<u4',5126:'<f4'}[a['componentType']],n,
            size+28+v.get('byteOffset',0)+a.get('byteOffset',0)).reshape(-1,3)
    for node in doc['nodes']:
        k=node['name']
        if k not in palette:continue
        p=doc['meshes'][node['mesh']]['primitives'][0]
        xyz=(read(p['attributes']['POSITION'])*1e6-center)*scale
        add(group,xyz,read(p['indices']),palette[k])

tissue('pancreas-lobule','lobule',[270,240,290],.0026,dict(acini_3d='ab584f',
    ducts_3d='ebc192',islet_3d='e69a72',islet_capillaries_3d='b7223a'))
tissue('beta-cell','wall',[0,1.9,0],.044,dict(plasma_membrane='cb795d'))
tissue('beta-cell','beta',[0,1.9,0],.044,dict(
    granules='db804a',docked_granules='ffbe69',nucleus_envelope='806a96',
    golgi='f4b241',mitochondria='a63333',rer='5ca7a9',immature_granules='f49a53',
    capillary_endothelium='b84540',red_cell='a41121'))
tissue('kidney-cortex','cortex',[160,119,190],.0018,dict(
    afferent_arteriole='c33b3d',efferent_arteriole='aa2b3c',glomerulus_capillaries='bd3541',
    glomerulus_podocytes='df8e82',peritubular_capillaries_3d='883349',proximal_tubule_S1_S2='ca7155'))
# Collecting duct cross-section. Tapered, slightly irregular cells share radial
# boundaries. The selected cell has its apical surface facing the lumen (+Y).
a,b=np.meshgrid(np.linspace(0,1,9),np.linspace(-.48,.48,15))
for i in range(-6,6):
    theta=(i+a-.5)*np.pi/6+.014*np.sin(21*b+i*2*np.pi)
    for j,r in enumerate([.225,.388]):
        rad=r+.004*np.cos(19*b+2*np.pi*a)+.006*np.cos(12*theta)
        grid('duct',np.stack([rad*np.sin(theta),-rad*np.cos(theta),b],-1),
             ('e39464' if i==0 else ('b75b46','d58768')[i%2]),False)
    r=.226+a*.16
    for z in [-.48,.48]:
        theta=(i+(b/.96))*np.pi/6+.014*np.sin(21*z)
        grid('duct',np.stack([r*np.sin(theta),-r*np.cos(theta),0*r+z],-1),
             'e8a77a' if i==0 else ('c4765f','9a554c')[i%2],False)
# Surface of one principal cell cut radially from the wall. Both arcs
# and lateral boundaries share the same coordinates. Place the nucleus
# deep behind the exposed trafficking face, with sparse apical projections.
def epithelial(p,q,z):
    angle=.278*p+.011*np.sin(23*z+6*q)+.006*np.sin(21*q+13*p)
    r=1.38-.292*q+.009*np.sin(31*p+7*z)+.011*np.sin(25*z+3*q)
    return np.stack((r*np.sin(angle),1.38-r*np.cos(angle),z+0*p+0*q),-1)
# Close the rear wall and add perinuclear cisternae and transport vesicles.
# Leave the near section open for inspection from the duct lumen to blood.
p,q=np.meshgrid(np.linspace(-1,1,39),np.linspace(-1,1,35))
grid('cell',epithelial(p,q,.31),'974e47',False)
for j in range(5):
    u,v=np.meshgrid(np.linspace(0,1,26),np.linspace(0,1,6))
    a=.38+j*.079+u*2.31
    r=.18+.015*j+.009*np.sin(8*a+3*v)
    z=.008+v*.146
    x=r*np.cos(a);y=-.035-r*.89*np.sin(a)
    grid('cell',np.stack([x,y,z],-1),'63958d' if j%2 else '4e7777',False)
    for k in range(1,25,4):
        bead('cell',[x[0,k],y[0,k],-.006],.008,'855475')
for i in range(8):
    a,b=np.meshgrid(np.linspace(0,2*np.pi,12,endpoint=False),np.linspace(.02,3.12,9))
    r=.021+.006*np.sin(3*a+2*b)
    grid('cell',np.stack([-.17+.05*i+r*np.cos(a)*np.sin(b),
         .175+.04*np.sin(2*i)+r*np.sin(a)*np.sin(b),.10+r*np.cos(b)],-1),'da9060')
for side in [-1,1]:
    p,z=np.meshgrid(np.linspace(-1,1,55),np.linspace(-.20,.31,22))
    grid('cell',epithelial(p,side,z),'d89168' if side>0 else 'be7264',False)
    q,z=np.meshgrid(np.linspace(-1,1,43),np.linspace(-.20,.31,22))
    grid('cell',epithelial(side,q,z),'af6658',False)
    # Basolateral infoldings flank the exposed transport channels.
    for j in range(7):
        u=np.linspace(0,1,18)
        tube('cell',epithelial(side*(.72+.038*j+.012*np.sin(u*9+j)),
             -.99+(.32+.18*np.sin(j))*u,-.19+.051*j),.008,'b46748')
for j in range(15):
    u=np.linspace(0,1,7)
    tube('cell',epithelial(-.92+.126*j+.016*u,1+.091*u,.008+.082*np.sin(2*j)),.006,'eda578')
u=np.linspace(0,1,29)
tube('cell',epithelial(-.48+.165*u*u,1+.47*u,-.08+.035*u),.009-.004*u,'e3b976')
# Rounded, folded envelope derived from the authored nucleus surface, recessed
# into the section instead of attaching a visible object above the cell.
tissue('beta-cell','cell',[.32,-1.34,-2.16],.045,dict(nucleus_envelope='806282'))
for i in [-1,1]:
    for j in range(3):
        t=np.linspace(0,1,23)
        path=np.stack((i*(.25+.031*j+.022*np.sin(6*t+j)),
                       -.20+(.32-.04*j)*t,.033*j+.02*np.sin(7*t)),axis=-1)
        tube('cell',path,.024*np.sin(.03+3.08*t)**.38,'a84c38',9)
        for k in range(4,20,3):
            tube('cell',[path[k]+[-.014,0,-.013],path[k]+[0,.01,-.024],path[k]+[.014,.004,-.013]],
                 .003,'df9462',5)
# Continuous neurite branching out of the neurosecretory soma.
t=np.linspace(-.48,.46,56)
tube('axon',np.stack([t,.03*np.sin(t*9),.05*np.cos(t*7)],-1),
    .049+.10*np.exp(-((t-.35)/.09)**2)+.18*np.exp(-((t+.33)/.106)**2),'d99568',22)
for i in range(5):
    u=np.linspace(0,1,26)
    tube('axon',np.stack([-.31+u*(i-2)*.13+.02*np.sin(12*u),(-1)**i*(.09+.4*u),.05+.075*i*u],-1),.044-.035*u,'c57653')
# Axonal transport tracks inside the exposed nerve fibre.
for z in [-.016,.005]:
    t=np.linspace(-.32,.36,42)
    tube('axon',np.stack([t,.03*np.sin(t*9)+z,.05*np.cos(t*7)-.019],-1),.0035,'8a6253')
# Stacked cisternae, membrane-bound ribosomes, trans Golgi face.
for j in range(6):
    a,b=np.meshgrid(np.linspace(-1,1,40),np.linspace(-1,1,13))
    x=-.23+.238*a
    z=.075+.15*b+.023*np.cos(4*a)
    y=.061*j-.17+.04*np.sin(4*a+j*.25)+.028*np.cos(5*b)
    grid('er',np.stack((x,y,z),-1),'41888f' if j%2 else '68aeb3',False)
    tube('er',np.stack((x[0],y[0],z[0]),-1),.009,'6ec1bb')
    for k in range(2,38,4):
        bead('er',[x[0,k],y[0,k]+.019,z[0,k]],.016,'774e7c')
    x=.245+.17*a; y=.05*j-.16+.118*a*a+.014*np.sin(4*b+j)
    grid('er',np.stack((x,y,z),-1),'e49e48',False)
    tube('er',np.stack((x[0],y[0],z[0]),-1),.014,'ffbd61')
# A granule membrane in section. A split lip exposes its cargo.
a,b=np.meshgrid(np.linspace(0,2*np.pi,42,endpoint=False),np.linspace(.025,1.98,23))
grid('granule',.38*np.stack([np.sin(b)*np.cos(a),np.sin(b)*np.sin(a),np.cos(b)],-1),'b86449')
# Membrane around the transporter site, leaving its central pore unobstructed.
for j in [-1,1]:
    x,z=np.meshgrid(np.linspace(.155,.56,22),np.linspace(-.12,.28,18))
    y=.012*np.sin(25*x+9*z)
    for k in [-1,1]:
        grid('lipid',np.stack([x*j,y+k*.067,z],-1),'c08056' if k<0 else 'ecad71',False)
        for i in range(0,22,2):
            bead('lipid',[j*x[0,i],y[0,i]+k*.066,-.12],.019,'f2b77f')
            tube('lipid',[[j*x[0,i],y[0,i]+k*.06,-.12],[j*x[0,i]-.009,y[0,i],-.11]],.009,'b25d43')
# Backbones from one deposited conformer per entry. Never bridge a missing loop.
def atoms(code):
    return {(l[21],int(l[22:26]),l[12:16].strip()):np.array([float(l[i:i+8]) for i in (30,38,46)])
         for l in (src/(code+'.pdb')).read_text().split('ENDMDL')[0].splitlines()
         if l.startswith('ATOM  ') and l[16] in ' A'}
def backbone(group,xyz,r,c):
    for path in np.split(xyz,np.where(np.linalg.norm(np.diff(xyz,axis=0),axis=1)>4.4)[0]+1):
        if len(path)>1:tube(group,path,r,c)
def chain(raw,ch):
    return np.array([v for (k,i,a),v in raw.items() if k==ch and a=='CA'])
p=atoms('2KQP')
x=chain(p,'A')
assert len(x)==86
center=(x.max(0)+x.min(0))/2
x-=center
backbone('insulin',x[:30],1.02,'42c7b1')
backbone('insulin',x[65:],1.02,'ff9464')
backbone('cleave',x[29:33],.8,'ca6676')
backbone('cleave',x[62:66],.8,'ca6676')
backbone('connecting',x[32:63],.95,'e8c154')
for i,j in [(7,72),(19,85),(71,76)]:
    path=np.array([p['A',n,a] for n,a in [(i,'CA'),(i,'CB'),(i,'SG'),(j,'SG'),(j,'CB'),(j,'CA')]])-center
    tube('insulin',path,.72,'ffe056')
for code,group,chains in [('7KH0','v2','R'),('4NEF','aqp','ABCD'),('3GD8','exit','A'),('7WSM','glut','A')]:
    raw=atoms(code)
    coords=np.concatenate([chain(raw,c) for c in chains])
    center=coords.mean(0)
    axes=[]
    for l in (src/(code+'.pdb')).read_text().splitlines():
        if not l.startswith('HELIX') or l[19]!=chains[0]:continue
        i,j=int(l[21:25]),int(l[33:37])
        if j-i>=14 and (l[19],i,'CA') in raw and (l[19],j,'CA') in raw:
            axes.append(raw[l[19],j,'CA']-raw[l[19],i,'CA'])
    up=np.linalg.svd(axes,full_matrices=False)[2][0]
    pole=chain(raw,'L').mean(0) if group=='v2' else coords[0]
    if (pole-center)@up>0:up=-up
    right=unit(np.cross(up,[0,0,1]))
    rotation=np.stack([right,up,np.cross(right,up)]).T
    if group=='aqp':center=chain(raw,'A').mean(0)
    for i,c in enumerate(chains):
        backbone(group,(chain(raw,c)-center)@rotation,1.26,['52b8b7','528faf','6395c4','7791bd'][i])
    if code=='3GD8':
        # Complete the deposited AQP4 tetramer, centred on the first monomer pore.
        rows=[list(map(float,l.split()[4:])) for l in (src/'3GD8.pdb').read_text().splitlines()
              if l.startswith('REMARK 350   BIOMT')]
        for tr in np.array(rows).reshape(4,3,4)[1:]:
            backbone('exit',(coords@tr[:,:3].T+tr[:,3]-center)@rotation,1.26,'749bb3')
    if code=='7KH0':
        # Include the cyclic ligand's complete heavy-atom graph.
        # The terminal amide N is deposited as HETATM, separate from GLY 9.
        end=next(l for l in (src/'7KH0.pdb').read_text().splitlines()
                 if l.startswith('HETATM') and l[17:22]=='NH2 L' and l[12:16].strip()=='N')
        ligand=np.array([v for (c,i,k),v in raw.items() if c=='L']+
                        [[float(end[k:k+8]) for k in (30,38,46)]])
        assert len(ligand)==75
        ligand=(ligand-center)@rotation
        for i,v in enumerate(ligand):
            bead('avp',v,.68,'ffad4b')
            for w in ligand[:i]:
                if np.linalg.norm(v-w)<1.9:tube('avp',[v,w],.35,'ffc677')
        tube('avp',([raw['L',i,'SG'] for i in (1,6)]-center)@rotation,.43,'fff271')
# Bovine regulatory fragment 1RGS is a structural illustration of cAMP binding.
pka=chain(atoms('1RGS'),'A')
origin=pka.mean(0)
backbone('pka',pka-origin,1.28,'af82bb')
for number in [401,601]:
    camp=np.array([[float(l[i:i+8]) for i in (30,38,46)] for l in
        (src/'1RGS.pdb').read_text().splitlines() if l.startswith('HETATM') and
        l[17:20]=='CMP' and int(l[22:26])==number])-origin
    assert len(camp)==22
    for i,pt in enumerate(camp):
        bead('camp',pt,.77,'ffbc44')
        for q in camp[:i]:
            if np.linalg.norm(pt-q)<1.85:tube('camp',[pt,q],.36,'fff077')
xyz,kind,edges=small(Path('data/raw/ccd-gly/BGC.sdf'))
for v,k in zip(xyz,kind):bead('glucose',v,.32 if k==1 else .51,['647585','fff3d4','dd3b2e'][k])
for a,b in edges:tube('glucose',[xyz[a],xyz[b]],.18,'e0b583')
for v in [[-.756,.586,0],[.756,.586,0]]:
    bead('water',v,.42,'edffff')
    tube('water',[[0,0,0],v],.16,'86b0d1')
bead('water',[0,0,0],.60,'d53328')
import endocrine_surfaces, endocrine_tissue
path=endocrine_surfaces.emit(add,src,atoms,unit,bead,tube)
endocrine_surfaces.extra(add,src,unit)
endocrine_tissue.emit(add,grid,tube,bead,tissue,src)
with open('unity/Assets/Anatomy/Resources/EndocrineDetail.bytes' ,'wb') as out:
    out.write(struct.pack('<i',len(groups)))
    for key,parts in groups.items():
        vertices=[];indices=[];count=0
        for pts,faces,color in parts:
            vertices.append(pts)
            indices.append(faces+count)
            count+=len(pts)
        pts=np.concatenate(vertices)
        # Flip Z of PDB structures only. Tissue reconstruction already faces -Z.
        if key=='hepatocyte':pts[:,[0,2]]*=-1
        if key in ['insulin','connecting','cleave','aqp','avp','glut','v2','glucose','water','exit','pka','camp']:pts[:,2]*=-1
        tri=np.concatenate(indices)
        assert count<65535
        print(key,count,len(tri))
        out.write(struct.pack('<B',len(key))+key.encode()+struct.pack('<ii',count,tri.size))
        out.write(pts.astype('<f4').tobytes())
        for p,_,color in parts:out.write(color*len(p))
        out.write(tri.astype('<u2').tobytes())

    out.write(struct.pack('<i',len(path)))
    out.write(path.astype('<f4').tobytes())
