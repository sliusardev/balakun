"""Готує фонову музику: рівна гучність, без тиші по краях, MP3. Записи беремо з Wikimedia Commons (див. app/music/music.json)."""
import json
import sys
from pathlib import Path

import numpy as np
import soundfile as sf

ROOT = Path(__file__).parents[1]
source, target = Path(sys.argv[1]), ROOT / "app/music"
COMMONS = "https://commons.wikimedia.org/wiki/File:"
CC0, PD = "CC0", "суспільне надбання"
TRACKS = [
    ("schumann-dreaming", "Ніжна: «Мрії»", "Роберт Шуман", "запис Musopen", PD, "Robert_Schumann_-_scenes_from_childhood,_op._15_-_vii._dreaming.ogg"),
    ("schumann-asleep", "На ніч: «Дитина засинає»", "Роберт Шуман", "запис Musopen", PD, "Robert_Schumann_-_scenes_from_childhood,_op._15_-_xii._child_falling_asleep.ogg"),
    ("bach-aria", "Спокійна: «Арія»", "Йоганн Себастьян Бах", "запис Musopen", CC0, "Bach,_Goldberg_Variations,_Aria_(Musopen_version).ogg"),
    ("schumann-happy", "Світла: «Щастя»", "Роберт Шуман", "запис Musopen", PD, "Robert_Schumann_-_scenes_from_childhood,_op._15_-_v._happiness.ogg"),
    ("bach-choral", "Урочиста: «Хорал»", "Йоганн Себастьян Бах", "оркестр Gli Armonici", CC0, "Bach,_BWV_147,_10._Jesus_bleibet_meine_Freude.ogg"),
    ("albinoni", "Жвава: «Алегро»", "Томазо Альбіноні", "запис Musopen", CC0, "Albinoni,_Concerto_for_Oboe_and_Strings_No._2_in_D_minor,_Op._9,_III._Allegro.ogg"),
    ("bizet", "Святкова: увертюра «Кармен»", "Жорж Бізе", "запис Musopen", CC0, "Carmen_-_Prelude_to_Act_1.ogg"),
    ("grieg-king", "Пригоди: «У печері гірського короля»", "Едвард Гріг", "Чеський національний симфонічний оркестр", PD, "Musopen_-_In_the_Hall_Of_The_Mountain_King.ogg"),
]


def even(wave, rate):
    """Тихі місця підтягує, гучні стишує: інакше тиха музика під голосом зникає, а гучна лякає."""
    step = rate // 10
    blocks = np.sqrt((wave[:len(wave) // step * step].mean(1).reshape(-1, step) ** 2).mean(1)) + 1e-5
    window = np.hanning(41)
    level = np.sqrt(np.convolve(np.pad(blocks ** 2, 20, mode="edge"), window / window.sum(), "valid"))
    middle = np.median(level)
    gain = np.clip((middle / level) ** 0.65, 0.3, 4)
    return wave * np.interp(np.arange(len(wave)) / step, np.arange(len(gain)) + 0.5, gain)[:, None]


for name, *_ in TRACKS:
    wave, rate = sf.read(source / f"{name}.ogg", always_2d=True)
    loud = np.flatnonzero(np.abs(wave).max(1) > 0.004)
    wave = even(wave[loud[0]:loud[-1]], rate)
    fade = np.linspace(0, 1, rate // 50)[:, None]
    wave[:len(fade)] *= fade
    wave[-len(fade):] *= fade[::-1]
    wave *= 0.9 / np.abs(wave).max()
    sf.write(target / f"{name}.mp3", wave, rate, format="MP3", bitrate_mode="VARIABLE", compression_level=0.6)
    print(name, f"{len(wave) / rate:.0f} с", (target / f"{name}.mp3").stat().st_size // 1024, "КБ")
json.dump([dict(id=i, title=t, author=a, performer=p, license=l, source=COMMONS + f) for i, t, a, p, l, f in TRACKS],
          open(target / "music.json", "w", encoding="utf-8"), ensure_ascii=False, indent=1)
