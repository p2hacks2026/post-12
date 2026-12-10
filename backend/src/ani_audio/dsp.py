"""フロント ⇔ バックエンド共通の DSP 定義（docs/SPEC.md 3.1 節）。

Unity 側 `frontend/Assets/Scripts/ANi/Audio/AudioFeatureMath.cs` と同じ式・同じ数値型で計算する。
ここを変えるときは C# 側と `tests/fixtures/csharp_level_features.json` も必ず合わせること。

SPEC が明示していない点は、C# で同じ結果を再現できるよう次のとおり固定している。

- 入力は float32 に変換してから計算する（契約上の入力型。クリッピング判定の境界が C# と一致する）。
- 二乗和・スペクトルは float64 で計算する（C# も二乗和は double）。
- Hann 窓は周期型: ``w[n] = 0.5 - 0.5 * cos(2πn / N)``（``numpy.hanning`` の対称型ではない）。
- 振幅スペクトル ``M[k]`` は窓掛け後の片側 DFT の絶対値そのまま（正規化なし、``k = 0 .. N/2``）。
- 帯域は両端を含む（``low <= f[k] <= high``）。
- ロールオフのエネルギーは ``M[k]^2``。無音（全エネルギー 0）のときは 0 Hz。
- フレーム分割は末尾の端数を捨てる。信号が 1 フレームより短いときだけ 0 埋めして 1 フレームにする。

帯域 ``LOW_BAND_HZ`` / ``HIGH_BAND_HZ`` は未実測の初期仮説なので、必ず引数で差し替えられるようにしてある。
"""

from __future__ import annotations

from dataclasses import asdict, dataclass

import numpy as np
from numpy.typing import ArrayLike, NDArray

# --- 共通契約の定数（SPEC 3.1） -------------------------------------------------
SAMPLE_RATE = 44100
FFT_SIZE = 2048
DBFS_FLOOR_RMS = 1e-7
CLIPPING_THRESHOLD = 0.99
ROLLOFF_RATIO = 0.85
EPSILON = 1e-10

# --- 初期仮説（差し替え前提） ---------------------------------------------------
LOW_BAND_HZ: tuple[float, float] = (100.0, 1000.0)
HIGH_BAND_HZ: tuple[float, float] = (2000.0, 8000.0)

FloatArray = NDArray[np.floating]


# ---------------------------------------------------------------------------
# 音量系（RMS / dBFS / Peak / Clipping Rate）
# ---------------------------------------------------------------------------
@dataclass(frozen=True)
class LevelFeatures:
    """C# の ``LevelFeatures`` と同じ 4 値。"""

    rms: float
    peak: float
    dbfs: float
    clipping_rate: float

    def to_dict(self) -> dict[str, float]:
        return asdict(self)


def as_mono_float32(samples: ArrayLike) -> NDArray[np.float32]:
    """契約上の入力型（モノラル float32 の 1 次元配列）にそろえる。"""
    x = np.asarray(samples, dtype=np.float32)
    if x.ndim != 1:
        raise ValueError(f"モノラルの 1 次元配列が必要です（shape={x.shape}）。")
    return x


def rms(samples: ArrayLike) -> float:
    """RMS = sqrt(mean(x^2))。空入力は 0。"""
    x = as_mono_float32(samples)
    if x.size == 0:
        return 0.0
    return float(np.sqrt(np.sum(np.square(x, dtype=np.float64)) / x.size))


def rms_to_dbfs(rms_value: float) -> float:
    """dBFS = 20 * log10(max(RMS, 1e-7))。無音は -140 dBFS。"""
    return float(20.0 * np.log10(max(float(rms_value), DBFS_FLOOR_RMS)))


def dbfs(samples: ArrayLike) -> float:
    return rms_to_dbfs(rms(samples))


def peak(samples: ArrayLike) -> float:
    """Peak = max(|x|)。空入力は 0。"""
    x = as_mono_float32(samples)
    if x.size == 0:
        return 0.0
    return float(np.max(np.abs(x)))


def clipping_rate(samples: ArrayLike) -> float:
    """``|x| >= 0.99`` のサンプル割合（0〜1）。空入力は 0。"""
    x = as_mono_float32(samples)
    if x.size == 0:
        return 0.0
    # C# は float 同士で比較しているので、閾値も float32 にして境界を一致させる。
    clipped = np.count_nonzero(np.abs(x) >= np.float32(CLIPPING_THRESHOLD))
    return float(clipped / x.size)


def level_features(samples: ArrayLike) -> LevelFeatures:
    """RMS / Peak / dBFS / Clipping Rate をまとめて算出する。"""
    x = as_mono_float32(samples)
    r = rms(x)
    return LevelFeatures(rms=r, peak=peak(x), dbfs=rms_to_dbfs(r), clipping_rate=clipping_rate(x))


# ---------------------------------------------------------------------------
# スペクトル系（FFT / Band Energy Ratio / Centroid / Rolloff）
# ---------------------------------------------------------------------------
@dataclass(frozen=True)
class SpectralFeatures:
    band_energy_ratio: float
    spectral_centroid_hz: float
    spectral_rolloff_hz: float

    def to_dict(self) -> dict[str, float]:
        return asdict(self)


def hann_window(size: int) -> NDArray[np.float64]:
    """周期型 Hann 窓 ``w[n] = 0.5 - 0.5 * cos(2πn / N)``。"""
    if size <= 0:
        raise ValueError("窓長は 1 以上が必要です。")
    n = np.arange(size, dtype=np.float64)
    return 0.5 - 0.5 * np.cos(2.0 * np.pi * n / size)


def fft_frequencies(sample_rate: float, fft_size: int = FFT_SIZE) -> NDArray[np.float64]:
    """片側スペクトルの周波数ビン ``f[k] = k * sample_rate / fft_size``（``k = 0 .. N/2``）。"""
    return np.arange(fft_size // 2 + 1, dtype=np.float64) * (float(sample_rate) / fft_size)


def magnitude_spectrum(frames: ArrayLike, fft_size: int = FFT_SIZE) -> NDArray[np.float64]:
    """Hann 窓を掛けた片側振幅スペクトル ``M[k]``。

    ``frames`` は長さ ``fft_size`` の 1 フレーム、または ``(n_frames, fft_size)`` の 2 次元配列。
    """
    x = np.asarray(frames, dtype=np.float32)
    if x.shape[-1] != fft_size:
        raise ValueError(f"フレーム長 {x.shape[-1]} が fft_size {fft_size} と一致しません。")
    windowed = x.astype(np.float64) * hann_window(fft_size)
    return np.abs(np.fft.rfft(windowed, n=fft_size, axis=-1))


def band_energy(
    magnitude: ArrayLike, frequencies: ArrayLike, band_hz: tuple[float, float]
) -> NDArray[np.float64] | float:
    """帯域内ビン（両端含む）の振幅二乗和 ``E``。"""
    m = np.asarray(magnitude, dtype=np.float64)
    f = np.asarray(frequencies, dtype=np.float64)
    low, high = band_hz
    if low > high:
        raise ValueError(f"帯域の下限 {low} が上限 {high} を超えています。")
    mask = (f >= low) & (f <= high)
    energy = np.sum(np.square(m[..., mask]), axis=-1)
    return energy if energy.ndim else float(energy)


def band_energy_ratio(
    magnitude: ArrayLike,
    frequencies: ArrayLike,
    low_band_hz: tuple[float, float] = LOW_BAND_HZ,
    high_band_hz: tuple[float, float] = HIGH_BAND_HZ,
) -> NDArray[np.float64] | float:
    """Band Energy Ratio ``R = E(high) / (E(low) + 1e-10)``。"""
    high = band_energy(magnitude, frequencies, high_band_hz)
    low = band_energy(magnitude, frequencies, low_band_hz)
    return high / (low + EPSILON)


def spectral_centroid(magnitude: ArrayLike, frequencies: ArrayLike) -> NDArray[np.float64] | float:
    """Spectral Centroid (Hz) ``= Σ f[k] M[k] / (Σ M[k] + 1e-10)``。"""
    m = np.asarray(magnitude, dtype=np.float64)
    f = np.asarray(frequencies, dtype=np.float64)
    centroid = np.sum(m * f, axis=-1) / (np.sum(m, axis=-1) + EPSILON)
    return centroid if centroid.ndim else float(centroid)


def spectral_rolloff(
    magnitude: ArrayLike, frequencies: ArrayLike, ratio: float = ROLLOFF_RATIO
) -> NDArray[np.float64] | float:
    """累積エネルギー（``M[k]^2`` の累積和）が全体の ``ratio`` に達する最小周波数 (Hz)。無音は 0。"""
    m = np.asarray(magnitude, dtype=np.float64)
    f = np.asarray(frequencies, dtype=np.float64)
    cumulative = np.cumsum(np.square(m), axis=-1)
    total = cumulative[..., -1:]
    # total == 0（無音）のときは最初のビンで条件を満たすので 0 Hz になる。
    reached = cumulative >= ratio * total
    index = np.argmax(reached, axis=-1)
    rolloff = f[index]
    return rolloff if np.ndim(rolloff) else float(rolloff)


def spectral_features(
    frame: ArrayLike,
    sample_rate: float,
    fft_size: int = FFT_SIZE,
    low_band_hz: tuple[float, float] = LOW_BAND_HZ,
    high_band_hz: tuple[float, float] = HIGH_BAND_HZ,
) -> SpectralFeatures:
    """1 フレーム（長さ ``fft_size``）のスペクトル特徴量。"""
    magnitude = magnitude_spectrum(frame, fft_size)
    if magnitude.ndim != 1:
        raise ValueError("spectral_features は 1 フレーム専用です。複数フレームは analyze_signal を使ってください。")
    frequencies = fft_frequencies(sample_rate, fft_size)
    return SpectralFeatures(
        band_energy_ratio=float(band_energy_ratio(magnitude, frequencies, low_band_hz, high_band_hz)),
        spectral_centroid_hz=float(spectral_centroid(magnitude, frequencies)),
        spectral_rolloff_hz=float(spectral_rolloff(magnitude, frequencies)),
    )


# ---------------------------------------------------------------------------
# 信号全体の解析
# ---------------------------------------------------------------------------
def frame_signal(samples: ArrayLike, frame_size: int = FFT_SIZE, hop_size: int | None = None) -> NDArray[np.float32]:
    """信号を ``(n_frames, frame_size)`` に分割する（既定のホップは半フレーム）。

    末尾の端数は捨てる。信号が 1 フレームより短い場合だけ 0 埋めして 1 フレームにする。空入力は 0 フレーム。
    """
    x = as_mono_float32(samples)
    hop = frame_size // 2 if hop_size is None else hop_size
    if frame_size <= 0 or hop <= 0:
        raise ValueError("frame_size と hop_size は 1 以上が必要です。")
    if x.size == 0:
        return np.zeros((0, frame_size), dtype=np.float32)
    if x.size < frame_size:
        padded = np.zeros(frame_size, dtype=np.float32)
        padded[: x.size] = x
        return padded[np.newaxis, :]
    return np.lib.stride_tricks.sliding_window_view(x, frame_size)[::hop]


@dataclass(frozen=True)
class FeatureSummary:
    """フレームごとの値の要約（発声区間の代表値には中央値を使う想定）。"""

    median: float
    mean: float
    minimum: float
    maximum: float

    @classmethod
    def of(cls, values: ArrayLike) -> "FeatureSummary":
        v = np.asarray(values, dtype=np.float64)
        if v.size == 0:
            return cls(0.0, 0.0, 0.0, 0.0)
        return cls(float(np.median(v)), float(np.mean(v)), float(np.min(v)), float(np.max(v)))

    def to_dict(self) -> dict[str, float]:
        return asdict(self)


@dataclass(frozen=True)
class SignalAnalysis:
    """1 つの信号（録音ファイル）ぶんの全特徴量。"""

    sample_rate: int
    num_samples: int
    fft_size: int
    hop_size: int
    low_band_hz: tuple[float, float]
    high_band_hz: tuple[float, float]
    min_frame_rms: float

    #: 信号全体（N = 全サンプル）で計算した音量特徴量。
    levels: LevelFeatures

    #: フレームごとの値（長さ n_frames）。
    frame_times: NDArray[np.float64]
    frame_rms: NDArray[np.float64]
    frame_dbfs: NDArray[np.float64]
    frame_band_energy_ratio: NDArray[np.float64]
    frame_spectral_centroid_hz: NDArray[np.float64]
    frame_spectral_rolloff_hz: NDArray[np.float64]

    #: 要約に使ったフレーム（``frame_rms >= min_frame_rms``）。
    frame_selected: NDArray[np.bool_]

    #: 周波数ビンと、選択フレームの平均パワースペクトル ``mean(M[k]^2)``（グラフ用）。
    frequencies: NDArray[np.float64]
    mean_power_spectrum: NDArray[np.float64]

    @property
    def duration_seconds(self) -> float:
        return self.num_samples / self.sample_rate if self.sample_rate else 0.0

    @property
    def num_frames(self) -> int:
        return int(self.frame_rms.size)

    @property
    def num_selected_frames(self) -> int:
        return int(np.count_nonzero(self.frame_selected))

    @property
    def band_energy_ratio(self) -> FeatureSummary:
        return FeatureSummary.of(self.frame_band_energy_ratio[self.frame_selected])

    @property
    def spectral_centroid_hz(self) -> FeatureSummary:
        return FeatureSummary.of(self.frame_spectral_centroid_hz[self.frame_selected])

    @property
    def spectral_rolloff_hz(self) -> FeatureSummary:
        return FeatureSummary.of(self.frame_spectral_rolloff_hz[self.frame_selected])

    def to_dict(self) -> dict[str, object]:
        """JSON 化できる要約（フレーム配列は含めない）。"""
        return {
            "sample_rate": self.sample_rate,
            "num_samples": self.num_samples,
            "duration_seconds": self.duration_seconds,
            "fft_size": self.fft_size,
            "hop_size": self.hop_size,
            "low_band_hz": list(self.low_band_hz),
            "high_band_hz": list(self.high_band_hz),
            "min_frame_rms": self.min_frame_rms,
            "num_frames": self.num_frames,
            "num_selected_frames": self.num_selected_frames,
            **self.levels.to_dict(),
            "band_energy_ratio": self.band_energy_ratio.to_dict(),
            "spectral_centroid_hz": self.spectral_centroid_hz.to_dict(),
            "spectral_rolloff_hz": self.spectral_rolloff_hz.to_dict(),
        }


def analyze_signal(
    samples: ArrayLike,
    sample_rate: int,
    fft_size: int = FFT_SIZE,
    hop_size: int | None = None,
    low_band_hz: tuple[float, float] = LOW_BAND_HZ,
    high_band_hz: tuple[float, float] = HIGH_BAND_HZ,
    min_frame_rms: float = 0.0,
) -> SignalAnalysis:
    """信号全体の音量特徴量と、フレームごとのスペクトル特徴量を算出する。

    周波数計算には必ず実際の ``sample_rate`` を使う（44100 Hz 以外の録音もそのまま扱う）。
    ``min_frame_rms`` を指定すると、その RMS 未満のフレーム（無音区間など）を要約から除外する。
    既定は 0（全フレームを使う）。閾値は未実測なのでここでは決め打ちしない。
    """
    if sample_rate <= 0:
        raise ValueError("sample_rate は 1 以上が必要です。")

    x = as_mono_float32(samples)
    hop = fft_size // 2 if hop_size is None else hop_size
    frames = frame_signal(x, fft_size, hop)
    frequencies = fft_frequencies(sample_rate, fft_size)
    magnitude = magnitude_spectrum(frames, fft_size) if frames.shape[0] else np.zeros((0, frequencies.size))

    frame_rms = np.sqrt(np.mean(np.square(frames, dtype=np.float64), axis=-1)) if frames.shape[0] else np.zeros(0)
    selected = frame_rms >= min_frame_rms
    power = np.square(magnitude)
    mean_power = power[selected].mean(axis=0) if np.any(selected) else np.zeros(frequencies.size)

    return SignalAnalysis(
        sample_rate=int(sample_rate),
        num_samples=int(x.size),
        fft_size=fft_size,
        hop_size=hop,
        low_band_hz=(float(low_band_hz[0]), float(low_band_hz[1])),
        high_band_hz=(float(high_band_hz[0]), float(high_band_hz[1])),
        min_frame_rms=float(min_frame_rms),
        levels=level_features(x),
        frame_times=np.arange(frames.shape[0], dtype=np.float64) * hop / sample_rate,
        frame_rms=frame_rms,
        frame_dbfs=20.0 * np.log10(np.maximum(frame_rms, DBFS_FLOOR_RMS)),
        frame_band_energy_ratio=np.atleast_1d(band_energy_ratio(magnitude, frequencies, low_band_hz, high_band_hz)),
        frame_spectral_centroid_hz=np.atleast_1d(spectral_centroid(magnitude, frequencies)),
        frame_spectral_rolloff_hz=np.atleast_1d(spectral_rolloff(magnitude, frequencies)),
        frame_selected=selected,
        frequencies=frequencies,
        mean_power_spectrum=mean_power,
    )
