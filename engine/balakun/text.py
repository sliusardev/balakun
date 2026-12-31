"""Підготовка тексту: наголоси користувача, абзаци, речення, частини для синтезу."""
import re
import unicodedata
from dataclasses import dataclass

ACUTE = "\u0301"
VOWELS = "аеєиіїоуюя"
_V = VOWELS + VOWELS.upper()
_DASHES = re.compile("[\u1806\u2010\u2011\u2012\u2013\u2014\u2015\u207b\u208b\u2212\u2e3a\u2e3b]")
_EMOJI = re.compile("[ \\t]*[\U0001F000-\U0001FAFF\u2600-\u27BF\u2B00-\u2BFF\uFE0F\u200D\u20E3\U000E0020-\U000E007F]+(\\w?)")
_SENTENCE_END = re.compile(r"[.!?…]+[\"»”)\]]*(?=\s)")


@dataclass
class Piece:
    """Один шматок синтезу. pause: тиша після нього, у секундах. start, end: місце в тексті людини."""
    text: str
    pause: float
    start: int = 0
    end: int = 0
    role: str | None = None


def user_stress_to_acute(text):
    """«Му+дрого» -> «Му́дрого». Плюс у «2+2» лишається плюсом."""
    text = re.sub(rf"(?<=[{_V}])\u00b4", ACUTE, text)
    return re.sub(rf"(?<=[{_V}])\+(?!\s*\d)", ACUTE, text)


def tidy(text):
    """Безпечні правки: їх видно в полі, тож вигляд тексту не змінюється."""
    text = unicodedata.normalize("NFC", text.replace("\r\n", "\n").replace("\r", "\n"))
    return user_stress_to_acute(text)


def drop_markup(text, braces=True):
    """Розмітку Markdown, дужки й емодзі модель читає як сміття, а слова лишаємо."""
    text = _EMOJI.sub(lambda m: " " + m[1] if m[1] else "", text)
    text = re.sub(r"</?\w[^<>\n]*>", " ", text)
    text = re.sub(r"[*_`~|\[\]<>\\]|^\s*#+(?=\s)", "", text, flags=re.M)
    return re.sub("[{}]", "", text) if braces else text


def _mask(text):
    """Та сама довжина, але замість розмітки пробіли: так межі речень знаходимо в тексті людини."""
    blank = lambda m: " " * len(m[0])
    text = _EMOJI.sub(lambda m: " " * (len(m[0]) - len(m[1])) + m[1], text)
    text = re.sub(r"</?\w[^<>\n]*>", blank, text)
    return re.sub(r"[*_`~|\[\]{}<>\\]|^\s*#+(?=\s)", blank, text, flags=re.M)


# «{Вовк: Хто там живе?} — спитав вовк.» або рядок «Вовк: Хто там живе?»
_INLINE = re.compile(r"\{\s*([^{}:\n]{1,40}?)\s*:([^{}\n]*)\}")
_PREFIX = re.compile(r"\s*(?:[-\u2013\u2014]\s*)?([^\W\d_][^{}:.!?\n]{0,39}?)\s*:(?=\s)")


def role_key(name):
    return re.sub(r"\s+", " ", unicodedata.normalize("NFC", name).replace(ACUTE, "").replace("*", "").strip()).lower()


def runs(line, roles=()):
    """Ділить рядок на частини [(роль або None, початок, кінець)]. Імена мовців у частини не входять."""
    out, last = [], 0
    m = _PREFIX.match(line)
    owner = None
    if m and role_key(m[1]) in roles:
        owner, last = role_key(m[1]), m.end()
    for m in _INLINE.finditer(line, last):
        out += [(owner, last, m.start()), (role_key(m[1]), m.start(2), m.end(2))]
        last = m.end()
    return [r for r in out + [(owner, last, len(line))] if r[1] < r[2]]


def clean(text):
    """Текст для синтезу: прості тире й апострофи, без лапок."""
    text = _DASHES.sub("-", drop_markup(tidy(text)))
    text = re.sub("(?<=\\w)[’ʼ‘`´](?=\\w)", "'", text)
    return re.sub('["«»“”„]', "", text)


def needs_normalizing(sentence):
    """Числа, знаки, латиниця та скорочення треба переписати словами."""
    plain = sentence.replace(ACUTE, "")
    if re.search(r"[0-9A-Za-z№%$€£₴°§&=<>/@#*^~_+]", plain):
        return True
    if re.search(r"\b\w*[А-ЯҐЄІЇ]\w*[А-ЯҐЄІЇ]\w*\b", plain):
        # крик великими літерами в казці не є абревіатурою
        return any(not re.search(f"[{_V}]", w) or len(w) <= 3 or not w.isupper()
                   for w in re.findall(r"\b\w*[А-ЯҐЄІЇ]\w*[А-ЯҐЄІЇ]\w*\b", plain))
    return bool(re.search(r"\b(?:грн|коп|км|кг|см|мм|вул|буд|кв|ст|рр|ім|тис|млн|млрд)\.?(?=\W|$)", plain))


def split_sentences(paragraph):
    return [paragraph[s:e] for s, e in sentence_spans(paragraph)]


def sentence_spans(paragraph):
    out, start = [], 0
    for m in _SENTENCE_END.finditer(paragraph):
        rest = paragraph[m.end():].lstrip(" \t-\u2013\u2014")
        # «вул. Шевченка», «т. д.»: коротке скорочення не закінчує речення
        word = re.search(r"([\w']+)\.$", paragraph[start:m.end()])
        if word and re.fullmatch(r"(?:[А-ЯҐЄІЇ]|вул|буд|ім|св|див|напр|проф|акад|кв|обл|просп|гр|т|та|м|с|р|рр|ст)", word[1]):
            continue
        # «- Ой! - сказав він»: репліка й слова автора лишаються разом
        if rest and rest[0].islower():
            continue
        out.append((start, m.end()))
        start = m.end()
    trimmed = []
    for s, e in out + [(start, len(paragraph))]:
        part = paragraph[s:e]
        if part.strip():
            trimmed.append((s + len(part) - len(part.lstrip()), s + len(part.rstrip())))
    return trimmed


def split_long(sentence, limit=240):
    """Дуже довге речення ділиться по розділових знаках, а без них по пробілах."""
    out = []
    while len(sentence) > limit:
        cut = max((m.end() for m in re.finditer(r"[,;:](?=\s)|\s-(?=\s)", sentence[:limit])), default=0)
        if cut < 40:
            cut = sentence.rfind(" ", 40, limit)
        if cut <= 0:
            cut = limit
        out.append(sentence[:cut].strip())
        sentence = sentence[cut:].strip()
    return out + ([sentence] if sentence else [])


def finish(sentence):
    """Останні правки перед наголосами, такі самі, як у демо HolosTTS."""
    # NFC тримає й, ї цілими, а знак наголосу окремим
    s = unicodedata.normalize("NFC", unicodedata.normalize("NFKC", sentence))
    s = re.sub(r"\s+", " ", s).strip()
    s = re.sub(r"^- *", "", s)
    s = s.replace("…", "...")
    if s and s[-1] not in ".?!:-":
        s = s.rstrip(",;") + "."
    return s.replace(" - ", ": ")


def plan(text, sentence_pause=0.15, paragraph_pause=0.5, roles=()):
    pieces = []
    for paragraph in re.finditer(r"[^\r\n]+", text):
        before = len(pieces)
        for role, a, b in runs(paragraph[0], roles):
            a += paragraph.start()
            b += paragraph.start()
            for s, e in sentence_spans(_mask(text[a:b])):
                sentence = clean(text[a + s:a + e]).strip()
                if re.search(r"\w", sentence):
                    pieces.append(Piece(sentence, sentence_pause, a + s, a + e, role))
        if len(pieces) > before:
            pieces[-1].pause = paragraph_pause
    if pieces:
        pieces[-1].pause = 0.0
    return pieces
