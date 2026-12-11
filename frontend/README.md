# Frontend (Unity / Live2D)

フロントエンド（Unity プロジェクト）を置くフォルダです。

## 開発環境
- **Unity バージョン**: `6000.3.27f1`
  - チームメンバーは Unity Hub から同じバージョンをインストールして開いてください。

## プロジェクトの開き方
1. Unity Hub を開く
2. **「Add」→「Add project from disk」** をクリック
3. この `frontend` フォルダを選択して開く

## ANi モードのセットアップと確認
1. Unity メニュー **「ANi」→「Setup Scene」** を実行する（何度実行しても同じ結果になります）  
   `main.unity` に対して次を行い、保存します。
   - `ANi` オブジェクトにマイク入力・音量解析・セッション進行・アバター演出のコンポーネントを追加し、参照を紐づける
   - 既存チャット UI（入力欄・送信ボタン・字幕パネル）を非表示にし、`LLMController` / `SpeechController` を無効化する
   - ANi 用の画面 UI（`Canvas/ANi UI`：字幕・右上ボタン・`Good!`・「もう一度」「終了」・終了メッセージ・風圧ライン）を生成する
   - アバターをバストアップ構図に合わせる（初回と、モデルを差し替えたときだけ）
   - iOS のマイク利用目的を設定する
2. 再生すると、API キー無し・サーバー無しで `INTRO → TAUNT → IMPACT → CRY → RESULT → ENDED` の演出が始まります
3. Hierarchy の `ANi` を選択すると、Inspector で進行状況の確認と調整ができます
   - **Session Controller** の Live Monitor：状態・内部達成度（画面には出しません）・声の強度。  
     **「模擬発声を始める」** を押すと、マイク無しでも指定した音量の声が出ているものとして流れを確認できます
   - **Voice Analyzer** の Live Monitor：マイク状態・RMS / dBFS / Peak / クリッピング率・発声判定
4. ロジックの単体テストは **Window → General → Test Runner → EditMode** から実行できます

- 新規コードは `Assets/Scripts/ANi/` 配下（`Audio/` `Session/` `Avatar/` `Effects/` `UI/` が実行時、`Editor/` が Editor 専用）
- 音量の閾値・達成までの秒数などは未実測の初期値です。`ANi` オブジェクトの Inspector で調整してください
- 生成された UI は、シーン上で位置・大きさ・色・文言を自由に変えてかまいません（セットアップを再実行しても上書きしません）。  
  作り直したいときは `Canvas/ANi UI` を削除してから「Setup Scene」を再実行します
- チャットモードに戻すときは、非表示にしたオブジェクトと無効化したコンポーネントを Inspector で有効に戻し、`ANi` と `ANi UI` を非表示にします

### 音声・表情・モデルの差し替え
| 差し替えるもの | 場所（`ANi` オブジェクト） | 未設定のときの動作 |
|---|---|---|
| 音声（`.wav` / `.ogg`） | **Voice Line Player** の `Taunt Clips` / `Retry Clips` / `Cry Clips` / `Result Clips`。同じ並びの字幕を `〜 Subtitles` に入れます | 字幕だけを、文字数に応じた秒数だけ表示して進行します |
| `surprised` / `cry` の `.exp3` | **Avatar Expression Driver** の `Surprised` / `Cry`（強風しかめっ面は `Wind`）の `Assets`。モデルを取り込むと生成される `〜.exp3.asset` を入れます。目を閉じる表情は `Disable Eye Blink` を ON | `Fallback` のパラメータ値で表情を作ります（モデルに無いパラメータは無視されます） |
| `normal` / `smile` | モデルに付いている既存の `Live2DExpressionController` の `Expression Mappings` | — |
| モデル | 古いモデルを非表示（または削除）にして新しいモデルを置き、「Setup Scene」を再実行します。参照の付け替えと構図合わせまで行います | モデルが無くても、字幕・UI・エフェクトだけで進行します |

- 音声は先頭から順に再生し、最後まで行ったら先頭へ戻ります。モデルに付いている `AudioSource` で鳴らすので、リップシンクもそのまま動きます
- 構図の微調整は **Avatar Stage** の「バストアップ構図」のスライダーで行います（動かすとその場で反映されます）。カメラのズームは `Main Camera` の `Size` です
- スピーカーの音声をマイクが拾って勝手に IMPACT へ進む場合は、**Session Controller** の「再生中の閾値倍率」を上げてください

### macOS でマイク許可ダイアログが出ない／値が常に 0 の場合
macOS では Unity Hub 経由でプロジェクトを開くと権限の責任元が「Unity Hub」になり、Unity Hub 側の `Info.plist` に `NSMicrophoneUsageDescription` が含まれないためマイク許可ダイアログが表示されないことがあります。

その場合は、Unity Editor を完全に終了（`Cmd + Q`）したあと、`frontend/` フォルダで以下を実行して Unity Editor を直接起動してください：

```bash
open -n "/Applications/Unity/Hub/Editor/6000.3.27f1/Unity.app" --args -projectPath "$PWD"
```

起動後に再生すると「"Unity" がマイクへのアクセスを求めています」ダイアログが表示されるため、「許可」を選択してください。

## フォルダ構成
- `Assets/` : シーン、スクリプト、Live2D モデル、画像・フォントなど
- `Packages/` : 使用している Unity パッケージ一覧
- `ProjectSettings/` : Unity プロジェクトの設定

> **Note**:
> - `Library/` や `Logs/`、`Build_Unity/` などの重い自動生成フォルダは `.gitignore` で除外されているため、GitHub には上がりません（Unity で開くと自動で再生成されます）。
> - `Assets/Scenes/main.unity` の `LLMController` に設定する `apiKey` はセキュリティのため空にしてあります。実行時は各自ローカルで設定してください（APIキーを入れたままコミットしないよう注意）。
