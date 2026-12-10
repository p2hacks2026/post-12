# Backend / Acoustic Research (Python)

ANi の**音響実験・周波数解析・特徴量設計・軽量分類モデル学習**（および必要になった場合の補助 API）を置くフォルダです。

> **Note**: ANi はスマホアプリ上でリアルタイム処理を完結させる方針のため、現時点では Web API サーバーではなく **Python による音響解析・検証基盤** が中心になります（サーバーが完全に不要と確定したら、将来的にフォルダ名を変更する可能性があります）。

## 仕様・タスク一覧
実装仕様と作業タスク（`BE-P0-1` 〜 `BE-P2-2`）は [../docs/SPEC.md](../docs/SPEC.md) を参照してください。

## セットアップ
Python 3.11 以上と [uv](https://docs.astral.sh/uv/) を使います。

```bash
cd backend
uv sync          # 仮想環境 (.venv) の作成と依存のインストール
uv run pytest    # 単体テスト
```

Linux で録音する場合だけ PortAudio が別途必要です（`sudo apt install libportaudio2`）。解析とテストには不要です。

## 使い方

### 1. ラベル付き録音（録音 → メタデータ追記 → 指標表示 → グラフ保存）
```bash
uv run ani-audio record --condition ani_full --mic-position behind --voice-type shout --speaker-id s01
```

1 コマンドで次をまとめて行います。

1. 3 秒カウントダウン後に 5 秒録音（`--countdown` / `--duration` で変更）
2. `recordings/raw/<日時>_<session>_<speaker>_<condition>_<mic>_<voice>.wav` に保存（モノラル 32-bit float）
3. `recordings/raw/metadata.csv` に 1 行追記（無ければヘッダー付きで作成）
4. RMS / dBFS / Peak / クリッピング率とスペクトル特徴量を表示（クリッピング・完全無音は警告）
5. 波形・フレーム音量・FFT スペクトルの図を `results/waveform_fft/<同名>.png` に保存

| オプション | 内容 |
|---|---|
| `--condition` | `no_device` / `pvc_only` / `pvc_urethane` / `pvc_baffle` / `ani_full` / `cloth_hand` / `mask` / `ambient` |
| `--mic-position` | `none` / `front` / `middle` / `behind` |
| `--voice-type` | `silence` / `white_noise` / `pink_noise` / `sine_sweep` / `quiet` / `normal` / `loud` / `shout` |
| `--speaker-id` | 発声者 ID（必須） |
| `--session-id` | セッション ID（省略時は今日の日付 `YYYYMMDD`） |
| `--device` | 入力デバイスの番号または名前の一部（`uv run ani-audio devices` で確認。省略時は OS 既定） |
| `--device-name` | `metadata.csv` に書くデバイス名（省略時は録音デバイス名） |
| `--sample-rate` | 要求サンプルレート（既定 44100。非対応なら端末の既定レートで録り、実際の値を記録） |

> macOS で初めて録音するときは、ターミナル（または IDE）へのマイク許可を求められます。拒否すると全サンプルが 0 になり、その旨の警告が出ます。

### 2. 既存の音声ファイルを解析
```bash
uv run ani-audio analyze path/to/a.wav                 # 全特徴量を表示
uv run ani-audio analyze recordings/raw/*.wav --plot   # 図も保存
uv run ani-audio analyze a.wav --json                  # JSON で出力
```

ステレオや 16-bit PCM、44100 Hz 以外の WAV もそのまま扱えます（モノラル化のみ行い、リサンプリングはせず実際のレートで周波数を計算します）。

解析条件は引数で差し替えられます: `--fft-size` / `--hop-size` / `--low-band LOW HIGH` / `--high-band LOW HIGH` / `--min-frame-rms`（無音フレームをスペクトル特徴量の要約から除外。既定は除外なし）。

## 共通 DSP 定義（フロントエンドと共有）
`src/ani_audio/dsp.py` が [SPEC 3.1](../docs/SPEC.md) の定義そのものです。Unity 側の `frontend/Assets/Scripts/ANi/Audio/AudioFeatureMath.cs` と同じ式・同じ数値型で計算しており、`tests/test_csharp_parity.py` が C# の実行結果（`tests/fixtures/csharp_level_features.json`）と一致することを検証します。

SPEC に明記のない点は、C# 側で同じ結果を再現できるよう次のとおり固定しています（Unity で FFT を実装するときはこれに合わせてください）。

| 項目 | 固定した定義 |
|---|---|
| Hann 窓 | 周期型 `w[n] = 0.5 - 0.5 * cos(2πn / N)`（`numpy.hanning` の対称型ではない） |
| 振幅スペクトル `M[k]` | 窓掛け後の片側 DFT の絶対値。正規化なし、`k = 0 .. N/2` |
| 帯域の端 | 両端を含む（`low <= f[k] <= high`） |
| ロールオフ | エネルギーは `M[k]^2`。累積が全体の 85% 以上になる最初のビンの周波数。無音は 0 Hz |
| クリッピング判定 | float32 同士で `|x| >= 0.99` |
| フレーム分割 | ホップは既定で `fft_size / 2`。末尾の端数は捨て、1 フレーム未満の信号だけ 0 埋め |
| ファイル単位の値 | 音量系は全サンプルで計算。スペクトル系はフレームごとに計算し、中央値を代表値として表示 |

C# 側の計算式を変えたときは、正解データを作り直してください（Unity のインストールが必要）。

```bash
uv run python tools/make_csharp_parity_fixture.py
```

## ディレクトリ構成
- `src/ani_audio/` : 共通 DSP（`dsp.py`）・WAV 入出力・メタデータ規約・録音・グラフ・CLI
- `tests/` : `pytest` 単体テスト（合成信号による特徴量検証、C# との一致検証、CLI の結合テスト）
- `tools/` : 開発補助スクリプト
- `experiments/` : マイク配置比較・条件比較などの実験スクリプト（今後追加）
- `recordings/raw/` : 生録音データと `metadata.csv`（`.gitignore` 対象。個人の声・大容量データを Git に入れない）
- `results/` : グラフ・測定レポート出力先（録音ごとに自動生成される `results/waveform_fft/` は `.gitignore` 対象）
- `configs/` : フロントエンド（Unity）へ渡す `ani_classifier_config.json` 等の出力先（今後追加）
