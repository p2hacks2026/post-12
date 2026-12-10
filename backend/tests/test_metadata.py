"""SPEC 3.4: 録音メタデータ CSV 規約。"""

from __future__ import annotations

import dataclasses

import pytest

from ani_audio import metadata
from ani_audio.metadata import MetadataError, RecordingMetadata

CONTRACT_HEADER = "filename,session_id,speaker_id,condition,mic_position,voice_type,device_name,sample_rate"


def entry(**overrides) -> RecordingMetadata:
    base = RecordingMetadata(
        filename="a.wav",
        session_id="20261211",
        speaker_id="s01",
        condition="ani_full",
        mic_position="behind",
        voice_type="shout",
        device_name="MacBook Air Microphone",
        sample_rate=44100,
    )
    return dataclasses.replace(base, **overrides)


def test_contract_columns_and_choices():
    assert ",".join(metadata.COLUMNS) == CONTRACT_HEADER
    assert metadata.CONDITIONS == (
        "no_device", "pvc_only", "pvc_urethane", "pvc_baffle", "ani_full", "cloth_hand", "mask", "ambient",
    )
    assert metadata.MIC_POSITIONS == ("none", "front", "middle", "behind")
    assert metadata.VOICE_TYPES == (
        "silence", "white_noise", "pink_noise", "sine_sweep", "quiet", "normal", "loud", "shout",
    )


def test_append_creates_file_with_header_then_appends(tmp_path):
    path = tmp_path / "raw" / "metadata.csv"
    metadata.append_metadata(path, entry())
    metadata.append_metadata(path, entry(filename="b.wav", condition="no_device", mic_position="none"))

    lines = path.read_text(encoding="utf-8").splitlines()
    assert lines[0] == CONTRACT_HEADER
    assert lines[1] == "a.wav,20261211,s01,ani_full,behind,shout,MacBook Air Microphone,44100"
    assert lines[2].startswith("b.wav,20261211,s01,no_device,none,shout,")
    assert len(lines) == 3

    rows = metadata.read_metadata(path)
    assert rows[0] == entry()
    assert rows[1].sample_rate == 44100


@pytest.mark.parametrize(
    "overrides",
    [
        {"condition": "ANi"},
        {"mic_position": "inside"},
        {"voice_type": "scream"},
        {"speaker_id": ""},
        {"session_id": "  "},
        {"filename": ""},
        {"sample_rate": 0},
    ],
)
def test_invalid_values_are_rejected_and_nothing_is_written(tmp_path, overrides):
    path = tmp_path / "metadata.csv"
    with pytest.raises(MetadataError):
        metadata.append_metadata(path, entry(**overrides))
    assert not path.exists()


def test_existing_file_with_wrong_header_is_left_untouched(tmp_path):
    path = tmp_path / "metadata.csv"
    original = "file,speaker\nx.wav,s01\n"
    path.write_text(original, encoding="utf-8")
    with pytest.raises(MetadataError):
        metadata.append_metadata(path, entry())
    assert path.read_text(encoding="utf-8") == original


def test_append_after_missing_trailing_newline_keeps_rows_separate(tmp_path):
    path = tmp_path / "metadata.csv"
    metadata.append_metadata(path, entry())
    path.write_text(path.read_text(encoding="utf-8").rstrip("\n"), encoding="utf-8")
    metadata.append_metadata(path, entry(filename="b.wav"))
    assert [row.filename for row in metadata.read_metadata(path)] == ["a.wav", "b.wav"]


def test_values_with_commas_and_newlines_stay_one_row(tmp_path):
    path = tmp_path / "metadata.csv"
    metadata.append_metadata(path, entry(device_name="USB Mic, Model X\n(rev 2)"))
    rows = metadata.read_metadata(path)
    assert len(rows) == 1
    assert rows[0].device_name == "USB Mic, Model X (rev 2)"
    assert len(path.read_text(encoding="utf-8").splitlines()) == 2
