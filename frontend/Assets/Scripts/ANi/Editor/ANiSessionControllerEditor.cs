using ANi.Session;
using UnityEditor;
using UnityEngine;
// UnityEditor.SessionState（Editor の一時保存 API）と名前が重なるため、ANi 側を明示する。
using SessionState = ANi.Session.SessionState;

namespace ANi.EditorTools
{
    /// <summary>
    /// ANiSessionController の Inspector。
    /// - 調整値（SessionSettings）に日本語の見出しと説明を付けて表示する。
    /// - 再生中は、画面には出さない内部達成度などの進行状況をリアルタイム表示する。
    /// - マイク無しでも流れを確認できるよう、模擬発声と状態操作のボタンを出す。
    /// 表示は Editor 側だけで行うので、実行時の処理・GC には影響しない。
    /// </summary>
    [CustomEditor(typeof(ANiSessionController))]
    public sealed class ANiSessionControllerEditor : Editor
    {
        private readonly struct SettingLabel
        {
            public readonly string Field;
            public readonly string Header;
            public readonly string Label;
            public readonly string Tooltip;

            public SettingLabel(string field, string header, string label, string tooltip)
            {
                Field = field;
                Header = header;
                Label = label;
                Tooltip = tooltip;
            }
        }

        // SessionSettings は UnityEngine 非依存（Tooltip 属性を付けられない）ので、説明はここで持つ。
        private static readonly SettingLabel[] SettingLabels =
        {
            new SettingLabel("introDelaySeconds", "INTRO（登場）", "登場までの待ち (秒)",
                "背景だけを見せてからアバターの登場を始めるまでの秒数。"),
            new SettingLabel("entranceSeconds", null, "登場アニメーション (秒)",
                "拡大＋フェードインの秒数。終わると TAUNT へ進みます。"),
            new SettingLabel("introVoiceDelaySeconds", null, "音声開始の遅れ (秒)",
                "登場開始から、出迎え・煽り音声を始めるまでの秒数。"),

            new SettingLabel("bargeInPlaybackThresholdMultiplier", "TAUNT（割り込み）", "再生中の閾値倍率",
                "アバター音声の再生中、割り込みに必要な RMS を「VAD 開始閾値 × この倍率」へ引き上げます。"
                + "スピーカーの音をマイクが拾って誤反応するなら上げ、割り込みにくいなら下げてください。1 で補正なし。"),
            new SettingLabel("bargeInPlaybackConfirmSeconds", null, "再生中の確定時間 (秒)",
                "アバター音声の再生中、補正後の閾値以上がこの秒数続いたら割り込みとみなします。"),
            new SettingLabel("bargeInPlaybackTailSeconds", null, "再生後の補正継続 (秒)",
                "アバター音声が止まってからも、この秒数は再生中と同じ補正を続けます（残響対策）。"),
            new SettingLabel("tauntProgressDecayPerSecond", null, "達成度の減衰 (/秒)",
                "未達で TAUNT に戻っている間、内部達成度が 1 秒あたりに減る量。0 で保持。"),

            new SettingLabel("intensityFloorRms", "IMPACT（内部達成度）", "強度 0 の RMS",
                "発声強度 0 とみなす RMS。これ未満の区間（息継ぎ・語尾）は加算が弱まります。"),
            new SettingLabel("intensityCeilingRms", null, "強度 1 の RMS",
                "発声強度 1 とみなす RMS。"),
            new SettingLabel("secondsToFullAtFloor", null, "小さい声での所要時間 (秒)",
                "発声強度 0 の声を出し続けたとき、達成度が 0 → 1 になるまでの秒数。"),
            new SettingLabel("secondsToFullAtCeiling", null, "強い声での所要時間 (秒)",
                "発声強度 1 の声を出し続けたとき、達成度が 0 → 1 になるまでの秒数。"),
            new SettingLabel("clearThreshold", null, "達成閾値",
                "達成とみなす内部達成度（0〜1）。"),
            new SettingLabel("windStageProgress", null, "強風段階に入る達成度",
                "この内部達成度から「強風しかめっ面」段階に入ります。それ未満は「驚き」。"),
            new SettingLabel("speechEndGraceSeconds", null, "発声終了後の猶予 (秒)",
                "発声が終わってから再発声を待つ秒数。過ぎたら、達成なら CRY、未達なら TAUNT へ。"),
            new SettingLabel("maxSecondsAfterClear", null, "達成後の最長発声 (秒)",
                "達成後もこの秒数発声が続いたら CRY へ進めます（環境音で発声判定が切れない場合の保険）。0 で無効。"),

            new SettingLabel("cryMinSeconds", "CRY（泣き）", "最短 (秒)",
                "泣き演出の最短秒数。音声・字幕が終わっていてもこの秒数は続けます。"),
            new SettingLabel("cryMaxSeconds", null, "最長 (秒)",
                "泣き演出の最長秒数。音声が長くてもここで RESULT へ進みます。0 で無効。"),
        };

        private bool _showSettings = true;
        private float _simulatedRms = 0.04f;
        private bool _simulating;

        public override bool RequiresConstantRepaint()
        {
            return Application.isPlaying;
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            SerializedProperty property = serializedObject.GetIterator();
            bool enterChildren = true;
            while (property.NextVisible(enterChildren))
            {
                enterChildren = false;
                if (property.name == "m_Script")
                {
                    using (new EditorGUI.DisabledScope(true)) EditorGUILayout.PropertyField(property);
                }
                else if (property.name == "settings")
                {
                    DrawSettings(property);
                }
                else
                {
                    EditorGUILayout.PropertyField(property, true);
                }
            }

            serializedObject.ApplyModifiedProperties();

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Live Monitor", EditorStyles.boldLabel);

            if (!Application.isPlaying)
            {
                _simulating = false;
                EditorGUILayout.HelpBox(
                    "再生中、ここに状態・内部達成度がリアルタイム表示され、マイク無しで流れを確認する操作も使えます。",
                    MessageType.Info);
                return;
            }

            var controller = (ANiSessionController)target;
            DrawMonitor(controller);
            EditorGUILayout.Space();
            DrawControls(controller);
        }

        private void DrawSettings(SerializedProperty settings)
        {
            _showSettings = EditorGUILayout.Foldout(_showSettings, "進行の調整値（未実測の初期値）", true);
            if (!_showSettings) return;

            EditorGUI.indentLevel++;
            SerializedProperty child = settings.Copy();
            SerializedProperty end = settings.GetEndProperty();
            bool enterChildren = true;
            while (child.NextVisible(enterChildren) && !SerializedProperty.EqualContents(child, end))
            {
                enterChildren = false;

                GUIContent content = null;
                for (int i = 0; i < SettingLabels.Length; i++)
                {
                    if (SettingLabels[i].Field != child.name) continue;

                    if (SettingLabels[i].Header != null)
                    {
                        EditorGUILayout.Space();
                        EditorGUILayout.LabelField(SettingLabels[i].Header, EditorStyles.boldLabel);
                    }

                    content = new GUIContent(SettingLabels[i].Label, SettingLabels[i].Tooltip);
                    break;
                }

                // 表に無いフィールド（後から追加されたもの）は既定の表示にする。
                if (content != null) EditorGUILayout.PropertyField(child, content, true);
                else EditorGUILayout.PropertyField(child, true);
            }

            EditorGUI.indentLevel--;
        }

        private static void DrawMonitor(ANiSessionController controller)
        {
            EditorGUILayout.LabelField("State", $"{controller.State}   ({controller.StateSeconds:F1} s)", EditorStyles.boldLabel);
            Meter("Progress（内部達成度）", controller.Progress,
                $"{controller.Progress:F2}{(controller.IsCleared ? "  CLEARED" : "")}");
            EditorGUILayout.LabelField("Impact Stage", controller.Stage.ToString());
            Meter("Voice Intensity", controller.VoiceIntensity, $"{controller.VoiceIntensity:F2}");
        }

        private void DrawControls(ANiSessionController controller)
        {
            EditorGUILayout.LabelField("動作確認（マイクの代わりに入力）", EditorStyles.boldLabel);

            _simulatedRms = EditorGUILayout.Slider(
                new GUIContent("模擬音量 (RMS)", "目安: 普通の声 0.04 / やや大声 0.12 / 強い発声 0.30（SPEC 3.2 の例）"),
                _simulatedRms, 0.01f, 0.5f);

            bool simulate = GUILayout.Toggle(_simulating, _simulating ? "模擬発声中（クリックで止める）" : "模擬発声を始める", "Button");
            // 模擬発声中はスライダーの変更を反映し続ける。解除するのは自分で始めたときだけ。
            if (simulate) controller.SetVoiceOverride(_simulatedRms);
            else if (_simulating) controller.ClearVoiceOverride();
            _simulating = simulate;

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(controller.State != SessionState.Result))
                {
                    if (GUILayout.Button("もう一度")) controller.Retry();
                    if (GUILayout.Button("終了")) controller.EndSession();
                }

                if (GUILayout.Button("最初から")) controller.RestartSession();
            }
        }

        private static void Meter(string label, float value01, string text)
        {
            Rect row = EditorGUILayout.GetControlRect(false, EditorGUIUtility.singleLineHeight);
            Rect content = EditorGUI.PrefixLabel(row, new GUIContent(label));
            if (content.width <= 1f) return;

            // Unity 6 の EditorGUI.ProgressBar は幅が狭いとき内部で例外を出すため自前描画する（VoiceAnalyzerEditor と同じ）。
            EditorGUI.DrawRect(content, new Color(0.16f, 0.16f, 0.16f, 1f));
            float clamped = Mathf.Clamp01(value01);
            if (clamped > 0f)
            {
                var fill = new Rect(content.x, content.y, content.width * clamped, content.height);
                EditorGUI.DrawRect(fill, new Color(1f, 0.36f, 0.54f, 0.85f));
            }

            if (content.width >= 24f) GUI.Label(content, text, EditorStyles.centeredGreyMiniLabel);
        }
    }
}
