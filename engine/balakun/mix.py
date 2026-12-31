"""Складає речення в один запис і підкладає тихішу музику."""
import numpy as np
import soundfile as sf

from .clone import RATE, resample

WIDE = 48000  # з музикою запис стерео й удвічі ширший за частотами
LEAD, TAIL, CROSS = 2.5, 4.0, 3.0
GAP = 1.2  # від такої паузи музика стає гучнішою


class Music:
    """Нескінченна музика: кінець плавно переходить у початок."""

    def __init__(self, path):
        with sf.SoundFile(path) as f:
            wave, rate = f.read(f.samplerate * 600, dtype="float32", always_2d=True), f.samplerate
        wave = np.stack([resample(wave[:, c % wave.shape[1]], rate, WIDE) for c in (0, 1)], 1)
        loud = np.flatnonzero(np.abs(wave).max(1) > 0.003)
        if not len(loud):
            raise ValueError("У файлі з музикою нічого не чути.")
        wave = wave[loud[0]:loud[-1] + 1]
        cross = min(int(CROSS * WIDE), len(wave) // 4)
        fade = np.sin(np.linspace(0, np.pi / 2, cross, dtype=np.float32))[:, None]
        body = wave[:len(wave) - cross].copy()
        self.first = body[:cross].copy()  # перший раз музика починається без переходу
        body[:cross] = body[:cross] * fade + wave[len(wave) - cross:] * fade[::-1]
        self.body, self.at = body, 0
        self.power = float(np.sqrt(np.mean(wave.astype(np.float64) ** 2)))

    def take(self, n):
        out = self.body[(self.at + np.arange(n)) % len(self.body)]
        if self.at < len(self.first):
            k = min(n, len(self.first) - self.at)
            out[:k] = self.first[self.at:self.at + k]
        self.at += n
        return out


def _envelope(times, total, quiet, loud):
    """Гучність музики 50 разів на секунду: під голосом тихо, у довгих паузах гучніше."""
    step = 50
    level = np.full(int(total * step) + 2, loud, np.float32)
    spans = []
    for a, b in times:
        if spans and a - spans[-1][1] < GAP:
            spans[-1][1] = b
        else:
            spans.append([a, b])
    for a, b in spans:
        level[max(0, int((a - 0.4) * step)):int((b + 0.3) * step)] = quiet
    k = step // 2 * 2 + 1  # плавно, за секунду
    smooth = np.convolve(np.pad(level, k // 2, mode="edge"), np.ones(k, np.float32) / k, "valid")
    t = np.arange(len(smooth)) / step
    smooth *= np.minimum(1, t / 1.0) * np.clip((total - t) / (TAIL - 0.5), 0, 1)
    return t, smooth


def write(out, waves, voice_power, music=None):
    """waves() видає (звук речення, пауза після нього). Повертає [(початок, кінець)] речень у секундах."""
    lead = 0 if music is None else int(LEAD * RATE)
    times, at = [], lead
    silence = lambda s: int(s * RATE)
    if music is None:
        with sf.SoundFile(out, "w", RATE, 1, format="WAV", subtype="PCM_16") as f:
            for wave, pause in waves():
                f.write(np.concatenate([wave, np.zeros(silence(pause), np.float32)]))
                times.append((at / RATE, (at + len(wave)) / RATE))
                at += len(wave) + silence(pause)
        return times
    for wave, pause in waves():
        times.append((at / RATE, (at + len(wave)) / RATE))
        at += len(wave) + silence(pause)
    total = at / RATE + TAIL
    track = Music(music["file"])
    level = voice_power / track.power * 10 ** (-min(40, max(6, float(music.get("below", 20)))) / 20)
    t, env = _envelope(times, total, level, level * 10 ** (7 / 20))
    pos = 0
    with sf.SoundFile(out, "w", WIDE, 2, format="WAV", subtype="PCM_16") as f:
        def put(voice):
            nonlocal pos
            for s in range(0, len(voice), WIDE * 10):  # частинами: книжка в пам'ять не вміститься
                part = voice[s:s + WIDE * 10]
                gain = np.interp((pos + np.arange(len(part))) / WIDE, t, env).astype(np.float32)
                f.write(np.clip(track.take(len(part)) * gain[:, None] + part[:, None], -1, 1))
                pos += len(part)
        put(np.zeros(lead * 2, np.float32))
        for wave, pause in waves():
            put(np.concatenate([resample(wave, RATE, WIDE), np.zeros(silence(pause) * 2, np.float32)]))
        put(np.zeros(int(TAIL * WIDE), np.float32))
    return times
