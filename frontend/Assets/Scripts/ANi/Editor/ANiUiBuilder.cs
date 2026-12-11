using ANi.Effects;
using ANi.UI;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace ANi.EditorTools
{
    /// <summary>
    /// FE-P0-4: ANi モードの画面 UI をシーンに生成し、<see cref="SessionHud"/> へ参照を紐づける。
    ///
    /// 生成するのは初回だけ。既に <see cref="SessionHud"/> があれば何もしないので、生成後にシーン上で位置・大きさ・
    /// 色・文言を調整しても、セットアップの再実行で元に戻ることはない。
    /// 既存 Canvas は「高さ 1920 基準で拡縮」（CanvasScaler: Scale With Screen Size / Match Height）なので、
    /// 寸法は高さ 1920 の画面を想定した値。縦持ちスマホ（1080x2340）では幅が約 886 になる。
    /// </summary>
    internal static class ANiUiBuilder
    {
        public const string HudObjectName = "ANi UI";

        private const string LogPrefix = "[ANi][Setup] ";
        private const string PreferredFontName = "NotoSansJP";
        private const int UiLayer = 5;

        private static readonly Color Ink = new Color32(0x2B, 0x2B, 0x2B, 0xFF);
        private static readonly Color Accent = new Color32(0xFF, 0x5C, 0x8A, 0xFF);
        private static readonly Color Paper = new Color(1f, 1f, 1f, 0.9f);
        private static readonly Vector2 Center = new Vector2(0.5f, 0.5f);
        private static readonly Vector2 BottomCenter = new Vector2(0.5f, 0f);

        public static Canvas FindOrCreateCanvas(Scene scene, out bool created)
        {
            created = false;
            Canvas fallback = null;
            foreach (Canvas canvas in ANiSceneSetup.FindAll<Canvas>(scene))
            {
                if (!canvas.isRootCanvas || !canvas.gameObject.activeInHierarchy) continue;
                if (canvas.renderMode == RenderMode.ScreenSpaceOverlay) return canvas;
                if (fallback == null) fallback = canvas;
            }

            if (fallback != null) return fallback;

            var canvasObject = new GameObject("Canvas", typeof(RectTransform));
            canvasObject.layer = UiLayer;
            SceneManager.MoveGameObjectToScene(canvasObject, scene);
            Undo.RegisterCreatedObjectUndo(canvasObject, "Create ANi canvas");

            Canvas newCanvas = canvasObject.AddComponent<Canvas>();
            newCanvas.renderMode = RenderMode.ScreenSpaceOverlay;

            CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080f, 1920f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 1f;

            canvasObject.AddComponent<GraphicRaycaster>();
            created = true;
            return newCanvas;
        }

        /// <summary>ボタン入力に必要な EventSystem が無ければ作る（Input System 用）。作ったら true。</summary>
        public static bool EnsureEventSystem(Scene scene)
        {
            if (ANiSceneSetup.FindFirst<EventSystem>(scene) != null) return false;

            var eventSystem = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
            SceneManager.MoveGameObjectToScene(eventSystem, scene);
            Undo.RegisterCreatedObjectUndo(eventSystem, "Create EventSystem");
            return true;
        }

        public static SessionHud FindOrBuildHud(Scene scene, Canvas canvas, out bool built)
        {
            built = false;
            SessionHud existing = ANiSceneSetup.FindFirst<SessionHud>(scene);
            if (existing != null) return existing;
            if (canvas == null) return null;

            TMP_FontAsset font = FindFont(scene);
            Sprite panelSprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");

            RectTransform root = CreateRect(HudObjectName, canvas.transform);
            Stretch(root);
            Undo.RegisterCreatedObjectUndo(root.gameObject, "Create ANi UI");
            SessionHud hud = root.gameObject.AddComponent<SessionHud>();
            var serialized = new SerializedObject(hud);

            // 風圧ライン（画面全体。セーフエリアの外まで描く）
            RectTransform wind = CreateRect("Wind Lines", root);
            Stretch(wind);
            wind.gameObject.AddComponent<CanvasRenderer>();
            WindLinesGraphic windLines = wind.gameObject.AddComponent<WindLinesGraphic>();
            windLines.color = new Color(1f, 1f, 1f, 0.85f);
            windLines.raycastTarget = false;

            RectTransform safeArea = CreateRect("Safe Area", root);
            Stretch(safeArea);
            Set(serialized, "safeArea", safeArea);

            BuildSubtitle(serialized, safeArea, font, panelSprite);
            BuildCornerButtons(serialized, safeArea, font, panelSprite);
            BuildToast(serialized, safeArea, font, panelSprite);
            BuildResult(serialized, safeArea, font, panelSprite);
            BuildEnded(serialized, safeArea, font);
            BuildInfoPopup(serialized, safeArea, font, panelSprite);
            BuildSettingsPopup(serialized, safeArea, font, panelSprite);

            serialized.ApplyModifiedPropertiesWithoutUndo();
            built = true;
            return hud;
        }

        private static void BuildSubtitle(SerializedObject hud, RectTransform parent, TMP_FontAsset font, Sprite sprite)
        {
            RectTransform panel = CreateRect("Subtitle", parent);
            Place(panel, BottomCenter, new Vector2(0f, 150f), new Vector2(840f, 240f));
            AddPanelImage(panel, sprite, Paper, raycastTarget: false);
            CanvasGroup group = panel.gameObject.AddComponent<CanvasGroup>();

            // 既存の ViewSubtitlePanel を流用する（Awake で自身に TextMeshProUGUI を追加し、Show(text) で表示する）。
            RectTransform text = CreateRect("Text", panel);
            ViewSubtitlePanel view = text.gameObject.AddComponent<ViewSubtitlePanel>();
            var viewSerialized = new SerializedObject(view);
            Set(viewSerialized, "fontAsset", font);
            SetVector2(viewSerialized, "anchoredPosition", new Vector2(0f, 24f));
            SetVector2(viewSerialized, "sizeDelta", new Vector2(780f, 192f));
            SetFloat(viewSerialized, "fontSize", 46f);
            SetColor(viewSerialized, "textColor", Ink);
            viewSerialized.ApplyModifiedPropertiesWithoutUndo();

            // 再生前のシーン上でも位置が分かるよう、ViewSubtitlePanel が Awake で設定するのと同じ配置にしておく。
            Place(text, BottomCenter, new Vector2(0f, 24f), new Vector2(780f, 192f));

            Set(hud, "subtitle", view);
            Set(hud, "subtitleGroup", group);
        }

        private static void BuildCornerButtons(SerializedObject hud, RectTransform parent, TMP_FontAsset font, Sprite sprite)
        {
            const float buttonSize = 96f;
            const float iconSize = 54f;
            const float gap = 16f;

            Sprite settingsIcon = LoadIcon("Assets/UI/Icons/icon_settings.png");
            Sprite volumeOnIcon = LoadIcon("Assets/UI/Icons/icon_volume_on.png");
            Sprite volumeOffIcon = LoadIcon("Assets/UI/Icons/icon_volume_off.png");
            Sprite infoIcon = LoadIcon("Assets/UI/Icons/icon_info.png");

            RectTransform group = CreateRect("Corner Buttons", parent);
            Place(group, Vector2.one, new Vector2(-24f, -24f), new Vector2(buttonSize, buttonSize * 3f + gap * 2f));
            CanvasGroup canvasGroup = group.gameObject.AddComponent<CanvasGroup>();
            Set(hud, "cornerGroup", canvasGroup);

            Button adjust = CreateIconButton("Adjust Button", group, sprite, Paper, settingsIcon, "調", font, Ink, iconSize, out _);
            Place((RectTransform)adjust.transform, Vector2.one, new Vector2(0f, 0f), new Vector2(buttonSize, buttonSize));
            Set(hud, "adjustButton", adjust);

            Button mute = CreateIconButton("Mute Button", group, sprite, Paper, volumeOnIcon, "音", font, Ink, iconSize, out Image muteIcon);
            Place((RectTransform)mute.transform, Vector2.one, new Vector2(0f, -(buttonSize + gap)), new Vector2(buttonSize, buttonSize));
            Set(hud, "muteButton", mute);
            Set(hud, "muteIconImage", muteIcon);
            Set(hud, "volumeOnSprite", volumeOnIcon);
            Set(hud, "volumeOffSprite", volumeOffIcon);

            Button info = CreateIconButton("Info Button", group, sprite, Paper, infoIcon, "i", font, Ink, iconSize, out _);
            Place((RectTransform)info.transform, Vector2.one, new Vector2(0f, -(buttonSize + gap) * 2f), new Vector2(buttonSize, buttonSize));
            Set(hud, "infoButton", info);
        }

        private static void BuildToast(SerializedObject hud, RectTransform parent, TMP_FontAsset font, Sprite sprite)
        {
            RectTransform panel = CreateRect("Toast", parent);
            Place(panel, new Vector2(0.5f, 1f), new Vector2(0f, -124f), new Vector2(800f, 140f));
            AddPanelImage(panel, sprite, new Color(0.1f, 0.1f, 0.12f, 0.82f), raycastTarget: false);
            CanvasGroup group = panel.gameObject.AddComponent<CanvasGroup>();

            TMP_Text text = CreateText("Text", panel, "マイクの状態などをここに表示します", font, 30f, Color.white);
            Stretch((RectTransform)text.transform, new Vector2(24f, 12f));

            Set(hud, "toastGroup", group);
            Set(hud, "toastText", text);
        }

        private static void BuildResult(SerializedObject hud, RectTransform parent, TMP_FontAsset font, Sprite sprite)
        {
            RectTransform good = CreateRect("Good", parent);
            Place(good, Center, new Vector2(0f, 600f), new Vector2(520f, 190f));
            AddPanelImage(good, sprite, Accent, raycastTarget: false);
            CanvasGroup goodGroup = good.gameObject.AddComponent<CanvasGroup>();
            TMP_Text goodText = CreateText("Text", good, "Good!", font, 120f, Color.white);
            goodText.fontStyle = FontStyles.Bold | FontStyles.Italic;
            Stretch((RectTransform)goodText.transform);

            Button retry = CreateButton("Retry Button", parent, sprite, Accent, "もう一度", font, 46f, Color.white);
            Place((RectTransform)retry.transform, Center, new Vector2(-190f, -520f), new Vector2(350f, 130f));

            Button end = CreateButton("End Button", parent, sprite, Color.white, "終了", font, 46f, Ink);
            Place((RectTransform)end.transform, Center, new Vector2(190f, -520f), new Vector2(350f, 130f));

            Set(hud, "goodRect", good);
            Set(hud, "goodGroup", goodGroup);
            Set(hud, "retryButton", retry);
            Set(hud, "endButton", end);
        }

        private static void BuildEnded(SerializedObject hud, RectTransform parent, TMP_FontAsset font)
        {
            // 画面全体を少し暗くして、下の UI への操作も遮る。
            RectTransform overlay = CreateRect("Ended", parent);
            Stretch(overlay);
            Image dim = overlay.gameObject.AddComponent<Image>();
            dim.color = new Color(0f, 0f, 0f, 0.55f);
            CanvasGroup group = overlay.gameObject.AddComponent<CanvasGroup>();

            // 画面のどこをタップしても反応する透明ボタン。
            RectTransform restart = CreateRect("Restart Button", overlay);
            Stretch(restart);
            Image hitArea = restart.gameObject.AddComponent<Image>();
            hitArea.color = new Color(0f, 0f, 0f, 0f);
            Button restartButton = restart.gameObject.AddComponent<Button>();
            restartButton.targetGraphic = hitArea;
            restartButton.transition = Selectable.Transition.None;

            TMP_Text message = CreateText("Message", overlay, "おつかれさま！", font, 58f, Color.white);
            message.fontStyle = FontStyles.Bold;
            Place((RectTransform)message.transform, Center, new Vector2(0f, 40f), new Vector2(820f, 360f));

            TMP_Text hint = CreateText("Restart Hint", overlay, "タップで最初に戻る", font, 34f, new Color(1f, 1f, 1f, 0.8f));
            Place((RectTransform)hint.transform, BottomCenter, new Vector2(0f, 260f), new Vector2(820f, 80f));

            // 編集中の画面を覆わないよう、シーン上では非表示にしておく（ENDED で表示される）。
            overlay.gameObject.SetActive(false);

            Set(hud, "endedGroup", group);
            Set(hud, "endedText", message);
            Set(hud, "restartButton", restartButton);
            Set(hud, "restartHint", hint.gameObject);
        }

        private static void BuildInfoPopup(SerializedObject hud, RectTransform parent, TMP_FontAsset font, Sprite sprite)
        {
            RectTransform overlay = CreateRect("Info Popup", parent);
            Stretch(overlay);
            Image dim = overlay.gameObject.AddComponent<Image>();
            dim.color = new Color(0f, 0f, 0f, 0.58f);
            CanvasGroup group = overlay.gameObject.AddComponent<CanvasGroup>();

            // 背景タップで閉じられる透明ボタン。
            RectTransform backdrop = CreateRect("Backdrop Button", overlay);
            Stretch(backdrop);
            Image backdropHit = backdrop.gameObject.AddComponent<Image>();
            backdropHit.color = new Color(0f, 0f, 0f, 0f);
            Button backdropButton = backdrop.gameObject.AddComponent<Button>();
            backdropButton.targetGraphic = backdropHit;
            backdropButton.transition = Selectable.Transition.None;

            RectTransform card = CreateRect("Card", overlay);
            Place(card, Center, Vector2.zero, new Vector2(880f, 980f));
            AddPanelImage(card, sprite, Paper, raycastTarget: true);

            TMP_Text title = CreateText("Title", card, "ANi について", font, 46f, Ink);
            title.fontStyle = FontStyles.Bold;
            Place((RectTransform)title.transform, new Vector2(0.5f, 1f), new Vector2(0f, -44f), new Vector2(780f, 68f));

            // 閉じるボタンと絶対に重ならないよう上下の余白を明確に分離し、AutoSizing で見切れを防ぐ。
            TMP_Text body = CreateText("Body", card, "", font, 28f, Ink);
            body.alignment = TextAlignmentOptions.TopLeft;
            body.textWrappingMode = TextWrappingModes.Normal;
            body.enableAutoSizing = true;
            body.fontSizeMin = 20f;
            body.fontSizeMax = 28f;
            RectTransform bodyRect = (RectTransform)body.transform;
            bodyRect.anchorMin = new Vector2(0f, 0f);
            bodyRect.anchorMax = new Vector2(1f, 1f);
            bodyRect.pivot = new Vector2(0.5f, 0.5f);
            bodyRect.offsetMin = new Vector2(60f, 184f);
            bodyRect.offsetMax = new Vector2(-60f, -132f);

            Button closeButton = CreateButton("Close Button", card, sprite, Accent, "閉じる", font, 38f, Color.white);
            Place((RectTransform)closeButton.transform, BottomCenter, new Vector2(0f, 44f), new Vector2(360f, 100f));

            // 編集中の画面を覆わないよう初期状態は非表示。
            overlay.gameObject.SetActive(false);

            Set(hud, "infoPopupGroup", group);
            Set(hud, "infoPopupTitle", title);
            Set(hud, "infoPopupBody", body);
            Set(hud, "infoPopupCloseButton", closeButton);
            Set(hud, "infoPopupBackdropButton", backdropButton);
        }

        private static void BuildSettingsPopup(SerializedObject hud, RectTransform parent, TMP_FontAsset font, Sprite sprite)
        {
            RectTransform overlay = CreateRect("Settings Popup", parent);
            Stretch(overlay);
            Image dim = overlay.gameObject.AddComponent<Image>();
            dim.color = new Color(0f, 0f, 0f, 0.58f);
            CanvasGroup group = overlay.gameObject.AddComponent<CanvasGroup>();

            RectTransform backdrop = CreateRect("Backdrop Button", overlay);
            Stretch(backdrop);
            Image backdropHit = backdrop.gameObject.AddComponent<Image>();
            backdropHit.color = new Color(0f, 0f, 0f, 0f);
            Button backdropButton = backdrop.gameObject.AddComponent<Button>();
            backdropButton.targetGraphic = backdropHit;
            backdropButton.transition = Selectable.Transition.None;

            RectTransform card = CreateRect("Card", overlay);
            Place(card, Center, Vector2.zero, new Vector2(920f, 1380f));
            AddPanelImage(card, sprite, Paper, raycastTarget: true);

            TMP_Text title = CreateText("Title", card, "マイク・スピーカー・反応の調整", font, 40f, Ink);
            title.fontStyle = FontStyles.Bold;
            Place((RectTransform)title.transform, new Vector2(0.5f, 1f), new Vector2(0f, -34f), new Vector2(840f, 56f));

            // リアルタイム入力メーター
            TMP_Text meterText = CreateText("Meter Label", card, "現在の入力: RMS 0.000 (-140 dBFS)", font, 24f, Ink);
            meterText.alignment = TextAlignmentOptions.MidlineLeft;
            Place((RectTransform)meterText.transform, new Vector2(0.5f, 1f), new Vector2(0f, -100f), new Vector2(800f, 36f));

            RectTransform meterBg = CreateRect("Meter BG", card);
            Place(meterBg, new Vector2(0.5f, 1f), new Vector2(0f, -140f), new Vector2(800f, 24f));
            AddPanelImage(meterBg, sprite, new Color(0.84f, 0.84f, 0.88f, 1f), raycastTarget: false);

            RectTransform meterFillRect = CreateRect("Meter Fill", meterBg);
            Stretch(meterFillRect);
            Image meterFill = meterFillRect.gameObject.AddComponent<Image>();
            meterFill.sprite = sprite;
            meterFill.type = Image.Type.Filled;
            meterFill.fillMethod = Image.FillMethod.Horizontal;
            meterFill.fillAmount = 0f;
            meterFill.color = Accent;
            meterFill.raycastTarget = false;

            // マイク入力 / スピーカー出力 セレクタ
            CreateDeviceSelector(
                "Mic Selector", card, font, sprite, -184f,
                "マイク入力", "OS 既定（自動）",
                out Button micPrev, out Button micNext, out TMP_Text micText);
            CreateDeviceSelector(
                "Output Selector", card, font, sprite, -310f,
                "スピーカー出力", "自動（イヤホン優先）",
                out Button outPrev, out Button outNext, out TMP_Text outText);

            // スライダー 4 項目
            Slider vadSlider = CreateLabeledSlider(
                "VAD Threshold", card, font, sprite, -444f,
                "発声検知の感度（小さいほど反応しやすい）", 0.005f, 0.150f, 0.015f, out TMP_Text vadVal);
            Slider secSlider = CreateLabeledSlider(
                "Scream Duration", card, font, sprite, -598f,
                "クリアまでの必要時間（普通の声基準）", 1.0f, 6.0f, 3.0f, out TMP_Text secVal);
            Slider loudSlider = CreateLabeledSlider(
                "Loud RMS", card, font, sprite, -752f,
                "強い叫びの基準（小さいほど全力扱いしやすい）", 0.05f, 0.45f, 0.25f, out TMP_Text loudVal);
            Slider guardSlider = CreateLabeledSlider(
                "BargeIn Guard", card, font, sprite, -906f,
                "再生中の誤反応ガード（スピーカー時は上げる）", 1.0f, 8.0f, 3.0f, out TMP_Text guardVal);

            // デフォルト値決定用の現在値サマリー
            TMP_Text summary = CreateText("Summary", card, "現在値: start=0.015 / sec=3.0 / ceil=0.25 / guard=3.0x", font, 23f, new Color(0.35f, 0.35f, 0.4f, 1f));
            summary.enableAutoSizing = true;
            summary.fontSizeMin = 18f;
            summary.fontSizeMax = 24f;
            Place((RectTransform)summary.transform, new Vector2(0.5f, 1f), new Vector2(0f, -1080f), new Vector2(840f, 44f));

            Button resetBtn = CreateButton("Reset Button", card, sprite, new Color(0.90f, 0.90f, 0.93f, 1f), "初期値に戻す", font, 32f, Ink);
            Place((RectTransform)resetBtn.transform, BottomCenter, new Vector2(-190f, 44f), new Vector2(340f, 94f));

            Button closeBtn = CreateButton("Close Button", card, sprite, Accent, "閉じる", font, 36f, Color.white);
            Place((RectTransform)closeBtn.transform, BottomCenter, new Vector2(190f, 44f), new Vector2(340f, 94f));

            overlay.gameObject.SetActive(false);

            Set(hud, "settingsPopupGroup", group);
            Set(hud, "settingsPopupCloseButton", closeBtn);
            Set(hud, "settingsPopupBackdropButton", backdropButton);
            Set(hud, "settingsResetButton", resetBtn);
            Set(hud, "settingsMeterFill", meterFill);
            Set(hud, "settingsMeterText", meterText);
            Set(hud, "micPrevButton", micPrev);
            Set(hud, "micNextButton", micNext);
            Set(hud, "micDeviceText", micText);
            Set(hud, "outputPrevButton", outPrev);
            Set(hud, "outputNextButton", outNext);
            Set(hud, "outputDeviceText", outText);
            Set(hud, "vadThresholdSlider", vadSlider);
            Set(hud, "vadThresholdValueText", vadVal);
            Set(hud, "screamDurationSlider", secSlider);
            Set(hud, "screamDurationValueText", secVal);
            Set(hud, "loudRmsSlider", loudSlider);
            Set(hud, "loudRmsValueText", loudVal);
            Set(hud, "bargeInGuardSlider", guardSlider);
            Set(hud, "bargeInGuardValueText", guardVal);
            Set(hud, "settingsSummaryText", summary);
        }

        private static void CreateDeviceSelector(
            string name, RectTransform parent, TMP_FontAsset font, Sprite sprite, float topY,
            string title, string initialValue, out Button prevBtn, out Button nextBtn, out TMP_Text valueText)
        {
            RectTransform row = CreateRect(name, parent);
            Place(row, new Vector2(0.5f, 1f), new Vector2(0f, topY), new Vector2(800f, 114f));

            TMP_Text label = CreateText("Label", row, title, font, 25f, Ink);
            label.fontStyle = FontStyles.Bold;
            label.alignment = TextAlignmentOptions.MidlineLeft;
            Place((RectTransform)label.transform, new Vector2(0f, 1f), new Vector2(0f, 0f), new Vector2(800f, 38f));

            Color btnBg = new Color(0.90f, 0.90f, 0.93f, 1f);
            prevBtn = CreateButton("Prev", row, sprite, btnBg, "<", font, 34f, Ink);
            Place((RectTransform)prevBtn.transform, new Vector2(0f, 1f), new Vector2(0f, -44f), new Vector2(88f, 64f));

            RectTransform box = CreateRect("Value Box", row);
            Place(box, new Vector2(0.5f, 1f), new Vector2(0f, -44f), new Vector2(600f, 64f));
            AddPanelImage(box, sprite, new Color(0.94f, 0.94f, 0.96f, 1f), raycastTarget: false);

            valueText = CreateText("Value", box, initialValue, font, 25f, Ink);
            valueText.enableAutoSizing = true;
            valueText.fontSizeMin = 18f;
            valueText.fontSizeMax = 25f;
            Stretch((RectTransform)valueText.transform, new Vector2(12f, 4f));

            nextBtn = CreateButton("Next", row, sprite, btnBg, ">", font, 34f, Ink);
            Place((RectTransform)nextBtn.transform, new Vector2(1f, 1f), new Vector2(0f, -44f), new Vector2(88f, 64f));
        }

        private static Slider CreateLabeledSlider(
            string name, RectTransform parent, TMP_FontAsset font, Sprite sprite, float topY,
            string title, float min, float max, float initial, out TMP_Text valueText)
        {
            RectTransform row = CreateRect(name, parent);
            Place(row, new Vector2(0.5f, 1f), new Vector2(0f, topY), new Vector2(780f, 144f));

            TMP_Text label = CreateText("Label", row, title, font, 26f, Ink);
            label.alignment = TextAlignmentOptions.MidlineLeft;
            Place((RectTransform)label.transform, new Vector2(0f, 1f), new Vector2(0f, 0f), new Vector2(620f, 44f));

            valueText = CreateText("Value", row, initial.ToString("F2"), font, 28f, Accent);
            valueText.fontStyle = FontStyles.Bold;
            valueText.alignment = TextAlignmentOptions.MidlineRight;
            Place((RectTransform)valueText.transform, new Vector2(1f, 1f), new Vector2(0f, 0f), new Vector2(150f, 44f));

            // Unity UI Slider
            RectTransform sliderRect = CreateRect("Slider", row);
            Place(sliderRect, new Vector2(0.5f, 1f), new Vector2(0f, -62f), new Vector2(780f, 64f));

            RectTransform bg = CreateRect("Background", sliderRect);
            bg.anchorMin = new Vector2(0f, 0.35f);
            bg.anchorMax = new Vector2(1f, 0.65f);
            bg.offsetMin = Vector2.zero;
            bg.offsetMax = Vector2.zero;
            AddPanelImage(bg, sprite, new Color(0.84f, 0.84f, 0.88f, 1f), raycastTarget: false);

            RectTransform fillArea = CreateRect("Fill Area", sliderRect);
            fillArea.anchorMin = new Vector2(0f, 0.35f);
            fillArea.anchorMax = new Vector2(1f, 0.65f);
            fillArea.offsetMin = new Vector2(16f, 0f);
            fillArea.offsetMax = new Vector2(-16f, 0f);

            RectTransform fill = CreateRect("Fill", fillArea);
            Stretch(fill);
            Image fillImage = AddPanelImage(fill, sprite, Accent, raycastTarget: false);

            RectTransform handleArea = CreateRect("Handle Slide Area", sliderRect);
            handleArea.anchorMin = Vector2.zero;
            handleArea.anchorMax = Vector2.one;
            handleArea.offsetMin = new Vector2(24f, 0f);
            handleArea.offsetMax = new Vector2(-24f, 0f);

            RectTransform handle = CreateRect("Handle", handleArea);
            handle.sizeDelta = new Vector2(52f, 52f);
            Image handleImage = AddPanelImage(handle, sprite, Color.white, raycastTarget: true);
            handleImage.color = new Color(0.98f, 0.98f, 1f, 1f);

            Slider slider = sliderRect.gameObject.AddComponent<Slider>();
            slider.minValue = min;
            slider.maxValue = max;
            slider.value = initial;
            slider.fillRect = fill;
            slider.handleRect = handle;
            slider.targetGraphic = handleImage;
            slider.direction = Slider.Direction.LeftToRight;
            return slider;
        }

        private static Sprite LoadIcon(string assetPath)
        {
            Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(assetPath);
            if (sprite == null)
            {
                Debug.LogWarning(LogPrefix + $"アイコン Sprite が見つかりません: {assetPath}");
            }
            return sprite;
        }

        private static Button CreateIconButton(
            string name, Transform parent, Sprite bgSprite, Color background,
            Sprite iconSprite, string fallbackLabel, TMP_FontAsset font, Color iconColor, float iconSize, out Image iconImage)
        {
            RectTransform rect = CreateRect(name, parent);
            Image bg = AddPanelImage(rect, bgSprite, background, raycastTarget: true);
            Button button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = bg;

            if (iconSprite != null)
            {
                RectTransform iconRect = CreateRect("Icon", rect);
                Place(iconRect, Center, Vector2.zero, new Vector2(iconSize, iconSize));
                iconImage = iconRect.gameObject.AddComponent<Image>();
                iconImage.sprite = iconSprite;
                iconImage.preserveAspect = true;
                iconImage.color = iconColor;
                iconImage.raycastTarget = false;
            }
            else
            {
                iconImage = null;
                TMP_Text text = CreateText("Label", rect, fallbackLabel, font, 34f, iconColor);
                Stretch((RectTransform)text.transform);
            }

            return button;
        }

        // ---- 部品 ----

        private static RectTransform CreateRect(string name, Transform parent)
        {
            var gameObject = new GameObject(name, typeof(RectTransform));
            gameObject.layer = UiLayer;
            var rect = (RectTransform)gameObject.transform;
            rect.SetParent(parent, false);
            return rect;
        }

        private static void Stretch(RectTransform rect, Vector2 padding = default)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = padding;
            rect.offsetMax = -padding;
        }

        /// <summary>親の <paramref name="anchor"/> の位置を基準に、同じ位置をピボットにして配置する。</summary>
        private static void Place(RectTransform rect, Vector2 anchor, Vector2 position, Vector2 size)
        {
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = anchor;
            rect.sizeDelta = size;
            rect.anchoredPosition = position;
        }

        private static Image AddPanelImage(RectTransform rect, Sprite sprite, Color color, bool raycastTarget)
        {
            Image image = rect.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.type = sprite != null ? Image.Type.Sliced : Image.Type.Simple;
            // 組み込みの角丸スプライトは小さいので、角の丸みを大きく見せる。
            image.pixelsPerUnitMultiplier = 0.35f;
            image.color = color;
            image.raycastTarget = raycastTarget;
            return image;
        }

        private static Button CreateButton(
            string name, Transform parent, Sprite sprite, Color background,
            string label, TMP_FontAsset font, float fontSize, Color textColor, FontStyles style = FontStyles.Bold)
        {
            RectTransform rect = CreateRect(name, parent);
            Image image = AddPanelImage(rect, sprite, background, raycastTarget: true);
            Button button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;

            TMP_Text text = CreateText("Label", rect, label, font, fontSize, textColor);
            text.fontStyle = style;
            Stretch((RectTransform)text.transform);
            return button;
        }

        private static TMP_Text CreateText(
            string name, Transform parent, string content, TMP_FontAsset font, float fontSize, Color color)
        {
            RectTransform rect = CreateRect(name, parent);
            TextMeshProUGUI text = rect.gameObject.AddComponent<TextMeshProUGUI>();
            if (font != null) text.font = font;
            text.text = content;
            text.fontSize = fontSize;
            text.color = color;
            text.alignment = TextAlignmentOptions.Center;
            text.raycastTarget = false;
            return text;
        }

        /// <summary>
        /// 日本語を表示できるフォントを探す。既存の字幕パネルが使っているもの → 名前に NotoSansJP を含むもの →
        /// TextMeshPro の既定フォント、の順。
        /// </summary>
        private static TMP_FontAsset FindFont(Scene scene)
        {
            foreach (ViewSubtitlePanel panel in ANiSceneSetup.FindAll<ViewSubtitlePanel>(scene))
            {
                SerializedProperty property = new SerializedObject(panel).FindProperty("fontAsset");
                if (property != null && property.objectReferenceValue is TMP_FontAsset used) return used;
            }

            foreach (string guid in AssetDatabase.FindAssets("t:TMP_FontAsset " + PreferredFontName))
            {
                var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(AssetDatabase.GUIDToAssetPath(guid));
                if (font != null) return font;
            }

            Debug.LogWarning(
                LogPrefix + "日本語フォント（TMP Font Asset）が見つからないため、TextMeshPro の既定フォントを使います。"
                + "文字が□になる場合は、生成された UI のテキストにフォントを設定してください。");
            return TMP_Settings.defaultFontAsset;
        }

        private static void Set(SerializedObject serialized, string propertyName, Object value)
        {
            SerializedProperty property = serialized.FindProperty(propertyName);
            if (property == null)
            {
                Debug.LogWarning(LogPrefix + $"{serialized.targetObject.GetType().Name}.{propertyName} が見つかりません。");
                return;
            }

            property.objectReferenceValue = value;
        }

        private static void SetVector2(SerializedObject serialized, string propertyName, Vector2 value)
        {
            SerializedProperty property = serialized.FindProperty(propertyName);
            if (property != null) property.vector2Value = value;
        }

        private static void SetFloat(SerializedObject serialized, string propertyName, float value)
        {
            SerializedProperty property = serialized.FindProperty(propertyName);
            if (property != null) property.floatValue = value;
        }

        private static void SetColor(SerializedObject serialized, string propertyName, Color value)
        {
            SerializedProperty property = serialized.FindProperty(propertyName);
            if (property != null) property.colorValue = value;
        }
    }
}
