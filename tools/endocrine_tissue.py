"""Original 3D teaching reconstructions, cut along the optical axis. Metres in
the atlas, normalized fields here. No imported artwork or third-party textures."""
import numpy as np


def emit(add,grid,tube,bead,tissue,src):
    # The hepatocyte source has a flat cut face toward +Z. Rotate about Y,
    # omit the section plate and leave all of the organelles at authored depth.
    tissue('hepatocyte','hepatocyte',[0,0,0],.035,dict(
        plasma_membrane_cut='be7553',sinusoidal_microvilli_cut='edab64',
        mitochondria_cut='b94f39',nucleus_cut='826595',glycogen_cut='ebad54',
        rough_er_cut='508c91',smooth_er_cut='82afa9',golgi_cut='cf8246',
        peroxisomes_cut='906969'),'-cutaway')
    tissue('muscle-fibre-block','fiber',[0,0,0],.079,dict(
        a_band='9f4345',h_zone='bd6060',i_band='d68976',longitudinal_sr='ab7563',
        terminal_cisternae='bb8357',z_disc='723948',mitochondria='a63939',t_tubules='d6a073'))
    # A shallow arch spanning a complete apical ring with a gap for the
    # transmembrane domain. Two leaflets with paired acyl chains and headgroups.
    rng=np.random.default_rng(815)
    for side in (-1,1):
        for i in range(-10,11):
            for j in range(-3,6):
                x=.048*i+rng.uniform(-.004,.004)
                z=.048*j+rng.uniform(-.005,.005)
                if x*x+z*z<.158**2:continue
                h=.009*np.cos(x*13+z*2)
                y=side*(.097+rng.uniform(-.006,.006))+h
                a=np.linspace(0,2*np.pi,6,endpoint=False)
                w=np.array([.011,.023,.020,.009])[:,None]
                shape=np.stack((x+w*np.cos(a),y+side*np.array([-.021,-.006,.012,.02])[:,None]+0*w*a,z+w*np.sin(a)),-1)
                grid('bilayer',shape,'c99259' if j%2 else 'daab71')
                for t in [-.010,.010]:
                    tube('bilayer',[[x+t,y-side*.017,z],[x+t+.004,h+side*.038,z+.005],
                         [x+t-.002,h+side*.006,z-.003]],.008,'b47743',4)
    # A two-sided biconcave corpuscle. No spheres for circulating cells.
    a,b=np.meshgrid(np.linspace(0,2*np.pi,32,endpoint=False),np.linspace(.001,np.pi-.001,19))
    r=np.sin(b); h=.5*np.cos(b)*(.207+2.003*r*r-1.123*r**4)
    grid('rbc',np.stack([r*np.cos(a)*.5,h*.5,r*np.sin(a)*.5],-1),'ad2331')
    # Short vascular section. Open the viewer-facing side. The fenestrations
    # remain actual holes in the endothelial sheet on rotation.
    for i in range(12):
        for j in range(9):
            u,v=np.meshgrid(np.linspace(0,2*np.pi,13,endpoint=False),np.array([.22,.30,.5]))
            r=np.where(v==.5,.5/np.maximum(abs(np.cos(u)),abs(np.sin(u))),v)
            x=-.48+.08*(i+.5+r*np.cos(u))
            a=.68+(j+.5+r*np.sin(u))*(2*np.pi-1.36)/9
            rad=.128+.004*np.cos(18*x+2*a)+np.where(v==.22,.007,0)
            grid('capillary',np.stack([x,rad*np.sin(a),-rad*np.cos(a)],-1),
                 'b65952' if (i+j)%3 else 'cc7063')
    # Liver acinus field. Irregular cords border the sinusoidal paths between
    # portal branches on the rim and the central draining vein.
    t=np.linspace(0,1,18)
    tube('hepatic',np.stack([0*t,0*t,.64*t-.32],-1),.061,'743746',23)
    for i in range(8):
        a=i*np.pi/4
        r=.42-.37*t
        tube('hepatic',np.stack([r*np.cos(a),r*np.sin(a),.024*np.sin(8*t+i)],-1),
             .017+.008*np.sin(5*t+i)**2,'b92939',10)
        tube('hepatic',np.stack([.42*np.cos(a)+0*t,.42*np.sin(a)+0*t,.54*t-.27],-1),.031,'5c6184',12)
        for j in range(5):
            n=int((j+1)*.92)+1
            for k in range(n):
                theta,phi=np.meshgrid(np.arange(9)*np.pi/4.5,np.linspace(.001,np.pi-.001,7))
                b=a+(.11+.78*(k+.5)/n)*np.pi/4
                rad=.127+.072*j
                x=.034*np.sin(phi)*np.cos(theta);y=.033*np.sin(phi)*np.sin(theta)
                # Clip the flanks into planar cell-cell contacts.
                v=np.clip(np.stack((x,y,.046*np.cos(phi)),-1),-.027,.027)
                v+=rng.uniform(-.004,.004,size=v.shape)
                addpos=np.array([rad*np.cos(b),rad*np.sin(b),.036*np.sin(b*7)])
                grid('hepatic',v+addpos,('b56d4c','ce845c','d79971')[k%3])
    # Villus core, capillary hairpin and the polarized epithelial layer.
    a=np.linspace(0,np.pi,52)
    tube('villus',np.stack([.092*np.cos(a),-.43+.77*np.sin(a),.02*np.cos(5*a)],-1),.024,'a7393a',11)
    for i in range(19):
        for j in range(8):
            b=.8+(2*np.pi-1.6)*i/18
            h=-.389+j*.092
            r=.123+.012*np.sin(4*b+j*.3)
            tube('villus',[[r*np.sin(b),h,-r*np.cos(b)],[(r+.116)*np.sin(b),h+.023,-(r+.116)*np.cos(b)]],
                 [.031,.048],('d59879','cf805e','cb9272')[i%3],7)
    a,b=np.meshgrid(np.arange(26)*np.pi/13,np.linspace(0,1,27))
    r=.12-.019*np.cos(5*a)+.013*np.sin(10*b+3*a)
    for j in [-1,0,1]:
        grid('enterocyte',np.stack([j*.296+r*np.sin(a),-.31+.57*b,r*np.cos(a)+.11],-1),
             'd1966a' if not j else 'b77459')
        for k in range(32):
            x=.296*j+.026*(k%6-2.5)
            z=.03+.028*(k//6)
            tube('enterocyte',[[x,.25,z],[x-.003,.315,z],[x+.006,.381+.008*np.sin(k),z]],
                 [.011,.012,.005],'efbb71',7)
    # Nuclear envelope opening, double helix and message exiting the pore.
    for r in [.285,.302]:
        a,b=np.meshgrid(np.arange(45)*2*np.pi/45,np.linspace(.16,2.4,26))
        grid('nucleus',np.stack([r*np.cos(b)-.14,r*np.sin(b)*np.sin(a),r*np.sin(b)*np.cos(a)],-1),'805b89')
    for j in range(8):
        a=np.pi*j/4
        tube('nucleus',[[x,.048*np.sin(a),.048*np.cos(a)] for x in [.12,.147,.179]],.017,'c9a585',7)
    t=np.linspace(0,1,128)
    for side in (-1,1):
        tube('nucleus',np.stack([-.16+.04*np.cos(t*28)*side,t*.39-.19,.041*np.sin(t*28)*side],-1),.008,'65b3b5')
    for j in range(18):
        t=j/18
        tube('nucleus',[[-.16+s*.04*np.cos(t*28),t*.39-.19,s*.041*np.sin(t*28)] for s in [-1,1]],.006,'ddb765',5)
    t=np.linspace(0,1,82)
    tube('message',np.stack([.32*t-.16,.015*np.sin(16*t),.013*np.cos(16*t)],-1),.008,'f9c95b')
    # Thick irregular cytoplasmic rim with one continuous, recessed nuclear envelope.
    tissue('beta-cell','enterocyte',[.3,1,-1.7],.025,dict(nucleus_envelope='806695'))
    # Secretory granule membrane seen in section. The regulated opening is
    # animated by the cut plane at the point where it meets the target membrane.
    t=np.linspace(-.45,.45,35)
    for j in [-1,1]:
        tube('track',np.stack([t,t*0-.13,.022*np.sin(9*t)+.024*j],-1),.013,'53a2ad')
    # Surface of an angled, perfused duct. A second microvascular bed runs
    # close to the basal walls at the magnification where the duct is selected.
    t=np.linspace(0,1,65)
    a=t*3.6+1
    tube('bed',np.stack([.405*np.cos(a),.405*np.sin(a),t*.78-.39],-1),.029,'9f243a',10)
    # Short glucan fragment. Use the actual five linked glucose
    # residues as a short alpha(1->4) segment, never invent a chemical bond.
    raw=[l for l in (src/'1P2B.pdb').read_text().splitlines() if l.startswith('HETATM') and l[17:22]=='GLC B']
    pos=np.array([[float(l[i:i+8])for i in [30,38,46]]for l in raw])
    pos-=pos.mean(0)
    _,_,axes=np.linalg.svd(pos,full_matrices=False)
    if np.linalg.det(axes)>0:axes[-1]*=-1
    pos=pos@axes.T
    for i,v in enumerate(pos):
        bead('glucan',v*.033,.020,'c88841' if raw[i][76:78].strip()=='C' else 'cd352c')
        for w in pos[:i]:
            if np.linalg.norm(v-w)<1.78:tube('glucan',[v*.033,w*.033],.009,'e1ae6e',6)
    for key,color in [('na','7e96ff'),('potassium','c183de'),('ca','50d9cf'),('phosphate','e48639')]:
        bead(key,[0,0,0],.5,color)
    for key in ['ATP','GDP','GTP','G6P']:
        txt=(src/(key+'.sdf')).read_text().splitlines()
        n,m=map(int,txt[3].split()[:2])
        rows=[l.split() for l in txt[4:4+n]]
        xyz=np.array([row[:3] for row in rows],float)
        xyz=(xyz-xyz.mean(0))*[.04,.04,-.04]
        for j,row in enumerate(rows):
            if row[3]=='H':continue
            bead(key,xyz[j],.021,dict(C='697381',N='497cd9',O='e45642',P='edac43')[row[3]])
        for l in txt[4+n:4+n+m]:
            i,j=[int(k)-1 for k in l.split()[:2]]
            if rows[i][3]!='H' and rows[j][3]!='H':tube(key,xyz[[i,j]],.011,'dcb89a',6)
