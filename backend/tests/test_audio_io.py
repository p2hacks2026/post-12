from __future__ import annotations

import numpy as np
import pytest
import soundfile as sf

from ani_audio import audio_io

from conftest import sine


def test_save_and_load_round_trip_is_lossless(tmp_path, rng):
    x = rng.uniform(-1.0, 1.0, 5000).astype(np.float32)
    path = audio_io.save_wav(tmp_path / "nested" / "a.wav", x, 44100)

    loaded, sample_rate = audio_io.load_audio(path)
    assert sample_rate == 44100
    assert loaded.dtype == np.float32
    assert np.array_equal(loaded, x)  # 32-bit float で保存するので量子化されない
    assert sf.info(str(path)).subtype == "FLOAT"
    assert sf.info(str(path)).channels == 1


def test_load_int16_stereo_48k_becomes_mono_float32(tmp_path):
    left = sine(1000.0, 0.5, count=4800, sample_rate=48000)
    stereo = np.stack([left, np.zeros_like(left)], axis=1)
    path = tmp_path / "stereo.wav"
    sf.write(str(path), stereo, 48000, subtype="PCM_16")

    loaded, sample_rate = audio_io.load_audio(path)
    assert sample_rate == 48000  # リサンプリングしない
    assert loaded.ndim == 1 and loaded.dtype == np.float32
    assert loaded == pytest.approx(left / 2, abs=1e-4)  # 2ch の平均
    assert np.max(np.abs(loaded)) <= 1.0


def test_save_rejects_multichannel(tmp_path):
    with pytest.raises(ValueError):
        audio_io.save_wav(tmp_path / "x.wav", np.zeros((10, 2), dtype=np.float32), 44100)


def test_load_unreadable_file_raises_value_error(tmp_path):
    path = tmp_path / "broken.wav"
    path.write_bytes(b"this is not audio")
    with pytest.raises(ValueError):
        audio_io.load_audio(path)
