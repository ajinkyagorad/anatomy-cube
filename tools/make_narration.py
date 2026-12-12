"""Piper TTS (MIT) with the LJSpeech voice (public-domain dataset) -> one narration.mp3 + timeline.json."""
import json, subprocess, sys, os, wave
D = os.path.abspath(sys.argv[1]); PIPER = "/srv/storage/anatomy-cube/tts-venv/bin/piper"; VOICE = "/srv/storage/anatomy-cube/voices/en_US-ljspeech-high.onnx"
segs = json.load(open(os.path.join(D, "script.json"))); out = []; t = 0.0; files = []
GAP = {"b2": 2.2, "t2": 2.2, "c2": 2.2, "m2": 2.2, "k9": 2.2}  # pauses around scene transitions
for i, (sid, scene, text) in enumerate(segs):
    CL = os.environ.get("CLIPS")
    w = os.path.join(CL or D, f"{sid}.wav")
    if not CL: subprocess.run([PIPER, "-m", VOICE, "-f", w, "--length_scale", "1.08", "--sentence_silence", "0.25"], input=text.encode(), check=True, capture_output=True)
    with wave.open(w) as f: dur = f.getnframes() / f.getframerate()
    lead = 0.6 if i == 0 or segs[i - 1][1] != scene else 0.35
    tail = GAP.get(sid, 0.5)
    out.append(dict(id=sid, scene=scene, text=text, start=round(t, 3), speech=round(t + lead, 3), dur=round(lead + dur + tail, 3)))
    files.append((lead, w, tail)); t += lead + dur + tail
RATE = wave.open(files[0][1]).getframerate()
lst = os.path.join(D, "concat.txt"); parts = []
for k, (lead, w, tail) in enumerate(files):
    for n, d in (("a", lead), ("b", tail)):
        p = os.path.join(D, f"sil{k}{n}.wav"); subprocess.run(["ffmpeg", "-y", "-loglevel", "error", "-f", "lavfi", "-i", "anullsrc=r=%d:cl=mono" % RATE + "", "-t", str(d), p], check=True)
    parts += [os.path.join(D, f"sil{k}a.wav"), w, os.path.join(D, f"sil{k}b.wav")]
open(lst, "w").write("".join(f"file '{p}'\n" for p in parts))
subprocess.run(["ffmpeg", "-y", "-loglevel", "error", "-f", "concat", "-safe", "0", "-i", lst, "-ac", "1", "-c:a", "libmp3lame", "-b:a", "56k", sys.argv[2]], check=True)
json.dump(dict(total=round(t, 3), voice=os.environ.get("VOICE_NOTE", "Piper TTS (MIT), voice en_US-ljspeech-high (LJ Speech dataset, public domain)"), segments=out), open(sys.argv[3], "w"), indent=1)
print(round(t, 1), "s", len(out), "segments")
