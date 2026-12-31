import os
import sys
from pathlib import Path

import pytest

ROOT = Path(__file__).parents[1]
sys.path[:0] = [str(ROOT), str(ROOT / "vendor")]
MODELS = Path(os.environ.get("BALAKUN_MODELS", ROOT.parent / ".work/data/models"))


@pytest.fixture(scope="session")
def engine():
    if not (MODELS / "holos").is_dir():
        pytest.skip("немає завантаженої моделі")
    from balakun.engine import Engine
    return Engine(MODELS)
