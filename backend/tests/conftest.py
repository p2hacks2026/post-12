from __future__ import annotations

import numpy as np
import pytest

SAMPLE_RATE = 44100
FFT_SIZE = 2048


def bin_frequency(k: int, sample_rate: int = SAMPLE_RATE, fft_size: int = FFT_SIZE) -> float:
    return k * sample_rate / fft_size


def sine(frequency_hz: float, amplitude: float = 1.0, count: int = FFT_SIZE, sample_rate: int = SAMPLE_RATE) -> np.ndarray:
    t = np.arange(count, dtype=np.float64) / sample_rate
    return (amplitude * np.sin(2.0 * np.pi * frequency_hz * t)).astype(np.float32)


@pytest.fixture
def rng() -> np.random.Generator:
    return np.random.default_rng(1234)
