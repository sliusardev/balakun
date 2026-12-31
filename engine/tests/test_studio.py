"""Ролі, словник людини, переозвучення речення, музика."""
import io

import numpy as np
import pytest
import soundfile as sf

from balakun import mix
from balakun import text as T

A = T.ACUTE
W, M = "Жіноче сопрано · доросле · тепле", "Чоловічий баритон · молодий · рівний"


def said(text, roles=()):
    return [(p.role, p.text) for p in T.plan(text, roles=roles)]


def test_plan_points_into_the_source():
    source = "Перше 😀 *речення*. Друге!\r\n\r\n— «Третє», — сказав він.\r\n{Вовк: Хто там?} — проревів вовк."
    pieces = T.plan(source, roles=["вовк"])
    assert [source[p.start:p.end] for p in pieces] == [
        "Перше 😀 *речення*.", "Друге!", "— «Третє», — сказав він.", "Хто там?", "— проревів вовк."]
    assert [p.role for p in pieces] == [None, None, None, "вовк", None]
    assert [p.pause for p in pieces] == [0.15, 0.5, 0.5, 0.15, 0.0]


def test_role_lines_only_for_known_roles():
    assert said("Вовк: Хто там?\nУвага: мокра підлога.", ["вовк"]) == [("вовк", "Хто там?"), (None, "Увага: мокра підлога.")]
    assert said(f"— За{A}йчик: Це я! І мишка.", ["зайчик"]) == [("зайчик", "Це я!"), ("зайчик", "І мишка.")]


def test_unknown_name_in_braces_is_not_read():
    assert said("{Лисиця: Впусти мене!}") == [("лисиця", "Впусти мене!")]


def test_mark_keeps_roles(engine):
    text = "Вовк: Старий замок.\n{Зайчик: Це мій дім!} — сказав зайчик."
    marked, doubts = engine.mark(text, roles=["вовк"])
    assert marked.replace(A, "") == text and marked.startswith("Вовк: Стари") and "{Зайчик: " in marked
    assert all(marked[s:e].strip() == marked[s:e] for s, e in doubts)


def test_own_words(engine):
    marked = lambda text, words: engine.mark(text, words=words)[0].replace(A, "+")
    assert marked("Мавринка спить.", [f"маври{A}нка"]).startswith("Маври+нка")
    assert marked("Мавринка спить.", [f"ма{A}вринка"]).startswith("Ма+вринка")
    assert marked("Бачу Мавринку з Мавринкою.", [f"ма{A}вринка"]) == "Ба+чу Ма+вринку з Ма+вринкою."
    assert marked("Маври+нка спить.", [f"ма{A}вринка"]).startswith("Маври+нка")
    # відоме слово від сусіда в словнику не залежить
    assert marked("Дорога далека.", [f"до{A}рогі"]) == marked("Дорога далека.", [])


def test_ambiguous(engine):
    assert engine.stress.ambiguous("Замок") and engine.stress.ambiguous("мене")
    assert not engine.stress.ambiguous("зайчик") and not engine.stress.ambiguous("Мавринка")


def test_only_changed_sentence_is_synthesized_again(engine, tmp_path):
    calls, real = [], engine._speak
    engine._speak = lambda *a: calls.append(a) or real(*a)
    try:
        say = lambda text, **k: engine.speak(text, W, tmp_path / "a.wav", cache=tmp_path / "c", **k)
        parts = say("Зайчик біжить. Вовк спить. Зайчик біжить.")
        assert len(calls) == 2 and [p[4] for p in parts] == ["Зайчик біжить.", "Вовк спить.", "Зайчик біжить.#2"]
        assert parts[0][2] == 0 and parts[0][3] < parts[1][2] < parts[1][3] < parts[2][2]
        calls.clear()
        say("Зайчик біжить. Вовк спить міцно. Зайчик біжить.")
        assert len(calls) == 1
        calls.clear()
        slow = say("Зайчик біжить. Вовк спить. Зайчик біжить.", manners={"Зайчик біжить.#2": {"speed": 0.8}})
        assert len(calls) == 1
        assert slow[0][3] == parts[0][3] and slow[2][3] - slow[2][2] > 1.1 * (parts[2][3] - parts[2][2])
    finally:
        engine._speak = real


def pitch(wave):
    """Висота голосу по кадрах через автокореляцію."""
    out = []
    for i in range(0, len(wave) - 1200, 600):
        x = wave[i:i + 1200] - wave[i:i + 1200].mean()
        if (x ** 2).mean() < 1e-3:
            continue
        c = np.correlate(x, x, "full")[1199:]
        k = 50 + int(np.argmax(c[50:400]))
        if c[k] > 0.6 * c[0]:
            out.append(24000 / k)
    return np.log2(out)


def test_manner_changes_melody(engine, tmp_path):
    text = "Маленький зайчик весело біжить широкою зеленою галявиною."

    def spread(**manner):
        p = pitch(engine.synthesize(text, W, manners={text: manner}))
        return np.percentile(p, 85) - np.percentile(p, 15), np.median(p)
    calm, normal, lively = spread(lively=0.5), spread(), spread(lively=1.5)
    assert calm[0] < normal[0] < lively[0]
    assert spread(pitch=1.15)[1] > normal[1] + 0.1


def test_roles_use_their_voices_and_same_loudness(engine, tmp_path):
    parts = engine.speak("Оповідач говорить спокійно.\nВовк: Хто живе в рукавичці?", W, tmp_path / "a.wav", roles={"Вовк": M})
    wave, rate = sf.read(tmp_path / "a.wav")
    a, b = (wave[int(p[2] * rate):int(p[3] * rate)] for p in parts)
    assert np.median(pitch(a)) > np.median(pitch(b)) + 0.3
    loud = lambda x: np.sqrt((x[abs(x) > 0.01] ** 2).mean())
    assert 0.7 < loud(a) / loud(b) < 1.4


def test_music_is_quieter_under_voice(tmp_path):
    t = np.arange(44100 * 8) / 44100
    sf.write(tmp_path / "m.wav", 0.3 * np.stack([np.sin(2 * np.pi * 220 * t), np.sin(2 * np.pi * 330 * t)], 1), 44100)
    voice = 0.2 * np.sin(2 * np.pi * 1000 * np.arange(24000 * 6) / 24000).astype(np.float32)
    times = mix.write(tmp_path / "o.wav", lambda: iter([(voice, 3.0), (voice, 0.0)]), 0.14, {"file": str(tmp_path / "m.wav"), "below": 20})
    wave, rate = sf.read(tmp_path / "o.wav")
    assert rate == 48000 and wave.shape[1] == 2 and times[0][0] == 2.5 and np.abs(wave).max() < 1

    def low(a, b):  # лише музика, без голосу на 1000 Гц
        x = np.abs(np.fft.rfft(wave[int(a * rate):int(b * rate), 0]))
        return x[int(200 * (b - a)):int(400 * (b - a))].max() / (b - a) / rate * 2
    under, gap = low(4, 7), low(times[0][1] + 1, times[1][0] - 1)
    assert 0.01 < under < 0.03 and gap > 1.8 * under
    assert np.abs(wave[-100:]).max() < 0.002


def test_music_loops_without_a_jump(tmp_path):
    t = np.arange(48000 * 5) / 48000
    sf.write(tmp_path / "m.wav", 0.3 * np.sin(2 * np.pi * 100 * t), 48000)
    x = mix.Music(tmp_path / "m.wav").take(48000 * 20)
    assert np.abs(np.diff(x[:, 0])).max() < 0.01


def test_roles_need_no_voice_in_memory():
    out = io.BytesIO()
    with pytest.raises(ValueError):
        mix.write(out, lambda: iter([(np.zeros(10, np.float32), 0)]), 0.1, {"file": io.BytesIO(sf_silence())})


def sf_silence():
    b = io.BytesIO()
    sf.write(b, np.zeros(48000), 48000, format="WAV")
    return b.getvalue()
