using ANi.Avatar;
using UnityEditor;
using UnityEngine;

namespace ANi.EditorTools
{
    /// <summary>
    /// AvatarMotionDriver の Inspector。調整値の下に、再生中に気分を固定して動きを確かめるプレビューを出す
    /// （声を出さなくても、強風の強さや涙目の量をスライダーで試せる）。
    /// </summary>
    [CustomEditor(typeof(AvatarMotionDriver))]
    public sealed class AvatarMotionDriverEditor : Editor
    {
        private static readonly AvatarMood[] Moods =
        {
            AvatarMood.Idle, AvatarMood.Taunt, AvatarMood.Surprised, AvatarMood.Wind, AvatarMood.Cry, AvatarMood.Result,
        };

        private static readonly string[] MoodLabels = { "待機", "煽り", "驚き", "強風", "泣き", "労い" };

        private float _intensity = 0.7f;
        private float _progress = 0.8f;

        public override bool RequiresConstantRepaint()
        {
            return Application.isPlaying;
        }

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            var driver = (AvatarMotionDriver)target;
            EditorGUILayout.Space();
            if (GUILayout.Button(new GUIContent("調整値を既定値に戻す", "Settings の値（状態ごとの基本ポーズも含む）をすべて初期値に戻します。参照と Parameter Ids は変えません。"))
                && EditorUtility.DisplayDialog("Avatar Motion Driver", "Settings の値をすべて既定値に戻します。よろしいですか？", "戻す", "キャンセル"))
            {
                Undo.RecordObject(driver, "Reset ANi avatar motion settings");
                driver.ResetSettings();
                EditorUtility.SetDirty(driver);
                serializedObject.Update();
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("プレビュー", EditorStyles.boldLabel);

            if (!Application.isPlaying)
            {
                EditorGUILayout.HelpBox(
                    "再生中にここへボタンが出て、気分を固定して動きを確認できます。調整値は再生中に変えてもその場で反映されます"
                    + "（再生を止めると元に戻るので、気に入った値は控えてから止めてください）。",
                    MessageType.Info);
                return;
            }

            if (!driver.IsBound)
            {
                EditorGUILayout.HelpBox("Live2D モデルが見つからないため、モーションは動いていません。", MessageType.Warning);
            }

            EditorGUILayout.LabelField("現在の気分", Label(driver.Mood) + (driver.IsPreviewing ? "（プレビュー中）" : ""));
            Rect bar = EditorGUILayout.GetControlRect();
            EditorGUI.ProgressBar(bar, driver.WindLevel, $"風の強さ {driver.WindLevel:0.00}");

            int selected = driver.IsPreviewing ? System.Array.IndexOf(Moods, driver.Mood) : -1;
            int clicked = GUILayout.Toolbar(selected, MoodLabels);

            EditorGUI.BeginChangeCheck();
            _intensity = EditorGUILayout.Slider(new GUIContent("声の強さ", "強風の傾き・震え・髪にかかる風に連動します。"), _intensity, 0f, 1f);
            _progress = EditorGUILayout.Slider(new GUIContent("進行度", "強風の間の涙目の量に連動します。"), _progress, 0f, 1f);
            bool slidersChanged = EditorGUI.EndChangeCheck();

            if (clicked != selected && clicked >= 0)
            {
                driver.SetPreview(Moods[clicked], _intensity, _progress);
            }
            else if (slidersChanged && driver.IsPreviewing)
            {
                driver.SetPreview(driver.Mood, _intensity, _progress);
            }

            using (new EditorGUI.DisabledScope(!driver.IsPreviewing))
            {
                if (GUILayout.Button("プレビューをやめる（セッションの進行に戻す）")) driver.ClearPreview();
            }
        }

        private static string Label(AvatarMood mood)
        {
            int index = System.Array.IndexOf(Moods, mood);
            return index >= 0 ? MoodLabels[index] : mood.ToString();
        }
    }
}
