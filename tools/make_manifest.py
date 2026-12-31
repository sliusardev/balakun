"""Список файлів моделі з розмірами й SHA-256 для кнопки «Завантажити модель»."""
import hashlib
import json
import sys
from pathlib import Path

HF = "https://huggingface.co"
SETS = [
    ("holos", "patriotyk/HolosTTS", "5d40fbaa99e55ebd3359a161bc86728ffdbd5c5f", "onnx-int8/",
     ["holos_onnx.json", "encoder.onnx", "prosody.onnx", "decoder.onnx"]),
    ("stress", "twilezha/ukrainian-stress-onnx", "21826cdc27aa7d8ef1111e91b20579acb68642f7", "",
     ["stanza.json", "stress.trie", "tokenize.onnx", "pos.onnx", "accentor.json", "accentor.onnx"]),
    ("norm", "skypro1111/lilnormalizer-uk", "d3c45bc88f170393ed804bd13e67a927896b3b5a", "onnx/",
     ["config.json", "encoder.onnx", "spans.onnx", "decoder_step.onnx"]),
]
models = Path(sys.argv[1])
files = []
for folder, repo, revision, prefix, names in SETS:
    for name in names:
        data = (models / folder / name).read_bytes()
        files.append({"path": f"{folder}/{name}", "url": f"{HF}/{repo}/resolve/{revision}/{prefix}{name}",
                      "size": len(data), "sha256": hashlib.sha256(data).hexdigest()})
Path(sys.argv[2]).write_text(json.dumps(files, indent=1), encoding="utf-8")
print(len(files), "файлів,", round(sum(f["size"] for f in files) / 1e6), "МБ")
