"""Пакує рушій. Однаковий вміст дає однаковий архів, тож програма не розпаковує його двічі."""
import sys
import zipfile
from pathlib import Path

root, out = Path(sys.argv[1]), Path(sys.argv[2])
with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
    for f in sorted(p for p in root.rglob("*") if p.is_file()):
        info = zipfile.ZipInfo(f.relative_to(root).as_posix(), (2026, 1, 1, 0, 0, 0))
        info.compress_type = zipfile.ZIP_DEFLATED
        z.writestr(info, f.read_bytes(), compresslevel=9)
print("engine.zip:", round(out.stat().st_size / 1e6), "МБ")
