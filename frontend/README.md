# Frontend (Unity / Live2D)

フロントエンド（Unity プロジェクト）を置くフォルダです。

## 開発環境
- **Unity バージョン**: `6000.3.27f1`
  - チームメンバーは Unity Hub から同じバージョンをインストールして開いてください。

## プロジェクトの開き方
1. Unity Hub を開く
2. **「Add」→「Add project from disk」** をクリック
3. この `frontend` フォルダを選択して開く

## フォルダ構成
- `Assets/` : シーン、スクリプト、Live2D モデル、画像・フォントなど
- `Packages/` : 使用している Unity パッケージ一覧
- `ProjectSettings/` : Unity プロジェクトの設定

> **Note**:
> - `Library/` や `Logs/`、`Build_Unity/` などの重い自動生成フォルダは `.gitignore` で除外されているため、GitHub には上がりません（Unity で開くと自動で再生成されます）。
> - `Assets/Scenes/main.unity` の `LLMController` に設定する `apiKey` はセキュリティのため空にしてあります。実行時は各自ローカルで設定してください（APIキーを入れたままコミットしないよう注意）。
