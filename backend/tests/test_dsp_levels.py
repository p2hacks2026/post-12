"""SPEC 3.1: RMS / dBFS / Peak / Clipping Rate。"""

from __future__ import annotations

import math

import numpy as np
import pytest

from ani_audio import dsp

from conftest import FFT_SIZE, bin_frequency, sine


def test_contract_constants():
    assert dsp.SAMPLE_RATE == 44100
    assert dsp.FFT_SIZE == 2048
    assert dsp.DBFS_FLOOR_RMS == 1e-7
    assert dsp.CLIPPING_THRESHOLD == 0.99
    assert dsp.ROLLOFF_RATIO == 0.85
    assert dsp.LOW_BAND_HZ == (100.0, 1000.0)
    assert dsp.HIGH_BAND_HZ == (2000.0, 8000.0)


def test_silence_is_zero_and_floor_dbfs():
    levels = dsp.level_features(np.zeros(FFT_SIZE, dtype=np.float32))
    assert levels.rms == 0.0
    assert levels.peak == 0.0
    assert levels.clipping_rate == 0.0
    assert levels.dbfs == pytest.approx(-140.0)


def test_empty_input_is_treated_as_silence():
    levels = dsp.level_features([])
    assert (levels.rms, levels.peak, levels.clipping_rate) == (0.0, 0.0, 0.0)
    assert levels.dbfs == pytest.approx(-140.0)


@pytest.mark.parametrize("amplitude", [0.01, 0.1, 0.5, 0.9])
def test_sine_rms_is_amplitude_over_root_two(amplitude):
    # 窓内に整数周期が入る周波数（ビン 32）にして端数誤差を避ける。
    x = sine(bin_frequency(32), amplitude)
    expected_rms = amplitude / math.sqrt(2.0)
    levels = dsp.level_features(x)
    assert levels.rms == pytest.approx(expected_rms, rel=1e-5)
    assert levels.peak == pytest.approx(amplitude, rel=1e-5)
    assert levels.dbfs == pytest.approx(20.0 * math.log10(expected_rms), abs=1e-4)
    assert levels.clipping_rate == 0.0


def test_white_noise_rms_matches_standard_deviation(rng):
    x = rng.normal(0.0, 0.1, 200_000).astype(np.float32)
    assert dsp.rms(x) == pytest.approx(0.1, rel=0.01)


def test_dc_offset_rms_and_peak():
    x = np.full(1000, -0.25, dtype=np.float32)
    assert dsp.rms(x) == pytest.approx(0.25)
    assert dsp.peak(x) == pytest.approx(0.25)  # Peak は絶対値


def test_rms_to_dbfs_contract_points():
    assert dsp.rms_to_dbfs(1.0) == pytest.approx(0.0)
    assert dsp.rms_to_dbfs(0.1) == pytest.approx(-20.0)
    assert dsp.rms_to_dbfs(0.0) == pytest.approx(-140.0)
    assert dsp.rms_to_dbfs(1e-9) == pytest.approx(-140.0)  # 下限 1e-7 でクリップ


def test_clipping_rate_counts_samples_at_or_above_threshold():
    x = np.array([0.99, -1.0, 1.0, 0.98, -0.5, 0.0, 0.1, -0.98], dtype=np.float32)
    assert dsp.clipping_rate(x) == pytest.approx(3 / 8)
    assert dsp.peak(x) == 1.0


def test_clipping_boundary_is_evaluated_in_float32():
    threshold = np.float32(0.99)
    just_below = np.nextafter(threshold, np.float32(0))
    assert dsp.clipping_rate(np.array([threshold], dtype=np.float32)) == 1.0
    assert dsp.clipping_rate(np.array([just_below], dtype=np.float32)) == 0.0
    # float64 の 0.99 は float32 に丸めると閾値そのものになる（C# の float 入力と同じ扱い）。
    assert dsp.clipping_rate(np.array([0.99], dtype=np.float64)) == 1.0


def test_full_scale_square_is_zero_dbfs_and_fully_clipped():
    x = np.where(np.arange(FFT_SIZE) % 2 == 0, 1.0, -1.0).astype(np.float32)
    levels = dsp.level_features(x)
    assert levels.rms == pytest.approx(1.0)
    assert levels.dbfs == pytest.approx(0.0, abs=1e-9)
    assert levels.clipping_rate == 1.0


def test_integer_pcm_like_input_is_accepted_after_normalisation():
    pcm = (sine(bin_frequency(32), 0.5) * 32767).astype(np.int16)
    levels = dsp.level_features(pcm / 32768.0)
    assert levels.rms == pytest.approx(0.5 / math.sqrt(2.0), rel=1e-3)


def test_rejects_multichannel_arrays():
    with pytest.raises(ValueError):
        dsp.level_features(np.zeros((10, 2), dtype=np.float32))
