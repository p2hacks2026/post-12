# ANi 開発仕様書・作業一覧（AI / チーム開発向け）

このドキュメントは、**P2HACKS2026 ハッカソン作品「ANi」** の開発仕様書です。  
チームメンバーおよびコーディング支援 AI（Antigravity / Claude / Cursor / Codex 等）に**そのまま渡して設計・実装を進められる粒度**でまとめています。

---

## 0. AI・開発者向け 必須ルール（Guardrails）

実装を始める前に、以下のルールを必ず守ってください。

1. **プロダクトの本質を外さない**
   - ANi は「単なる消音装置」でも「単なる AI チャット妹アプリ」でもない。
   - **非電子の物理消音機構（アナログ音響フィルター）× リアルタイム音響解析（非言語）× Live2D 妹アバター制御** を統合した体験を作る。
   - LLM や音声認識（ASR）は必須ではない。P0〜P1 では**言葉の内容ではなく声の音響特徴量（音量・継続時間・周波数特性）**を中核にする。
2. **優先順位（P0 → P1 → P2）を厳守する**
   - ハッカソン期間が短いため、**P0（実機デモが動く最小構成）が完成する前に P2（ML 高度化や体験モード等）へ時間を使わない**。
3. **仮説と実測を混同しない**
   - 消音性能・周波数応答・ANi 識別精度は**現時点で未実測**。
   - 「高周波が必ず X dB 下がる」などの決め打ちハードコードは禁止。閾値・帯域・重みはすべて **Inspector または JSON 設定で差し替え可能** に実装する。
4. **既存プロジェクトとリポジトリの保護**
   - シーンファイル（`main.unity` 等）に API キーや秘密情報を絶対に保存しない。
   - 既存の Unity スクリプト（`Live2DExpressionController.cs` 等）の公開メソッドや Inspector 参照を無断で壊さない。新規コードは原則 `frontend/Assets/Scripts/ANi/` 配下に追加する。
   - Unity の自動生成物（`Library/`, `Logs/`, `Build_Unity/` 等）や生録音データ（`backend/recordings/raw/`）はコミットしない。
   - 新規スクリプトを追加・削除した際は、Unity 上で生成される対応 `.meta` ファイルも必ずセットで管理する（GitHub Actions の軽量 CI で自動検証される）。
5. **Unity の Inspector 手作業を最小化する（1クリック自動セットアップ）**
   - コンポーネント参照は可能な限り `Awake()` 内で `GetComponent` / `FindFirstObjectByType` により自動取得する。
   - シーンへの GameObject 追加・アタッチ・参照紐づけが必要な場合は、人手で Inspector を組ませず、必ず `frontend/Assets/Scripts/ANi/Editor/` に **Unity メニュー（例：`ANi/Setup Main Scene`）から 1 クリックで自動構成・保存できる Editor スクリプト** も併せて作成する。
   - `.unity` シーンファイルの生 YAML をテキストエディタ的に直接編集して GameObject を増やすことは避け（GUID / FileID 破損防止）、Editor スクリプト経由で構成する。

---

## 1. リポジトリ構成（案A）

```text
post-12/
├── .github/
│   ├── workflows/ci.yml       # 軽量ガードレールCI（秘密情報・.meta整合性・容量・Pythonテスト）
│   └── scripts/check_repo.py  # ローカルでも `python3 .github/scripts/check_repo.py` で実行可能
├── frontend/                  # スマホアプリ本体（Unity 6000.3.27f1 + Live2D Cubism 5）
│   ├── Assets/
│   │   ├── Scenes/            # main.unity（メインシーン）
│   │   ├── Scripts/           # 既存スクリプト + 新規は Scripts/ANi/ 配下へ配置
│   │   ├── Live2D/            # Live2D Cubism SDK for Unity
│   │   └── hiyori_free/       # 妹アバター（桃瀬ひより）モデル
│   ├── Packages/              # Unity パッケージ定義
│   ├── ProjectSettings/       # Unity プロジェクト設定
│   └── .gitignore
├── backend/                   # 音響実験・FFT解析・特徴量検証・軽量ML学習（Python）
│   │                          # ※ サーバーAPIが必要になった場合もここに配置
│   ├── src/                   # 共通DSP・特徴量抽出・学習・エクスポート
│   ├── experiments/           # マイク位置比較・周波数応答測定スクリプト
│   ├── recordings/raw/        # 生録音データ（.gitignore 対象）
│   ├── results/               # 可視化グラフ・レポート出力先
│   └── configs/               # Unity 連携用 JSON 出力先
├── hardware/                  # 消音デバイス設計データ（CAD / STL / 材料・手順）
├── docs/                      # 仕様書・実験ログ・共通メモ
│   └── SPEC.md                # 本ドキュメント
├── .gitignore
└── README.md                  # P2HACKS アピールシート
```

---

## 2. フロント ⇔ バックエンド共通仕様（DSP & Data Contract）

Python（`backend/`）での実験結果・閾値・モデルを、Unity（`frontend/`）でそのまま再現できるよう、以下の数値定義と JSON 契約を共通仕様とします。

### 2.1 音声・フレーム解析パラメータ（デフォルト値）

| 項目 | 値 | 備考 |
|---|---|---|
| サンプリングレート (`sample_rate`) | `44100 Hz` | 端末が `48000 Hz` 固定の場合は実測レートを使用し、周波数ビン計算（`bin * sample_rate / fft_size`）に反映する |
| チャンネル数 | `1`（モノラル） | PCM `float32` 範囲 `[-1.0, 1.0]` |
| FFT サイズ (`fft_size`) | `2048` | 約 46.4ms（@44.1kHz）。2の冪乗。 |
| ホップサイズ (`hop_size`) | `512`（Python解析時） | Unity リアルタイム処理ではフレーム毎に最新 `fft_size` サンプルを使用 |
| 窓関数 (`window`) | `Hann` 窓 | Python / Unity 双方で Hann 窓を適用してスペクトル漏れを抑制 |

### 2.2 共通特徴量の計算定義

1. **RMS**
   $$\text{RMS} = \sqrt{\frac{1}{N} \sum_{i=0}^{N-1} x_i^2}$$
2. **dBFS**
   $$\text{dBFS} = 20 \log_{10}(\max(\text{RMS}, 10^{-7}))$$
3. **Peak**
   $$\text{Peak} = \max_{0 \le i < N} |x_i|$$
4. **Clipping Rate**
   - `|x_i| >= 0.99` となるサンプルの割合（マイク配置評価・キャリブレーション警告に使用）。
5. **Band Energy（帯域エネルギー）**
   - 片側振幅スペクトル `M[k] = |FFT(x * hann)[k]|` に対し、対応周波数 `f[k] = k * sample_rate / fft_size` が `[f_min, f_max]` に含まれるビンのパワー合計 `E(f_min, f_max) = sum(M[k]^2)`。
6. **高低周波エネルギー比（Band Energy Ratio `R`）**
   $$R = \frac{E(f_{\text{high\_min}}, f_{\text{high\_max}})}{E(f_{\text{low\_min}}, f_{\text{low\_max}}) + \epsilon}$$
   - 初期仮説の帯域：`low = [100, 1000] Hz`、`high = [2000, 8000] Hz`、`ε = 1e-10`（※実測後に変更可能）。
7. **Spectral Centroid（スペクトル重心, Hz）**
   $$C = \frac{\sum_k f[k] \cdot M[k]}{\sum_k M[k] + \epsilon}$$
8. **Spectral Rolloff（85% ロールオフ周波数, Hz）**
   - 累積エネルギーが全体の `85%` に達する最小周波数 `f[k]`。

### 2.3 キャリブレーション設定スキーマ（Unity ローカル保存）

`Application.persistentDataPath/calibration_profile.json` に保存する形式：

```json
{
  "version": 1,
  "sampleRate": 44100,
  "ambientRms": 0.005,
  "normalVoiceRms": 0.04,
  "loudVoiceRms": 0.12,
  "shoutVoiceRms": 0.30,
  "vadStartThresholdRms": 0.015,
  "vadEndThresholdRms": 0.010,
  "reactThresholdRms": 0.10,
  "clippingDetected": false
}
```

### 2.4 ANi 分類設定スキーマ（Backend → Frontend 連携）

`backend/configs/ani_classifier_config.json` に出力し、Unity の `StreamingAssets/`（または `Resources/`）へ配置して読み込む形式：

```json
{
  "version": 1,
  "mode": "threshold",
  "dsp": {
    "sampleRate": 44100,
    "fftSize": 2048,
    "lowBandHz": [100, 1000],
    "highBandHz": [2000, 8000]
  },
  "thresholdRule": {
    "maxBandEnergyRatio": 0.15,
    "maxSpectralCentroidHz": 1200.0,
    "minSnrDb": 6.0
  },
  "linearModel": {
    "featureNames": ["band_energy_ratio", "spectral_centroid_hz", "spectral_rolloff_hz"],
    "means": [0.0, 0.0, 0.0],
    "stds": [1.0, 1.0, 1.0],
    "weights": [0.0, 0.0, 0.0],
    "bias": 0.0,
    "decisionThreshold": 0.5
  }
}
```

- `mode`: `"threshold"`（P1 簡易判定）または `"logistic_regression"`（P2 線形モデル）。
- この形式なら、Unity 側に外部 ML ランタイムを入れなくても **純粋な C#（数行のドット積＋シグモイド）で iOS / Android / Mac 全環境でゼロ遅延推論**できる。

---

## 3. フロントエンド仕様（`frontend/`：Unity + Live2D）

### 3.1 実行環境・既存コード資産

- **Unity バージョン**: `6000.3.27f1`（URP `17.3.0`, Input System `1.20.1`, TextMeshPro / uGUI）
- **メインシーン**: `frontend/Assets/Scenes/main.unity`
- **既存スクリプト（`frontend/Assets/Scripts/`）**:
  - `Live2DExpressionController.cs`
    - `Exp3s` enum（現在 `normal`, `smile`）＋ Inspector の `ExpressionMapping[]` で安全に表情切替。
    - 既存公開メソッド：`ChangeExpressionon(string expression)`（※元コードのタイポ `on` を維持）。
    - `CubismEyeBlinkController`（実行順序 400）と `CubismExpressionController`（実行順序 300）の競合を自動回避する実装済み。
  - `ViewSubtitlePanel.cs`
    - `public void Show(string text)` で画面下部に字幕テキストを表示。**ANi の妹の台詞表示にそのまま流用可能**。
  - `PresenterSubtitlePanel.cs`
    - 素の C# `event` で Controller と `ViewSubtitlePanel` を接続（UniRx 不使用）。
  - `ResponsiveCamera.cs`
    - 基準解像度 `1080x2340`（縦持ちスマホ）対応カメラ。
  - `LLMController.cs` / `SpeechController.cs` / `AsrApiController.cs`
    - 元のチャット用スクリプト。ANi モードでは**無効化またはモード切替で非アクティブ**にする（削除は必須ではない）。

### 3.2 Live2D モデル（`hiyori_free_t08`）の実在パラメータ ID

`frontend/Assets/hiyori_free/runtime/hiyori_free_t08.cdi3.json` で確認済みの制御対象パラメータ：

| 用途 | パラメータ ID | 制御イメージ |
|---|---|---|
| 顔の向き・傾き | `ParamAngleX`, `ParamAngleY`, `ParamAngleZ` | 傾聴時の首傾げ、驚き時の動き |
| 照れ | `ParamCheek` | 労い・照れ演出 |
| 目の開閉・笑顔 | `ParamEyeLOpen`, `ParamEyeROpen`, `ParamEyeLSmile`, `ParamEyeRSmile` | 驚きで目を見開く・笑顔 |
| 眉 | `ParamBrowLForm`, `ParamBrowRForm` | 心配・驚き・優しさ |
| 口 | `ParamMouthForm`, `ParamMouthOpenY` | 驚きの口開き・微笑み |
| 体の動き | `ParamBodyAngleX`, `ParamBodyAngleY`, `ParamBodyAngleZ` | 音量変化率に応じた跳ね・揺れ |
| 腕 | `ParamArmLA`, `ParamArmRA` | リアクションの強弱 |

> **実装上の重要注意（Live2D Cubism）**:  
> `CubismModel.Parameters` の値をスクリプトから直接上書きする場合、通常の `Update()` だと `CubismExpressionController` / `CubismEyeBlinkController` 等に上書きされる。**`LateUpdate()` または `ICubismUpdatable`（適切な `ExecutionOrder`）** で `BlendToValue` / `Value` を適用すること。

### 3.3 新規スクリプトの推奨ディレクトリ構成

既存コードと衝突しないよう、新規コードはすべて `frontend/Assets/Scripts/ANi/` 配下に作成する。

```text
frontend/Assets/Scripts/ANi/
├── Audio/
│   └── MicrophoneInputProvider.cs      # PCMリングバッファ取得・権限確認
├── DSP/
│   ├── AcousticFeatures.cs             # 特徴量構造体（RMS, Peak, dBFS, R, Centroid 等）
│   └── AcousticAnalyzer.cs             # RMS / VAD / FFT(Hann) / 帯域エネルギー計算
├── Classifier/
│   ├── AniClassifierConfig.cs          # JSON デシリアライズ用モデル
│   └── AniUsageEstimator.cs            # 閾値判定 / ロジスティック回帰推論
├── Calibration/
│   ├── CalibrationProfile.cs           # キャリブレーション設定データ・保存/読込
│   └── CalibrationController.cs        # 4段階キャリブレーション進行制御
├── Interaction/
│   ├── InteractionState.cs             # IDLE / LISTENING / REACTING / CONTINUOUS_REACTION / RESPONDING
│   ├── InteractionEngine.cs            # ステートマシン（ヒステリシス・デバウンス・台詞選択）
│   └── DialogueRepository.cs           # 状態・強度別の妹の台詞テーブル
├── Avatar/
│   └── Live2DAcousticAvatarDriver.cs   # 状態＆特徴量 → Live2D パラメータ補間制御 + 表情切替
├── UI/
│   ├── AniSubtitlePresenter.cs         # InteractionEngine.OnDialogueChanged → ViewSubtitlePanel.Show
│   └── AcousticDebugOverlay.cs         # 審査・デバッグ用のリアルタイム数値表示UI
└── Editor/
    └── AniSceneSetupEditor.cs          # メニュー `ANi/Setup Main Scene` による1クリック自動セットアップ
```

### 3.4 インタラクション状態遷移仕様

```text
IDLE
  ├─ (RMS >= vadStartThreshold が startDebounceSec 継続) ──→ LISTENING
LISTENING
  ├─ (RMS >= reactThreshold が reactDebounceSec 継続)    ──→ REACTING
  ├─ (RMS <  vadEndThreshold が endHoldSec 継続)         ──→ RESPONDING
REACTING
  ├─ (発声継続時間 >= continuousDurationSec)             ──→ CONTINUOUS_REACTION
  ├─ (RMS <  vadEndThreshold が endHoldSec 継続)         ──→ RESPONDING
CONTINUOUS_REACTION
  ├─ (RMS <  vadEndThreshold が endHoldSec 継続)         ──→ RESPONDING
RESPONDING
  ├─ (労い台詞・モーション表示時間 respondingSec 経過)   ──→ IDLE
  └─ (再発声を検出)                                      ──→ LISTENING
```

- 初期推奨値（Inspector で調整可能）：`startDebounceSec = 0.08s`, `endHoldSec = 0.45s`, `continuousDurationSec = 2.5s`, `respondingSec = 3.0s`。

### 3.5 フロントエンド作業タスク一覧

#### 【P0：必須・実機デモの土台】

- **`FE-P0-1`: リアルタイムマイク入力（PCM 取得）**
  - **作成ファイル**: `Assets/Scripts/ANi/Audio/MicrophoneInputProvider.cs`
  - **要件**:
    - `Microphone.Start()` でマイク録音をループ開始し、最新 `N` サンプル（デフォルト `2048`）の PCM `float[]` を非アロケーションで取得できる API を提供。
    - マイクデバイス未接続・権限未許可時の安全なエラーハンドリングとログ出力。
    - iOS (`NSMicrophoneUsageDescription`) / Android (`RECORD_AUDIO`) 権限設定を `ProjectSettings` に反映。
  - **完了条件**: Unity Editor（Mac）上でマイクに向かって発声すると、毎フレーム最新の PCM 配列が 0 以外で取得でき、メモリスパイク（毎フレーム `new float[]`）が発生しない。

- **`FE-P0-2`: 基本音量・発声継続時間解析（DSP 基礎）**
  - **作成ファイル**: `Assets/Scripts/ANi/DSP/AcousticFeatures.cs`, `AcousticAnalyzer.cs`
  - **要件**:
    - 2.2 節の定義通りに `RMS`, `Peak`, `dBFS`, `ClippingRate`, `DeltaRms`（前フレーム比の変化率）を計算。
    - ヒステリシス付き VAD（開始閾値 > 終了閾値）と、`VoiceDurationSec`（連続発声秒数）を算出。
  - **完了条件**: 無音・小さい声・叫び声で `RMS` と `dBFS` が妥当に変化し、発声開始〜終了の `VoiceDurationSec` が正確にカウントされる。

- **`FE-P0-3`: 妹アバターのリアルタイム反応（状態遷移＋表情＋台詞）**
  - **作成ファイル**: `Assets/Scripts/ANi/Interaction/InteractionState.cs`, `InteractionEngine.cs`, `DialogueRepository.cs`, `Assets/Scripts/ANi/UI/AniSubtitlePresenter.cs`
  - **要件**:
    - 3.4 節の 5 状態ステートマシンを実装（ヒステリシス・デバウンス込み）。
    - 状態変化イベント（`OnStateChanged`）と台詞イベント（`OnDialogueChanged`）を発行。
    - 既存の `Live2DExpressionController` で表情を切り替え、`ViewSubtitlePanel.Show()` で労い・励まし等の台詞を表示。
  - **完了条件**: 無音→小さい声→大きい声→長い叫び→発声終了の一連の操作で、状態がチャタリングせず遷移し、表情と字幕が切り替わる。

- **`FE-P0-4`: 既存チャット機能の整理＆ANi モード統合**
  - **変更ファイル**: `Assets/Scenes/main.unity`（および必要に応じてモード切替スクリプト）
  - **要件**:
    - 既存の `LLMController` / `SpeechController` / チャット入力欄（InputField・SendButton）を ANi モード起動時に非表示・無効化できるようにする（API キー未設定でもエラーが出ずに起動する状態にする）。
  - **完了条件**: `main.unity` を再生するだけで、API キー無し・ローカルサーバー無しで ANi のマイク反応デモが即座に動作する。

- **`FE-P0-5`: スマホ実機ビルド＆動作確認**
  - **要件**: iOS（Xcode ビルド）または Android（APK ビルド）で実機起動し、マイク許可ダイアログ→発声→妹の反応がリアルタイムに動くことを確認。
  - **完了条件**: 実機上でクラッシュや顕著な遅延なく P0 フロー全体が動作する。

#### 【P1：技術的独自性・ハード連携】

- **`FE-P1-1`: 初回キャリブレーション機能**
  - **作成ファイル**: `Assets/Scripts/ANi/Calibration/CalibrationProfile.cs`, `CalibrationController.cs` + キャリブレーション UI
  - **要件**:
    - ①環境音（2秒）→ ②普通の声（2秒）→ ③少し大きな声（2秒）→ ④強い発声（2秒）を順に計測。
    - 計測結果から `vadStartThresholdRms`, `vadEndThresholdRms`, `reactThresholdRms` を自動計算して `calibration_profile.json` に永続保存。
    - クリッピングが検出された場合は警告表示。
  - **完了条件**: アプリ再起動後もキャリブレーション値が復元され、個人やマイク差に応じて反応感度が自動調整される。

- **`FE-P1-2`: 動的 Live2D パラメータ制御**
  - **作成ファイル**: `Assets/Scripts/ANi/Avatar/Live2DAcousticAvatarDriver.cs`
  - **要件**:
    - 3.2 節のパラメータ（`ParamEyeLOpen/R`, `ParamAngleX/Y/Z`, `ParamBodyAngleX/Y/Z`, `ParamBrowL/RForm`, `ParamMouthOpenY` 等）を、音響特徴量（正規化 `RMS`, `DeltaRms`, `VoiceDurationSec`）に応じて `Mathf.Lerp` / `SmoothDamp` で滑らかに駆動。
    - `LateUpdate` で適用し、まばたき・表情コントローラと不自然に競合しないよう調整。
  - **完了条件**: 発声の強弱や急上昇に応じて、プリセット再生ではない滑らかなリアルタイム動作（驚き・傾聴・体の跳ね等）が確認できる。

- **`FE-P1-3`: リアルタイム FFT ＋ 簡易 ANi 使用推定の組み込み**
  - **作成ファイル**: `AcousticAnalyzer.cs`（FFT 拡張）, `Assets/Scripts/ANi/Classifier/AniClassifierConfig.cs`, `AniUsageEstimator.cs`
  - **要件**:
    - 2.1〜2.2 節と同一仕様（Hann 窓 + 2048pt FFT）で `BandEnergyRatio`, `SpectralCentroid`, `SpectralRolloff` を計算。
    - 2.4 節の `ani_classifier_config.json` を読み込み、`mode == "threshold"` で ANi 使用状態（通常音声 / ANi 通過音声 / 不明）とスコアを推定。
    - 推定結果に応じてアバターの反応（例：ANi 装着時の特別リアクションや表示）を切り替えられるイベントを提供。
  - **完了条件**: JSON 設定の差し替えだけで閾値や帯域を変更でき、通常音声と消音音声（こもった音）で特徴量と判定結果が変化する。

#### 【P2：追加機能】

- **`FE-P2-1`: 軽量 ML モデル（ロジスティック回帰等）のオンデバイス推論**
  - `AniUsageEstimator.cs` で `mode == "logistic_regression"` を実装（標準化 `(x - mean) / std` → 線形結合 → シグモイド）。
- **`FE-P2-2`: 審査・デバッグ用リアルタイム可視化オーバーレイ**
  - `AcousticDebugOverlay.cs`：画面隅のトグルで `RMS`, `dBFS`, `R`, `Centroid`, `State`, `ANi推定確率`, 簡易スペクトルバーを表示。
- **`FE-P2-3`: ハード未所持者向け体験モード**
  - 録音済みサンプル音声またはボタン操作で妹のリアクションを体験できるモードと、簡易製作ガイド画面を追加。

---

## 4. バックエンド / 音響解析仕様（`backend/`：Python）

### 4.1 推奨環境

- **Python**: `3.11+`（パッケージ管理：`uv`）
- **主要ライブラリ**: `numpy`, `scipy`, `librosa`, `matplotlib`, `soundfile`, `sounddevice`, `scikit-learn`

### 4.2 推奨ディレクトリ構成

```text
backend/
├── pyproject.toml
├── src/
│   ├── dsp.py                  # 2.2 節と完全一致する特徴量抽出モジュール
│   ├── metrics.py              # 周波数応答 Gain(f)、クリッピング率、SNR 計算
│   ├── plotting.py             # 波形・FFT・スペクトログラム・比較グラフ描画
│   ├── train_classifier.py     # 軽量分類モデル学習・GroupKFold評価
│   └── export_config.py        # Unity 向け ani_classifier_config.json 出力
├── experiments/
│   ├── record_audio.py         # 固定長・条件ラベル付き録音CLI（metadata.csv自動追記）
│   ├── compare_mic_pos.py      # マイク配置（前/中/後）比較レポート生成
│   └── compare_conditions.py   # 5条件（なし/塩ビ/ウレタン/完成ANi/布や手）周波数応答比較
├── recordings/
│   └── raw/                    # 生音声 .wav + metadata.csv（.gitignore 対象）
├── results/                    # 出力PNGグラフ・Markdown集計レポート
└── configs/
    └── ani_classifier_config.json
```

### 4.3 録音メタデータ規約（`recordings/raw/metadata.csv`）

データリーク防止（発声者・セッション単位の分割）と再現性確保のため、録音ファイルごとに以下を記録する：

```csv
filename,session_id,speaker_id,condition,mic_position,voice_type,device_name,sample_rate
20261211_001.wav,s01,spk01,no_device,none,normal,macbook_mic,44100
20261211_002.wav,s01,spk01,ani_full,behind,shout,wired_mic_a,44100
```

- `condition`: `no_device` / `pvc_only` / `pvc_urethane` / `pvc_baffle` / `ani_full` / `cloth_hand` / `mask` / `ambient`
- `mic_position`: `none` / `front` / `middle` / `behind`
- `voice_type`: `silence` / `white_noise` / `pink_noise` / `sine_sweep` / `quiet` / `normal` / `loud` / `shout`

### 4.4 バックエンド / 音響解析 作業タスク一覧

#### 【P0：必須・実験基盤】

- **`BE-P0-1`: Python 音響解析環境のセットアップ**
  - **作成ファイル**: `backend/pyproject.toml`, `backend/src/dsp.py`
  - **要件**:
    - `uv init` + 必要ライブラリ（`numpy`, `scipy`, `librosa`, `matplotlib`, `soundfile`, `sounddevice`, `scikit-learn`）を定義。
    - `src/dsp.py` に 2.1〜2.2 節と完全一致する関数群（`compute_rms`, `compute_dbfs`, `compute_clipping_rate`, `compute_fft_spectrum`, `compute_band_energy_ratio`, `compute_spectral_centroid`, `compute_spectral_rolloff`, `extract_frame_features`）を実装。
    - 合成信号（1kHz サイン波・ホワイトノイズ等）に対する単体テストを追加し、計算結果の妥当性を検証。
  - **完了条件**: `uv run pytest` が通り、任意の `.wav` ファイルに対して全特徴量がエラーなく計算できる。

- **`BE-P0-2`: 録音＆基本計測 CLI スクリプト**
  - **作成ファイル**: `backend/experiments/record_audio.py`, `backend/src/plotting.py`
  - **要件**:
    - コマンドライン引数で `condition`, `mic_position`, `voice_type`, `duration`, `speaker_id` を指定して録音し、`recordings/raw/` に保存＋`metadata.csv` へ自動記録。
    - 録音直後に `RMS`, `dBFS`, `Peak`, `Clipping Rate` をコンソール表示し、波形＋FFT 画像を `results/` に保存。
  - **完了条件**: マイクから 3 秒録音し、クリッピング有無とスペクトル画像がワンコマンドで確認できる。

#### 【P1：技術的独自性・実験と検証】

- **`BE-P1-1`: マイク配置比較実験スクリプト（消音前 / 途中 / 後ろ）**
  - **作成ファイル**: `backend/experiments/compare_mic_pos.py`, `backend/src/metrics.py`
  - **要件**:
    - `metadata.csv` を読み込み、`mic_position` 別（`front` / `middle` / `behind`）に無音 RMS・普通声 RMS・強い声 RMS・クリッピング率・SNR を集計し、Markdown 比較表と棒グラフを `results/` に自動出力。
  - **完了条件**: 実測データを流し込むだけで、マイク配置 3 候補の比較表とグラフが自動生成される。

- **`BE-P1-2`: ANi 周波数応答（相対減衰量）の比較・可視化**
  - **作成ファイル**: `backend/experiments/compare_conditions.py`
  - **要件**:
    - 基準条件（`no_device`）と各条件（`pvc_only`, `pvc_urethane`, `pvc_baffle`, `ani_full`, `cloth_hand`）の平均振幅スペクトルを比較し、`Gain(f) = 20 * log10(|Y(f)| / |X(f)|)` の周波数応答グラフとスペクトログラム比較画像を出力。
    - 帯域別（80-250 / 250-500 / 500-1k / 1k-2k / 2k-4k / 4k-8k Hz）の平均減衰量（dB）を表形式で出力。
  - **完了条件**: 複数条件の録音データから、どの周波数帯が何 dB 減衰・共振しているか一目で分かるグラフと表が出力される。

- **`BE-P1-3`: 特徴量比較＆簡易判定設定（JSON）の出力**
  - **作成ファイル**: `backend/src/export_config.py`
  - **要件**:
    - `no_device` vs `ani_full`（＋ `cloth_hand`）について `BandEnergyRatio` と `SpectralCentroid` の分布プロット（ヒストグラム／散布図）を作成。
    - 実測データから最適な閾値（または手動指定閾値）を 2.4 節の `backend/configs/ani_classifier_config.json`（`mode: "threshold"`）として出力。
  - **完了条件**: 出力された JSON を Unity の `FE-P1-3` がそのまま読み込んで動作する。

#### 【P2：追加・機械学習】

- **`BE-P2-1`: 軽量分類モデルの学習・リーク防止評価**
  - **作成ファイル**: `backend/src/train_classifier.py`
  - **要件**:
    - `GroupKFold` / `GroupShuffleSplit` を使い、必ず **`session_id` または `speaker_id` 単位で学習・評価データを分離**（フレーム単位のランダム分割は禁止）。
    - Logistic Regression / SVM / Random Forest を比較し、Accuracy, Precision, Recall, F1, Confusion Matrix, **False Positive Rate（通常音声を ANi と誤判定する率）** をレポート出力。
  - **完了条件**: リークのない交差検証スコアと混同行列が `results/` に出力される。

- **`BE-P2-2`: 学習済みモデルの Unity 向けエクスポート**
  - **変更ファイル**: `backend/src/export_config.py`
  - **要件**:
    - 学習済み Logistic Regression（`StandardScaler` + `coef_` + `intercept_`）を 2.4 節の `ani_classifier_config.json`（`mode: "logistic_regression"`）形式で出力し、Python 推論結果と Unity 側推論式の一致をテストで検証。
  - **完了条件**: Python と同一の入力特徴量に対し、エクスポートした JSON による予測確率が小数点第 4 位まで一致する。

---

## 5. 他の AI に作業を依頼するときのプロンプト例

別の AI エージェントやメンバーに作業を渡す際は、以下のように伝えるだけで同じ設計・契約で実装を進められます：

> **フロントエンド担当 AI への指示例**：  
> `docs/SPEC.md` を最後まで読んで前提ルールと共通仕様を把握してください。  
> そのうえで、タスク `FE-P0-1`（MicrophoneInputProvider）と `FE-P0-2`（AcousticAnalyzer）を実装してください。既存の `frontend/Assets/Scripts/` は壊さないでください。

> **バックエンド（音響解析）担当 AI への指示例**：  
> `docs/SPEC.md` を最後まで読んで前提ルールと 2 節の共通 DSP 仕様を把握してください。  
> そのうえで、タスク `BE-P0-1`（Python 環境＋`src/dsp.py`＋単体テスト）と `BE-P0-2`（録音＆可視化スクリプト）を `backend/` 配下に作成してください。
