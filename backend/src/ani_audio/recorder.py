"""マイク録音（sounddevice / PortAudio）。

``sounddevice`` は import 時に PortAudio を読み込むため、録音する関数の中でだけ import する。
こうすると PortAudio の無い環境（CI など）でも解析・テストは動く。
"""

from __future__ import annotations

from dataclasses import dataclass

import numpy as np
from numpy.typing import NDArray


class RecordingError(RuntimeError):
    """録音できなかった（マイク無し・非対応設定・PortAudio 未導入など）。"""


@dataclass(frozen=True)
class Recording:
    samples: NDArray[np.float32]
    sample_rate: int
    device_name: str


@dataclass(frozen=True)
class InputDevice:
    index: int
    name: str
    max_input_channels: int
    default_sample_rate: float
    is_default: bool


def _sounddevice():
    try:
        import sounddevice
    except OSError as error:  # PortAudio が見つからない
        raise RecordingError(
            "PortAudio を読み込めません。Linux では `sudo apt install libportaudio2` が必要です。"
            f"（{error}）"
        ) from error
    return sounddevice


def parse_device(value: str | None) -> int | str | None:
    """CLI の ``--device`` 値を sounddevice の指定形式にする（数字なら番号、それ以外は名前の一部）。"""
    if value is None or value == "":
        return None
    return int(value) if value.strip().isdigit() else value


def list_input_devices() -> list[InputDevice]:
    """入力チャンネルを持つデバイスの一覧。"""
    sd = _sounddevice()
    try:
        devices = sd.query_devices()
        default_input = sd.default.device[0]
    except sd.PortAudioError as error:
        raise RecordingError(f"オーディオデバイスを取得できません: {error}") from error

    return [
        InputDevice(
            index=index,
            name=str(info["name"]),
            max_input_channels=int(info["max_input_channels"]),
            default_sample_rate=float(info["default_samplerate"]),
            is_default=index == default_input,
        )
        for index, info in enumerate(devices)
        if int(info["max_input_channels"]) > 0
    ]


def record(duration_seconds: float, sample_rate: int, device: int | str | None = None) -> Recording:
    """``duration_seconds`` 秒ぶんモノラル float32 で録音する。

    指定レートに端末が対応しない場合は、端末の既定レートで録り直して実際のレートを返す
    （SPEC 3.1: 実測レートを周波数計算に反映）。
    """
    if duration_seconds <= 0:
        raise RecordingError("録音時間は 0 より大きくしてください。")

    sd = _sounddevice()
    try:
        info = sd.query_devices(device, "input")
    except (sd.PortAudioError, ValueError) as error:
        raise RecordingError(
            f"入力デバイスが見つかりません（{error}）。`ani-audio devices` で一覧を確認してください。"
        ) from error

    device_name = str(info["name"])
    rate = int(sample_rate)
    try:
        sd.check_input_settings(device=device, channels=1, dtype="float32", samplerate=rate)
    except (sd.PortAudioError, ValueError):
        fallback = int(round(float(info["default_samplerate"])))
        print(f"[警告] {device_name} は {rate} Hz に対応していないため {fallback} Hz で録音します。")
        rate = fallback

    frames = int(round(duration_seconds * rate))
    try:
        data = sd.rec(frames, samplerate=rate, channels=1, dtype="float32", device=device)
        sd.wait()
    except sd.PortAudioError as error:
        raise RecordingError(f"録音に失敗しました: {error}") from error
    except KeyboardInterrupt:
        sd.stop()
        raise

    return Recording(samples=np.ascontiguousarray(data[:, 0], dtype=np.float32), sample_rate=rate, device_name=device_name)
