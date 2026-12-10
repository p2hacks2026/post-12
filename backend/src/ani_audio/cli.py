"""``ani-audio`` コマンド（BE-P0-1 / BE-P0-2）。

- ``ani-audio record``  : ラベル付き録音 → metadata.csv 追記 → 基本指標表示 → グラフ保存
- ``ani-audio analyze`` : 任意の音声ファイルから全特徴量を算出
- ``ani-audio devices`` : 入力デバイス一覧
"""

from __future__ import annotations

import argparse
import json
import re
import sys
import time
from datetime import datetime
from pathlib import Path
from typing import Sequence

from ani_audio import audio_io, dsp, metadata, paths, plotting, recorder
from ani_audio.dsp import SignalAnalysis

PLOT_SUBDIR = "waveform_fft"


def main(argv: Sequence[str] | None = None) -> int:
    parser = build_parser()
    args = parser.parse_args(argv)
    try:
        return int(args.handler(args))
    except KeyboardInterrupt:
        print("\n中断しました（何も保存していません）。", file=sys.stderr)
        return 130
    except (recorder.RecordingError, metadata.MetadataError, OSError, ValueError) as error:
        print(f"[エラー] {error}", file=sys.stderr)
        return 1


# ---------------------------------------------------------------------------
# 引数定義
# ---------------------------------------------------------------------------
def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        prog="ani-audio",
        description="ANi 音響実験ツール: ラベル付き録音・特徴量算出・波形/FFT グラフ出力。",
    )
    commands = parser.add_subparsers(dest="command", required=True)

    record = commands.add_parser(
        "record",
        help="ラベルを付けて録音し、metadata.csv 追記・基本指標表示・グラフ保存まで行う",
        description="録音 → backend/recordings/raw/ へ保存 → metadata.csv 追記 → 指標表示 → グラフ保存。",
    )
    labels = record.add_argument_group("ラベル（docs/SPEC.md 3.4）")
    labels.add_argument("--condition", required=True, choices=metadata.CONDITIONS, help="消音条件")
    labels.add_argument("--mic-position", required=True, choices=metadata.MIC_POSITIONS, help="マイク位置")
    labels.add_argument("--voice-type", required=True, choices=metadata.VOICE_TYPES, help="音源・発声の種類")
    labels.add_argument("--speaker-id", required=True, help="発声者 ID（例: s01）。学習時のグループ分割に使う")
    labels.add_argument("--session-id", default=None, help="セッション ID。省略時は今日の日付（YYYYMMDD）")
    labels.add_argument("--device-name", default=None, help="metadata.csv に書くデバイス名。省略時は録音デバイス名")

    capture = record.add_argument_group("録音")
    capture.add_argument("--duration", type=float, default=5.0, help="録音秒数（既定 5）")
    capture.add_argument("--sample-rate", type=int, default=dsp.SAMPLE_RATE, help="要求サンプルレート（既定 44100）")
    capture.add_argument("--device", default=None, help="入力デバイスの番号または名前の一部。省略時は OS 既定")
    capture.add_argument("--countdown", type=int, default=3, help="録音開始までのカウントダウン秒（既定 3、0 で即開始）")

    output = record.add_argument_group("出力")
    output.add_argument("--raw-dir", type=Path, default=None, help="WAV と metadata.csv の保存先（既定 backend/recordings/raw）")
    output.add_argument("--results-dir", type=Path, default=None, help="グラフの出力先（既定 backend/results）")
    output.add_argument("--no-plot", action="store_true", help="グラフを保存しない")
    _add_analysis_options(record)
    record.set_defaults(handler=run_record)

    analyze = commands.add_parser(
        "analyze",
        help="音声ファイルから全特徴量を算出する",
        description="任意の音声ファイル（WAV など）から SPEC 3.1 の全特徴量を算出する。",
    )
    analyze.add_argument("files", nargs="+", type=Path, help="音声ファイル")
    analyze.add_argument("--plot", action="store_true", help="波形・FFT グラフも保存する")
    analyze.add_argument("--results-dir", type=Path, default=None, help="グラフの出力先（既定 backend/results）")
    analyze.add_argument("--json", action="store_true", help="結果を JSON で出力する")
    _add_analysis_options(analyze)
    analyze.set_defaults(handler=run_analyze)

    devices = commands.add_parser("devices", help="入力デバイスの一覧を表示する")
    devices.set_defaults(handler=run_devices)
    return parser


def _add_analysis_options(parser: argparse.ArgumentParser) -> None:
    group = parser.add_argument_group("解析（既定値は docs/SPEC.md 3.1。帯域は未実測の初期仮説）")
    group.add_argument("--fft-size", type=int, default=dsp.FFT_SIZE, help="FFT サイズ（既定 2048）")
    group.add_argument("--hop-size", type=int, default=None, help="フレームのホップ（既定 fft-size の半分）")
    group.add_argument(
        "--low-band", type=float, nargs=2, default=list(dsp.LOW_BAND_HZ), metavar=("LOW_HZ", "HIGH_HZ"),
        help="低域の範囲（既定 100 1000）",
    )
    group.add_argument(
        "--high-band", type=float, nargs=2, default=list(dsp.HIGH_BAND_HZ), metavar=("LOW_HZ", "HIGH_HZ"),
        help="高域の範囲（既定 2000 8000）",
    )
    group.add_argument(
        "--min-frame-rms", type=float, default=0.0,
        help="この RMS 未満のフレームをスペクトル特徴量の要約から除く（既定 0 = 全フレーム）",
    )


def _analyze(samples, sample_rate: int, args: argparse.Namespace) -> SignalAnalysis:
    return dsp.analyze_signal(
        samples,
        sample_rate,
        fft_size=args.fft_size,
        hop_size=args.hop_size,
        low_band_hz=(args.low_band[0], args.low_band[1]),
        high_band_hz=(args.high_band[0], args.high_band[1]),
        min_frame_rms=args.min_frame_rms,
    )


# ---------------------------------------------------------------------------
# record
# ---------------------------------------------------------------------------
def run_record(args: argparse.Namespace) -> int:
    raw_dir: Path = args.raw_dir or paths.default_raw_dir()
    results_dir: Path = args.results_dir or paths.default_results_dir()
    csv_path = raw_dir / metadata.METADATA_FILENAME
    session_id = args.session_id or datetime.now().strftime("%Y%m%d")

    # 録り終えてからメタデータ不備で失敗しないよう、書き込めるかを先に確かめる。
    draft = metadata.RecordingMetadata(
        filename="pending.wav",
        session_id=session_id,
        speaker_id=args.speaker_id,
        condition=args.condition,
        mic_position=args.mic_position,
        voice_type=args.voice_type,
        device_name=args.device_name or "",
        sample_rate=args.sample_rate,
    )
    draft.validate()
    if csv_path.exists() and csv_path.stat().st_size > 0:
        metadata.read_metadata(csv_path)

    print(
        f"条件: {args.condition} / マイク位置: {args.mic_position} / 発声: {args.voice_type} / "
        f"発声者: {args.speaker_id} / セッション: {session_id}"
    )
    _countdown(args.countdown)
    print(f"● 録音中（{args.duration:g} 秒）...", flush=True)
    recording = recorder.record(args.duration, args.sample_rate, recorder.parse_device(args.device))
    print("■ 録音終了")

    wav_path = _unique_path(raw_dir / _recording_filename(draft, datetime.now()))
    audio_io.save_wav(wav_path, recording.samples, recording.sample_rate)
    entry = metadata.RecordingMetadata(
        filename=wav_path.name,
        session_id=session_id,
        speaker_id=args.speaker_id,
        condition=args.condition,
        mic_position=args.mic_position,
        voice_type=args.voice_type,
        device_name=args.device_name or recording.device_name,
        sample_rate=recording.sample_rate,
    )
    metadata.append_metadata(csv_path, entry)
    print(f"保存: {wav_path}")
    print(f"追記: {csv_path}")

    # ここから先で失敗しても、録音とメタデータは保存済み。
    analysis = _analyze(recording.samples, recording.sample_rate, args)
    print()
    print(format_report(wav_path.name, analysis))
    _print_warnings(analysis)

    if not args.no_plot:
        plot_path = _save_plot(recording.samples, analysis, results_dir, wav_path.stem, _label_line(entry))
        print(f"グラフ: {plot_path}")
    return 0


def _countdown(seconds: int) -> None:
    for remaining in range(seconds, 0, -1):
        print(f"  {remaining}...", flush=True)
        time.sleep(1.0)


def _slug(value: str) -> str:
    """ファイル名に使える文字だけにする。"""
    return re.sub(r"[^0-9A-Za-z._-]+", "-", value.strip()).strip("-") or "unknown"


def _recording_filename(entry: metadata.RecordingMetadata, now: datetime) -> str:
    parts = (
        now.strftime("%Y%m%d-%H%M%S"),
        _slug(entry.session_id),
        _slug(entry.speaker_id),
        entry.condition,
        entry.mic_position,
        entry.voice_type,
    )
    return "_".join(parts) + ".wav"


def _unique_path(path: Path) -> Path:
    candidate = path
    counter = 2
    while candidate.exists():
        candidate = path.with_name(f"{path.stem}-{counter}{path.suffix}")
        counter += 1
    return candidate


def _label_line(entry: metadata.RecordingMetadata) -> str:
    return (
        f"{entry.condition} / mic {entry.mic_position} / {entry.voice_type} / "
        f"speaker {entry.speaker_id} / session {entry.session_id}"
    )


def _print_warnings(analysis: SignalAnalysis) -> None:
    levels = analysis.levels
    if levels.peak == 0.0:
        print(
            "[警告] 録音が完全な無音（全サンプル 0）です。OS のマイク権限（macOS: システム設定 > "
            "プライバシーとセキュリティ > マイク でターミナルを許可）と入力デバイスを確認してください。"
        )
    elif levels.clipping_rate > 0.0:
        print(
            f"[警告] クリッピングを検出しました（{levels.clipping_rate * 100:.2f} %）。"
            "入力ゲインを下げるかマイクを離して録り直してください。"
        )


# ---------------------------------------------------------------------------
# analyze
# ---------------------------------------------------------------------------
def run_analyze(args: argparse.Namespace) -> int:
    results_dir: Path = args.results_dir or paths.default_results_dir()
    reports: list[dict[str, object]] = []

    for index, path in enumerate(args.files):
        if not path.is_file():
            raise FileNotFoundError(f"ファイルが見つかりません: {path}")
        samples, sample_rate = audio_io.load_audio(path)
        analysis = _analyze(samples, sample_rate, args)

        plot_path = None
        if args.plot:
            plot_path = _save_plot(samples, analysis, results_dir, path.stem, None)

        if args.json:
            report: dict[str, object] = {"file": str(path), **analysis.to_dict()}
            if plot_path is not None:
                report["plot"] = str(plot_path)
            reports.append(report)
        else:
            if index:
                print()
            print(format_report(str(path), analysis))
            if plot_path is not None:
                print(f"グラフ: {plot_path}")

    if args.json:
        print(json.dumps(reports if len(reports) > 1 else reports[0], ensure_ascii=False, indent=2))
    return 0


# ---------------------------------------------------------------------------
# devices
# ---------------------------------------------------------------------------
def run_devices(args: argparse.Namespace) -> int:
    devices = recorder.list_input_devices()
    if not devices:
        print("入力デバイスが見つかりません。")
        return 1
    print("番号  既定  ch  既定レート  名前")
    for device in devices:
        mark = "*" if device.is_default else " "
        print(
            f"{device.index:>4}   {mark}   {device.max_input_channels:>2}  "
            f"{device.default_sample_rate:>8.0f} Hz  {device.name}"
        )
    return 0


# ---------------------------------------------------------------------------
# 共通
# ---------------------------------------------------------------------------
def _save_plot(samples, analysis: SignalAnalysis, results_dir: Path, stem: str, labels: str | None) -> Path:
    title = stem if labels is None else labels
    subtitle = None
    if labels is not None:
        levels = analysis.levels
        subtitle = (
            f"{stem}.wav   RMS {levels.rms:.4f} ({levels.dbfs:.1f} dBFS)   Peak {levels.peak:.4f}   "
            f"Clipping {levels.clipping_rate * 100:.2f} %   {analysis.sample_rate} Hz   "
            f"{analysis.duration_seconds:.2f} s"
        )
    return plotting.save_overview_figure(
        samples, analysis, results_dir / PLOT_SUBDIR / f"{stem}.png", title=title, subtitle=subtitle
    )


def format_report(name: str, analysis: SignalAnalysis) -> str:
    """特徴量の表示用テキスト。"""
    levels = analysis.levels
    low, high = analysis.low_band_hz, analysis.high_band_hz
    ratio = analysis.band_energy_ratio
    centroid = analysis.spectral_centroid_hz
    rolloff = analysis.spectral_rolloff_hz

    frames = f"{analysis.num_selected_frames} フレームの中央値"
    if analysis.num_selected_frames != analysis.num_frames:
        frames += f"（全 {analysis.num_frames} 中、RMS >= {analysis.min_frame_rms:g}）"

    lines = [
        f"ファイル           : {name}",
        f"サンプルレート     : {analysis.sample_rate} Hz",
        f"長さ               : {analysis.duration_seconds:.2f} 秒（{analysis.num_samples} サンプル）",
        "--- 音量（信号全体）",
        f"RMS                : {levels.rms:.5f}",
        f"dBFS               : {levels.dbfs:.2f}",
        f"Peak               : {levels.peak:.5f}",
        f"Clipping Rate      : {levels.clipping_rate * 100:.3f} %",
        f"--- スペクトル（FFT {analysis.fft_size} / hop {analysis.hop_size}、{frames}）",
        f"Band Energy Ratio  : {ratio.median:.5f}   "
        f"[{high[0]:g}-{high[1]:g} Hz / {low[0]:g}-{low[1]:g} Hz]  平均 {ratio.mean:.5f}",
        f"Spectral Centroid  : {centroid.median:.1f} Hz   平均 {centroid.mean:.1f} Hz",
        f"Spectral Rolloff   : {rolloff.median:.1f} Hz   平均 {rolloff.mean:.1f} Hz",
    ]
    return "\n".join(lines)


if __name__ == "__main__":
    raise SystemExit(main())
