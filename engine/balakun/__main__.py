"""Спілкування з вікном програми: по одному JSON у рядку через stdin і stdout."""
import base64
import json
import os
import queue
import sys
import threading

os.environ.setdefault("OMP_WAIT_POLICY", "PASSIVE")


def utf16(text):
    """C# рахує символи в UTF-16, де емодзі займає два місця."""
    if text.isascii() or max(text) <= "\uffff":
        return int
    where = [0]
    for ch in text:
        where.append(where[-1] + 1 + (ch > "\uffff"))
    return where.__getitem__


def main():
    # Бібліотеки вантажимо до потоку читання: у Windows їхній запуск зависає,
    # доки інший потік чекає на stdin.
    import lilnormalizer.onnx_infer  # noqa: F401
    import numpy as np
    import soundfile as sf

    from . import clone
    from .engine import Cancelled, Engine
    from .text import role_key

    # stdout лише для протоколу: чужі print не мають його зіпсувати
    out = os.fdopen(os.dup(1), "w", encoding="utf-8", newline="\n")
    os.dup2(2, 1)  # друк із бібліотек на C теж іде до журналу
    sys.stdout = sys.stderr
    lock = threading.Lock()

    def send(**msg):
        with lock:
            out.write(json.dumps(msg, ensure_ascii=False) + "\n")
            out.flush()

    jobs, cancelled = queue.Queue(), set()

    def read():
        for line in sys.stdin.buffer:
            if line.strip():
                msg = json.loads(line.decode("utf-8-sig"))
                if msg["cmd"] == "cancel":
                    cancelled.add(msg["target"])
                else:
                    jobs.put(msg)
        os._exit(0)  # вікно закрили

    threading.Thread(target=read, daemon=True).start()
    engine = None
    while True:
        msg = jobs.get()
        i, cmd = msg["id"], msg["cmd"]
        try:
            if cmd == "load":
                engine = Engine(msg["models"])
                send(id=i, ok=True)
            elif cmd == "warm":
                engine.tts, engine.stress
                send(id=i, ok=True)
            elif cmd == "mark":
                text, doubts = engine.mark(
                    msg["text"], progress=lambda d, t: send(id=i, progress=[d, t]),
                    cancelled=lambda: i in cancelled, words=msg.get("words"), roles=[role_key(r) for r in msg.get("roles", [])])
                at = utf16(text)
                send(id=i, ok=True, text=text, doubts=[[at(s), at(e)] for s, e in doubts])
            elif cmd == "speak":
                voice = lambda m: np.frombuffer(base64.b64decode(m["vector"]), "<f4") if m.get("vector") else m["voice"]
                parts = engine.speak(
                    msg["text"], voice(msg), msg["out"], msg.get("speed", 1.0),
                    msg.get("sentence_pause", 0.15), msg.get("paragraph_pause", 0.5),
                    roles={r["name"]: voice(r) for r in msg.get("roles", [])}, words=msg.get("words"),
                    manners=msg.get("manners"), music=msg.get("music"), cache=msg.get("cache"),
                    progress=lambda d, t: send(id=i, progress=[d, t]),
                    cancelled=lambda: i in cancelled)
                at = utf16(msg["text"])
                send(id=i, ok=True, seconds=sf.info(msg["out"]).duration, parts=[[at(s), at(e), round(a, 3), round(b, 3), k] for s, e, a, b, k in parts])
            elif cmd == "word":
                send(id=i, ok=True, ambiguous=engine.stress.ambiguous(msg["text"]))
            elif cmd == "clone":
                try:
                    with sf.SoundFile(msg["src"]) as f:  # довгий запис повністю не читаємо
                        rate, wave = f.samplerate, f.read(f.samplerate * 300, dtype="float32")
                except sf.LibsndfileError:
                    raise clone.BadRecording("Не вдалося прочитати цей запис. Спробуйте WAV, MP3 або M4A.") from None
                vector = clone.encode(clone.prepare(wave, rate), engine.models / "clone" / "voice_encoder.pt")
                send(id=i, ok=True, vector=base64.b64encode(vector.astype("<f4").tobytes()).decode())
            elif cmd == "export":
                mp3 = msg["out"].lower().endswith(".mp3")
                kind = dict(format="MP3", bitrate_mode="CONSTANT", compression_level=0.2) if mp3 else dict(format="WAV", subtype="PCM_16")
                try:
                    # частинами: запис книжки в пам'ять не вміститься
                    with sf.SoundFile(msg["src"]) as src, sf.SoundFile(msg["out"], "w", src.samplerate, src.channels, **kind) as dst:
                        for block in src.blocks(src.samplerate * 10, dtype="float32"):
                            dst.write(block)
                except sf.LibsndfileError:
                    raise ValueError("Не вдалося записати файл. Можливо, він відкритий в іншій програмі або сюди не можна писати.") from None
                send(id=i, ok=True)
            else:
                raise ValueError(f"Невідома команда {cmd}")
        except Cancelled:
            send(id=i, ok=False, cancelled=True, error="Скасовано")
        except Exception as e:  # помилка однієї команди не зупиняє рушій
            import traceback
            traceback.print_exc()
            send(id=i, ok=False, error=str(e) or type(e).__name__)


if __name__ == "__main__":
    main()
