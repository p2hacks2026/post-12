"""WAV の読み書き。共通契約（SPEC 3.1）の入力型であるモノラル float32 にそろえる。"""

from __future__ import annotations

from pathlib import Path

import numpy as np
import soundfile as sf
from numpy.typing import ArrayLike, NDArray


def load_audio(path: str | Path) -> tuple[NDArray[np.float32], int]:
    """音声ファイルをモノラル float32（[-1, 1]）とサンプルレートで返す。

    - 整数 PCM は [-1, 1) に正規化される。
    - 多チャンネルは全チャンネルの平均でモノラル化する。
    - リサンプリングはしない。周波数計算には返り値のサンプルレートを使うこと。
    """
    try:
        data, sample_rate = sf.read(str(path), dtype="float32", always_2d=True)
    except sf.LibsndfileError as error:
        raise ValueError(f"音声ファイルを読み込めません: {path}（{error}）") from error
    mono = data.mean(axis=1, dtype=np.float32) if data.shape[1] > 1 else data[:, 0]
    return np.ascontiguousarray(mono, dtype=np.float32), int(sample_rate)


def save_wav(path: str | Path, samples: ArrayLike, sample_rate: int) -> Path:
    """モノラル float32 の WAV（32-bit float PCM）として保存する。

    取得した値を量子化せずそのまま残すため、整数 PCM ではなく float で書く。
    """
    x = np.asarray(samples, dtype=np.float32)
    if x.ndim != 1:
        raise ValueError(f"モノラルの 1 次元配列が必要です（shape={x.shape}）。")
    target = Path(path)
    target.parent.mkdir(parents=True, exist_ok=True)
    sf.write(str(target), x, int(sample_rate), subtype="FLOAT", format="WAV")
    return target
