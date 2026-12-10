"""Python 実装が Unity 側 C# 実装（AudioFeatureMath.cs）と一致することの検証。

正解データは `tools/make_csharp_parity_fixture.py` が C# を実際に実行して作ったもの。
"""

from __future__ import annotations

import json
import re
from pathlib import Path

import numpy as np
import pytest

from ani_audio import dsp

BACKEND = Path(__file__).resolve().parents[1]
FIXTURE = json.loads((BACKEND / "tests/fixtures/csharp_level_features.json").read_text(encoding="utf-8"))
CSHARP_SOURCE = BACKEND.parent / FIXTURE["source"]


@pytest.mark.parametrize("case", FIXTURE["cases"], ids=lambda case: case["name"])
def test_level_features_match_csharp(case):
    samples = np.frombuffer(bytes.fromhex(case["samples_hex"]), dtype="<f4")
    expected = case["expected"]
    levels = dsp.level_features(samples)

    # Peak と Clipping Rate は float32 に丸めれば C# と完全に一致する。
    assert np.float32(levels.peak) == np.float32(expected["peak"])
    assert np.float32(levels.clipping_rate) == np.float32(expected["clipping_rate"])
    # RMS / dBFS は C# が float32 で返すぶんの丸め誤差だけ許容する。
    assert levels.rms == pytest.approx(expected["rms"], rel=1e-6, abs=1e-12)
    assert levels.dbfs == pytest.approx(expected["dbfs"], abs=1e-4)


def test_fixture_covers_edge_cases():
    names = {case["name"] for case in FIXTURE["cases"]}
    assert {"empty", "silence", "below_dbfs_floor", "clipping_boundary"} <= names


def test_contract_constants_match_csharp_source():
    """C# 側の定数が変わったら、フィクスチャを作り直す前でもここで気づけるようにする。"""
    if not CSHARP_SOURCE.is_file():
        pytest.skip("frontend/ が無い環境では C# ソースと照合できない")
    source = CSHARP_SOURCE.read_text(encoding="utf-8")

    floor = re.search(r"DbfsFloorRms\s*=\s*([0-9.eE+-]+)f", source)
    threshold = re.search(r"ClippingThreshold\s*=\s*([0-9.eE+-]+)f", source)
    assert floor and float(floor.group(1)) == dsp.DBFS_FLOOR_RMS
    assert threshold and float(threshold.group(1)) == dsp.CLIPPING_THRESHOLD
