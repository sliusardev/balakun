"""Рушій як окремий процес, так само, як його запускає вікно."""
import json
import subprocess
import sys
import threading

import pytest

from conftest import MODELS, ROOT


@pytest.fixture
def ask():
    if not (MODELS / "holos").is_dir():
        pytest.skip("немає завантаженої моделі")
    p = subprocess.Popen([sys.executable, "-X", "utf8", str(ROOT / "run.py")], stdin=subprocess.PIPE,
                         stdout=subprocess.PIPE, encoding="utf-8")
    watchdog = threading.Timer(50, p.kill)
    watchdog.start()

    def call(*messages):
        for m in messages:
            p.stdin.write(json.dumps(m) + "\n")
        p.stdin.flush()
        want = {m["id"] for m in messages if m["cmd"] != "cancel"}
        done, progress = {}, []
        while want - done.keys():
            r = json.loads(p.stdout.readline())
            if "progress" in r:
                progress.append(r["progress"])
            else:
                done[r["id"]] = r
        return done, progress

    yield call
    p.stdin.close()
    assert p.wait(10) == 0
    watchdog.cancel()


def test_conversation(ask, tmp_path):
    voice = "Жіноче сопрано · доросле · тепле"
    wav, mp3 = str(tmp_path / "а.wav"), str(tmp_path / "казка.mp3")
    done, progress = ask({"id": 1, "cmd": "load", "models": str(MODELS)},
                         {"id": 2, "cmd": "mark", "text": "\U0001f600 Старий замок."},
                         {"id": 3, "cmd": "speak", "text": "Привіт. Бувай.", "voice": voice, "out": wav},
                         {"id": 4, "cmd": "export", "src": wav, "out": mp3},
                         {"id": 5, "cmd": "speak", "text": "...", "voice": voice, "out": wav})
    assert [done[i]["ok"] for i in range(1, 6)] == [True, True, True, True, False]
    assert "немає слів" in done[5]["error"]
    utf16 = done[2]["text"].encode("utf-16-le")
    s, e = done[2]["doubts"][0]
    assert utf16[s * 2:e * 2].decode("utf-16-le").replace("\u0301", "") == "замок"
    assert [2, 2] in progress
    assert open(mp3, "rb").read(3)[:2] in (b"\xff\xf3", b"\xff\xfb", b"\xff\xf2", b"ID")

    done, _ = ask({"id": 6, "cmd": "speak", "text": "Довгий текст. " * 300, "voice": voice, "out": wav},
                  {"id": 0, "cmd": "cancel", "target": 6})
    assert done[6]["cancelled"]


def test_own_voice(ask, tmp_path):
    if not (MODELS / "clone").is_dir():
        pytest.skip("немає частини моделі для власного голосу")
    voice, wav, bad = "Жіноче сопрано · доросле · тепле", str(tmp_path / "запис.wav"), tmp_path / "не звук.mp3"
    bad.write_text("це не звук", encoding="utf-8")
    done, _ = ask({"id": 1, "cmd": "load", "models": str(MODELS)},
                  {"id": 2, "cmd": "speak", "text": "Уночі випав сніг, і в нашому місті стало тихо. " * 3, "voice": voice, "out": wav},
                  {"id": 3, "cmd": "clone", "src": wav}, {"id": 4, "cmd": "clone", "src": str(bad)},
                  {"id": 5, "cmd": "export", "src": wav, "out": str(tmp_path / "немає" / "а.mp3")})
    assert done[3]["ok"] and not done[4]["ok"] and not done[5]["ok"]
    assert "прочитати" in done[4]["error"] and "записати" in done[5]["error"]
    done, _ = ask({"id": 6, "cmd": "speak", "text": "Привіт.", "voice": "Мій", "vector": done[3]["vector"], "out": wav})
    assert done[6]["ok"] and done[6]["seconds"] > 0.3
