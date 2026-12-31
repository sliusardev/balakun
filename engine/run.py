import sys
from pathlib import Path

root = Path(__file__).resolve().parent
sys.path[:0] = [str(root), str(root / "vendor"), str(root / "packages")]

from balakun.__main__ import main  # noqa: E402

main()
