"""Kokoro-82M (Apache-2.0) voice bm_george (Eureka's British voice) -> one wav per segment."""
import json, sys, os, numpy as np, soundfile as sf
from kokoro import KPipeline
script, out = sys.argv[1], sys.argv[2]; os.makedirs(out, exist_ok=True)
pipe = KPipeline(lang_code="b")  # British English
for sid, scene, text in json.load(open(script)):
    text = text.replace("N A D H", "N.A.D.H.").replace("N A D", "N.A.D.").replace("A T P", "A.T.P.").replace("G T P", "G.T.P.")
    audio = np.concatenate([a for _, _, a in pipe(text, voice="bm_george", speed=1.0)])
    sf.write(os.path.join(out, sid + ".wav"), audio, 24000); print(sid, round(len(audio) / 24000, 1), flush=True)
