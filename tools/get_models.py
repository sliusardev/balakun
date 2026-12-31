"""Завантажує модель для тестів у вказану папку: ті самі файли, що й кнопка «Завантажити модель»."""
import hashlib
import json
import sys
import urllib.request
from pathlib import Path

root = Path(__file__).parents[1]
target = Path(sys.argv[1])
for name in ("models.json", "clone-model.json"):
    for f in json.loads((root / "app" / name).read_text(encoding="utf-8")):
        path = target / f["path"]
        if path.is_file() and path.stat().st_size == f["size"]:
            continue
        path.parent.mkdir(parents=True, exist_ok=True)
        part, digest = path.with_name(path.name + ".part"), hashlib.sha256()
        with urllib.request.urlopen(f["url"], timeout=60) as r, open(part, "wb") as out:
            while chunk := r.read(1 << 20):
                out.write(chunk)
                digest.update(chunk)
        if digest.hexdigest() != f["sha256"]:
            sys.exit(f"Файл пошкоджено: {f['path']}")
        part.replace(path)
        print(f["path"], flush=True)
