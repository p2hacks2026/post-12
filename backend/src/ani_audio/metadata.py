"""録音メタデータ CSV の規約（docs/SPEC.md 3.4 節）。

保存先は ``backend/recordings/raw/metadata.csv``。学習・評価の分割は必ず ``session_id`` または
``speaker_id`` 単位で行う（同一録音内のフレーム単位ランダム分割は禁止）ため、この 2 列は必須。
"""

from __future__ import annotations

import csv
from dataclasses import asdict, dataclass
from pathlib import Path

METADATA_FILENAME = "metadata.csv"

COLUMNS: tuple[str, ...] = (
    "filename",
    "session_id",
    "speaker_id",
    "condition",
    "mic_position",
    "voice_type",
    "device_name",
    "sample_rate",
)

CONDITIONS: tuple[str, ...] = (
    "no_device",
    "pvc_only",
    "pvc_urethane",
    "pvc_baffle",
    "ani_full",
    "cloth_hand",
    "mask",
    "ambient",
)
MIC_POSITIONS: tuple[str, ...] = ("none", "front", "middle", "behind")
VOICE_TYPES: tuple[str, ...] = (
    "silence",
    "white_noise",
    "pink_noise",
    "sine_sweep",
    "quiet",
    "normal",
    "loud",
    "shout",
)


class MetadataError(ValueError):
    """メタデータが規約に合わない。"""


@dataclass(frozen=True)
class RecordingMetadata:
    filename: str
    session_id: str
    speaker_id: str
    condition: str
    mic_position: str
    voice_type: str
    device_name: str
    sample_rate: int

    def validate(self) -> None:
        for name in ("filename", "session_id", "speaker_id"):
            value = getattr(self, name)
            if not isinstance(value, str) or not value.strip():
                raise MetadataError(f"{name} は空にできません。")
        _require_choice("condition", self.condition, CONDITIONS)
        _require_choice("mic_position", self.mic_position, MIC_POSITIONS)
        _require_choice("voice_type", self.voice_type, VOICE_TYPES)
        if int(self.sample_rate) <= 0:
            raise MetadataError("sample_rate は 1 以上が必要です。")

    def to_row(self) -> dict[str, str]:
        row = asdict(self)
        # CSV を 1 行 1 録音に保つため、ラベル中の改行は空白に置き換える。
        return {key: " ".join(str(row[key]).split()) for key in COLUMNS}


def _require_choice(name: str, value: str, choices: tuple[str, ...]) -> None:
    if value not in choices:
        raise MetadataError(f"{name}={value!r} は規約外です。使える値: {', '.join(choices)}")


def read_metadata(csv_path: str | Path) -> list[RecordingMetadata]:
    """``metadata.csv`` を読み込む。ヘッダーが規約と違う場合は ``MetadataError``。"""
    path = Path(csv_path)
    with path.open("r", encoding="utf-8", newline="") as handle:
        reader = csv.DictReader(handle)
        _check_header(path, reader.fieldnames)
        return [
            RecordingMetadata(
                filename=row["filename"],
                session_id=row["session_id"],
                speaker_id=row["speaker_id"],
                condition=row["condition"],
                mic_position=row["mic_position"],
                voice_type=row["voice_type"],
                device_name=row["device_name"],
                sample_rate=int(row["sample_rate"]),
            )
            for row in reader
        ]


def append_metadata(csv_path: str | Path, entry: RecordingMetadata) -> Path:
    """1 録音ぶんの行を追記する。ファイルが無ければヘッダー付きで作る。

    既存ファイルのヘッダーが規約と違う場合は、壊さないよう何も書かずに ``MetadataError`` を出す。
    """
    entry.validate()
    path = Path(csv_path)
    path.parent.mkdir(parents=True, exist_ok=True)

    is_new = not path.exists() or path.stat().st_size == 0
    if not is_new:
        with path.open("r", encoding="utf-8", newline="") as handle:
            _check_header(path, next(csv.reader(handle), None))
        _ensure_trailing_newline(path)

    with path.open("a", encoding="utf-8", newline="") as handle:
        writer = csv.DictWriter(handle, fieldnames=COLUMNS, lineterminator="\n")
        if is_new:
            writer.writeheader()
        writer.writerow(entry.to_row())
    return path


def _check_header(path: Path, header: list[str] | None) -> None:
    if header is None or tuple(header) != COLUMNS:
        raise MetadataError(
            f"{path} のヘッダーが規約（docs/SPEC.md 3.4）と一致しません。\n"
            f"  期待: {','.join(COLUMNS)}\n"
            f"  実際: {','.join(header) if header else '(空)'}"
        )


def _ensure_trailing_newline(path: Path) -> None:
    """手編集で末尾改行が消えていても、追記行が前の行につながらないようにする。"""
    with path.open("rb+") as handle:
        handle.seek(-1, 2)
        if handle.read(1) != b"\n":
            handle.write(b"\n")
