# Frontend (Unity / Live2D)

フロントエンド（Unity プロジェクト）を置くフォルダです。

## 開発環境
- **Unity バージョン**: `6000.3.27f1`
  - チームメンバーは Unity Hub から同じバージョンをインストールして開いてください。

## プロジェクトの開き方
1. Unity Hub を開く
2. **「Add」→「Add project from disk」** をクリック
3. この `frontend` フォルダを選択して開く

## ANi モードのセットアップ（マイク入力・音量解析）
1. Unity メニュー **「ANi」→「Setup Scene (Mic + Voice Analysis)」** を実行する  
   （`main.unity` に `ANi` オブジェクトを追加して保存し、iOS のマイク利用目的も設定します。何度実行しても同じ結果になります）
2. 再生して Hierarchy の `ANi` を選択すると、Inspector の **Live Monitor** にマイク状態・RMS / dBFS / Peak / クリッピング率・発声判定・連続発声秒数が表示されます
3. ロジックの単体テストは **Window → General → Test Runner → EditMode** から実行できます

- 新規コードは `Assets/Scripts/ANi/` 配下（`Audio/` が実行時、`Editor/` が Editor 専用）
- VAD の閾値などは未実測の初期値です。`ANi` オブジェクトの Inspector で調整してください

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
