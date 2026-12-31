"""Наголоси без PyTorch.

Повторює ukrainian-word-stress (словник + морфологія Stanza + нейронний
ukrainian-accentor) на ONNX-копіях тих самих моделей.
"""
import json
import re
from pathlib import Path

import marisa_trie
import numpy as np
import onnxruntime as ort

from .stress_tags import TAGS, decompress_tags
from .text import ACUTE, VOWELS

_NUMERIC = re.compile(r"^[\d]+([,\.]+[\d]+)*[,\.]*$")
_UNK = 1

# Займенники, на яких словник вагається: без прийменника наголос на кінці
# (мене́, того́), після прийменника на першому складі (до ме́не, у то́му).
_SHIFTING = {"мене", "тебе", "себе", "того", "цього", "тому", "цьому", "кого", "чого", "чому"}
_FIXED = {"коли": [4], "його": [4], "йому": [4], "її": [2], "була": [4], "було": [4], "були": [4],
          "мені": [4], "усі": [3], "усіх": [3], "усім": [3], "самі": [4], "сама": [4], "само": [4], "також": [4],
          "одного": [4], "нічого": [4], "дякую": [2], "знайди": [6], "жила": [4], "жило": [4], "жили": [4],
          "мала": [4], "висів": [4], "шумів": [4], "дорогу": [4], "висіла": [4], "висіло": [4], "висіли": [4],
          "їй": [1], "їм": [1]}
_PREPOSITIONS = set("у в на до від од з із зі зо за без для про при по під над перед через біля коло "
                    "після крім проти серед між о об к ік поза попри заради навколо замість щодо".split())


def session(path, threads=0):
    o = ort.SessionOptions()
    o.intra_op_num_threads = threads
    o.log_severity_level = 3
    return ort.InferenceSession(str(path), o, providers=["CPUExecutionProvider"])


def load_rules(path):
    """Вбудовані наголоси: {слово: (місце, завжди)} і [(основа, місце або None, завжди)]."""
    words, stems = {}, []
    for line in Path(path).read_text(encoding="utf-8").splitlines():
        if line.startswith("#") or ":" not in line:
            continue
        for rule in line.split(":", 1)[1].split():
            always, rule = rule.startswith("!"), rule.lstrip("!")
            stem, at = rule.rstrip("*>").replace(ACUTE, ""), rule.find(ACUTE)
            if rule[-1] in "*>":
                stems.append((stem, at if at > 0 else None, always))
            else:
                words[stem] = (at, always)
    return words, stems


def syllables(word):
    return sum(c in VOWELS for c in word.lower())


def split_marks(text):
    """Прибирає знаки наголосу. Повертає чистий текст і позиції, після яких вони стояли."""
    out, marks = [], set()
    for ch in text:
        if ch == ACUTE:
            marks.add(len(out))
        else:
            out.append(ch)
    return "".join(out), marks
_ONCE_UPON = re.compile(r"\b(жил[аои])\s*[-\u2013\u2014]\s*(бул[аои])\b", re.I)


class Stressifier:
    def __init__(self, folder):
        folder = Path(folder)
        d = json.loads((folder / "stanza.json").read_text(encoding="utf-8"))
        a = json.loads((folder / "accentor.json").read_text(encoding="utf-8"))
        ids = lambda units: {u: i for i, u in enumerate(units)}
        self.units = ids(d["tokenize"]["units"])
        p = d["pos"]
        self.words, self.pretrained = ids(p["words"]), ids(p["pretrained"])
        self.fwd, self.bwd = ids(p["forward_chars"]), ids(p["backward_chars"])
        self.upos, self.feats = p["upos"], p["feats"]
        self.start, self.end = p["charlm_start"], p["charlm_end"]
        self.acc_chars, self.acc_len = a["chars"], a["length"]
        self.rules, self.stems = load_rules(Path(__file__).with_name("stresses.txt"))
        self.trie = marisa_trie.BytesTrie()
        self.trie.load(str(folder / "stress.trie"))
        self.tok = session(folder / "tokenize.onnx", 1)
        self.pos = session(folder / "pos.onnx")
        self.acc = session(folder / "accentor.onnx", 1)

    # --- Stanza -----------------------------------------------------------
    def tokenize(self, text):
        """[(початок, кінець)] по реченнях."""
        n = len(text)
        if not n:
            return []
        units = np.array([[self.units.get(c, _UNK) for c in text]], np.int64)
        feats = np.array([[[c == " ", c.isupper(), bool(_NUMERIC.match(c)), i == n - 1, i == 0]
                           for i, c in enumerate(text)]], np.float32)
        labels = self.tok.run(None, {"units": units, "feats": feats})[0][0].copy()
        labels[-1] = 2
        sents, cur, start = [], [], 0
        for i, lab in enumerate(labels):
            if lab:
                s = start
                while s <= i and text[s] == " ":
                    s += 1
                if s <= i:
                    cur.append((s, i + 1))
                start = i + 1
                if lab in (2, 4) and cur:
                    sents.append(cur)
                    cur = []
        return sents + ([cur] if cur else [])

    def _chars(self, words, vocab, backward):
        if backward:
            words = [w[::-1] for w in reversed(words)]
        seq, offs = [self.start], []
        for w in words:
            seq.extend(w)
            seq.append(self.end)
            offs.append(len(seq) - 1)
        if backward:
            offs.reverse()
        return np.array([[vocab.get(c, _UNK) for c in seq]], np.int64), np.array(offs, np.int64)

    def tag(self, words):
        fc, fo = self._chars(words, self.fwd, False)
        bc, bo = self._chars(words, self.bwd, True)
        upos, feats = self.pos.run(None, {
            "word": np.array([[self.words.get(w.lower(), _UNK) for w in words]], np.int64),
            "pretrained": np.array([[self.pretrained.get(w.lower().replace(" ", "\xa0"), _UNK) for w in words]], np.int64),
            "forward_chars": fc, "forward_offsets": fo, "backward_chars": bc, "backward_offsets": bo})
        res = []
        for t in range(len(words)):
            tags = {f"upos={self.upos[upos[0, t]]}"}
            for k, (name, values) in enumerate(self.feats):
                v = feats[0, t, k]
                if v >= 4:
                    tags.add(f"{name}={values[v]}")
            res.append(tags)
        return res

    # --- словник і нейронна підказка ----------------------------------------
    def _lookup(self, word):
        for w in (word, word.lower(), word.title()):
            if w in self.trie:
                return self._parse(self.trie[w][0])
        return []

    def known(self, word):
        return bool(self._lookup(word))

    def ambiguous(self, word):
        """Наголос залежить від значення: замок, мука. Такі слова не можна запам'ятати раз і назавжди."""
        word = word.replace(ACUTE, "").replace("’", "'").replace("ʼ", "'").lower()
        return word in _SHIFTING or len({tuple(a[:1]) for _, a in self._lookup(word)}) > 1

    @staticmethod
    def _parse(value):
        rec, pos = TAGS["Record-separator"], TAGS["POS-separator"]
        if rec not in value:
            return [([], [int(b) for b in value])]
        out = []
        for item in value.split(rec):
            if item:
                accents, _, tags = item.partition(pos)
                out.append((decompress_tags(tags), [int(b) for b in accents]))
        return out

    def _preferred(self, word, entries, always=False):
        """Вбудований наголос. Без always лише вибирає між варіантами, які дає словник."""
        rule = self.rules.get(word)
        for stem, at, sure in () if rule else self.stems:
            if word.startswith(stem):
                rule = at or next((i + 1 for i in range(len(stem), len(word)) if word[i] in VOWELS), 0), sure
                break
        if not rule or (always and not rule[1]):
            return []
        return [rule[0]] if rule[1] or any(rule[0] in a for _, a in entries) else []

    @staticmethod
    def _choose(entries, tags):
        if len(entries) == 1:
            return entries[0][1]
        fits = [a for t, a in entries if all(x in tags for x in t)]
        return fits[0] if fits and all(a == fits[0] for a in fits) else []

    def _guess(self, word):
        """Позиція наголосу для слова, якого немає у словнику."""
        ids = [self.acc_chars.get(c, _UNK) for c in word.lower()][:self.acc_len]
        ids += [0] * (self.acc_len - len(ids))
        if syllables(word) == 1:
            return [next(i + 1 for i, c in enumerate(word) if c.lower() in VOWELS)]
        i = int(self.acc.run(None, {"chars": np.array([ids], np.int64)})[0][0])
        return [i + 1] if i < len(word) and word[i].lower() in VOWELS else []

    @staticmethod
    def _one(word, accents):
        """Словник інколи дає рівноправні варіанти (ко́шту́є): вголос звучить один, перший.
        Довгі складені слова мають справді два наголоси."""
        return accents if syllables(word) >= 6 else accents[:1]

    def _common(self, word, previous):
        if word in _FIXED:
            return _FIXED[word]
        if word in _SHIFTING:
            vowels = [i + 1 for i, c in enumerate(word) if c in VOWELS]
            return [vowels[0] if previous in _PREPOSITIONS else vowels[-1]]
        return None

    def analyze(self, text):
        """Повертає текст з наголосами і місця слів, у наголосі яких програма не певна."""
        plain, marks = split_marks(text)
        for m in _ONCE_UPON.finditer(plain):  # «жила́-була́», а не «жи́ла-була́»
            for g in (1, 2):
                if not any(m.start(g) < x <= m.end(g) for x in marks):
                    marks.add(m.end(g))
        inserts, doubts = set(marks), []
        for sent in self.tokenize(plain):
            words = [plain[s:e] for s, e in sent]
            tags = None

            def known(word, k):
                nonlocal tags
                entries = self._lookup(word)
                if len(entries) > 1 and tags is None:
                    tags = self.tag(words)
                chosen = self._choose(entries, tags[k] if tags else ()) if entries else []
                return chosen if len(chosen) == 1 else self._preferred(word.lower(), entries) or chosen

            for k, (s, e) in enumerate(sent):
                w = words[k].replace("’", "'").replace("ʼ", "'")
                if not syllables(w) or any(s < m <= e for m in marks):
                    continue
                accents = (self._common(w.lower(), words[k - 1].lower() if k else "")
                           or self._preferred(w.lower(), (), always=True) or known(w, k))
                if accents:
                    inserts.update(s + a for a in self._one(w, accents))
                    if len(accents) > 1 and syllables(w) < 6:
                        doubts.append((s, e))
                    continue
                for m in re.finditer(r"[^\W\d_]+(?:'[^\W\d_]+)*", w):
                    n = syllables(m[0])
                    if not n:
                        continue
                    # частини «жила-була», «жовто-чорний» теж шукаємо у словнику
                    part = known(m[0], k) if m[0] != w else []
                    if not part:
                        part = self._guess(m[0])
                        if n > 1:
                            doubts.append((s + m.start(), s + m.end()))
                    inserts.update(s + m.start() + a for a in self._one(m[0], part))
        shift, moved, out = 0, [0] * (len(plain) + 1), []
        for i in range(len(plain) + 1):
            if i in inserts:
                out.append(ACUTE)
                shift += 1
            moved[i] = i + shift
            if i < len(plain):
                out.append(plain[i])
        # знак стоїть після голосної, тож кінець слова рахуємо разом із ним
        return "".join(out), [(moved[s], moved[e]) for s, e in doubts]

    def __call__(self, text):
        return self.analyze(text)[0]
