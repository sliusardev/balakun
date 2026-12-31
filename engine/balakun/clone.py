"""Голос із запису: 256 чисел, які HolosTTS приймає замість готового голосу.

Граф енкодера лежить у програмі, а ваги читаємо з офіційного voice_encoder.pt без PyTorch.
"""
import pickle
import zipfile
from collections import OrderedDict
from pathlib import Path

import numpy as np

RATE = 24000
HERE = Path(__file__).parent / "clone_model"
MIN_SECONDS, MAX_SECONDS = 5, 30
LEVEL = 10 ** (-23 / 20)  # за такої гучності вектор найближчий до готових голосів


class BadRecording(ValueError):
    """Запис не підходить. Текст помилки бачить людина."""


class _Weights(pickle.Unpickler):
    """Читає лише числові масиви. Будь-який інший об'єкт у файлі є помилкою."""

    def __init__(self, archive, root):
        super().__init__(archive.open(f"{root}/data.pkl"))
        self.archive, self.root = archive, root

    def find_class(self, module, name):
        if (module, name) == ("collections", "OrderedDict"):
            return OrderedDict
        if (module, name) == ("torch._utils", "_rebuild_tensor_v2"):
            return self._tensor
        if module == "torch" and name == "FloatStorage":
            return np.float32
        if module == "torch" and name == "LongStorage":
            return np.int64
        raise pickle.UnpicklingError(f"Неочікуваний об'єкт {module}.{name}")

    def persistent_load(self, pid):
        _, kind, key, _, _ = pid
        return np.frombuffer(self.archive.read(f"{self.root}/data/{key}"), kind)

    @staticmethod
    def _tensor(storage, offset, size, stride, *_):
        view = np.lib.stride_tricks.as_strided(storage[offset:], size, [s * storage.itemsize for s in stride])
        return np.ascontiguousarray(view)


def read_weights(path):
    with zipfile.ZipFile(path) as z:
        root = next(n for n in z.namelist() if n.endswith("/data.pkl")).rsplit("/", 1)[0]
        state = _Weights(z, root).load()
    state = state.get("state_dict", state)
    return {k.removeprefix("module."): v for k, v in state.items() if isinstance(v, np.ndarray)}


def resample(wave, rate, target=RATE):
    if rate == target:
        return wave.astype(np.float32)
    pad = rate // 10  # тиша по краях, щоб кінець запису не загорнувся на початок
    x = np.pad(wave, pad)
    n = int(np.ceil(len(x) / rate)) * rate  # ціла кількість секунд: точне відношення частот
    spectrum = np.fft.rfft(x, n)
    m = n // rate * target
    out = np.zeros(m // 2 + 1, spectrum.dtype)
    k = min(len(out), len(spectrum))
    out[:k] = spectrum[:k]
    y = np.fft.irfft(out, m) * (m / n)
    start = round(pad * target / rate)
    return y[start:start + round(len(wave) * target / rate)].astype(np.float32)


def mel(wave):
    """Те саме, що torchaudio MelSpectrogram(16000, 2048, 1200, 300, n_mels=80) з HolosTTS."""
    window = np.zeros(2048)
    window[424:1624] = 0.5 - 0.5 * np.cos(2 * np.pi * np.arange(1200) / 1200)
    frames = np.lib.stride_tricks.sliding_window_view(np.pad(wave, 1024, mode="reflect"), 2048)[::300]
    power = np.abs(np.fft.rfft(frames * window, axis=1)) ** 2
    m = (np.log(1e-5 + power @ np.load(HERE / "mel_filters.npy")) + 4) / 4
    return m[:len(m) - len(m) % 2].T[None].astype(np.float32)


def prepare(wave, rate):
    """Моно 24 кГц без тиші по краях, не довше 30 секунд, однакової гучності."""
    if wave.ndim > 1:
        wave = wave.mean(1)
    wave = resample(wave[:rate * 300], rate)
    step = RATE // 50
    loud = np.sqrt(np.mean(wave[:len(wave) // step * step].reshape(-1, step) ** 2, 1))
    top = np.percentile(loud, 95) if len(loud) else 0
    if not top >= 0.003:
        raise BadRecording("У записі майже нічого не чути. Запишіть голос гучніше або ближче до мікрофона.")
    speech = np.flatnonzero(loud > top * 0.1)
    wave = wave[max(0, speech[0] - 5) * step:(speech[-1] + 6) * step]
    if len(speech) * step < MIN_SECONDS * RATE:
        raise BadRecording(f"Замало мовлення: треба щонайменше {MIN_SECONDS} секунд, а найкраще від 15 до {MAX_SECONDS}.")
    wave = wave[:MAX_SECONDS * RATE]
    return wave * (LEVEL / np.sqrt(np.mean(wave ** 2)))


def encode(wave, weights_path):
    import onnxruntime as ort
    weights = read_weights(weights_path)
    options = ort.SessionOptions()
    options.log_severity_level = 3
    graph = (HERE / "graph.onnx").read_bytes()
    names = [n for n in weights if n.encode() in graph and weights[n].size > 64]
    values = [ort.OrtValue.ortvalue_from_numpy(weights[n]) for n in names]
    options.add_external_initializers(names, values)
    session = ort.InferenceSession(graph, options, providers=["CPUExecutionProvider"])
    m = mel(wave)
    return session.run(None, {"mel": m, "mel_cropped": m})[0].reshape(-1).astype(np.float32)
