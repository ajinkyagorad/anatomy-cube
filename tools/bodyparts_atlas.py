"""Build the independent BodyParts3D lens and whole-body context with the Cube ACHK v2 writer."""
import argparse, hashlib, importlib.util, re, zipfile
from pathlib import Path
import numpy as np
import fast_simplification as fs

credit = """BodyParts3D, © The Database Center for Life Science licensed under CC Attribution 4.0 International.
https://creativecommons.org/licenses/by/4.0/
https://dbarchive.biosciencedbc.jp/en/bodyparts3d/lic.html
https://dbarchive.biosciencedbc.jp/update_histories/180
https://dbarchive.biosciencedbc.jp/data/bodyparts3d/LATEST/isa_BP3D_4.0_obj_99.zip
Adapted for Anatomy Cube. Coordinate conversion, rebasing, normal generation, quantization,
tissue grouping and colour, spatial chunking and simplified overview. Educational surface atlas.
"""
# Category indices match AnatomyCubeTissue.Cat. Leave unclassified parts under Other.
def tissue(groups, name):
    for key,cat in [('FMA7163',21),('FMA5018',1),('FMA5022',7),('FMA50720',9),
                    ('FMA50723',10),('FMA55676',14),('FMA12224',16),('FMA7203',18)]:
        if key in groups: return cat
    for cat,words in [(2,'cartilage'),(3,'ligament'),(6,'tendon'),(7,'muscle'),(9,'artery|aorta'),
                      (10,'vein|vena cava'),(12,'lymph node|spleen|thymus'),(13,'nerve'),
                      (14,'brain|spinal cord|cerebellum|cerebrum'),(16,'lung|bronchus|trachea'),
                      (18,'ureter|urinary bladder'),(17,'liver|stomach|duodenum|colon|ileum|jejunum|pancreas'),
                      (11,'heart|myocardium')]:
        if re.search(r'\b('+words+r')\b',name,re.I): return cat
    return other_tissue(name)

# The is_a export omits the parent category on many organ parts. Keep the
# source date, structure IDs and geometry independent of the display groups.
def other_tissue(name):
    for cat,words in [
        (1,'body of sternum|manubrium|xiphoid process'),
        (2,'intervertebral disk'),
        (3,'interosseous membrane'),
        (5,'retinaculum|iliotibial tract|linea alba'),
        (6,'tendinous ring|tendinous arch'),
        (7,'pectoralis major|deltoid|trapezius|vastus|rectus femoris|biceps|triceps|interossei|gastrocnemius|longus colli|lumbricals|flexor|interspinales|intertransversarii|adductor|pronator teres|cricothyroid|puborectalis|pubococcygeus|iliococcygeus|levatores costarum'),
        (9,'arteries|arterial arch|pulmonary trunk|celiac trunk|thyrocervical trunk|costocervical trunk|deep palmar arch'),
        (10,'veins|venous arch|venous network|coronary sinus'),
        (13,'ciliary ganglion'),
        (14,'corpus callosum|interpeduncular fossa|tentorium cerebelli|ventricle|interventricular foramen|caudate nucleus|choroid plexus|cerebral|amygdala|commissure|fornix|midbrain|hippocampus|thalamus|hypothalamus|pons|putamen|globus pallidus|internal capsule|optic tract|optic chiasm|geniculate body|habenula|colliculus|mammillary body|telencephalon|lamina terminalis|stria terminalis|tuber cinereum'),
        (15,'iris|trochlea of (left|right) superior oblique|eyeball|cornea|lens|choroid|sclera|retina|eyelid|external ear|lacrimal|nasolacrimal|vitreous body|corona ciliaris'),
        (16,'conus elasticus|aryepiglotticus|epiglottis|thyrohyoid membrane'),
        (17,'lip|gallbladder|hepatic duct|cystic duct|biliary tree|pancreatic duct|esophagus|rectum|appendix|tooth|gingiva|tongue|ileocecal junction|taenia|mesocolon|mesoappendix|mesentery|hepatovenous segment'),
        (18,'urethra'),(19,'seminal vesicle|prostate|epididymis|penis|testis|deferent duct'),
        (20,'adrenal gland|pituitary gland|sublingual gland|submandibular gland|pineal body')]:
        if re.search(r'\b('+words+r')\b',name,re.I): return cat
    return 0

def main():
    p=argparse.ArgumentParser()
    p.add_argument('source',type=Path)
    p.add_argument('out',type=Path)
    p.add_argument('--primary',action='store_true',help='Generate an independent primary bank for the BP3D-only viewer')
    p.add_argument('--writer',type=Path,default=Path.home()/'projects/z-anatomy-xr/DataPipeline/cube/build_cube_chunks.py')
    a=p.parse_args()
    spec=importlib.util.spec_from_file_location('cube',a.writer)
    cube=importlib.util.module_from_spec(spec);spec.loader.exec_module(cube)
    src=a.source/'isa_BP3D_4.0_obj_99.zip'
    digest=hashlib.sha256(src.read_bytes()).hexdigest()
    if digest not in ('ac7d9ab0b3d75b4c75445f0f39e3782f309bbb321d2191f449773107ae504793','40665852c49f218326590e204db91064a1ecfc3c6f8cbd7bbbcaac62c7cd409e'): raise ValueError(digest)
    groups={}
    for line in (a.source/'isa_element_parts.txt').read_text().splitlines()[1:]:
        key,_,fj=line.split('\t')
        groups.setdefault(fj,set()).add(key)
    a.out.mkdir(parents=True,exist_ok=True)
    names=[]; detail=[]; overview=[]
    with zipfile.ZipFile(src) as z:
        for i,path in enumerate(sorted(f for f in z.namelist() if f.endswith('.obj')),1):
            fj=Path(path).stem
            raw=z.read(path).decode()
            name=raw.split('# English name : ')[1].splitlines()[0].strip()
            if not name and path[:-4]+'M.obj' in z.NameToInfo:
                name=z.read(path[:-4]+'M.obj').decode().split('# English name : ')[1].splitlines()[0].strip()
            name=name or fj
            cat=11 if 2417 <= int(fj[2:].rstrip('M')) <= 2439 else tissue(groups[fj],name)
            names.append(f'{i}\t{cat}\t{fj}\t{name}')
            v=np.fromstring(raw.split('\nv ',1)[1].split('\nvn ',1)[0].replace('\nv ',' '),sep=' ').reshape(-1,3)
            f=np.fromstring(re.sub(r'//\d+','',raw.split('\nf ',1)[1].replace('\nf ',' ')),dtype=np.int32,sep=' ').reshape(-1,3)-1
            assert len(f) and f.min()>=0 and f.max()<len(v)
            # Archive right is -X, anterior -Y, superior +Z. Writer reflects X for Unity.
            v=(v[:,[0,2,1]]*[1,1,-1]+[0,78.1112,-100])*0.001
            detail.append((v.astype('f'),f,i))
            if cat==1:
                n=min(len(f),max(8,int(len(f)*0.05)))
                if n<len(f): v,f=fs.simplify(v,f,target_count=n,agg=10)
                if len(f): overview.append((v.astype('f'),f,i))
    assert len(names)==2234
    jobs=[('overview',overview),('detail',detail)]
    if a.primary:
        # Keep the runtime's eight system slots. BP3D does not have a separate
        # muscle insertion bank, so that slot has a valid zero-chunk index.
        slots=['01-skeletal-system','02-muscular-insertions','03-joints','04-muscular-system',
               '05-cardiovascular-system','06-lymphoid-organs','07-nervous-system-sense-organs','08-visceral-systems']
        by_category=[7,0,2,2,2,3,3,3,1,4,4,4,5,6,6,6,7,7,7,7,7,8,7]
        layers=[[] for _ in range(9)]
        for row in detail:
            category=int(names[row[2]-1].split('\t')[1])
            layers[by_category[category]].append(row)
        jobs=list(zip(slots,layers[:8]))+[('shell-skeleton',overview),('shell-skin',layers[8])]
        (a.out/'names.tsv').write_text(''.join(f'{r.split()[0]}\t{r.split(chr(9))[-1]}\n' for r in names))
    for tag,rows in jobs:
        if not rows:
            (a.out/(tag+'.chk')).write_bytes(b'ACHK'+bytes([2])+bytes(11))
            continue
        offsets=np.cumsum([0]+[len(v) for v,_,_ in rows[:-1]])
        arrays=(np.vstack([v for v,_,_ in rows]),np.concatenate([np.full(len(v),i,'<u2') for v,_,i in rows]),
                np.vstack([f+int(off) for (_,f,_),off in zip(rows,offsets)]))
        cube.load_glb=lambda _:arrays
        print(cube.run((tag,str(a.out/(tag+'.chk'))))[:4],flush=True)
    (a.out/'parts.tsv').write_text('\n'.join(names)+'\n')
    (a.out/'NOTICE.txt').write_text(credit+'Source SHA256 '+digest+'\n')
if __name__=='__main__': main()
