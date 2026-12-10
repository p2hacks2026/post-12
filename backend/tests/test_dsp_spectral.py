"""SPEC 3.1: FFT 条件 / Band Energy Ratio / Spectral Centroid / Spectral Rolloff。"""

from __future__ import annotations

import numpy as np
import pytest

from ani_audio import dsp

from conftest import FFT_SIZE, SAMPLE_RATE, bin_frequency, sine


# --- FFT 条件 -----------------------------------------------------------------
def test_hann_window_is_periodic():
    w = dsp.hann_window(FFT_SIZE)
    assert w.shape == (FFT_SIZE,)
    assert w[0] == pytest.approx(0.0)
    assert w[FFT_SIZE // 2] == pytest.approx(1.0)
    assert w.sum() == pytest.approx(FFT_SIZE / 2)  # 周期型は総和がちょうど N/2
    assert w[1] == pytest.approx(w[-1])  # w[n] == w[N - n]
    # numpy.hanning（対称型）とは別物であることを明示する。
    assert not np.allclose(w, np.hanning(FFT_SIZE))


@pytest.mark.parametrize("sample_rate", [44100, 48000, 16000])
def test_fft_frequencies_follow_contract(sample_rate):
    f = dsp.fft_frequencies(sample_rate, FFT_SIZE)
    assert f.shape == (FFT_SIZE // 2 + 1,)
    assert f[0] == 0.0
    assert f[1] == pytest.approx(sample_rate / FFT_SIZE)
    assert f[-1] == pytest.approx(sample_rate / 2)
    assert f[100] == pytest.approx(100 * sample_rate / FFT_SIZE)


def test_magnitude_spectrum_of_bin_centred_sine():
    k0, amplitude = 100, 0.5
    m = dsp.magnitude_spectrum(sine(bin_frequency(k0), amplitude))
    assert m.shape == (FFT_SIZE // 2 + 1,)
    assert int(np.argmax(m)) == k0
    # Hann 窓・正規化なし: 中心ビン A*N/4、両隣 A*N/8、それ以外はほぼ 0。
    assert m[k0] == pytest.approx(amplitude * FFT_SIZE / 4, rel=1e-4)
    assert m[k0 - 1] == pytest.approx(amplitude * FFT_SIZE / 8, rel=1e-3)
    assert m[k0 + 1] == pytest.approx(amplitude * FFT_SIZE / 8, rel=1e-3)
    assert m[k0 + 5] < 1e-2


def test_magnitude_spectrum_rejects_wrong_frame_length():
    with pytest.raises(ValueError):
        dsp.magnitude_spectrum(np.zeros(1000, dtype=np.float32), FFT_SIZE)


def test_magnitude_spectrum_accepts_frame_batches():
    frames = np.stack([sine(bin_frequency(50)), sine(bin_frequency(300))])
    m = dsp.magnitude_spectrum(frames)
    assert m.shape == (2, FFT_SIZE // 2 + 1)
    assert list(np.argmax(m, axis=1)) == [50, 300]


# --- Band Energy Ratio --------------------------------------------------------
def test_band_energy_ratio_of_two_tones_is_squared_amplitude_ratio():
    low_bin, high_bin = 23, 186  # 約 495 Hz と 約 4005 Hz
    low_amp, high_amp = 0.4, 0.1
    x = sine(bin_frequency(low_bin), low_amp) + sine(bin_frequency(high_bin), high_amp)
    features = dsp.spectral_features(x, SAMPLE_RATE)
    assert features.band_energy_ratio == pytest.approx((high_amp / low_amp) ** 2, rel=1e-3)


def test_band_energy_ratio_without_low_band_energy_does_not_divide_by_zero():
    x = sine(bin_frequency(186), 0.5)
    ratio = dsp.spectral_features(x, SAMPLE_RATE).band_energy_ratio
    assert np.isfinite(ratio)
    assert ratio > 1e3


def test_band_edges_are_inclusive():
    f = np.array([0.0, 100.0, 500.0, 1000.0, 2000.0, 8000.0, 9000.0])
    m = np.array([9.0, 1.0, 2.0, 3.0, 4.0, 5.0, 9.0])
    assert dsp.band_energy(m, f, (100.0, 1000.0)) == pytest.approx(1 + 4 + 9)
    assert dsp.band_energy(m, f, (2000.0, 8000.0)) == pytest.approx(16 + 25)
    assert dsp.band_energy_ratio(m, f) == pytest.approx(41 / (14 + 1e-10))


def test_bands_can_be_replaced_without_code_changes():
    x = sine(bin_frequency(23), 0.4) + sine(bin_frequency(186), 0.1)
    swapped = dsp.spectral_features(x, SAMPLE_RATE, low_band_hz=(2000, 8000), high_band_hz=(100, 1000))
    assert swapped.band_energy_ratio == pytest.approx((0.4 / 0.1) ** 2, rel=1e-3)


def test_band_with_reversed_edges_is_rejected():
    with pytest.raises(ValueError):
        dsp.band_energy(np.ones(4), np.arange(4.0), (3.0, 1.0))


# --- Spectral Centroid --------------------------------------------------------
@pytest.mark.parametrize("k0", [20, 100, 400, 900])
def test_centroid_of_pure_tone_is_its_frequency(k0):
    features = dsp.spectral_features(sine(bin_frequency(k0), 0.5), SAMPLE_RATE)
    assert features.spectral_centroid_hz == pytest.approx(bin_frequency(k0), rel=1e-3)


def test_centroid_of_two_equal_tones_is_their_mean():
    k1, k2 = 100, 300
    x = sine(bin_frequency(k1), 0.3) + sine(bin_frequency(k2), 0.3)
    centroid = dsp.spectral_features(x, SAMPLE_RATE).spectral_centroid_hz
    assert centroid == pytest.approx((bin_frequency(k1) + bin_frequency(k2)) / 2, rel=1e-3)


def test_centroid_uses_measured_sample_rate():
    # 同じサンプル列でも、実レートが 48000 Hz なら周波数は 48000/44100 倍になる。
    x = sine(bin_frequency(100), 0.5)
    at_44k = dsp.spectral_features(x, 44100).spectral_centroid_hz
    at_48k = dsp.spectral_features(x, 48000).spectral_centroid_hz
    assert at_48k / at_44k == pytest.approx(48000 / 44100, rel=1e-6)


# --- Spectral Rolloff ---------------------------------------------------------
def test_rolloff_of_pure_tone_is_the_bin_where_85_percent_is_reached():
    # Hann 窓の主ローブはエネルギー比 1/6 : 4/6 : 1/6。累積は 16.7% → 83.3% → 100% なので、
    # 85% に初めて達するのは中心ビンの 1 つ上。
    k0 = 100
    features = dsp.spectral_features(sine(bin_frequency(k0), 0.5), SAMPLE_RATE)
    assert features.spectral_rolloff_hz == pytest.approx(bin_frequency(k0 + 1))


def test_rolloff_is_minimum_frequency_reaching_ratio():
    f = np.arange(5.0) * 100.0
    m = np.sqrt(np.array([10.0, 30.0, 45.0, 10.0, 5.0]))  # エネルギー累積 10, 40, 85, 95, 100
    assert dsp.spectral_rolloff(m, f) == 200.0  # ちょうど 85% に達するビンを含む
    assert dsp.spectral_rolloff(m, f, ratio=0.86) == 300.0
    assert dsp.spectral_rolloff(m, f, ratio=0.10) == 0.0


def test_white_noise_centroid_and_rolloff(rng):
    x = rng.normal(0.0, 0.1, FFT_SIZE * 200).astype(np.float32)
    analysis = dsp.analyze_signal(x, SAMPLE_RATE)
    nyquist = SAMPLE_RATE / 2
    assert analysis.spectral_centroid_hz.mean == pytest.approx(nyquist / 2, rel=0.03)
    assert analysis.spectral_rolloff_hz.mean == pytest.approx(0.85 * nyquist, rel=0.03)


def test_muffled_signal_has_lower_features_than_bright_signal(rng):
    # 「こもった声」を模して高域を落とすと、3 特徴量がすべて下がる（ANi 使用推定の前提）。
    bright = rng.normal(0.0, 0.1, FFT_SIZE * 50)
    spectrum = np.fft.rfft(bright)
    frequencies = np.fft.rfftfreq(bright.size, 1 / SAMPLE_RATE)
    spectrum[frequencies > 1500] *= 0.05
    muffled = np.fft.irfft(spectrum, n=bright.size)

    a = dsp.analyze_signal(bright.astype(np.float32), SAMPLE_RATE)
    b = dsp.analyze_signal(muffled.astype(np.float32), SAMPLE_RATE)
    assert b.band_energy_ratio.median < a.band_energy_ratio.median * 0.05
    assert b.spectral_centroid_hz.median < a.spectral_centroid_hz.median
    assert b.spectral_rolloff_hz.median < a.spectral_rolloff_hz.median


# --- 無音・数値安定性 ---------------------------------------------------------
def test_silence_gives_zero_spectral_features_without_nan():
    features = dsp.spectral_features(np.zeros(FFT_SIZE, dtype=np.float32), SAMPLE_RATE)
    assert features.band_energy_ratio == 0.0
    assert features.spectral_centroid_hz == 0.0
    assert features.spectral_rolloff_hz == 0.0


# --- フレーム分割と信号全体の解析 ---------------------------------------------
def test_frame_signal_counts_and_drops_tail():
    x = np.arange(10_000, dtype=np.float32)
    frames = dsp.frame_signal(x, 2048, 1024)
    assert frames.shape == (1 + (10_000 - 2048) // 1024, 2048)
    assert frames[1][0] == 1024.0
    assert dsp.frame_signal(x, 2048).shape == frames.shape  # 既定ホップは半フレーム


def test_frame_signal_pads_short_input_and_handles_empty():
    short = dsp.frame_signal(np.ones(100, dtype=np.float32), 2048)
    assert short.shape == (1, 2048)
    assert short[0, :100].sum() == 100 and short[0, 100:].sum() == 0
    assert dsp.frame_signal(np.zeros(0, dtype=np.float32), 2048).shape == (0, 2048)


def test_analyze_signal_reports_all_features():
    x = np.tile(sine(bin_frequency(32), 0.5), 20)
    analysis = dsp.analyze_signal(x, SAMPLE_RATE)
    assert analysis.num_samples == x.size
    assert analysis.duration_seconds == pytest.approx(x.size / SAMPLE_RATE)
    assert analysis.num_frames == 1 + (x.size - FFT_SIZE) // (FFT_SIZE // 2)
    assert analysis.levels.rms == pytest.approx(0.5 / np.sqrt(2), rel=1e-5)
    assert analysis.frame_rms == pytest.approx(0.5 / np.sqrt(2), rel=1e-4)
    assert analysis.frame_dbfs == pytest.approx(analysis.levels.dbfs, abs=1e-3)
    assert analysis.spectral_centroid_hz.median == pytest.approx(bin_frequency(32), rel=1e-3)
    assert analysis.frame_times[1] == pytest.approx((FFT_SIZE // 2) / SAMPLE_RATE)
    assert analysis.mean_power_spectrum.shape == analysis.frequencies.shape

    summary = analysis.to_dict()
    for key in ("rms", "peak", "dbfs", "clipping_rate", "band_energy_ratio", "spectral_centroid_hz", "spectral_rolloff_hz"):
        assert key in summary


def test_analyze_signal_min_frame_rms_excludes_quiet_frames():
    tone = np.tile(sine(bin_frequency(100), 0.5), 10)
    x = np.concatenate([np.zeros(FFT_SIZE * 10, dtype=np.float32), tone])
    ungated = dsp.analyze_signal(x, SAMPLE_RATE)
    gated = dsp.analyze_signal(x, SAMPLE_RATE, min_frame_rms=0.05)
    assert gated.num_frames == ungated.num_frames
    assert gated.num_selected_frames < ungated.num_selected_frames
    assert gated.spectral_centroid_hz.minimum == pytest.approx(bin_frequency(100), rel=1e-2)
    assert ungated.spectral_centroid_hz.minimum == 0.0  # 無音フレームを含む


def test_analyze_signal_handles_empty_and_short_input():
    empty = dsp.analyze_signal(np.zeros(0, dtype=np.float32), SAMPLE_RATE)
    assert empty.num_frames == 0
    assert empty.levels.dbfs == pytest.approx(-140.0)
    assert empty.spectral_centroid_hz.median == 0.0

    short = dsp.analyze_signal(sine(1000.0, 0.5, count=500), SAMPLE_RATE)
    assert short.num_frames == 1
    assert short.levels.rms == pytest.approx(0.5 / np.sqrt(2), rel=0.05)  # 音量は 0 埋め前の信号で計算


def test_analyze_signal_rejects_invalid_sample_rate():
    with pytest.raises(ValueError):
        dsp.analyze_signal(np.zeros(10, dtype=np.float32), 0)
