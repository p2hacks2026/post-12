using ANi.Avatar;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ANi.EditorTools
{
    /// <summary>
    /// AvatarStage の Inspector。バストアップ構図のスライダーを動かすと、その場でモデルの位置・スケールへ反映する
    /// （モデルを差し替えたあとの再調整用）。再生中は反映しない。
    /// </summary>
    [CustomEditor(typeof(AvatarStage))]
    public sealed class AvatarStageEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            var stage = (AvatarStage)target;
            BustUpFraming framing = stage.Framing;
            float visibleFraction = framing.visibleFraction;
            float headroom = framing.headroom;
            float horizontalOffset = framing.horizontalOffset;

            DrawDefaultInspector();

            EditorGUILayout.Space();
            if (Application.isPlaying)
            {
                EditorGUILayout.HelpBox("構図の調整は、再生を止めてから行ってください。", MessageType.Info);
                return;
            }

            bool framingChanged = !Mathf.Approximately(visibleFraction, framing.visibleFraction)
                || !Mathf.Approximately(headroom, framing.headroom)
                || !Mathf.Approximately(horizontalOffset, framing.horizontalOffset);

            bool clicked = GUILayout.Button("バストアップ構図を適用");
            EditorGUILayout.HelpBox(
                "上のスライダーを動かすと、その場でモデルの位置とスケールに反映されます。"
                + "細かい位置はモデルの Transform を直接動かしてもかまいません（このボタンを押すと数値どおりに戻ります）。"
                + "カメラのズームは Main Camera の Size で変えられます（変えたあとはこのボタンで合わせ直してください）。",
                MessageType.None);

            if (!framingChanged && !clicked) return;

            if (stage.ApplyFraming())
            {
                EditorSceneManager.MarkSceneDirty(stage.gameObject.scene);
            }
            else if (clicked)
            {
                Debug.LogWarning("[ANi][Stage] 構図を適用できませんでした（モデル・カメラ・描画範囲のいずれかが見つかりません）。", stage);
            }
        }
    }
}
