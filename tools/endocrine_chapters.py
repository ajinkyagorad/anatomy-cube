"""Timed clauses for five seekable chapters. All timestamps come from the actual PCM."""
import json, os, subprocess, wave
from pathlib import Path

# At every change of scale, first name the anatomical compartment and the membrane face.
scripts = {
'insulin':[
[
'In the jejunum, a fold of small intestine carries hundreds of projections called villi. Follow one villus from its tip to its blood supply.',
'The absorptive cells are enterocytes. Their brush border faces digested food. The opposite surface faces tissue fluid beside a capillary.',
'At the brush border, S G L T one couples the entry of one glucose molecule to the inward movement of two sodium ions.',
'The sodium gradient comes from a pump on the opposite membrane. It uses A T P to move three sodium ions out and two potassium ions in.',
'When glucose accumulates in this cell, it can leave through GLUT two and enter the capillary. Follow that blood toward the portal vein.',
'Blood from the intestine passes through the liver. Glucose that remains in circulation returns through the heart and lungs to the arterial supply of the pancreas.'
],[
'In the pancreas, a pale islet sits between clusters of digestive cells. Capillaries run among the hormone producing cells inside the islet.',
'This is a human beta cell. Its nucleus contains the insulin gene. A messenger R N A copy exits through a nuclear pore.',
'At the rough endoplasmic reticulum a ribosome translates that message. A signal peptide directs the growing preproinsulin chain into the lumen.',
'Removal of the signal peptide leaves proinsulin. Three disulfide bridges stabilize its fold. Two of them link the future A and B chains.',
'Transport vesicles carry folded proinsulin to the Golgi. The far face of the Golgi sorts it into immature secretory granules.',
'Inside an acidifying granule, prohormone convertases cut beside the connecting peptide. Carboxypeptidase E trims the basic residues.',
'The A and B chains stay linked as insulin. C peptide is now separate. Both products wait inside the same granule.',
'Release is faster than synthesis. Glucose enters this beta cell through transporters including GLUT one. Glucokinase makes glucose six phosphate.',
'Glycolysis and mitochondrial oxidation raise the ratio of A T P to A D P. A T P sensitive potassium channels close. Less potassium leaves.',
'The membrane depolarizes. Voltage gated calcium channels open. Local calcium entry triggers fusion of primed granules with the cell membrane.'
],[
'Insulin and C peptide leave through the fusion pore. They cross the narrow tissue space into an islet capillary with a perforated endothelial lining.',
'Follow one drainage route. Pancreatic veins empty into the splenic vein. This joins the superior mesenteric vein to form the hepatic portal vein.',
'Inside the liver, portal branches supply the edges of a lobule. Blood crosses channels called sinusoids toward a central vein.',
'Here is a sinusoid in section. Red cells stay in the lumen. Insulin passes through endothelial pores into the space of Disse.',
'Across that space are microvilli of a liver cell, a hepatocyte. Insulin binds its surface receptor. The receptor spans the membrane.',
'The kinase domains inside the hepatocyte phosphorylate tyrosines on each other. Insulin receptor substrates recruit P I three kinase.',
'This enzyme converts P I P two to P I P three in the inner membrane leaflet. The lipid recruits signalling proteins including Akt.',
'Activated Akt inhibits G S K three. That removes one brake on glycogen synthase. Phosphatases also help activate the synthase.',
'Glucose can enter through GLUT two without recruitment of GLUT four. Glucokinase traps it as glucose six phosphate.',
'Glucose one phosphate supplies U D P glucose. Glycogen synthase adds its glucose to a growing chain. A branching enzyme introduces branch points.'
],[
'The liver removes some insulin. Follow the remainder from central veins into hepatic veins and the inferior vena cava.',
'The right heart sends it through the lungs. The left heart returns it through the aorta. Follow the iliac and femoral arteries into thigh muscle.',
'In the vastus lateralis, a capillary lies beside a muscle fibre. Insulin crosses the endothelium and binds a receptor on the muscle membrane.',
'The receptor again activates the pathway through P I three kinase and Akt. Here a key target is T B C one D four.',
'Phosphorylation relieves a restraint on Rab proteins. Vesicles carrying GLUT four move to the surface, dock and fuse.',
'The vesicle membrane becomes part of the muscle membrane. GLUT four now provides a path for glucose to enter down its concentration gradient.',
'Hexokinase converts glucose to glucose six phosphate, keeping free glucose low. This phosphate can enter glycolysis or contribute to muscle glycogen.'
],[
'Return to the same islet. As blood glucose falls, beta cell metabolism slows. The balance of A T P and A D P changes.',
'More potassium channels open. Outward potassium current brings the membrane potential back down. Voltage gated calcium channels close.',
'Calcium is cleared from the cytosol. Fewer granules fuse. Stored granules remain available for the next rise in glucose.'
]],
'vasopressin':[
[
'When plasma becomes more concentrated, osmosensitive circuits increase the activity of large secretory neurons in the hypothalamus.',
'Follow one magnocellular neuron. Its cell body contains the nucleus, rough endoplasmic reticulum and Golgi. Its long axon descends toward the pituitary.',
'Inside the nucleus, transcription of the vasopressin gene produces R N A. A processed message exits through a nuclear pore.',
'A ribosome on the rough endoplasmic reticulum feeds the precursor into the lumen. Removal of its signal peptide leaves a prohormone.',
'The same precursor contains the vasopressin sequence, its carrier neurophysin two, and a terminal segment called copeptin.',
'At the Golgi, the precursor enters dense core granules. The granules leave the cell body and enter the axon.'
],[
'Motor proteins carry granules along microtubules down the pituitary stalk. Enzymes inside the granules process the precursor during transport.',
'Mature vasopressin has nine amino acids. A disulfide bond between cysteines one and six closes the ring. The final glycine is amidated.',
'The peptide is stored with neurophysin in nerve endings of the posterior pituitary. This is a release site. The cell body made the precursor.',
'An action potential reaches a nerve ending. Calcium enters through voltage gated channels. A granule fuses and releases its contents beside a capillary.',
'Vasopressin enters the fenestrated capillary. Venous blood drains through dural sinuses to the jugular veins and the superior vena cava.'
],[
'Blood goes through the right heart and pulmonary circulation. Pulmonary veins return it to the left heart, which ejects into the aorta.',
'Follow a renal artery to smaller branches and an afferent arteriole. Blood remaining in the glomerular capillaries exits by the efferent arteriole.',
'That arteriole supplies a network around the tubules. Here, vasopressin reaches the outside of a collecting duct from the blood side.',
'Follow the duct toward the medulla. Tubular fluid flows along its central lumen. The wall contains principal cells and intercalated cells.',
'Select a principal cell. Its apical surface and single cilium face tubular fluid. Its basolateral surface faces interstitial fluid beside a blood vessel.',
'Keep those two faces in view. The hormone approaches from the blood below. The water we will follow starts in the duct lumen above.'
],[
'At the basolateral membrane, vasopressin fits into the extracellular pocket of a V two receptor. Its seven helices span the lipid bilayer.',
'On the cytoplasmic side, the activated receptor promotes exchange of G D P for G T P on the alpha subunit of G s.',
'G T P bound alpha stimulates adenylyl cyclase. Its catalytic domains face the cytosol and convert A T P into cyclic A M P and pyrophosphate.',
'Cyclic A M P binds regulatory subunits of protein kinase A. This increases the activity of the catalytic subunits.',
'One important regulatory site is serine two fifty six on the cytoplasmic tail of aquaporin two. Phosphorylation favours surface accumulation.',
'Aquaporin two already sits in the membrane of intracellular vesicles. Those vesicles move toward the apical membrane, dock and fuse.',
'Fusion leaves the water channels spanning the membrane facing tubular fluid. Vasopressin stayed on the other side of the cell.'
],[
'Now enter one patch of the apical membrane. Aquaporin two forms a group of four subunits. Each subunit contains its own water pore.',
'Follow the pore through one subunit. At its narrow selectivity filter, water molecules pass in single file.',
'Near the centre, asparagines sixty eight and one eighty four help orient the water molecules. Their changing orientation helps prevent a proton relay.',
'Water moves both ways. When the medullary interstitium is more concentrated than tubular fluid, there is net movement into the cell.',
'Across the cytoplasm, aquaporins three and four allow water to leave through the basolateral membrane. Here we follow aquaporin four.',
'Water crosses the interstitial space and enters nearby vessels. Less water remains in the duct, so urine becomes more concentrated.',
'As plasma concentration returns toward normal, the hypothalamic drive decreases. Less vasopressin is released, and channels can be retrieved by endocytosis.'
]]}

def assemble(rows,cache,work,root):
    picks=[key for key,*_ in rows if key in scripts]
    if not picks:return
    plan=[[f'{key}-{i}-{j}','',text] for key in picks for i,chapter in enumerate(scripts[key]) for j,text in enumerate(chapter)]
    spec=work/'chapter_script.json'
    sub=work/'phrases'
    if not spec.exists() or json.loads(spec.read_text())!=plan or not all((sub/(p[0]+'.wav')).is_file() for p in plan):
        spec.write_text(json.dumps(plan,indent=1))
        subprocess.run([Path.home()/'venvs/tts/bin/python',root/'tools/kokoro_clips.py',spec,sub],
                        env=dict(os.environ,HF_HUB_OFFLINE='1'),check=True)
    records=[]
    for key in picks:
        for i,chapter in enumerate(scripts[key]):
            ends=[]
            with wave.open(str(cache/f'{key}-{i}.wav'),'wb') as out:
                out.setparams((1,2,24000,0,'NONE','not compressed'))
                for j,text in enumerate(chapter):
                    with wave.open(str(sub/f'{key}-{i}-{j}.wav')) as wav:
                        assert (wav.getnchannels(),wav.getsampwidth(),wav.getframerate())==(1,2,24000)
                        out.writeframes(wav.readframes(wav.getnframes()))
                    out.writeframes(bytes(2*3600))
                    ends.append(out.getnframes()/24000)
            records.append(dict(lesson='hormone-'+key,step=i,ends=ends,text=chapter))
    return records
