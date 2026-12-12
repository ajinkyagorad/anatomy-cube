"""Narration text -> text for the speech engine: spelled-out abbreviations get full stops so Kokoro reads them letter by letter.
(tools/kokoro_clips.py already does this for N A D H, N A D, A T P and G T P.)
usage: betaox_tts_script.py <script.json> <script-tts.json>"""
import json, sys
REP = [("F A D H two", "F.A.D.H. two"), ("F A D", "F.A.D."), ("A C S L one", "A.C.S.L. one"), ("C P T one", "C.P.T. one"), ("C P T two", "C.P.T. two"), ("E T F", "E.T.F.")]
out = []
for sid, scene, text in json.load(open(sys.argv[1])):
    for a, b in REP: text = text.replace(a, b)
    out.append([sid, scene, text])
json.dump(out, open(sys.argv[2], "w"), indent=1)
