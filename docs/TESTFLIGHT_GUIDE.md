# iOS / TestFlight ビルド・配信手順

Unity（`frontend/`）から iOS 向けにビルドし、Xcode 経由で TestFlight へアップロード・配布するための手順書です。

---

## 1. 事前確認（Unity 側）
1. `Edit → Project Settings → Player → iOS` を確認：
   - **Product Name**: `ANi`
   - **Bundle Identifier**: `com.p2hacks2026.post12.ani`
   - **Default Icon**: `Assets/UI/AppIcon.png`（1024×1024 px・透過なし RGB PNG）
   - **Target SDK**: **`Device SDK`**（※ Simulator SDK のままだと実機・TestFlight 不可）
   - **Build Number**: **再アップロード時は前回の数字から +1** する（例：`1` → `2`）
   - **Show Splash Screen**: OFF
   - **Prepare iOS for Recording / Force iOS Speakers when Recording**: ON（ビルド前処理でも自動補完）
2. `File → Build Profiles → iOS` → **`Build`**
   - 出力先は **`frontend/Builds/iOS_Device`**（`.gitignore` 対象）を指定。
   - ビルド後処理により `Info.plist` へ `ITSAppUsesNonExemptEncryption = false` が自動追記されます。

---

## 2. Xcode から TestFlight へアップロード
1. `frontend/Builds/iOS_Device/Unity-iPhone.xcodeproj` を Xcode で開く
2. 左上 **`Unity-iPhone` → TARGETS `Unity-iPhone` → `Signing & Capabilities`**
   - `☑ Automatically manage signing`
   - **Team** に Apple Developer Program（有料）のチームを選択
3. 画面上部のターゲットを **`Any iOS Device (arm64)`** に変更
4. メニュー **`Product → Archive`** を実行
5. 完了後に開く Organizer で **`Distribute App`** をクリック：
   - **App Store Connect** → `Next`
   - **Upload** → `Next`
   - Distribution options：`Upload your app's symbols` ON / `Manage version and build number` ON / `TestFlight internal testing only` **OFF**（外部テスト／QR リンクを使うため）→ `Next`
   - Signing：`Automatically manage signing` → `Next` → **`Upload`**

---

## 3. App Store Connect（TestFlight タブ）での配布
アップロード完了後、5〜15 分ほどで App Store Connect の **TestFlight** タブにビルドが表示されます。

- **内部テスト（審査なし・即配布・最大 100 名）**：チームメンバーの動作確認用。
- **外部テスト（審査あり・公開リンク / QR コード発行可）**：審査員・一般ユーザー向け。初回ビルド審査時の **Review Notes（審査メモ）** テンプレート：

```text
This app is designed to pair with a passive acoustic muffling hardware device (ANi),
but no hardware is required to test it.
During the taunt phase, simply speak toward the iPhone microphone for 2–3 seconds
to experience the full reaction, crying animation, and result screen.
All microphone audio is processed locally on-device in real time and is never transmitted or stored.
```
