"""Turns the text from collect_corpus.py into Resources/model.bin.
Usage: train.py <corpus dir> <output> [shards to use].

Per language the file holds, all numbers little-endian:
  four UInt32 sizes: alphabet bytes, trigrams, words, links;  the alphabet in UTF-8
  trigrams  UInt8  cost of each letter given the two before it
  words     UInt32 hashes, sorted, then a UInt8 cost for each
  links     UInt32 hashes, sorted, then an Int8 score for each: how much likelier than chance two words are side by side
Costs are -ln(p) in sixteenths, so lower means likelier."""
import collections, math, re, struct, sys
from concurrent.futures import ProcessPoolExecutor
from functools import lru_cache
from pathlib import Path
import numpy as np, pyarrow as pa

PUNCT = "',./;-!?():"
LETTERS = {"en": "abcdefghijklmnopqrstuvwxyz", "he": "אבגדהוזחטיךכלםמןנסעףפץצקרשת"}
EDGE = "',./;-!?():#0\"[]{}"
WORDS, LINKS = 30000, 12000

# Hebrew letters by the key they share with English. Used to find words that are real in both languages.
KEYS = dict(zip("qwertyuiopasdfghjkl;'zxcvbnm,./", "/'קראטוןםפשדגכעיחלךף,זסבהנמצתץ."))

# Everyday words that are rarer on web pages than in chats.
CHAT = {
    "en": "btw idk omg lol lmk imo tbh afaik asap fyi brb thx pls plz ty np nvm wtf rn ok yeah yep nope gonna wanna gotta kinda dunno bro dude "
          "npm pr prs api apis url json yaml repo env dev prod ui ux ci cd db sql css html js ts tsx jsx git ssh cli sdk llm gpt ai vs etc",
    "he": "אחי אחותי סבבה יאללה וואלה חחח חחחח חחחחח תכלס בקיצור כאילו אשכרה מגניב באסה סתם נו טוב בסדר מה שלומך קורה ביי היי אהלן "
          "דוקר סטארטאפ באג פיצ'ר לינק קוד",
}

def normalise(token):
    token = re.sub(r"[\u0591-\u05bd\u05bf-\u05c7]", "", token.lower())
    for a, b in (("׳", "'"), ("’", "'"), ("‘", "'"), ("״", '"'), ("“", '"'), ("”", '"'), ("־", "-"), ("–", "-"), ("…", ".")):
        token = token.replace(a, b)
    return token

def is_word(text, lang): return 0 < len(text) <= 30 and all(c in LETTERS[lang] or c in "'-" for c in text)

def lines(path):
    with pa.input_stream(str(path), compression="zstd") as f:
        rest = b""
        while block := f.read(1 << 24):
            *whole, rest = (rest + block).split(b"\n")
            for line in whole: yield line.decode("utf8", "ignore")

def repeated(counts):
    """Whatever turns up once in a whole shard is mostly typos, and most of the data."""
    return collections.Counter({k: n for k, n in counts.items() if n > 1})

def count_tokens(path):
    raw = collections.Counter()
    for line in lines(path): raw.update(line.split())
    tokens, lang = collections.Counter(), path.name[:2]
    for token, n in raw.items():
        token = normalise(token) if len(token) <= 40 else ""
        if len(token) <= 30 and any(c in LETTERS[lang] for c in token): tokens[token] += n
    return repeated(tokens)

def count_links(path, twins):
    """Neighbours of the words that are real in both languages; punctuation between two words separates them."""
    lang, links = path.name[:2], collections.Counter()
    @lru_cache(1 << 21)
    def parse(token):
        word = normalise(token).strip(EDGE)
        return (word if is_word(word, lang) else None), token[-1] in ".!?:;,)"
    for line in lines(path):
        before = None
        for token in line.split():
            word, ends = parse(token)
            if word and before and (word in twins or before in twins): links[before, word] += 1
            before = None if ends else word
    return repeated(links)

def word_counts(tokens, lang):
    words = collections.Counter()
    for token, n in tokens.items():
        core = token.strip(EDGE)
        if is_word(core, lang): words[core] += n
    return words

def find_twins(words):
    """Words whose keys also spell a word in the other language, where neither is too rare to matter."""
    totals = {lang: sum(words[lang].values()) for lang in words}
    rate = {lang: {w: n / totals[lang] for w, n in words[lang].items()} for lang in words}
    out = {"en": set(), "he": set()}
    for en, p in rate["en"].items():
        he = "".join(KEYS.get(c, c) for c in en).strip(EDGE)
        q = rate["he"].get(he, 0)
        if min(p, q) > 1e-6 and max(p, q) / min(p, q) < 3000: out["en"].add(en); out["he"].add(he)
    return out

def trigram_costs(tokens, alphabet):
    index, size = {c: i for i, c in enumerate(alphabet)}, len(alphabet)
    tri = np.zeros((size,) * 3)
    for token, n in tokens.items():
        if n < 2: continue
        a = b = 0
        for c in [index.get(c, index["0" if c.isdigit() else "#"]) for c in token] + [1]:
            tri[a, b, c] += n
            a, b = b, c
    tri *= min(1, 2e6 / tri.sum())
    def smooth(counts, lower):
        seen, kinds = counts.sum(-1, keepdims=True), (counts > 0).sum(-1, keepdims=True)
        return np.where(seen > 0, (counts + kinds * lower) / np.maximum(seen + kinds, 1e-12), lower)
    one = tri.sum((0, 1)) + 0.5
    return -np.log(smooth(tri, smooth(tri.sum(0), (one / one.sum())[None])[None]))

def link_scores(links, words):
    total, scored = sum(words.values()), []
    for (a, b), n in links.items():
        if n < 4 or not words[a] or not words[b]: continue
        chance = words[a] * words[b] / total
        score = max(-1, min(6, math.log((n + 0.5) / (chance + 0.5))))
        scored.append((n * abs(score), f"{a} {b}", score))
    return {pair: score for _, pair, score in sorted(scored, reverse=True)[:LINKS]}

def fnv(text):
    h = 0x811C9DC5
    for byte in text.encode(): h = (h ^ byte) * 0x01000193 & 0xFFFFFFFF
    return h

def table(values, kind, low, high):
    rows = sorted({fnv(k): v for k, v in values.items()}.items())
    numbers = np.clip(np.rint(np.array([v for _, v in rows]) * 16), low, high)
    return np.array([h for h, _ in rows], "<u4").tobytes() + numbers.astype(kind).tobytes(), len(rows)

def pack(lang, tokens, words, links):
    alphabet = "^$#0" + LETTERS[lang] + PUNCT
    total = sum(words.values())
    for word in map(normalise, CHAT[lang].split()): words[word] = max(words[word], total // 20000)
    grams = np.clip(np.rint(trigram_costs(tokens, alphabet) * 16), 0, 255).astype("u1").ravel()
    word_table, n_words = table({w: -math.log(n / total) for w, n in words.most_common(WORDS)}, "u1", 0, 255)
    link_table, n_links = table(link_scores(links, words), "i1", -128, 127)
    print(f"{lang}: {total / 1e6:.0f}M words read, {n_words} words and {n_links} links kept")
    return struct.pack("<4I", len(alphabet.encode()), len(grams), n_words, n_links) + alphabet.encode() + grams.tobytes() + word_table + link_table

if __name__ == "__main__":
    corpus, out, most = Path(sys.argv[1]), Path(sys.argv[2]), int(sys.argv[3]) if len(sys.argv) > 3 else None
    shards = {lang: sorted(corpus.glob(f"{lang}.*.zst"))[:most] for lang in LETTERS}
    def merged(results):
        whole = collections.Counter()
        for part in results: whole.update(part)
        return whole
    with ProcessPoolExecutor(8) as pool:
        tokens = {lang: merged(pool.map(count_tokens, paths)) for lang, paths in shards.items()}
        words = {lang: word_counts(tokens[lang], lang) for lang in tokens}
        twins = find_twins(words)
        links = {lang: merged(pool.map(count_links, paths, [twins[lang]] * len(paths))) for lang, paths in shards.items()}
    out.write_bytes(b"".join(pack(lang, tokens[lang], words[lang], links[lang]) for lang in ("en", "he")))
    print(out, out.stat().st_size // 1024, "KB")
