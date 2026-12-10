"""波形・音量推移・FFT スペクトルのグラフ出力（BE-P0-2）。

GUI の無い環境でも動くよう、pyplot を使わず Agg キャンバスへ直接描く。
図中の文字は英語にしている（既定フォントに日本語グリフが無く、文字化けするため）。
"""

from __future__ import annotations

from pathlib import Path

import numpy as np
from matplotlib.backends.backend_agg import FigureCanvasAgg
from matplotlib.figure import Figure
from numpy.typing import ArrayLike

from ani_audio import dsp
from ani_audio.dsp import SignalAnalysis

# 配色: 系列は 1 色、注釈（帯域）は淡い面、文字と軸は無彩色。
_SURFACE = "#ffffff"
_TEXT = "#191919"
_TEXT_SECONDARY = "#666666"
_GRID = "#e6e6e6"
_SERIES = "#257de0"
_LOW_BAND = "#00b894"
_HIGH_BAND = "#f47230"

#: これより長い波形は区間ごとの最小・最大で描く（描画時間と見た目を保つため）。
_MAX_WAVEFORM_POINTS = 4000
_MIN_PLOT_HZ = 20.0
_LEVEL_FLOOR_DB = -120.0


def save_overview_figure(
    samples: ArrayLike,
    analysis: SignalAnalysis,
    output_path: str | Path,
    title: str,
    subtitle: str | None = None,
) -> Path:
    """波形・フレーム音量・平均スペクトルを 1 枚の PNG に保存する。"""
    x = dsp.as_mono_float32(samples)
    target = Path(output_path)
    target.parent.mkdir(parents=True, exist_ok=True)

    figure = Figure(figsize=(10.0, 9.0), dpi=150, facecolor=_SURFACE)
    FigureCanvasAgg(figure)
    grid = figure.add_gridspec(3, 1, height_ratios=(1.0, 0.8, 1.3), hspace=0.5)
    waveform_axes = figure.add_subplot(grid[0])
    level_axes = figure.add_subplot(grid[1], sharex=waveform_axes)
    spectrum_axes = figure.add_subplot(grid[2])

    _draw_waveform(waveform_axes, x, analysis.sample_rate)
    _draw_frame_level(level_axes, analysis)
    _draw_spectrum(spectrum_axes, analysis)

    figure.suptitle(title, x=0.07, y=0.975, ha="left", fontsize=13, fontweight="bold", color=_TEXT)
    figure.text(0.07, 0.94, subtitle or _default_subtitle(analysis), ha="left", fontsize=9.5, color=_TEXT_SECONDARY)
    figure.subplots_adjust(left=0.07, right=0.97, top=0.89, bottom=0.06)
    figure.savefig(target, facecolor=_SURFACE)
    return target


def _default_subtitle(analysis: SignalAnalysis) -> str:
    levels = analysis.levels
    return (
        f"RMS {levels.rms:.4f} ({levels.dbfs:.1f} dBFS)   Peak {levels.peak:.4f}   "
        f"Clipping {levels.clipping_rate * 100:.2f} %   "
        f"{analysis.sample_rate} Hz   {analysis.duration_seconds:.2f} s"
    )


def _style(axes, title: str, xlabel: str, ylabel: str) -> None:
    axes.set_facecolor(_SURFACE)
    axes.set_title(title, loc="left", fontsize=10.5, color=_TEXT, pad=6)
    axes.set_xlabel(xlabel, fontsize=9, color=_TEXT_SECONDARY)
    axes.set_ylabel(ylabel, fontsize=9, color=_TEXT_SECONDARY)
    axes.grid(True, color=_GRID, linewidth=0.8)
    axes.set_axisbelow(True)
    axes.tick_params(colors=_TEXT_SECONDARY, labelsize=8.5, length=0)
    for side in ("top", "right"):
        axes.spines[side].set_visible(False)
    for side in ("left", "bottom"):
        axes.spines[side].set_color(_GRID)


def _draw_waveform(axes, x: np.ndarray, sample_rate: int) -> None:
    _style(axes, "Waveform", "Time (s)", "Amplitude")
    duration = x.size / sample_rate if x.size else 0.0

    if x.size > _MAX_WAVEFORM_POINTS * 2:
        bins = _MAX_WAVEFORM_POINTS
        usable = (x.size // bins) * bins
        blocks = x[:usable].reshape(bins, -1)
        times = (np.arange(bins) + 0.5) * (usable / bins) / sample_rate
        axes.fill_between(times, blocks.min(axis=1), blocks.max(axis=1), color=_SERIES, linewidth=0.4)
    elif x.size:
        axes.plot(np.arange(x.size) / sample_rate, x, color=_SERIES, linewidth=0.8)

    for level in (dsp.CLIPPING_THRESHOLD, -dsp.CLIPPING_THRESHOLD):
        axes.axhline(level, color=_TEXT_SECONDARY, linewidth=0.8, linestyle=(0, (4, 3)))
    axes.annotate(
        f"clipping threshold ±{dsp.CLIPPING_THRESHOLD}",
        xy=(1.0, dsp.CLIPPING_THRESHOLD),
        xycoords=("axes fraction", "data"),
        xytext=(-4, -11),
        textcoords="offset points",
        ha="right",
        fontsize=8,
        color=_TEXT_SECONDARY,
    )
    axes.set_ylim(-1.08, 1.08)
    axes.set_xlim(0.0, max(duration, 1e-3))


def _draw_frame_level(axes, analysis: SignalAnalysis) -> None:
    _style(axes, f"Level per frame ({analysis.fft_size} samples)", "Time (s)", "dBFS")
    if analysis.num_frames:
        centers = analysis.frame_times + analysis.fft_size / (2.0 * analysis.sample_rate)
        levels = np.maximum(analysis.frame_dbfs, _LEVEL_FLOOR_DB)
        axes.plot(centers, levels, color=_SERIES, linewidth=1.6)
        # 下端は最小値の少し下（10 dB 刻み）に合わせ、上端は 0 dBFS 固定にする。
        bottom = max(_LEVEL_FLOOR_DB, 10.0 * np.floor((float(levels.min()) - 5.0) / 10.0))
        axes.set_ylim(min(bottom, -20.0), 3.0)
    else:
        axes.set_ylim(_LEVEL_FLOOR_DB, 3.0)


def _draw_spectrum(axes, analysis: SignalAnalysis) -> None:
    frames_note = f"{analysis.num_selected_frames} frames"
    _style(
        axes,
        f"Mean spectrum (Hann, FFT {analysis.fft_size}, {frames_note})",
        "Frequency (Hz)",
        "Level (dB re full-scale sine)",
    )
    nyquist = analysis.sample_rate / 2.0
    frequencies = analysis.frequencies
    visible = frequencies >= _MIN_PLOT_HZ

    # 振幅 1.0 の正弦波がビン中心にあるとき M = N/4 になるので、それを 0 dB とする。
    reference_power = (analysis.fft_size / 4.0) ** 2
    with np.errstate(divide="ignore"):
        level_db = 10.0 * np.log10(analysis.mean_power_spectrum / reference_power)
    level_db = np.maximum(level_db, _LEVEL_FLOOR_DB - 40.0)

    axes.set_xscale("log")
    axes.set_xlim(_MIN_PLOT_HZ, nyquist)
    for band, color, label in (
        (analysis.low_band_hz, _LOW_BAND, "low band"),
        (analysis.high_band_hz, _HIGH_BAND, "high band"),
    ):
        low = max(band[0], _MIN_PLOT_HZ)
        high = min(band[1], nyquist)
        if high <= low:
            continue
        axes.axvspan(low, high, color=color, alpha=0.12, linewidth=0)
        axes.annotate(
            f"{label}\n{band[0]:g}–{band[1]:g} Hz",
            xy=(np.sqrt(low * high), 1.0),
            xycoords=("data", "axes fraction"),
            xytext=(0, -5),
            textcoords="offset points",
            ha="center",
            va="top",
            fontsize=8,
            color=_TEXT_SECONDARY,
        )

    if np.any(visible) and analysis.num_selected_frames:
        axes.plot(frequencies[visible], level_db[visible], color=_SERIES, linewidth=1.6)
        top = float(np.max(level_db[visible]))
        axes.set_ylim(max(top - 100.0, _LEVEL_FLOOR_DB - 40.0), top + 18.0)

        for value, label in (
            (analysis.spectral_centroid_hz.median, "median centroid"),
            (analysis.spectral_rolloff_hz.median, "median rolloff"),
        ):
            if not (_MIN_PLOT_HZ < value < nyquist):
                continue
            # 上部の帯域ラベルに重ならない高さで止める。
            axes.axvline(value, ymax=0.84, color=_TEXT_SECONDARY, linewidth=0.9, linestyle=(0, (4, 3)))
            axes.annotate(
                f"{label} {value:.0f} Hz",
                xy=(value, 0.0),
                xycoords=("data", "axes fraction"),
                xytext=(3, 5),
                textcoords="offset points",
                rotation=90,
                ha="left",
                va="bottom",
                fontsize=8,
                color=_TEXT_SECONDARY,
                bbox={"facecolor": _SURFACE, "alpha": 0.75, "edgecolor": "none", "pad": 1.0},
            )

    ticks = [t for t in (20, 50, 100, 200, 500, 1000, 2000, 5000, 10000, 20000) if _MIN_PLOT_HZ <= t <= nyquist]
    axes.set_xticks(ticks)
    axes.set_xticklabels([f"{t // 1000}k" if t >= 1000 else str(t) for t in ticks])
    axes.minorticks_off()
