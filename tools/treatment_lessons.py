"""One person's symptoms, supportive care, medicine, response and limits.

HumanBody supplied topic ideas. See docs/Treatments.md for clinical sources.
Use a separate private speech cache and a fresh staging directory.
"""
from hormone_lessons import generate

nose = 'Mucosa of nasal cavity'
airway = 'Right main bronchus'
muscle = 'Vastus lateralis muscle.r'
artery = 'Brachial artery.r'
heart = 'Left ventricle'
liver = 'Liver'
knee = 'Medial meniscus.r|Patella.r'
leg = 'Tibia.r|Fibula.r'
brain = 'Middle frontal gyrus.r|Middle frontal gyrus.l'
coronary = 'Right coronary artery'
lung = 'Superior lobe of right lung'
sites = {nose:'Nose', airway:'Bronchus', muscle:'Muscle', artery:'Artery', heart:'Heart',
         liver:'Liver', knee:'Knee', leg:'Lower leg', brain:'Brain', coronary:'Coronary', lung:'Lung',
         'Trachea':'Trachea','Diaphragm':'Diaphragm','Pancreas':'Pancreas'}

def lesson(key, name, title, icon, url, rows):
    assert len(rows)==5
    return key, name, title, icon, url, [
        (role, target, text) for role,(target,text) in zip(
            ('sense','send','act','act','return'), rows, strict=True)]

lessons = [
lesson('cold','COMMON COLD','Why a blocked nose opens','nose','https://www.cdc.gov/common-cold/treatment/index.html',[
(nose,'During a cold, the nasal lining swells and mucus builds up. The space left for air becomes narrower.'),
(nose,'Saline spray moistens the lining and helps wash mucus out. Watch the film of mucus clear from the surface.'),
(nose,'A nasal decongestant can temporarily narrow the blood vessels inside the swollen lining.'),
(nose,'As swelling falls, the passage opens. Air can move through more easily, even while the infection continues.'),
(nose,'Relief is temporary. The virus is still there, and prolonged use of some sprays can worsen congestion.')]),
lesson('flu','INFLUENZA','Release from an infected airway cell','lungs','https://www.cdc.gov/flu/treatment/index.html',[
('Trachea','Flu infects cells lining the airways. Cough and fever can accompany the immune response.'),
('Trachea','Rest and fluids support recovery. They do not directly stop new virus particles leaving an infected cell.'),
('Trachea','An early prescription antiviral such as oseltamivir can inhibit neuraminidase, a viral enzyme involved in release.'),
('Trachea','More newly formed particles stay attached to the cell surface. Fewer are free to spread to nearby cells.'),
('Trachea','Illness may be shorter or milder. Recovery still depends on the immune response. Clinical risk affects treatment decisions.')]),
lesson('asthma','ASTHMA','Opening a constricted airway','lungs','https://www.nhs.uk/conditions/asthma/',[
(airway,'In asthma, inflamed airways can narrow as muscle around them tightens. Airflow falls and breathing can sound wheezy.'),
(airway,'Reducing exposure to a known trigger such as smoke can help prevent symptoms. It cannot reliably reverse an attack.'),
(airway,'A prescribed reliever such as inhaled salbutamol relaxes smooth muscle around the airway. Watch the right bronchus widen.'),
(airway,'The opening widens and air moves more freely. The lining can still be inflamed. Steroid inhalers help control inflammation.'),
(lung,'A reliever alone does not control asthma. Severe or worsening breathing difficulty needs emergency care.')]),
lesson('rhinitis','HAY FEVER','Blocking the histamine signal','nose','https://www.nhs.uk/conditions/allergic-rhinitis/',[
(nose,'With hay fever, exposure to pollen can trigger histamine release in the nasal lining. Itching and sneezing follow.'),
(nose,'Reducing pollen exposure limits new triggers. Saline can help rinse pollen from the nasal surface.'),
(nose,'An antihistamine blocks histamine signalling at receptors. The model shows one receptor occupied by the medicine.'),
(nose,'Histamine can still be present, but fewer signals get through. Sneezing and itching may ease.'),
(nose,'The sensitivity remains. This example concerns nasal allergy only. A severe allergic reaction is an emergency.')]),
lesson('pressure','HIGH BLOOD PRESSURE','Resistance in small arteries','heart','https://www.nhs.uk/medicines/amlodipine/about-amlodipine/',[
(artery,'High blood pressure is often silent. The arm is a common measurement site. The cutaway shows a small resistance vessel.'),
(heart,'Regular activity and less dietary salt can help lower pressure over time. One pressure reading cannot show that trend.'),
(artery,'Amlodipine reduces calcium entry into vascular smooth muscle. As the muscle relaxes, small arteries widen.'),
(artery,'A wider channel offers less resistance to flow. Across many small arteries, this can lower blood pressure.'),
(heart,'The heart pumps against less pressure. Repeated measurements track the response even when the person feels no different.')]),
lesson('coronary','CORONARY DISEASE','Removing LDL from the blood','heart','https://www.nhs.uk/conditions/coronary-heart-disease/treatment/',[
(coronary,'Plaque can narrow a coronary artery. During exertion, limited blood supply to heart muscle can cause chest discomfort.'),
(coronary,'Stopping smoking and suitable activity can reduce future risk. Plaque does not instantly disappear.'),
(liver,'Statins reduce cholesterol production in the liver. Liver cells respond by displaying more receptors for L D L particles.'),
(liver,'The receptors capture more particles from blood and move them into liver cells. Circulating L D L falls.'),
(coronary,'This can reduce future heart attack risk. It cannot relieve an acute blockage. Suspected heart attack needs emergency care.')]),
lesson('diabetes','TYPE 2 DIABETES','Glucose entering and leaving blood','stomach','https://medlineplus.gov/druginfo/meds/a696005.html',[
('Pancreas','In type two diabetes, insulin action is reduced and the pancreas may not keep up. High blood glucose can cause thirst.'),
(muscle,'Contracting muscle can take up glucose during activity. Watch glucose leave the blood and enter muscle.'),
(liver,'Another route works at the liver. Metformin can reduce the amount of glucose the liver releases into the blood.'),
(liver,'With less glucose arriving from the liver, blood glucose can fall. The two illustrations show different routes.'),
('Pancreas','Blood tests track glucose control. Improved results do not prove that the pancreas has recovered or that treatment can stop.')]),
lesson('knee','KNEE ARTHRITIS','Movement and pain in osteoarthritis','knee','https://www.nhs.uk/conditions/osteoarthritis/treatment/',[
(knee,'Osteoarthritis affects the whole knee joint. Movement may hurt, and stiffness can make stairs difficult.'),
(muscle,'A tailored exercise programme strengthens the thigh muscles over time. These muscles help control the knee as it moves.'),
(knee,'A topical anti-inflammatory medicine such as diclofenac can reduce local production of substances that promote pain and swelling.'),
(leg,'Less pain may make movement easier. Watch the joint bend while the worn surface stays the same.'),
(knee,'Relief and improved function are different from regrowing cartilage. The movement shown is an example, not a prescribed exercise.')]),
lesson('depression','DEPRESSION','Treatment and time to benefit','brain','https://www.nhs.uk/mental-health/conditions/clinical-depression/treatment/',[
(brain,'Depression can involve low mood and loss of interest. Many circuits are involved. The highlighted area is only a landmark.'),
(brain,'Talking therapy can help people identify and change patterns of thought and behaviour. This takes practice over time.'),
(brain,'One medicine class slows serotonin reuptake. Watch a transporter on the sending nerve cell become blocked.'),
(brain,'Serotonin can remain between cells for longer. This early effect is only part of the picture. Mood may take weeks to improve.'),
(brain,'The model illustrates one drug action. It cannot explain every case of depression as a chemical shortage or predict recovery.')]),
lesson('anxiety','GENERALISED ANXIETY','Worry, breathing and nerve signals','brain','https://www.nhs.uk/mental-health/conditions/generalised-anxiety-disorder/treatment/',[
(brain,'Generalised anxiety can involve persistent worry and muscle tension. Several brain networks contribute, beyond this landmark.'),
('Diaphragm','Slow breathing may help with physical tension. Cognitive behavioural therapy also helps people practise new responses to worry.'),
(brain,'Some prescribed antidepressants reduce serotonin reuptake. In the example, fewer signals are carried back into the sending nerve cell.'),
(brain,'Serotonin stays in the gap longer. This happens before the person may notice any change in worry, which can take weeks.'),
(brain,'Changes in everyday functioning and distress matter. Activity at a single synapse cannot measure the success of therapy.')])
]

if __name__=='__main__':
    generate(lessons,'treatments','care-',sites,
             'Educational examples only. The atlas locates a body region. The cutaway simplifies shape, timing and scale. See ')
