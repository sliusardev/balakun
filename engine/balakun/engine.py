"""Текст -> мовлення: числа словами, наголоси, фонеми, HolosTTS."""
import collections
import dataclasses
import hashlib
import io
import re
import tempfile
from pathlib import Path

import numpy as np
import soundfile as sf
from holos_onnx import HolosTTS
from ipa_uk import ipa

from . import mix
from . import text as T
from .stress import Stressifier, syllables

RATE = 24000
_WORD = re.compile(rf"[^\W\d_]+(?:['’ʼ{T.ACUTE}]+[^\W\d_]*)*")


class Cancelled(Exception):
    pass


class _Tts(HolosTTS):
    """Голоси програма має власні, тож файл голосів моделі не потрібен."""

    liveliness = pitch = 1.0

    def _load_voices(self, filename):
        return {}

    def _encode(self, text, voice, speed):
        """Манера одного речення: ширша чи вужча мелодія та висота голосу."""
        e = super()._encode(text, voice, speed)
        voiced = e.f0 > 0
        if (self.liveliness, self.pitch) == (1.0, 1.0) or not voiced.any():
            return e
        middle = np.median(e.f0[voiced])
        f0 = np.where(voiced, middle * self.pitch * (np.maximum(e.f0, 1e-3) / middle) ** self.liveliness, e.f0)
        return dataclasses.replace(e, f0=f0.astype(np.float32))


class Engine:
    def __init__(self, models):
        self.models = Path(models)
        self._tts = self._stress = self._norm = None
        with np.load(Path(__file__).parent / "voices" / "voices.npz", allow_pickle=False) as z:
            self.voices = dict(zip(z["names"].astype(str).tolist(), z["values"].astype(np.float32)))

    # Моделі завантажуються в пам'ять, коли вперше потрібні
    @property
    def tts(self):
        if self._tts is None:
            self._tts = _Tts(self.models / "holos")
        return self._tts

    @property
    def stress(self):
        if self._stress is None:
            self._stress = Stressifier(self.models / "stress")
        return self._stress

    @property
    def norm(self):
        if self._norm is None:
            from lilnormalizer.onnx_infer import OnnxNormalizer
            self._norm = OnnxNormalizer(self.models / "norm", threads=4)
        return self._norm

    def words(self, sentence):
        """«5 яблук» -> «п'ять яблук». Речення без цифр і знаків не чіпаємо."""
        if not T.needs_normalizing(sentence):
            return sentence
        return self.norm.normalize(sentence)

    def apply_words(self, text, words):
        """Ставить наголоси зі словника людини. Де знак уже стоїть, нічого не міняє."""
        if not words:
            return text

        def fix(m):
            if T.ACUTE in m[0]:
                return m[0]
            at = self._own_stress(m[0].replace("’", "'").replace("ʼ", "'").lower(), words)
            return m[0][:at] + T.ACUTE + m[0][at:] if at else m[0]
        return _WORD.sub(fix, text)

    def _own_stress(self, word, words):
        if word in words:
            return words[word]
        # «Яри́нка» підказує й «Яри́нку», «Яри́нкою»: інша форма слова, якого немає у великому словнику
        if len(word) < 4 or self.stress.known(word):
            return None
        for own, at in words.items():
            stem = max(4, len(own) - 2)
            if at < stem <= len(own) and word[:stem] == own[:stem] and len(word) - stem <= 4 and not self.stress.known(own):
                return at
        return None

    def mark(self, text, progress=lambda done, total: None, cancelled=lambda: False, words=None, roles=()):
        """Текст для поля редагування: числа словами, наголоси, місця спірних слів."""
        words = own_words(words)
        lines, doubts, base = [], [], 0
        source = T.drop_markup(T.tidy(text), braces=False).split("\n")
        for n, line in enumerate(source):
            if cancelled():
                raise Cancelled()
            progress(n, len(source))
            marked, last = "", 0
            # імена мовців і дужки ролей лишаються, як є
            for _, s, e in T.runs(line, roles):
                marked += line[last:s]
                part, last = line[s:e], e
                if part.strip():
                    left, right = part[:len(part) - len(part.lstrip())], part[len(part.rstrip()):]
                    part = self.apply_words(" ".join(self.words(x) for x in T.split_sentences(part)), words)
                    part, found = _hide_single(*self.stress.analyze(part))
                    at = base + len(marked) + len(left)
                    doubts += [[at + a, at + b] for a, b in found]
                    part = left + part + right
                marked += part
            marked += line[last:]
            lines.append(marked)
            base += len(marked) + 1
        return "\n".join(lines), doubts

    def phonemes(self, sentence):
        return ipa(self.stress(T.finish(sentence)))

    def _speak(self, phonemes, voice, speed):
        try:
            return self.tts.generate(phonemes, voice=voice, speed=speed)
        except ValueError as e:
            if "max_frames" not in str(e):
                raise
        # понад 25 секунд за раз модель не вміє: ділимо біля середини по пробілу
        spaces = [i for i, c in enumerate(phonemes) if c == " "]
        if not spaces:
            raise ValueError("Задовге слово, його не можна озвучити.")
        cut = min(spaces, key=lambda i: abs(i - len(phonemes) // 2))
        return np.concatenate([self._speak(phonemes[:cut], voice, speed), self._speak(phonemes[cut + 1:], voice, speed)])

    def _style(self, voice):
        # голос: назва готового або 256 чисел власного
        style = self.voices.get(voice) if isinstance(voice, str) else np.asarray(voice, np.float32)
        if style is None or style.shape != (256,) or not np.isfinite(style).all():
            raise ValueError("Немає такого голосу.")
        return style

    def _sentence(self, text, style, speed, manner, cache, cancelled):
        """Звук одного речення. Незмінене речення бере готовим, тож переозвучується лише те, що виправили."""
        name = hashlib.sha1(repr((text, style.tobytes(), round(speed, 3), sorted(manner.items()))).encode()).hexdigest()
        file = cache and Path(cache) / (name + ".npy")
        if file and file.exists():
            return np.load(file).astype(np.float32)
        self.tts.liveliness, self.tts.pitch = manner.get("lively", 1.0), manner.get("pitch", 1.0)
        audio = [np.zeros(0, np.float32)]
        for part in T.split_long(T.clean(self.words(text))):
            if cancelled():
                raise Cancelled()
            ps = self.phonemes(part)
            if ps.strip(" .,!?:;-"):
                audio.append(self._speak(ps, style, min(1.6, max(0.5, speed * manner.get("speed", 1.0)))))
        wave = np.concatenate(audio)
        if file:
            file.parent.mkdir(parents=True, exist_ok=True)
            temp = file.with_suffix(".tmp")
            with open(temp, "wb") as f:
                np.save(f, wave.astype(np.float16))
            temp.replace(file)
        return wave

    def speak(self, text, voice, out, speed=1.0, sentence_pause=0.15, paragraph_pause=0.5, roles=None, words=None,
              manners=None, music=None, cache=None, progress=lambda done, total: None, cancelled=lambda: False):
        """Озвучує текст у файл out. Повертає речення: місце в тексті, час у записі та ключ манери."""
        styles = {None: self._style(voice)} | {T.role_key(n): self._style(v) for n, v in (roles or {}).items()}
        words, manners = own_words(words), manners or {}
        speed = min(1.3, max(0.7, float(speed)))
        pieces = T.plan(text, sentence_pause, paragraph_pause, styles.keys() - {None})
        if not pieces:
            raise ValueError("У тексті немає слів для озвучення.")
        with tempfile.TemporaryDirectory() as own:
            cache = cache or own
            seen, jobs, levels = collections.Counter(), [], {}
            for i, piece in enumerate(pieces):
                progress(i, len(pieces))
                if cancelled():
                    raise Cancelled()
                key = piece.text.replace(T.ACUTE, "")
                seen[key] += 1
                if seen[key] > 1:
                    key += f"#{seen[key]}"
                # роль без вибраного голосу читає оповідач
                style = styles.get(piece.role, styles[None])
                job = (self.apply_words(piece.text, words), style, speed, manners.get(key, {}), cache, cancelled)
                wave = self._sentence(*job)
                loud = wave[np.abs(wave) > 0.01]
                total, count, peak = levels.get(style.tobytes(), (0.0, 0, 0.0))
                levels[style.tobytes()] = (total + float((loud.astype(np.float64) ** 2).sum()), count + len(loud), max(peak, float(np.abs(wave).max(initial=0))))
                jobs.append((piece, key, job))
            progress(len(pieces), len(pieces))
            # Голоси мають різну гучність: підтягуємо ролі до основного
            power = {k: (t / n) ** 0.5 for k, (t, n, _) in levels.items() if n}
            main = power.get(styles[None].tobytes()) or max(power.values(), default=1.0)
            gains = {k: min(1.8, max(0.55, main / p)) for k, p in power.items()}
            peak = max((gains.get(k, 1.0) * p for k, (_, _, p) in levels.items()), default=0)
            scale = (0.95 if music is None else 0.8) / peak if peak > 0 else 1.0

            def waves():
                for piece, _, job in jobs:
                    if cancelled():
                        raise Cancelled()
                    yield self._sentence(*job) * (gains.get(job[1].tobytes(), 1.0) * scale), piece.pause
            times = mix.write(out, waves, main * scale, music)
        return [(p.start, p.end, a, b, key) for (p, key, _), (a, b) in zip(jobs, times)]

    def synthesize(self, text, voice, speed=1.0, sentence_pause=0.15, paragraph_pause=0.5, **rest):
        out = io.BytesIO()
        self.speak(text, voice, out, speed, sentence_pause, paragraph_pause, **rest)
        out.seek(0)
        return sf.read(out, dtype="float32")[0]


def own_words(words):
    """[«яри́нка»] -> {«яринка»: місце після наголошеної голосної}."""
    if isinstance(words, dict):
        return words
    return {w.replace(T.ACUTE, ""): w.index(T.ACUTE) for w in map(str.lower, words or []) if T.ACUTE in w}


def _hide_single(marked, doubts):
    """У словах з одного складу знак наголосу лише заважає читати."""
    out, removed, last = [], [], 0
    for m in re.finditer(rf"[^\W\d_]+(?:['’ʼ{T.ACUTE}]+[^\W\d_]*)*", marked):
        if syllables(m[0]) == 1 and T.ACUTE in m[0]:
            i = m.start() + m[0].index(T.ACUTE)
            out.append(marked[last:i])
            removed.append(i)
            last = i + 1
    out.append(marked[last:])
    fix = lambda p: p - sum(r < p for r in removed)
    return "".join(out), [(fix(s), fix(e)) for s, e in doubts]
