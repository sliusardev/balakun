import numpy as np
from pathlib import Path

import pytest

from balakun.engine import RATE, Cancelled


def plus(s):
    return s.replace("\u0301", "+")


@pytest.mark.parametrize("source, expected", [
    ("Старий замок стояв на горі.", "Стари+й за+мок стоя+в на горі+."),
    ("Коли сонце сіло, його не було.", "Коли+ со+нце сі+ло, його+ не було+."),
    ("Ходімо до мене. Він бачив мене.", "Ході+мо до ме+не. Він ба+чив мене+."),
    ("Жила-була дівчинка.", "Жила+-була+ ді+вчинка."),
    ("Жив-був пес.", "Жив-був пес."),
    ("Одного разу усі жили дружно.", "Одно+го ра+зу усі+ жили+ дру+жно."),
    ("Дякую, мені також нічого не треба.", "Дя+кую, мені+ тако+ж нічо+го не тре+ба."),
    ("Му+дрого слухай.", "Му+дрого слу+хай."),
    ("Замо+к на дверях.", "Замо+к на две+рях."),
    ("М’яч і п'ять ґудзиків.", "М’яч і п'ять ґу+дзиків."),
    ("— Ой, — сказав «зайчик».", "— Ой, — сказа+в «за+йчик»."),
])
def test_marks(engine, source, expected):
    assert plus(engine.mark(source)[0]) == expected


def test_numbers_become_words(engine):
    assert plus(engine.mark("Було 5 яблук.")[0]) == "Було+ п'ять я+блук."


def test_markup_does_not_break_numbers(engine):
    assert "яблук" in engine.mark("Було [сміх] 5 *яблук*.")[0].replace("\u0301", "")


def test_ready_stress_marks_are_kept(engine):
    source = "Стари+й замо+к, жи+ла-була+ мала+ Мавка+."
    assert plus(engine.mark(source)[0]) == source


def test_doubts_point_at_words(engine):
    text, doubts = engine.mark("Перший рядок.\nСтарий замок стоїть.")
    assert "замок" in [text[s:e].replace("\u0301", "") for s, e in doubts]


def test_marking_twice_changes_nothing(engine):
    once = engine.mark("Зайчик побіг у ліс.\n\nМама кличе його 3 рази.")[0]
    assert engine.mark(once)[0] == once


def test_all_voices_speak(engine):
    assert len(engine.voices) == 29
    for name in engine.voices:
        w = engine.synthesize("Привіт!", name)
        assert 0.3 < len(w) / RATE < 3 and np.isfinite(w).all()
        assert np.sqrt((w ** 2).mean()) > 0.02, name


def test_speed_and_pauses_change_length(engine):
    v = next(iter(engine.voices))
    size = lambda **k: len(engine.synthesize("Зайчик побіг у ліс. Вовк спав.", v, **k))
    assert size(speed=0.7) > size() * 1.2 > size(speed=1.3) * 1.3
    assert size(sentence_pause=1.15) - size() == pytest.approx(RATE, abs=1)


def test_very_long_sentence(engine):
    w = engine.synthesize("слово за словом " * 60, next(iter(engine.voices)))
    assert len(w) > 20 * RATE


def test_cancel_and_errors(engine):
    v = next(iter(engine.voices))
    with pytest.raises(Cancelled):
        engine.synthesize("Привіт.", v, cancelled=lambda: True)
    with pytest.raises(ValueError):
        engine.synthesize("...", v)
    with pytest.raises(ValueError):
        engine.synthesize("Привіт.", "нема такого")


@pytest.mark.parametrize("words", [
    "піти+ пра+вильний пра+вильного складни+й складно+го основні+ за+хідного гірськи+х твари+на твари+ною",
    "у+ряд у+рядом за+клад при+клад пере+клад ві+дділ ро+змір вихо+дить вихо+дили ди+хання викона+ння",
    "ві+рші ві+ршами пе+карська залиши+ти закінчи+ти закінчи+ли випа+док", "про+бував дя+куємо пого+дився ко+хана пустота+",
    "бери+ веди+ іди+ лети+ ходи+ говори+ пливи+ повтори+ зайди+ пусти+ пройди+ гони+ виси+ть вися+ть",
])
def test_built_in_stresses(engine, words):
    for word in words.replace("випа+док", "ви+падок").split():
        assert plus(engine.mark(word.replace("+", ""))[0]) == word


def test_every_built_in_word(engine):
    """Кожне слово з вбудованого словника читається з тим наголосом, який там записано."""
    from balakun import stress
    lines = Path(stress.__file__).with_name("stresses.txt").read_text(encoding="utf-8").splitlines()
    words = [w.lstrip("!") for line in lines if ":" in line and not line.startswith("#") for w in line.split(":")[1].split() if w[-1] not in "*>"]  # решта рядків: закінчення
    assert len(words) > 250
    by_meaning = {"си\u0301дячи", "сто\u0301ячи"}  # «їв сто́ячи», але «стоячи́ на ґанку»
    plain = lambda w: w.replace("\u0301", "")
    wrong = [(w, got) for w in words if w not in by_meaning and (got := engine.mark(plain(w))[0]) != w]
    assert not wrong


@pytest.mark.parametrize("text", [
    "Яка+ ти така+ весе+ла! Розкажи+ мені+ таку+ ка+зку, яку+ я люблю+.", "З тако+ю дру+жбою не пропаде+ш.",
    "Усе+ до+бре. Він усе+ зна+є. Усі+ прийшли+.", "Ді+ти бі+гали круго+м яли+нки.", "Учо+ра мого+ бра+та не було+ вдо+ма.",
    "Вона+ взяла+ кни+жку, а вони+ взяли+ хліб.", "Ніхто+ ніко+го не ба+чив, але+ кого+сь чу+ли.", "Вони+ пили+ чай.",
    "Коли+ вони+ прийшли+, було+ вже те+мно.", "Чому+ ти така+ сумна+ сього+дні?", "Скажи+ мені+, хто там живе+?",
])
def test_frequent_words_in_sentences(engine, text):
    assert plus(engine.mark(text.replace("+", ""))[0]) == text


def test_built_in_does_not_break_other_meanings(engine):
    marked = lambda s: plus(engine.mark(s)[0])
    assert marked("Це складно.") == "Це скла+дно."
    assert "зали+шу" in marked("Я залишу тебе.") or "залишу+" in marked("Я залишу тебе.")
