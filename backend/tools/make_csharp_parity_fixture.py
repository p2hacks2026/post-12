"""C# 実装（Unity 側）の計算結果を、Python 側テストの正解データとして書き出す。

`frontend/Assets/Scripts/ANi/Audio/AudioFeatureMath.cs` を Unity 同梱のコンパイラでビルドして
テスト入力に対して実行し、入力と出力を `tests/fixtures/csharp_level_features.json` に保存する。
`tests/test_csharp_parity.py` がこの JSON を使って、Python 実装が C# と一致することを検証する。

C# 側の計算式を変えたら、このスクリプトで JSON を作り直すこと（Unity のインストールが必要）:

    uv run python tools/make_csharp_parity_fixture.py

Unity の場所が既定と違う場合は環境変数 `UNITY_SCRIPTING_DIR` に
`<Unity>/Contents/Resources/Scripting`（Windows は `<Unity>/Editor/Data`）を指定する。
"""

from __future__ import annotations

import hashlib
import json
import os
import struct
import subprocess
import sys
import tempfile
from pathlib import Path

import numpy as np

BACKEND = Path(__file__).resolve().parents[1]
CSHARP_SOURCE = BACKEND.parent / "frontend/Assets/Scripts/ANi/Audio/AudioFeatureMath.cs"
FIXTURE = BACKEND / "tests/fixtures/csharp_level_features.json"
DEFAULT_SCRIPTING_DIR = "/Applications/Unity/Hub/Editor/6000.3.27f1/Unity.app/Contents/Resources/Scripting"

HARNESS = r"""
using System;
using System.Globalization;
using System.IO;
using ANi.Audio;

public static class Harness
{
    public static int Main(string[] args)
    {
        using (var reader = new BinaryReader(File.OpenRead(args[0])))
        {
            int cases = reader.ReadInt32();
            for (int c = 0; c < cases; c++)
            {
                var samples = new float[reader.ReadInt32()];
                for (int i = 0; i < samples.Length; i++) samples[i] = reader.ReadSingle();
                LevelFeatures f = AudioFeatureMath.ComputeLevels(samples);
                Console.WriteLine(string.Join(" ",
                    f.Rms.ToString("R", CultureInfo.InvariantCulture),
                    f.Peak.ToString("R", CultureInfo.InvariantCulture),
                    f.Dbfs.ToString("R", CultureInfo.InvariantCulture),
                    f.ClippingRate.ToString("R", CultureInfo.InvariantCulture)));
            }
        }
        return 0;
    }
}
"""


def build_cases() -> list[tuple[str, np.ndarray]]:
    rng = np.random.default_rng(20261211)
    n = 512
    t = np.arange(n) / 44100.0
    threshold = np.float32(0.99)
    cases = [
        ("empty", np.zeros(0)),
        ("silence", np.zeros(n)),
        ("single_sample", np.array([-0.25])),
        ("below_dbfs_floor", np.full(n, 1e-9)),
        ("sine_440hz_half_scale", 0.5 * np.sin(2 * np.pi * 440.0 * t)),
        ("quiet_noise", rng.normal(0.0, 0.003, n)),
        ("voice_like_noise", rng.normal(0.0, 0.12, n) * np.hanning(n)),
        ("clipped_noise", np.clip(rng.normal(0.0, 0.7, n), -1.0, 1.0)),
        ("full_scale_square", np.where(np.arange(n) % 2 == 0, 1.0, -1.0)),
        (
            "clipping_boundary",
            np.array(
                [
                    threshold,
                    np.nextafter(threshold, np.float32(0)),
                    np.nextafter(threshold, np.float32(1)),
                    -threshold,
                    -np.nextafter(threshold, np.float32(0)),
                    1.0,
                    -1.0,
                    0.5,
                ],
                dtype=np.float32,
            ),
        ),
    ]
    return [(name, np.asarray(values, dtype=np.float32)) for name, values in cases]


def run_csharp(cases: list[tuple[str, np.ndarray]]) -> list[dict[str, float]]:
    scripting = Path(os.environ.get("UNITY_SCRIPTING_DIR", DEFAULT_SCRIPTING_DIR))
    dotnet = scripting / "NetCoreRuntime/dotnet"
    csc = scripting / "DotNetSdkRoslyn/csc.dll"
    netstandard = scripting / "NetStandard/ref/2.1.0/netstandard.dll"
    for required in (dotnet, csc, netstandard, CSHARP_SOURCE):
        if not required.exists():
            sys.exit(f"見つかりません: {required}\nUNITY_SCRIPTING_DIR を確認してください。")

    runtime = sorted((scripting / "NetCoreRuntime/shared/Microsoft.NETCore.App").iterdir())[-1].name

    with tempfile.TemporaryDirectory() as tmp:
        work = Path(tmp)
        (work / "Harness.cs").write_text(HARNESS, encoding="utf-8")
        with (work / "input.bin").open("wb") as handle:
            handle.write(struct.pack("<i", len(cases)))
            for _, samples in cases:
                handle.write(struct.pack("<i", samples.size))
                handle.write(samples.astype("<f4").tobytes())
        (work / "Harness.runtimeconfig.json").write_text(
            json.dumps(
                {
                    "runtimeOptions": {
                        "tfm": "net" + ".".join(runtime.split(".")[:2]),
                        "framework": {"name": "Microsoft.NETCore.App", "version": runtime},
                    }
                }
            ),
            encoding="utf-8",
        )
        subprocess.run(
            [
                str(dotnet), str(csc), "-nologo", "-target:exe", "-langversion:9.0", "-nostdlib+",
                f"-r:{netstandard}", f"-out:{work / 'Harness.dll'}", str(work / "Harness.cs"), str(CSHARP_SOURCE),
            ],
            check=True,
        )
        output = subprocess.run(
            [str(dotnet), str(work / "Harness.dll"), str(work / "input.bin")],
            check=True, capture_output=True, text=True,
        ).stdout

    results = []
    for line in output.strip().splitlines():
        rms, peak, dbfs, clipping_rate = (float(value) for value in line.split())
        results.append({"rms": rms, "peak": peak, "dbfs": dbfs, "clipping_rate": clipping_rate})
    if len(results) != len(cases):
        sys.exit(f"C# の出力行数 {len(results)} がケース数 {len(cases)} と一致しません。")
    return results


def main() -> None:
    cases = build_cases()
    expected = run_csharp(cases)
    fixture = {
        "description": (
            "Outputs of the Unity C# implementation (AudioFeatureMath.ComputeLevels) for fixed inputs. "
            "Regenerate with: uv run python tools/make_csharp_parity_fixture.py"
        ),
        "source": "frontend/Assets/Scripts/ANi/Audio/AudioFeatureMath.cs",
        "source_sha256": hashlib.sha256(CSHARP_SOURCE.read_bytes()).hexdigest(),
        "sample_encoding": "little-endian float32, hex",
        "cases": [
            {"name": name, "samples_hex": samples.astype("<f4").tobytes().hex(), "expected": result}
            for (name, samples), result in zip(cases, expected)
        ],
    }
    FIXTURE.parent.mkdir(parents=True, exist_ok=True)
    FIXTURE.write_text(json.dumps(fixture, indent=1) + "\n", encoding="utf-8")
    print(f"{len(cases)} ケースを書き出しました: {FIXTURE}")
    for (name, _), result in zip(cases, expected):
        print(f"  {name:24s} {result}")


if __name__ == "__main__":
    main()
