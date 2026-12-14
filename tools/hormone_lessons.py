"""Generate the endocrine lessons for the Anatomy Cube story player. No network access."""
from pathlib import Path
import argparse, json, os, subprocess, wave, uuid
from concurrent.futures import ThreadPoolExecutor

ROOT = Path(__file__).resolve().parents[1]
# Each tuple gives the short name, title, icon, NCBI source and five ordered cues.
# Amber identifies the endocrine source, teal an effect, violet regulation or feedback.
H = 'Hypothalamus'
P = 'Adenohypophysis'
A = 'Suprarenal gland'
K = 'Renal cortex'
M = 'Vastus lateralis muscle.r'
B = 'Pancreas'
L = 'Liver'
C = 'Inferior parathyroid gland|Superior parathyroid gland'
V = 'Hepatic portal vein'
lessons = [
('insulin','INSULIN','After a meal','stomach','NBK279029',[
('sense','Jejunum','After a meal, glucose enters the blood from the small intestine. It passes through the liver, then circulates to the pancreas.'),
('send',B,'Inside an islet, a beta cell makes insulin. Ribosomes feed a chain into the rough endoplasmic reticulum. Proinsulin folds, then travels through the Golgi.'),
('act',L,'In maturing granules, enzymes cut out C peptide. Calcium triggers release of stored insulin. Pancreatic veins carry it through the portal vein to the liver.'),
('act',M,'Some insulin reaches the heart, lungs, and then muscle. Receptor signalling brings glucose transporters to the surface. Glucose enters the fibre.'),
('return',B,'As glucose falls, beta cells release less insulin. Making new insulin takes longer than emptying granules that were already stored.')]),
('glucagon','GLUCAGON','Between meals','cycle','NBK30',[
('sense',B,'Between meals, falling blood glucose favours glucagon release from alpha cells in the pancreas.'),
('send',V,'Glucagon travels in portal blood. The liver is the first major organ it reaches.'),
('act',L,'Glucagon signals liver cells to break down their glycogen stores and release glucose into blood.'),
('act',L,'As fasting continues, the liver also makes new glucose from smaller molecules, including lactate.'),
('return',B,'When glucose availability recovers, the drive for further glucagon release falls.')]),
('adrenaline','ADRENALINE','Responding to danger','heart','NBK507716',[
('sense',H,'When the brain detects a threat, the hypothalamus helps activate sympathetic nerves.'),
('send',A,'Those nerves stimulate the inner part of each adrenal gland. Its cells release adrenaline into the blood.'),
('act','Right atrium','In the right atrium, adrenaline speeds the firing of the natural pacemaker. The heart beats faster.'),
('act',M,'Muscle fibres break down glycogen to fuel their own work. They keep that glucose fuel for local use.'),
('return',A,'As the immediate threat passes, less nerve activity reaches the adrenal medulla. Adrenaline release subsides.')]),
('cortisol','CORTISOL','A slower stress response','brain','NBK538239',[
('sense',H,'During stress, the hypothalamus releases a signal into small blood vessels leading to the pituitary.'),
('send',P,'The anterior pituitary responds by releasing the hormone A C T H into the circulation.'),
('send',A,'That signal reaches the outer layer of the adrenal glands. This cortex makes and releases cortisol.'),
('act',L,'In the liver, cortisol supports the production of glucose. This response develops more slowly than the adrenaline surge.'),
('return',P+'|'+H,'Cortisol also feeds back to the pituitary and hypothalamus. Both reduce their drive to the adrenal cortex.')]),
('vasopressin','VASOPRESSIN','Saving water','cycle','NBK279157',[
('sense',H,'In the hypothalamus, a neuron makes a vasopressin precursor. The rough endoplasmic reticulum and Golgi process it and pack it into granules.'),
('send','Neurohypophysis','Granules travel down the axon as the precursor is cut. When blood is concentrated, the posterior pituitary nerve endings release vasopressin into veins.'),
('act',K,'Through the right heart, lungs and left heart, blood reaches the aorta. A renal artery leads to the kidney. Follow a collecting duct to one principal cell.'),
('act','~Renal pyramid','Vasopressin binds a V two receptor on the blood side. Cyclic A M P activates protein kinase A. Vesicles add aquaporin two channels on the urine side.'),
('return',H,'Water crosses into the cell, then leaves through other channels toward the blood. As blood concentration returns toward normal, the brain reduces release.')]),
('aldosterone','ALDOSTERONE','Restoring circulating volume','cycle','NBK470410',[
('sense',K,'A drop in blood supply to the kidneys can trigger specialised cells near their filters to release renin.'),
('send',L,'The liver supplies a circulating protein called angiotensinogen. In blood, renin cuts it to form angiotensin one.'),
('send',A,'Enzymes on blood vessels convert that peptide into angiotensin two. It stimulates the adrenal cortex to release aldosterone.'),
('act',K,'In the late kidney tubules, aldosterone increases sodium recovery and potassium secretion. Retaining sodium helps restore fluid volume.'),
('return','Right renal artery|Left renal artery','As blood flow and pressure recover at the kidneys, the stimulus for renin release decreases.')]),
('calcium','PTH','Keeping calcium in range','knee','NBK45504',[
('sense',C,'Small parathyroid glands behind the thyroid detect a fall in free calcium in the blood. They release parathyroid hormone.'),
('act',K,'The kidneys return more calcium to the blood and lose more phosphate in urine. They also activate more vitamin D.'),
('act','Duodenum','Active vitamin D helps the small intestine absorb more calcium from food.'),
('act','Femur.r','Sustained parathyroid hormone signalling can also increase calcium release from bone. Here the thigh bone is one example.'),
('return',C,'When free calcium rises, calcium sensors on the parathyroid cells reduce further hormone release.')]),
('thyroid','THYROID','Setting metabolic activity','throat','NBK519566',[
('sense',H,'The hypothalamus releases a signal that tells the anterior pituitary to stimulate the thyroid.'),
('send',P,'The anterior pituitary releases thyroid stimulating hormone into the blood.'),
('send','Thyroid gland','The thyroid gland in the neck responds by releasing mostly thyroxine, also called T four, and some T three.'),
('act',L,'The liver converts some T four to the more active T three. In many tissues, T three changes gene activity and energy use.'),
('return',H+'|'+P,'As thyroid hormone levels rise, both the hypothalamus and pituitary reduce their signals to the thyroid.')]),
('growth','GROWTH','Growth hormone and the liver','arm','NBK279142',[
('sense',H,'In the hypothalamus, releasing hormone and somatostatin help set the pulses of growth hormone.'),
('send',P,'Cells in the anterior pituitary send a pulse of growth hormone into the blood.'),
('send',L,'Growth hormone stimulates the liver to make insulin like growth factor one. Other tissues make this factor locally too.'),
('act',M,'In muscle, growth signals can support protein synthesis and tissue maintenance. The body shown here is an adult.'),
('return',P,'Rising levels of growth factor feed back at the pituitary and reduce further growth hormone release.')]),
('testosterone','TESTOSTERONE','Testicular feedback','cycle','NBK526128',[
('sense',H,'In this male reference body, neurons in the hypothalamus release gonadotropin releasing hormone in pulses.'),
('send',P,'Each pulse can stimulate the anterior pituitary to release luteinising hormone into the blood.'),
('send','Testis','In the testes, luteinising hormone stimulates Leydig cells to make testosterone from cholesterol.'),
('act',M,'In skeletal muscle, testosterone binds to androgen receptors. These receptors regulate genes involved in muscle maintenance.'),
('return',H+'|'+P,'Testosterone and its metabolites feed back to the brain and pituitary, reducing further stimulation of the testes.')]),
('melatonin','MELATONIN','Signalling biological night','eye','NBK550972',[
('sense','Retina','Light sensitive cells in the retina send information about light exposure to the brain.'),
('sense',H,'A small clock in the hypothalamus uses this information to align daily rhythms with the outside world.'),
('send','Pineal gland','During biological night, a nerve pathway allows the pineal gland to increase melatonin release in darkness.'),
('act',H,'Melatonin acts on receptors in the brain, including those in the clock itself. It signals biological night.'),
('return','Retina','Light reaching the retina during the night can suppress melatonin production through that same brain pathway.')]),
('epo','EPO','Oxygen and red blood cell production','lungs','11479173',[
('sense',K,'When kidney tissue receives too little oxygen, oxygen sensitive cells near the tubules change their gene activity.'),
('send',K,'These cells release more erythropoietin, a hormone carried in the blood to red bone marrow.'),
('act','Hip bone.r','Inside the pelvis, erythropoietin helps immature red blood cells survive and mature. The bone marks the marrow site.'),
('act','Superior lobe of right lung','Over days, more red cells enter circulation. In the lungs, their haemoglobin binds oxygen for delivery to tissues.'),
('return',K,'As oxygen delivery improves in the kidney, the signal to make more erythropoietin declines.')])]

colours = {'sense':'#99CCFF','send':'#FFBD57','act':'#4CE3CD','return':'#CAADFF'}
sites = {H:'Hypothal.', P:'Pituitary', A:'Adrenals', K:'Kidneys', M:'Muscle', B:'Pancreas', L:'Liver',
         C:'Parathyroid', V:'Portal vein', 'Jejunum':'Intestine', 'Right atrium':'Heart',
         'Neurohypophysis':'Pituitary', '~Renal pyramid':'Medulla', 'Right renal artery|Left renal artery':'Renal flow',
         'Duodenum':'Intestine', 'Femur.r':'Bone', 'Thyroid gland':'Thyroid','Testis':'Testes',
         'Retina':'Retina','Pineal gland':'Pineal','Hip bone.r':'Pelvis','Superior lobe of right lung':'Lung',
         P+'|'+H:'Brain', H+'|'+P:'Brain'}
speeds = [50,75,100,150,200,250,300,400]


def write_json(path, data):
    path.write_text(json.dumps(data, indent=2)+'\n')


def encode(task):
    src, folder, i, speed = task
    out = folder if speed==100 else folder / f'x{speed:03}'
    out.mkdir(exist_ok=True)
    fx = f'atempo={speed/100}' if speed <= 200 else f'atempo=2,atempo={speed/200}'
    if speed==100: fx='anull'
    subprocess.run(['ffmpeg','-nostdin','-v','error','-y','-i',str(src),'-af',fx,'-ac','1','-ar','24000',
                    '-c:a','libvorbis','-q:a','3',str(out/f'{i}.ogg')], check=True)


def generate(lessons, category, prefix, sites, note):
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('work', type=Path, help='Private speech cache, outside the project')
    parser.add_argument('--output', type=Path, default=ROOT/'unity/Assets/StreamingAssets/anatomy-cube')
    args=parser.parse_args()
    args.work.mkdir(exist_ok=True,parents=True)
    out=args.output
    (out/'phenomena').mkdir(exist_ok=True,parents=True)
    script=[[key+'-'+str(i),'',row[2]] for key,*_,steps in lessons for i,row in enumerate(steps)]
    cache=args.work/'wav'
    script_file=args.work/'script.json'
    if not script_file.exists() or json.loads(script_file.read_text())!=script or not all((cache/(s[0]+'.wav')).is_file() for s in script):
        write_json(script_file,script)
        subprocess.run([Path.home()/'venvs/tts/bin/python', ROOT/'tools/kokoro_clips.py',script_file,cache],
                       env=dict(os.environ, HF_HUB_OFFLINE='1'),check=True)
    if category=='hormones':
        from endocrine_chapters import assemble
        details=assemble(lessons,cache,args.work,ROOT)
        if details:
            resource=ROOT/'unity/Assets/Anatomy/Resources/EndocrineClock.json'
            old=json.loads(resource.read_text())['chapters'] if resource.exists() else []
            ids={r['lesson'] for r in details}
            write_json(resource,dict(chapters=[r for r in old if r['lesson'] not in ids]+details))
    index=out/'phenomena/index.json'
    manifest=json.loads(index.read_text()) if index.exists() else {'schema':'anatomy-sequence/1','files':[]}
    tasks=[]
    for key,name,title,icon,ref,steps in lessons:
        uid=prefix+key
        voice=out/'voice'/uid
        voice.mkdir(parents=True,exist_ok=True)
        url=ref if ref.startswith('https://') else ('https://www.ncbi.nlm.nih.gov/books/' if ref.startswith('NBK') else 'https://pubmed.ncbi.nlm.nih.gov/')+ref+'/'
        story=dict(schema='anatomy-sequence/1',id=uid,name=name,title=title,icon=icon,category=category,
                   note=note+' '+url,
                   period=2.4*len(steps),dim=0.68,origin='none',zoom3=True,steps=[])
        if uid == 'care-asthma':
            story['context']=['Trachea','Left main bronchus','Intermediate bronchus.r','~lobar bronchus']
        seconds=[]
        for i,(role,target,text) in enumerate(steps):
            assert text.isascii() and len(text)<=160
            cue={'at':round(2.4*i,2),'for':2.4,'tail':0.55,'match':target.split('|'),'side':'both',
                 'state':sites[target],'say':text,'effect':'endocrine','color':colours[role]}
            if category=='hormones': cue['signal']=role
            story['steps'].append(cue)
            src=cache/f'{key}-{i}.wav'
            with wave.open(str(src)) as wav:
                seconds.append(wav.getnframes()/wav.getframerate())
            tasks.extend((src,voice,i,s) for s in speeds)
        write_json(voice/'durations.json',dict(seconds=seconds))
        write_json(out/'phenomena'/f'{uid}.json',story)
        if uid+'.json' not in manifest['files']: manifest['files'].append(uid+'.json')
    with ThreadPoolExecutor(max_workers=3) as pool:
        list(pool.map(encode,tasks))
    for base in ('phenomena','voice'):
        for item in (out/base).glob(prefix+'*'):
            for f in [item,*item.rglob('*')]:
                if f.name.endswith('.meta'):continue
                meta=Path(str(f)+'.meta')
                if meta.exists():continue
                guid=uuid.uuid5(uuid.NAMESPACE_URL,'anatomycube/'+str(f.relative_to(out))).hex
                meta.write_text(f'fileFormatVersion: 2\nguid: {guid}\n'+('folderAsset: yes\n' if f.is_dir() else '')+
                                'DefaultImporter:\n  externalObjects: {}\n  userData:\n  assetBundleName:\n  assetBundleVariant:\n')
    index.write_text(json.dumps(manifest,indent=1)+'\n')
    print(len(lessons),'lessons',len(script),'spoken steps',len(tasks),'clips')


if __name__=='__main__':
    generate(lessons, 'hormones', 'hormone-', sites,
             'Organ locations illustrate the sequence. Colour marks the active site. Cell types and timing are simplified.')
