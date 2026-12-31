from balakun import text as T

A = T.ACUTE


def test_plus_becomes_stress_but_not_in_sums():
    assert T.tidy("Му+дрого") == f"Му{A}дрого"
    assert T.tidy("2+2, а + 3") == "2+2, а + 3"


def test_plus_at_end_of_word():
    assert T.tidy("на Русі+, а тоді") == f"на Русі{A}, а тоді"


def test_visible_text_keeps_quotes_and_dashes():
    assert T.tidy("— «Ой», — м’яч") == "— «Ой», — м’яч"
    assert T.clean("— «Ой», — м’яч") == "- Ой, - м'яч"


def test_letters_with_dots_survive():
    assert T.finish("Її їжак і йогурт") == "Її їжак і йогурт."


def test_sentences():
    assert T.split_sentences("Він живе на вул. Лісовій. А ти? Ні!") == ["Він живе на вул. Лісовій.", "А ти?", "Ні!"]
    assert T.split_sentences("- Ой! - сказав він. Так.") == ["- Ой! - сказав він.", "Так."]


def test_direct_speech_author_words_stay():
    assert T.split_sentences("- Хто тут? - спитав зайчик.") == ["- Хто тут? - спитав зайчик."]


def test_normalizing_only_when_needed():
    assert T.needs_normalizing("5 яблук")
    assert T.needs_normalizing("ЗСУ прийшли")
    assert T.needs_normalizing("ціна сто грн.")
    assert not T.needs_normalizing("Невеличкі котеджі й сади.")
    assert not T.needs_normalizing("ААААА! - закричав ВОВЧИСЬКО.")
    assert not T.needs_normalizing(f"Му{A}дрий")


def test_long_sentence_is_split_without_losing_words():
    s = "дуже довге речення, " * 40
    parts = T.split_long(s.strip())
    assert all(len(p) <= 240 for p in parts)
    assert " ".join(parts) == s.strip()
    x = "а" * 700
    assert "".join(T.split_long(x)) == x


def test_pauses():
    p = T.plan("Раз. Два.\n\nТри.\n***", 0.1, 0.9)
    assert [(x.text, x.pause) for x in p] == [("Раз.", 0.1), ("Два.", 0.9), ("Три.", 0.0)]


def test_only_punctuation_gives_nothing():
    assert T.plan("... !!! —") == []


def test_markup_is_not_read():
    assert T.drop_markup("# Казка\n**Було** [сміх] 5 _яблук_ <break time='1s'/>ой") == " Казка\nБуло сміх 5 яблук  ой"


def test_emoji_are_not_read():
    assert T.drop_markup("Привіт! 😀🐰 Казка ❤️ про зайчика👨‍👩‍👧.") == "Привіт! Казка про зайчика."
    assert T.drop_markup("1️⃣ Раз😀два") == "1 Раз два"
