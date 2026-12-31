import numpy as np
import pytest

from balakun import clone


def tone(seconds, rate, level=0.2):
    t = np.arange(int(seconds * rate)) / rate
    return (level * np.sin(2 * np.pi * 220 * t) * (1 + np.sin(2 * np.pi * 3 * t)) / 2).astype(np.float32)


def test_resample_keeps_pitch_and_length():
    for rate in (8000, 16000, 44100, 48000):
        y = clone.resample(np.sin(2 * np.pi * 440 * np.arange(rate * 2) / rate), rate)
        assert len(y) == 2 * clone.RATE
        assert np.abs(y[2400:-2400] - np.sin(2 * np.pi * 440 * np.arange(48000) / 24000)[2400:-2400]).max() < 0.01


def test_prepare_levels_trims_and_limits():
    quiet, loud = clone.prepare(tone(8, 44100, 0.03), 44100), clone.prepare(tone(8, 44100, 0.9), 44100)
    assert np.allclose(quiet, loud, atol=0.01)
    padded = np.concatenate([np.zeros(44100 * 3), tone(8, 44100), np.zeros(44100 * 3)])
    assert len(clone.prepare(padded, 44100)) / clone.RATE < 8.5
    assert len(clone.prepare(np.stack([tone(40, 24000)] * 2, 1), 24000)) == 30 * clone.RATE


def test_bad_recordings_are_explained():
    with pytest.raises(clone.BadRecording, match="не чути"):
        clone.prepare(np.zeros(240000, np.float32), 24000)
    with pytest.raises(clone.BadRecording, match="не чути"):
        clone.prepare(np.zeros(0, np.float32), 24000)
    with pytest.raises(clone.BadRecording, match="Замало"):
        clone.prepare(tone(2, 24000), 24000)


def test_cloned_voice_resembles_its_source(engine):
    weights = engine.models / "clone" / "voice_encoder.pt"
    if not weights.exists():
        pytest.skip("немає voice_encoder.pt")
    text = "Одного разу маленький зайчик загубив свою рукавичку і пішов шукати її по всьому лісу. Він дуже засмутився."
    voices = list(engine.voices)[::9]
    vectors = [clone.encode(clone.prepare(engine.synthesize(text, v), clone.RATE), weights) for v in voices]
    for i, vector in enumerate(vectors):
        near = [vector @ engine.voices[v] / np.linalg.norm(vector) / np.linalg.norm(engine.voices[v]) for v in voices]
        assert np.argmax(near) == i
    assert len(engine.synthesize("Привіт!", vectors[0])) > 5000
