# ANi 要求仕様書・作業一覧（Requirements & Contracts）

このドキュメントは、**P2HACKS2026 ハッカソン作品「ANi」** の要求仕様書です。  
**「何を作るか（What）」「なぜ作るか（Why）」「守るべき制約・連携契約（Constraints & Interfaces）」「何をもって合格とするか（Acceptance Criteria）」** を厳密に定義しています。

---

## 0. 実装 AI・開発者への委任方針（重要）

本仕様書は **要求・制約・インターフェース・合格条件のみを厳密に指定** し、**実装方法（How）は実装担当者の裁量に委ねます**。

- **厳守すること（What / Why / Constraints / Acceptance Criteria）**
  - プロダクトの目的・ユーザー体験・優先順位（P0 → P1 → P2）
  - 既存コード・リポジトリの保護ルール
  - フロントエンド ⇔ バックエンド間の共通 DSP 定義・JSON スキーマ・メタデータ規約
  - 各タスクの完了条件（Acceptance Criteria）と例外時の期待動作
- **自由に設計・改善してよいこと（How）**
  - 内部アーキテクチャ、ディレクトリ・クラス・関数分割、アルゴリズム詳細、使用する標準・補助ライブラリ
  - 実装中に、より簡潔・堅牢・保守しやすい設計を見つけた場合は積極的に採用してよい（ただし共通契約と完了条件を満たすこと）

---

## 1. プロダクトの本質と必須ガードレール

### 1.1 Why / What（プロダクトの目的・体験）
- **本質**：単なる消音装置でも単なる AI チャット妹アプリでもなく、**「非電子の物理消音デバイス（アナログ音響フィルター）× 非言語のリアルタイム音響解析 × Live2D 妹アバターの動的インタラクション」** を音響情報で統合したプロダクト。
- **体験**：周囲を気にせず消音デバイスに向かって声・叫びを出すと、言葉の内容ではなく**声の強さ・継続時間・音色（周波数特性）**にリアルタイムで妹アバターが反応し、発声終了後に労い・励ましを返す。
- **LLM / 音声認識（ASR）は必須ではない**：P0〜P1 の中核はデジタル信号処理・音響特徴量・リアルタイムアバター制御。

### 1.2 必須ガードレール
1. **P0 最優先**：ハッカソン期間が短いため、P0（実機デモが成立する最小構成）が完成する前に P2 以降の高度化に時間を使わない。
2. **仮説と実測を分離する**：消音性能・周波数応答・ANi 使用推定の精度は**未実測**。特定の減衰量や閾値をコードに決め打ちせず、必ず設定（Inspector / JSON）で差し替え可能にする。
3. **既存資産・セキュリティ保護**：
   - `main.unity` 等のシーンやコードに API キー・秘密情報を絶対に保存しない。
   - 既存スクリプト（`Live2DExpressionController.cs` 等）の公開メソッドや Inspector 参照を無断で壊さない。新規コードは原則 `frontend/Assets/Scripts/ANi/` 配下に分離する。
   - Unity の自動生成物（`Library/`, `Logs/`, `Build_Unity/` 等）や生録音データ（`backend/recordings/raw/`）はコミットしない。
   - 新規 Unity アセット／スクリプトを追加・削除する際は対応する `.meta` も必ずセットで管理する（GitHub Actions の `.github/scripts/check_repo.py` で自動検証される）。
4. **Unity の Inspector 手作業を最小化する**：
   - コンポーネント参照は可能な限りコード側（`Awake()` での自動取得等）で解決する。
   - シーンへの GameObject 追加・コンポーネント紐づけが必要な場合は、人間が手作業で Inspector を組まなくて済むよう、**Unity メニューから 1 クリックでシーンを自動構成・保存できる Editor スクリプト** も併せて用意する。
   - `.unity` シーンファイルの生 YAML をテキスト編集で大規模改変しない（GUID / FileID 破損防止）。

---

## 2. リポジトリ構成（案A）

```text
post-12/
├── .github/
│   ├── workflows/ci.yml              # 軽量ガードレールCI（秘密情報・.meta整合性・容量・Pythonテスト）
│   ├── scripts/check_repo.py         # ローカルでも `python3 .github/scripts/check_repo.py` で実行可能
│   ├── PULL_REQUEST_TEMPLATE.md
│   └── ISSUE_TEMPLATE/task.md
├── frontend/                         # スマホアプリ本体（Unity 6000.3.27f1 + Live2D Cubism 5）
├── backend/                          # 音響実験・FFT解析・特徴量検証・軽量ML学習（Python）
├── hardware/                         # 消音デバイス設計データ（CAD / STL / 材料・手順）
├── docs/                             # 仕様書・実験ログ・共通メモ
└── README.md                         # P2HACKS アピールシート
```

---

## 3. フロント ⇔ バックエンド共通契約（Interfaces）

Python（`backend/`）の実験結果・閾値・モデルを Unity（`frontend/`）でそのまま再現するため、以下の定義とファイル形式を共通契約とします。

### 3.1 音声・特徴量の共通定義

| 項目 | 契約仕様 |
|---|---|
| 入力音声 | モノラル PCM `float32`（`[-1.0, 1.0]`）。基準 `sample_rate = 44100 Hz`（端末が `48000 Hz` 固定等の場合は実測レートを周波数計算に反映） |
| FFT 条件 | デフォルト `fft_size = 2048`、`Hann` 窓適用、周波数ビン `f[k] = k * sample_rate / fft_size` |
| `RMS` | $\sqrt{\frac{1}{N} \sum_{i=0}^{N-1} x_i^2}$ |
| `dBFS` | $20 \log_{10}(\max(\text{RMS}, 10^{-7}))$ |
| `Peak` | $\max_{0 \le i < N} |x_i|$ |
| `Clipping Rate` | `|x_i| >= 0.99` のサンプル割合 |
| `Band Energy Ratio (R)` | $E(f_{\text{high}}) / (E(f_{\text{low}}) + 10^{-10})$（`E` は該当周波数帯ビンの振幅二乗和。初期仮説：`low=[100,1000]Hz`, `high=[2000,8000]Hz`） |
| `Spectral Centroid (Hz)` | $\sum_k f[k] M[k] / (\sum_k M[k] + 10^{-10})$（`M[k]` は片側振幅スペクトル） |
| `Spectral Rolloff (Hz)` | 累積エネルギーが全体の `85%` に達する最小周波数 |

### 3.2 キャリブレーション設定 JSON（Unity ローカル永続化）

保存先：`Application.persistentDataPath/calibration_profile.json`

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

### 3.3 ANi 使用推定設定 JSON（Backend → Frontend 連携）

出力先：`backend/configs/ani_classifier_config.json`（Unity 側は `StreamingAssets/` 等から読み込み）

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

- `mode`: `"threshold"`（P1 簡易判定）または `"logistic_regression"`（P2 線形モデル：標準化→内積→シグモイド）。外部 ML ランタイム不要で iOS / Android / Mac で動作可能。

### 3.4 録音メタデータ CSV（Backend 実験規約）

保存先：`backend/recordings/raw/metadata.csv`（データリーク防止のため発声者・セッション単位で管理）

```csv
filename,session_id,speaker_id,condition,mic_position,voice_type,device_name,sample_rate
```

- `condition`: `no_device` / `pvc_only` / `pvc_urethane` / `pvc_baffle` / `ani_full` / `cloth_hand` / `mask` / `ambient`
- `mic_position`: `none` / `front` / `middle` / `behind`
- `voice_type`: `silence` / `white_noise` / `pink_noise` / `sine_sweep` / `quiet` / `normal` / `loud` / `shout`

---

## 4. フロントエンド要求仕様（`frontend/`：Unity + Live2D）

### 4.1 既存の技術制約・活用可能な資産
- **環境**: Unity `6000.3.27f1`（URP `17.3.0`, Input System `1.20.1`, TextMeshPro / uGUI, Live2D Cubism 5）
- **メインシーン**: `frontend/Assets/Scenes/main.unity`
- **キャラクター差し替え前提（重要）**:
  - 現在は仮モデルとして `hiyori_free_t08`（Live2D）が配置されているが、**後日チームメンバー制作のオリジナル妹キャラクターへ差し替える前提**で設計する。
  - 表情は `normal` / `smile` に加え、メンバー制作の **`surprised`（驚き）・`cry`（泣き）の `.exp3` アセット** を後から Inspector で紐づけられる設計にする（未設定時は Live2D パラメータ制御でフォールバック）。
  - オリジナルモデルでは**髪や服の物理揺れが動かない可能性**があるため、強風・被弾の演出は髪揺れに依存せず、**「表情変化＋モデル全体の傾き・小刻みな揺れ（Transform 制御可）＋画面エフェクト（風圧ライン・カメラ微小シェイク）」** で成立させること。
  - **画角（バストアップ構図）**：下半身は映さず、**証明写真のように上半身・顔が大きく見える近さ**で表示する（モデル差し替え時に位置・スケール・カメラズームを Inspector で容易に再調整できるようにする）。
- **音声（リリンちゃんボイス）の扱い**:
  - TestFlight / オフライン実機動作を前提とし、外部 TTS サーバーは使わず **事前書き出し音声（`.wav` / `.ogg`）をアプリ内（`AudioClip`）に同梱して再生**する方式とする。
  - 音声ファイルはまだ未作成のため、**Inspector（例：`tauntClips[]`, `cryClips[]`, `resultClips[]`）から後から差し込めるスロット**を用意し、未設定（空）の状態でも字幕＋タイマーで全演出フローが完走するようにする。
- **既存スクリプト（`frontend/Assets/Scripts/`）**:
  - `ANi/Audio/MicrophoneInput.cs` & `VoiceAnalyzer.cs`（Issue #2 実装済み）：リアルタイム音量・VAD・発声秒数の入力元。
  - `Live2DExpressionController.cs`：`Exp3s`（`normal`, `smile`）による表情切替＆目パチ競合回避実装済み（公開メソッド `ChangeExpressionon(string)` のタイポは既存互換のため維持）。
  - `ViewSubtitlePanel.cs`：`Show(string text)` で画面下部に字幕表示可能（ANi の台詞表示に流用可能）。
  - `ResponsiveCamera.cs`：縦持ちスマホ（基準 `1080x2340`）対応済み。
  - `LLMController.cs` / `SpeechController.cs` / `AsrApiController.cs`：既存チャット用。ANi モード時は API キー無しでエラーを出さず無効化できる状態にする。
- **仮モデル（`hiyori_free_t08`）の実在主要パラメータ ID**（`hiyori_free_t08.cdi3.json` 確認済み）：
  - 顔：`ParamAngleX`, `ParamAngleY`, `ParamAngleZ`, `ParamCheek`
  - 目：`ParamEyeLOpen`, `ParamEyeROpen`, `ParamEyeLSmile`, `ParamEyeRSmile`, `ParamEyeBallX`, `ParamEyeBallY`
  - 眉・口：`ParamBrowLForm`, `ParamBrowRForm`, `ParamMouthForm`, `ParamMouthOpenY`
  - 体・腕：`ParamBodyAngleX`, `ParamBodyAngleY`, `ParamBodyAngleZ`, `ParamBreath`, `ParamArmLA`, `ParamArmRA`
  - **Cubism 制約**：スクリプトから `CubismModel.Parameters` を動的上書きする場合は、`CubismExpressionController`（順序300）／`CubismEyeBlinkController`（順序400）に打ち消されないタイミング（`LateUpdate` または適切な `ICubismUpdatable`）で適用すること。また、差し替え後のモデルで一部パラメータが存在しない場合も null 安全にフォールバックすること。

### 4.2 フロントエンド作業タスク一覧（What & Acceptance Criteria）

> 内部のクラス分割・命名・実装方式は実装 AI の裁量に委ねます（新規コードは `frontend/Assets/Scripts/ANi/` 配下へ配置すること）。

#### 【P0：必須・実機デモ】

- **`FE-P0-1`: リアルタイムマイク入力（PCM 取得）** ✅ *完了（Issue #2）*
  - **要求**: マイクから最新フレームの PCM `float[]` をリアルタイム取得できるようにする。iOS（`NSMicrophoneUsageDescription`）/ Android（`RECORD_AUDIO`）権限設定を含む。
  - **例外時の期待動作**: マイク未接続・権限拒否時にクラッシュせず、明確なログまたは状態通知を出す。
  - **合格条件**: Unity Editor（Mac）で発声すると毎フレーム非ゼロの PCM が低遅延で取得でき、毎フレームの不要な配列確保（GC スパイク）が起きない。

- **`FE-P0-2`: 基本音量・発声継続時間解析** ✅ *完了（Issue #2）*
  - **要求**: 3.1 節定義の `RMS`, `Peak`, `dBFS`, `ClippingRate`, 音量変化率、およびヒステリシス付き VAD と連続発声秒数を毎フレーム算出する。
  - **合格条件**: 無音・小声・叫び声で値が妥当に推移し、短時間のノイズで発声判定がバタつかない。

- **`FE-P0-3`: 妹アバターのリアルタイム反応 ＆ 一連のセッション演出（6 状態＋内部達成度）**
  - **要求**: 起動からリザルトまでを 1 シーン（部屋背景維持）のまま、以下の 6 状態と**画面非表示の内部達成度（`progress: 0.0〜1.0`）**で進行させる：
    1. **`INTRO`（起動・登場）**：背景のみ表示 → 約 0.2s 後にバストアップ構図の妹アバターが下部中央基点で `Scale 0.5 → 1.0`（`EaseOutBack`）＋フェードイン（`Opacity 0 → 1`）で登場。登場途中（約 0.15〜0.3s 後）から出迎え・煽り音声を開始可能にする。
    2. **`TAUNT`（出迎え・煽り・発声待機）**：煽り表情（`smile` 等）・字幕・リリンちゃんボイス（未設定時は字幕のみ）を再生し、右上に操作ボタン枠（調整 / 体験 / 情報）を表示。**この状態でもマイク監視を継続し、発声検知で煽り音声を即停止して `IMPACT` へ割り込み遷移（Audio Barge-in）** する。スピーカー再生時の誤反応を防ぐため、音声再生中は割り込み用の閾値補正を Inspector で調整可能にする。
    3. **`IMPACT`（叫び検知・段階リアクション＆内部達成度）**：右上ボタンをフェードアウト、煽り字幕を非表示にし、発声している間「**発声強度 × 継続時間**」で内部達成度 `progress`（`0.0 → 1.0`、UI 非表示）を加算する。**過度な大声は必須にせず、普通の声でも 2〜3 秒で 1.0 に達する（大きい声ならより速く達する）** ように係数・必要時間を Inspector で調整可能にする。
       - 段階変化：`progress` 序盤は **驚き（`surprised`）**＋軽い揺れ、中盤〜後半は **強風しかめっ面**＋音量連動の身体の傾き・小刻みな揺れ・簡易風圧エフェクト（集中線/風ライン＋カメラ微小シェイク）。
       - 発声終了後の猶予（初期値 1.0〜1.5s、Inspector 調整可）を経て再発声が無い場合：`progress >= 1.0`（または達成閾値以上）なら `CRY` へ移行。ごく短い発声で未達の場合は `TAUNT` に戻って再挑戦できる（`progress` は緩やかに減衰または保持して再発声で加算継続）。
    4. **`CRY`（発声終了・泣き演出）**：風圧エフェクトと揺れが収まり、**泣き顔（`cry`）** へ変化し、泣き/悔しがりボイス＆字幕を再生。**この状態からマイク発声判定を停止**し、再生音声による再トリガー（ループ）を防ぐ。
    5. **`RESULT`（決着・`Good!` 演出）**：泣き演出のあと、画面右外から `Good!` が `EaseOut`＋フェードインでスライドイン。続いて時間差（Stagger）で **「もう一度」「終了」の 2 ボタンが Spring アニメーションで出現**し、右上ボタンも再表示する。
       - 「もう一度」：`progress` をリセットし、マイク判定を再開して `TAUNT`（または `INTRO`）へ戻る。
       - 「終了」：`ENDED` へ遷移。
    6. **`ENDED`（終了待機）**：マイク入力を完全停止し、終了メッセージを表示して待機する（**iOS / TestFlight 準拠のため `Application.Quit()` による強制終了はしない**）。
  - **例外時の期待動作**: 音声 `AudioClip` 未設定時、`surprised` / `cry` の `.exp3` 未設定時、またはモデル差し替えで一部 Live2D パラメータが無い場合でもエラーを出さず、字幕・タイマー・パラメータフォールバック・Transform 演出・エフェクトで完走する。
  - **合格条件**:
    - 起動 → 登場 → 煽り（途中で声を出して割り込み停止）→ 段階リアクション（驚き → 強風しかめっ面、声量で揺れ・エフェクト変化）→ 泣き → `Good!` スライドイン → Spring ボタン（「もう一度」「終了」）の一連の流れが 1 シーン上で途切れず動作する。
    - 普通の声量でも 2〜3 秒発声すれば無理なく完走でき、ごく短い雑音や単発音だけでは即クリアにならない。
    - `CRY` / `RESULT` / `ENDED` 中に音声や雑音で `IMPACT` へ誤遷移しない。
    - キャラはバストアップ構図で表示され、後からモデル・`.exp3`・音声ファイルを差し替えられる。

- **`FE-P0-4`: ANi モード起動構成 ＆ 1 クリック自動セットアップ**
  - **要求**: `main.unity` を再生するだけで、元のチャット UI（`InputField` / 送信ボタン）・`LLMController`・`SpeechController` を無効化／非表示にし、API キー無し・外部サーバー無しで ANi の一連の演出が起動するようにする。右上 3 ボタン（調整 / 体験 / 情報）は P0 では表示制御と仮のクリック反応（マイク状態確認等）までとし、中身は P1/P2 で差し込める構造にする。Unity メニューの 1 クリック自動セットアップ（既存 `ANiSceneSetup` の拡張）で全オブジェクト・UI・カメラ画角・参照を構成・保存できるようにする。
  - **合格条件**: 人手で Inspector を細かく組まなくても、Editor メニュー実行→再生でエラーゼロのまま P0 デモ全体が動作する。

- **`FE-P0-5`: スマホ実機ビルド・動作確認**
  - **要求**: iOS（Xcode）または Android（APK）実機でマイク許可〜発声反応デモの動作を確認する。
  - **合格条件**: 実機上でクラッシュ・体感できる遅延なく P0 フロー全体が動作する。

#### 【P1：技術的独自性・ハード連携】

- **`FE-P1-1`: 初回キャリブレーション**
  - **要求**: 環境音・普通の声・やや大声・強い発声の 4 段階を順に計測し、ユーザー・端末ごとの反応閾値を算出して 3.2 節形式で永続保存する。クリッピング発生時は警告する。
  - **合格条件**: アプリ再起動後も保存値が復元され、キャリブレーション結果が反応閾値に反映される。

- **`FE-P1-2`: 動的 Live2D パラメータ制御**
  - **要求**: プリセット表情の切替だけでなく、正規化音量・音量変化率・発声継続時間に応じて 4.1 節の実在パラメータ（目の開き・首傾げ・体の跳ね・眉など）を滑らかに補間駆動する。
  - **合格条件**: 声の強弱・急上昇に応じて連続的に動きが変化し、まばたき・表情切替と不自然に競合しない。

- **`FE-P1-3`: リアルタイム FFT ＋ 簡易 ANi 使用推定**
  - **要求**: 3.1 節仕様で FFT・`BandEnergyRatio`・`SpectralCentroid`・`SpectralRolloff` をリアルタイム計算し、3.3 節の `ani_classifier_config.json`（`mode: "threshold"`）で通常音声と ANi 通過音声を推定し、イベント通知する。
  - **例外時の期待動作**: JSON 未配置・破損時はデフォルト設定へ安全にフォールバックし、P0 の音量反応は止めない。
  - **合格条件**: JSON の数値変更だけで閾値・帯域が切り替わり、通常声とこもった声で特徴量と推定結果が変化する。

#### 【P2：追加機能】

- **`FE-P2-1`: 軽量 ML モデル（ロジスティック回帰等）のオンデバイス推論**（3.3 節 `mode: "logistic_regression"` 対応）
- **`FE-P2-2`: 審査・デバッグ用リアルタイム可視化オーバーレイ**（トグルで音量・特徴量・状態・推定スコア表示）
- **`FE-P2-3`: ハード未所持者向け体験モード**（サンプル音声またはボタン操作での反応体験＋簡易製作ガイド）

---

## 5. バックエンド / 音響解析 要求仕様（`backend/`：Python）

### 5.1 技術制約
- **環境**: Python `3.11+`、`uv` 管理（`backend/pyproject.toml`）。
- **CI 連携**: `backend/pyproject.toml` と `pytest` テストが存在すると GitHub Actions が自動で `uv sync && uv run pytest` を実行する。
- **データリーク禁止**: 機械学習の学習・評価データ分割は必ず `session_id` または `speaker_id` 単位で行い、同一録音内のフレーム単位ランダム分割は禁止。

### 5.2 バックエンド作業タスク一覧（What & Acceptance Criteria）

> モジュール構成・CLI インターフェース・可視化デザインの詳細は実装 AI の裁量に委ねます。

#### 【P0：必須・実験基盤】

- **`BE-P0-1`: Python 音響解析環境と共通 DSP モジュール**
  - **要求**: `uv` プロジェクトを初期化し、3.1 節と完全一致する特徴量計算関数群と、合成信号（サイン波・ノイズ等）を使った `pytest` 単体テストを実装する。
  - **合格条件**: `uv run pytest` が全件通過し、任意の `.wav` から全特徴量が算出できる。

- **`BE-P0-2`: 条件ラベル付き録音 ＆ 基本計測ツール**
  - **要求**: 条件・マイク位置・発声者等のラベルを指定して録音し、`backend/recordings/raw/` と 3.4 節の `metadata.csv` へ記録する。録音直後に RMS / dBFS / Peak / クリッピング率を表示し、波形・FFT グラフを `backend/results/` へ出力する。
  - **合格条件**: ワンコマンドで録音→メタデータ追記→基本指標表示・グラフ保存まで完結する。

#### 【P1：技術的独自性・実験と検証】

- **`BE-P1-1`: マイク配置比較実験ツール（消音前 / 途中 / 後ろ）**
  - **要求**: `metadata.csv` から `mic_position` 別に無音 RMS・普通声 RMS・強い声 RMS・クリッピング率・SNR を集計し、比較表（Markdown）とグラフを出力する。
  - **合格条件**: 録音データを渡すだけで 3 配置の定量比較レポートが自動生成される。

- **`BE-P1-2`: ANi 周波数応答（相対減衰量）の比較・可視化**
  - **要求**: 基準条件（`no_device`）と各条件（`pvc_only`, `pvc_urethane`, `pvc_baffle`, `ani_full`, `cloth_hand` 等）を比較し、$\text{Gain}(f) = 20 \log_{10}(|Y(f)| / |X(f)|)$ のグラフ・スペクトログラム・帯域別平均減衰量（dB）表を出力する。
  - **合格条件**: どの周波数帯が何 dB 減衰・共振しているかをグラフと表で定量確認できる。

- **`BE-P1-3`: 特徴量比較 ＆ Unity 向け簡易判定 JSON 出力**
  - **要求**: 条件別の特徴量分布を可視化し、3.3 節の `backend/configs/ani_classifier_config.json`（`mode: "threshold"`）を出力する。
  - **合格条件**: 出力 JSON が 3.3 節スキーマに準拠し、Unity の `FE-P1-3` でそのまま読み込める。

#### 【P2：追加・機械学習】

- **`BE-P2-1`: 軽量分類モデルの学習・リーク防止評価**
  - **要求**: `session_id` / `speaker_id` 単位のグループ交差検証で軽量モデル（Logistic Regression / SVM / Random Forest 等）を比較し、Accuracy / F1 / Confusion Matrix / **False Positive Rate（通常音声を ANi と誤判定する率）** を出力する。
  - **合格条件**: データリークのない評価レポートと混同行列が `backend/results/` に出力される。

- **`BE-P2-2`: 学習済みモデルの Unity 向けエクスポート**
  - **要求**: 学習済み線形モデルを 3.3 節の `ani_classifier_config.json`（`mode: "logistic_regression"`）として出力し、Python 推論結果と JSON 数式による推論結果の一致をテストで検証する。
  - **合格条件**: 同一特徴量に対する予測確率が小数点第 4 位まで一致することが `pytest` で保証される。

---

## 6. 実装 AI（Fable 等）への依頼プロンプト例

> **フロントエンド担当 AI 向け**：  
> `docs/SPEC.md` を読んで要求・制約・共通契約・合格条件を把握してください。実装の内部設計（クラス構成やアルゴリズム）は最適な形を自由に判断して構いません。まずは Issue に紐づくタスク `FE-P0-1` と `FE-P0-2` を実装してください。

> **バックエンド（音響解析）担当 AI 向け**：  
> `docs/SPEC.md` を読んで要求・制約・3 節の共通 DSP 契約・合格条件を把握してください。モジュール構成や CLI 設計は最適な形を自由に判断して構いません。まずは `BE-P0-1` と `BE-P0-2` を `backend/` 配下に実装してください。
