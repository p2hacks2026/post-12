"""CLI の結合テスト。録音はマイクの代わりに合成信号を返すスタブで行う。"""

from __future__ import annotations

import json

import numpy as np
import pytest

from ani_audio import audio_io, cli, metadata, recorder

from conftest import FFT_SIZE, bin_frequency, sine

PNG_SIGNATURE = b"\x89PNG\r\n\x1a\n"


@pytest.fixture
def tone_wav(tmp_path):
    x = np.tile(sine(bin_frequency(100), 0.5), 30)
    return audio_io.save_wav(tmp_path / "tone.wav", x, 44100)


@pytest.fixture
def fake_microphone(monkeypatch):
    """`recorder.record` を差し替え、呼び出し引数を記録する。"""
    calls = []
    state = {"amplitude": 0.3, "sample_rate": None}

    def fake_record(duration_seconds, sample_rate, device=None):
        calls.append({"duration": duration_seconds, "sample_rate": sample_rate, "device": device})
        rate = state["sample_rate"] or sample_rate
        count = int(round(duration_seconds * rate))
        samples = sine(1000.0, state["amplitude"], count=count, sample_rate=rate)
        return recorder.Recording(samples=samples, sample_rate=rate, device_name="Fake Mic")

    monkeypatch.setattr(recorder, "record", fake_record)
    return calls, state


def record_args(tmp_path, *extra):
    return [
        "record",
        "--condition", "ani_full",
        "--mic-position", "behind",
        "--voice-type", "shout",
        "--speaker-id", "s01",
        "--session-id", "sess-a",
        "--duration", "0.5",
        "--countdown", "0",
        "--raw-dir", str(tmp_path / "raw"),
        "--results-dir", str(tmp_path / "results"),
        *extra,
    ]


# --- analyze ------------------------------------------------------------------
def test_analyze_prints_every_feature(tone_wav, capsys):
    assert cli.main(["analyze", str(tone_wav)]) == 0
    out = capsys.readouterr().out
    for label in ("RMS", "dBFS", "Peak", "Clipping Rate", "Band Energy Ratio", "Spectral Centroid", "Spectral Rolloff"):
        assert label in out
    assert "44100 Hz" in out


def test_analyze_json_and_plot(tone_wav, tmp_path, capsys):
    results = tmp_path / "results"
    assert cli.main(["analyze", str(tone_wav), "--json", "--plot", "--results-dir", str(results)]) == 0

    report = json.loads(capsys.readouterr().out)
    assert report["sample_rate"] == 44100
    assert report["rms"] == pytest.approx(0.5 / np.sqrt(2), rel=1e-4)
    assert report["spectral_centroid_hz"]["median"] == pytest.approx(bin_frequency(100), rel=1e-3)
    assert report["num_frames"] == 1 + (30 * FFT_SIZE - FFT_SIZE) // (FFT_SIZE // 2)

    plot = results / cli.PLOT_SUBDIR / "tone.png"
    assert report["plot"] == str(plot)
    assert plot.read_bytes().startswith(PNG_SIGNATURE)


def test_analyze_custom_bands_change_the_ratio(tmp_path, capsys):
    x = np.tile(sine(bin_frequency(23), 0.4) + sine(bin_frequency(186), 0.1), 10)
    path = audio_io.save_wav(tmp_path / "two_tones.wav", x, 44100)

    cli.main(["analyze", str(path), "--json"])
    default = json.loads(capsys.readouterr().out)["band_energy_ratio"]["median"]
    cli.main(["analyze", str(path), "--json", "--low-band", "2000", "8000", "--high-band", "100", "1000"])
    swapped = json.loads(capsys.readouterr().out)["band_energy_ratio"]["median"]

    assert default == pytest.approx(1 / 16, rel=1e-2)
    assert swapped == pytest.approx(16, rel=1e-2)


def test_analyze_missing_file_is_a_clean_error(tmp_path, capsys):
    assert cli.main(["analyze", str(tmp_path / "nope.wav")]) == 1
    assert "見つかりません" in capsys.readouterr().err


# --- record -------------------------------------------------------------------
def test_record_saves_wav_metadata_and_plot_in_one_command(tmp_path, fake_microphone, capsys):
    calls, _ = fake_microphone
    assert cli.main(record_args(tmp_path)) == 0
    out = capsys.readouterr().out

    wavs = list((tmp_path / "raw").glob("*.wav"))
    assert len(wavs) == 1
    assert wavs[0].name.endswith("_sess-a_s01_ani_full_behind_shout.wav")
    samples, sample_rate = audio_io.load_audio(wavs[0])
    assert sample_rate == 44100 and samples.size == 22050

    rows = metadata.read_metadata(tmp_path / "raw" / "metadata.csv")
    assert rows == [
        metadata.RecordingMetadata(
            filename=wavs[0].name,
            session_id="sess-a",
            speaker_id="s01",
            condition="ani_full",
            mic_position="behind",
            voice_type="shout",
            device_name="Fake Mic",
            sample_rate=44100,
        )
    ]

    plot = tmp_path / "results" / cli.PLOT_SUBDIR / f"{wavs[0].stem}.png"
    assert plot.read_bytes().startswith(PNG_SIGNATURE)

    for label in ("RMS", "dBFS", "Peak", "Clipping Rate"):
        assert label in out
    assert calls == [{"duration": 0.5, "sample_rate": 44100, "device": None}]


def test_record_appends_one_row_per_take(tmp_path, fake_microphone):
    for _ in range(3):
        assert cli.main(record_args(tmp_path, "--no-plot")) == 0
    rows = metadata.read_metadata(tmp_path / "raw" / "metadata.csv")
    assert len(rows) == 3
    assert len({row.filename for row in rows}) == 3  # 同じ秒に録っても上書きしない
    assert not (tmp_path / "results").exists()


def test_record_writes_actual_sample_rate_and_device_label(tmp_path, fake_microphone):
    _, state = fake_microphone
    state["sample_rate"] = 48000  # 端末が 44100 Hz に対応せず 48000 Hz で録れた場合
    assert cli.main(record_args(tmp_path, "--no-plot", "--device", "2", "--device-name", "iPhone 15")) == 0

    row = metadata.read_metadata(tmp_path / "raw" / "metadata.csv")[0]
    assert row.sample_rate == 48000
    assert row.device_name == "iPhone 15"
    _, sample_rate = audio_io.load_audio(tmp_path / "raw" / row.filename)
    assert sample_rate == 48000


def test_record_warns_on_clipping_and_on_digital_silence(tmp_path, fake_microphone, capsys):
    _, state = fake_microphone
    state["amplitude"] = 1.0
    cli.main(record_args(tmp_path, "--no-plot"))
    assert "クリッピング" in capsys.readouterr().out

    state["amplitude"] = 0.0
    cli.main(record_args(tmp_path, "--no-plot"))
    assert "無音" in capsys.readouterr().out


def test_record_rejects_labels_outside_the_contract(tmp_path, fake_microphone):
    calls, _ = fake_microphone
    with pytest.raises(SystemExit):
        cli.main(record_args(tmp_path, "--condition", "unknown"))
    assert calls == []


def test_record_fails_before_recording_when_metadata_header_is_wrong(tmp_path, fake_microphone, capsys):
    calls, _ = fake_microphone
    raw = tmp_path / "raw"
    raw.mkdir()
    (raw / "metadata.csv").write_text("file,speaker\n", encoding="utf-8")

    assert cli.main(record_args(tmp_path)) == 1
    assert "ヘッダー" in capsys.readouterr().err
    assert calls == []  # 録る前に気づく
    assert list(raw.glob("*.wav")) == []


def test_record_reports_microphone_errors_without_traceback(tmp_path, monkeypatch, capsys):
    def no_microphone(*args, **kwargs):
        raise recorder.RecordingError("入力デバイスが見つかりません")

    monkeypatch.setattr(recorder, "record", no_microphone)
    assert cli.main(record_args(tmp_path)) == 1
    assert "入力デバイスが見つかりません" in capsys.readouterr().err
    assert not (tmp_path / "raw" / "metadata.csv").exists()


def test_parse_device():
    assert recorder.parse_device(None) is None
    assert recorder.parse_device("") is None
    assert recorder.parse_device("3") == 3
    assert recorder.parse_device("MacBook") == "MacBook"
