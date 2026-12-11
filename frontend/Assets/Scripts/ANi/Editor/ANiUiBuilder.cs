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
            const float width = 148f;
            const float height = 80f;
            const float gap = 10f;

            RectTransform group = CreateRect("Corner Buttons", parent);
            Place(group, Vector2.one, new Vector2(-24f, -24f), new Vector2(width * 3f + gap * 2f, height));
            CanvasGroup canvasGroup = group.gameObject.AddComponent<CanvasGroup>();
            Set(hud, "cornerGroup", canvasGroup);

            string[] names = { "Adjust Button", "Experience Button", "Info Button" };
            string[] labels = { "調整", "体験", "情報" };
            string[] properties = { "adjustButton", "experienceButton", "infoButton" };
            for (int i = 0; i < names.Length; i++)
            {
                // 小さい文字は擬似ボールドだと潰れるので標準の太さにする。
                Button button = CreateButton(names[i], group, sprite, Paper, labels[i], font, 32f, Ink, FontStyles.Normal);
                Place(
                    (RectTransform)button.transform, new Vector2(0f, 0.5f),
                    new Vector2(i * (width + gap), 0f), new Vector2(width, height));
                Set(hud, properties[i], button);
            }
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
            Place(good, Center, new Vector2(0f, -60f), new Vector2(520f, 190f));
            AddPanelImage(good, sprite, Accent, raycastTarget: false);
            CanvasGroup goodGroup = good.gameObject.AddComponent<CanvasGroup>();
            TMP_Text goodText = CreateText("Text", good, "Good!", font, 120f, Color.white);
            goodText.fontStyle = FontStyles.Bold | FontStyles.Italic;
            Stretch((RectTransform)goodText.transform);

            Button retry = CreateButton("Retry Button", parent, sprite, Accent, "もう一度", font, 46f, Color.white);
            Place((RectTransform)retry.transform, Center, new Vector2(-190f, -290f), new Vector2(350f, 130f));

            Button end = CreateButton("End Button", parent, sprite, Color.white, "終了", font, 46f, Ink);
            Place((RectTransform)end.transform, Center, new Vector2(190f, -290f), new Vector2(350f, 130f));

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
