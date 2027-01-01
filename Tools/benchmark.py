"""Measures how often the first press of the shortcut gets a whole line right, next to simpler ways of doing it and to fixing as you type.
Usage: benchmark.py [runs per accident, default 40000].  Needs only Python and swiftc.

The sentences are everyday ones people wrote for Tatoeba (https://tatoeba.org, CC BY 2.0). The model was not trained on them.
Half were used to choose settings; this uses the other half. Tatoeba grows, so results move slightly over time."""
import bz2, hashlib, re, subprocess, sys, urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
WORK = ROOT / "build" / "benchmark"
ALLOWED = {"en": ("eng", r"[a-z0-9',.?! \-]+"), "he": ("heb", r"[א-ת0-9',.?! \-]+")}

def md5(text): return hashlib.md5(text.encode()).hexdigest()

def sentences(lang):
    """Lowercase and without a final full stop, the way people type in chats: capitals would make it too easy."""
    code, allowed = ALLOWED[lang]
    archive = WORK / f"{code}_sentences.tsv.bz2"
    if not archive.exists():
        print(f"Downloading {archive.name} from Tatoeba", flush=True)
        part = archive.with_suffix(".part")
        urllib.request.urlretrieve(f"https://downloads.tatoeba.org/exports/per_language/{code}/{archive.name}", part)
        part.rename(archive)
    found = set()
    with bz2.open(archive, "rt", encoding="utf8") as rows:
        for row in rows:
            text = re.sub(r"[.!]+$", "", row.rstrip("\n").split("\t")[2].lower().replace("’", "'"))
            if 2 <= len(text.split()) <= 14 and re.fullmatch(allowed, text): found.add(text)
    unseen = [s for s in found if int(md5(s), 16) % 2 == 0]
    return sorted(unseen, key=lambda s: md5(s + "x"))[:40000]

if __name__ == "__main__":
    WORK.mkdir(parents=True, exist_ok=True)
    for lang in ALLOWED: (WORK / f"{lang}.txt").write_text("\n".join(sentences(lang)), encoding="utf8")
    subprocess.run(["swiftc", "-O", "-parse-as-library", *map(str, sorted((ROOT / "Core").glob("*.swift"))), str(ROOT / "Tools/benchmark.swift"), "-o", str(WORK / "benchmark")], check=True)
    subprocess.run([WORK / "benchmark", ROOT / "Resources/model.bin", WORK / "en.txt", WORK / "he.txt", sys.argv[1] if len(sys.argv) > 1 else "40000"], check=True)
