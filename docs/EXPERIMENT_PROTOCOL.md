# ANi 音響検証プロトコル（実験手順書）

ANi の**①外への消音効果（音漏れ緩和）**と**②内部マイクの収音・周波数特性**を再現性よく計測するための手順書です。  
計測には `backend/` の `ani-audio` CLI を使用します（前提セットアップは [../backend/README.md](../backend/README.md) を参照）。

---

## 0. 事前確認とデータ共有ルール

### デバイス番号の確認
```bash
cd backend
uv run ani-audio devices
```
例（環境により番号は変わります）：
- `0`: Type-C イヤホンマイク（例：`ELECOM USB Audio`）→ **内部マイク検証（Step B）**
- `1`: MacBook 内蔵マイク → **外部からの消音効果検証（Step A）**

### 録音時の共通注意
- Type-C イヤホンの片方を耳に装着する構成の場合、**録音中は耳側イヤホンを無音（音量 0）** にする（OS のエコーキャンセルや自動ゲイン調整による周波数歪みを防ぐため）。
- マイクと口元（またはスピーカー）の距離・向き・入力ゲインは条件間で固定する。

### データの共有ルール（重要）
- **生の録音音声（`backend/recordings/raw/*.wav`）と `metadata.csv` は GitHub に上げない**（`.gitignore` で除外済み。プライバシー保護・容量肥大化防止のため）。
  - メンバー間で生データが必要な場合は Google Drive / Discord / AirDrop 等で共有し、各自 `backend/recordings/raw/` に配置する。
- **集計グラフ（`.png`）・数値レポート（`.md`）・出力設定（`backend/configs/ani_classifier_config.json`）のみ GitHub に共有する。**

---

## 1. 必要な録音本数の目安（初期検証 P0〜P1）

合計 **20〜30 本（15〜20 分程度）** で初期の定量検証が可能です。

| 検証の目的 | 目安本数 | 使用マイク |
|---|---|---|
| Step A：外への消音効果（dB 緩和） | 7〜9 本（環境音 1 ＋ なし叫び 3 ＋ あり叫び 3 ＋ 可能ならスピーカー 2） | 外部マイク（Mac 内蔵等・50cm 固定） |
| Step B：内部マイクの音割れ＆周波数差 | 9〜12 本（なし / ANi 装着 / 手や布 × 無音・普通・叫び） | Type-C イヤホンマイク |
| Step C：マイク配置比較（前 / 中 / 後ろ） | 9 本（3 位置 × 無音・普通・叫び） | Type-C イヤホンマイク |
| （参考）P2 機械学習用 | 60〜100 本以上（可能なら 2〜3 名分） | Type-C イヤホンマイク |

---

## 2. Step A：外への消音効果（叫び声が何 dB 緩和されるか）

MacBook（または計測用外部マイク）を口元から **50cm（または 1m）離して固定** します（以下の `--device 1` は環境に合わせて変更）。

```bash
# 1. 環境音（静かにする）
uv run ani-audio record --condition ambient --mic-position none --voice-type silence --speaker-id s01 --device 1

# 2. ANi なしで叫ぶ（3回繰り返す）
uv run ani-audio record --condition no_device --mic-position none --voice-type shout --speaker-id s01 --device 1

# 3. ANi を口元にしっかり当てて同じ強さで叫ぶ（3回繰り返す）
uv run ani-audio record --condition ani_full --mic-position none --voice-type shout --speaker-id s01 --device 1
```

> **より厳密な周波数別の減衰量を取りたい場合（スピーカー法）**：  
> 別スマホ等からピンクノイズ（または録音した叫び声）を一定音量で流し、スピーカーを口元開口部に当てて `--voice-type pink_noise` で `no_device` と `ani_full` を各 1 回録音する（発声のブレがゼロになる）。

### 確認ポイント
- `no_device`（3回平均）と `ani_full`（3回平均）の **`dBFS` の差** が、外への消音効果（dB 低減量）の目安になる。

---

## 3. Step B：内部マイクの収音・クリッピング・周波数差の検証

Type-C イヤホンマイク（以下の `--device 0` は環境に合わせて変更）で録音します。`--mic-position` は実際の配置（`front` / `middle` / `behind`）に合わせます。

```bash
# 1. デバイスなし（比較基準）
uv run ani-audio record --condition no_device --mic-position none --voice-type normal --speaker-id s01 --device 0
uv run ani-audio record --condition no_device --mic-position none --voice-type shout  --speaker-id s01 --device 0

# 2. ANi 装着（無音・普通声・叫び）
uv run ani-audio record --condition ani_full --mic-position behind --voice-type silence --speaker-id s01 --device 0
uv run ani-audio record --condition ani_full --mic-position behind --voice-type normal  --speaker-id s01 --device 0
uv run ani-audio record --condition ani_full --mic-position behind --voice-type shout   --speaker-id s01 --device 0

# 3. 他のこもった音との比較（口を手や布で覆う）
uv run ani-audio record --condition cloth_hand --mic-position none --voice-type normal --speaker-id s01 --device 0
```

※ マイク配置比較（`front` / `middle` / `behind`）を行う場合は、`--mic-position` を変えて上記 2 を各位置で繰り返す。

---

## 4. 結果の一覧確認とチェック指標

```bash
uv run ani-audio analyze recordings/raw/*.wav
```

最低限チェックする 3 項目：
1. **消音効果（Step A）**：`ani_full` が `no_device` より何 dB 下がったか。
2. **音割れ有無（Step B）**：`ani_full` + `shout` で **`Clipping Rate` がほぼ `0%`** か（高い場合はマイクを消音機構の後ろ側へ移動）。
3. **ANi 識別の兆候（Step B）**：`no_device` と `ani_full` で **`Band Energy Ratio`** および **`Spectral Centroid`** に明確な差が出ているか。
