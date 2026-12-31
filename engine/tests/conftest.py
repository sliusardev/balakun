import os
import sys
from pathlib import Path

import pytest

ROOT = Path(__file__).parents[1]
sys.path[:0] = [str(ROOT), str(ROOT / "vendor")]
MODELS = Path(os.environ.get("BALAKUN_MODELS", ROOT.parent / ".work/data/models"))


def need_model():
    if not (MODELS / "holos").is_dir():
        # На GitHub модель має бути завжди, інакше тести мовчки нічого не перевірять
        (pytest.fail if os.environ.get("CI") else pytest.skip)("немає завантаженої моделі")


@pytest.fixture(scope="session")
def engine():
    need_model()
    from balakun.engine import Engine
    return Engine(MODELS)
