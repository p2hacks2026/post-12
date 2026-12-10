using ANi.Audio;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ANi.EditorTools
{
    /// <summary>
    /// メニュー「ANi > Setup Scene」: main.unity に ANi 用の GameObject とコンポーネントを追加し、
    /// マイク権限まわりの Player Settings を設定してシーンを保存する。何度実行しても結果は同じ。
    /// シーン YAML を手で編集しないための入口（docs/SPEC.md 1.2 節 4）。
    /// </summary>
    public static class ANiSceneSetup
    {
        public const string MainScenePath = "Assets/Scenes/main.unity";
        public const string RootObjectName = "ANi";

        private const string LogPrefix = "[ANi][Setup] ";
        private const string DialogTitle = "ANi Setup";

        [MenuItem("ANi/Setup Scene (Mic + Voice Analysis)", priority = 0)]
        public static void SetupScene()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorUtility.DisplayDialog(DialogTitle, "再生を停止してから実行してください。", "OK");
                return;
            }

            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != MainScenePath)
            {
                if (AssetDatabase.LoadAssetAtPath<SceneAsset>(MainScenePath) == null)
                {
                    EditorUtility.DisplayDialog(DialogTitle, $"{MainScenePath} が見つかりません。", "OK");
                    return;
                }

                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                scene = EditorSceneManager.OpenScene(MainScenePath, OpenSceneMode.Single);
            }

            GameObject root = FindOrCreateRoot(scene, out bool createdRoot);
            bool addedMic = EnsureComponent<MicrophoneInput>(root);
            bool addedAnalyzer = EnsureComponent<VoiceAnalyzer>(root);
            bool changedSettings = ANiPlayerSettings.EnsureMicrophoneSettings();

            if (createdRoot || addedMic || addedAnalyzer)
            {
                EditorSceneManager.MarkSceneDirty(scene);
            }

            if (scene.isDirty && !EditorSceneManager.SaveScene(scene))
            {
                Debug.LogError(LogPrefix + $"{scene.path} を保存できませんでした。");
                return;
            }

            if (changedSettings) AssetDatabase.SaveAssets();

            Selection.activeGameObject = root;
            EditorGUIUtility.PingObject(root);

            bool changedScene = createdRoot || addedMic || addedAnalyzer;
            Debug.Log(
                LogPrefix
                + (changedScene ? $"\"{root.name}\" を構成して {scene.path} を保存しました。" : "シーンは構成済みです（変更なし）。")
                + (changedSettings ? " iOS のマイク利用目的（NSMicrophoneUsageDescription）を設定しました。" : "")
                + " 再生して \"ANi\" を選択すると Inspector にリアルタイム値が出ます。",
                root);
        }

        private static GameObject FindOrCreateRoot(Scene scene, out bool created)
        {
            created = false;
            GameObject named = null;

            foreach (GameObject candidate in scene.GetRootGameObjects())
            {
                // 既に配置済みならそのオブジェクトを使う（別名・子階層に置き直されていても尊重する）。
                MicrophoneInput mic = candidate.GetComponentInChildren<MicrophoneInput>(true);
                if (mic != null) return mic.gameObject;

                VoiceAnalyzer analyzer = candidate.GetComponentInChildren<VoiceAnalyzer>(true);
                if (analyzer != null) return analyzer.gameObject;

                if (named == null && candidate.name == RootObjectName) named = candidate;
            }

            if (named != null) return named;

            var root = new GameObject(RootObjectName);
            SceneManager.MoveGameObjectToScene(root, scene);
            Undo.RegisterCreatedObjectUndo(root, "Create ANi root");
            created = true;
            return root;
        }

        private static bool EnsureComponent<T>(GameObject target) where T : Component
        {
            if (target.GetComponent<T>() != null) return false;
            Undo.AddComponent<T>(target);
            return true;
        }
    }

    /// <summary>
    /// マイク権限に関する Player Settings（docs/SPEC.md FE-P0-1）。
    /// - iOS: NSMicrophoneUsageDescription が空だと起動時にクラッシュするため、空なら既定文言を入れる。
    /// - Android: スクリプトが Microphone API を参照していると Unity が RECORD_AUDIO を
    ///   AndroidManifest に自動追加する。実行時の許可要求は MicrophoneInput が行う。
    /// </summary>
    public static class ANiPlayerSettings
    {
        public const string DefaultMicrophoneUsageDescription =
            "声の大きさや長さにアバターが反応するためにマイクを使用します。";

        /// <summary>必要な設定が欠けていれば補う。変更した場合 true。</summary>
        public static bool EnsureMicrophoneSettings()
        {
            if (!string.IsNullOrWhiteSpace(PlayerSettings.iOS.microphoneUsageDescription)) return false;

            PlayerSettings.iOS.microphoneUsageDescription = DefaultMicrophoneUsageDescription;
            return true;
        }
    }

    /// <summary>
    /// セットアップメニューを実行し忘れても、iOS ビルドに必ずマイク利用目的が入るようにする。
    /// </summary>
    internal sealed class ANiBuildPreprocessor : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            if (report.summary.platform != BuildTarget.iOS) return;

            if (ANiPlayerSettings.EnsureMicrophoneSettings())
            {
                Debug.Log("[ANi][Build] iOS のマイク利用目的（NSMicrophoneUsageDescription）が未設定だったため既定文言を設定しました。");
            }
        }
    }
}
