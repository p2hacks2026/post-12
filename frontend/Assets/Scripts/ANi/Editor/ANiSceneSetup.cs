using System.Collections.Generic;
using System.IO;
using ANi.Audio;
using ANi.Avatar;
using ANi.Effects;
using ANi.Session;
using ANi.UI;
using Live2D.Cubism.Core;
using Live2D.Cubism.Framework;
using Live2D.Cubism.Framework.HarmonicMotion;
using Live2D.Cubism.Framework.MouthMovement;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ANi.EditorTools
{
    /// <summary>
    /// メニュー「ANi > Setup Scene」: main.unity を ANi モードで起動できるように 1 クリックで構成して保存する
    /// （docs/SPEC.md FE-P0-4、1.2 節 4）。シーン YAML を手で編集しないための入口。
    ///
    /// 行うこと:
    /// 1. "ANi" オブジェクトにマイク入力・音量解析・セッション進行・アバター演出のコンポーネントを追加
    /// 2. Live2D モデル・カメラ・AudioSource を探して参照を紐づけ
    /// 3. 既存チャット UI（InputField / 送信ボタン / 字幕パネル）を非表示にし、LLMController / SpeechController を無効化
    /// 4. ANi 用の画面 UI（字幕・右上ボタン・Good!・「もう一度」「終了」・終了メッセージ・風圧ライン）を Canvas に生成
    /// 5. アバターをバストアップ構図に合わせる（初回、またはモデルを差し替えたとき）
    /// 6. マイク権限まわりの Player Settings を設定
    ///
    /// 何度実行しても結果は同じ。すでにある UI や手で調整した値は上書きしない
    /// （UI を作り直したいときは "ANi UI" を削除してから再実行する）。
    /// </summary>
    public static class ANiSceneSetup
    {
        public const string MainScenePath = "Assets/Scenes/main.unity";
        public const string RootObjectName = "ANi";

        private const string LogPrefix = "[ANi][Setup] ";
        private const string DialogTitle = "ANi Setup";

        [MenuItem("ANi/Setup Scene", priority = 0)]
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

            GameObject root = ConfigureAndSave(scene);
            if (root == null) return;

            Selection.activeGameObject = root;
            EditorGUIUtility.PingObject(root);
        }

        [MenuItem("ANi/Reframe Avatar (Bust-Up)", priority = 1)]
        public static void ReframeAvatar()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorUtility.DisplayDialog(DialogTitle, "再生を停止してから実行してください。", "OK");
                return;
            }

            Scene scene = SceneManager.GetActiveScene();
            AvatarStage stage = FindFirst<AvatarStage>(scene);
            if (stage == null)
            {
                EditorUtility.DisplayDialog(DialogTitle, "AvatarStage がありません。先に「ANi > Setup Scene」を実行してください。", "OK");
                return;
            }

            if (stage.ApplyFraming())
            {
                EditorSceneManager.MarkSceneDirty(scene);
                Debug.Log(LogPrefix + "アバターをバストアップ構図に合わせました（シーンは未保存です）。", stage);
            }
            else
            {
                Debug.LogWarning(LogPrefix + "構図を適用できませんでした（モデル・カメラ・描画範囲のいずれかが見つかりません）。", stage);
            }
        }

        [MenuItem("ANi/Rebuild UI (Icons + Info Popup)", priority = 2)]
        public static void RebuildUi()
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

            SessionHud existing = FindFirst<SessionHud>(scene);
            if (existing != null)
            {
                Undo.DestroyObjectImmediate(existing.gameObject);
            }

            GameObject root = ConfigureAndSave(scene);
            if (root == null) return;

            Selection.activeGameObject = root;
            EditorGUIUtility.PingObject(root);
        }

        /// <summary>
        /// ダイアログを出さない版（batchmode の -executeMethod 用）。main.unity を開いて構成・保存する。
        /// </summary>
        public static void SetupSceneBatch()
        {
            Scene scene = EditorSceneManager.OpenScene(MainScenePath, OpenSceneMode.Single);
            if (ConfigureAndSave(scene) == null)
            {
                throw new System.InvalidOperationException("ANi scene setup failed. See the log above.");
            }
        }

        /// <summary>シーンを構成して保存する。成功したら "ANi" ルートを返す。</summary>
        private static GameObject ConfigureAndSave(Scene scene)
        {
            var notes = new List<string>();
            bool changed = false;

            // 1. ルートとコンポーネント
            GameObject root = FindOrCreateRoot(scene, out bool createdRoot);
            changed |= createdRoot;
            changed |= EnsureComponent<MicrophoneInput>(root);
            changed |= EnsureComponent<VoiceAnalyzer>(root);
            changed |= EnsureComponent<AvatarStage>(root, out bool addedStage);
            changed |= EnsureComponent<AvatarExpressionDriver>(root);
            changed |= EnsureComponent<AvatarMotionDriver>(root, out bool addedMotion);
            changed |= EnsureComponent<VoiceLinePlayer>(root);
            changed |= EnsureComponent<CameraShake>(root);
            changed |= EnsureComponent<ANiSessionController>(root);

            var analyzer = root.GetComponent<VoiceAnalyzer>();
            var stage = root.GetComponent<AvatarStage>();
            var expressions = root.GetComponent<AvatarExpressionDriver>();
            var motion = root.GetComponent<AvatarMotionDriver>();
            var voice = root.GetComponent<VoiceLinePlayer>();
            var cameraShake = root.GetComponent<CameraShake>();
            var controller = root.GetComponent<ANiSessionController>();

            // 2. モデル・カメラ・AudioSource
            CubismModel model = FindModel(scene);
            Camera camera = FindCamera(scene);
            bool modelChanged = false;

            if (model != null)
            {
                modelChanged = SetSceneReference(stage, "modelRoot", model.transform);
                changed |= modelChanged;
                changed |= SetSceneReference(expressions, "model", model.gameObject);
                changed |= SetSceneReference(motion, "model", model.gameObject);
            }
            else
            {
                notes.Add("Live2D モデル（CubismModel）が見つからないため、アバター演出は紐づけていません。");
            }

            if (camera != null)
            {
                changed |= SetReferenceIfMissing(stage, "viewCamera", camera);
                changed |= SetReferenceIfMissing(cameraShake, "targetCamera", camera);
            }
            else
            {
                notes.Add("カメラが見つからないため、構図合わせとカメラシェイクは紐づけていません。");
            }

            changed |= EnsureVoiceSource(root, voice, model);
            if (model != null)
            {
                changed |= EnsureLive2DDefaults(model, voice, notes);
            }

            // 3. 既存チャット UI の無効化
            changed |= ANiChatModeSwitch.DisableChat(scene, notes);

            // 4. 画面 UI
            Canvas canvas = ANiUiBuilder.FindOrCreateCanvas(scene, out bool createdCanvas);
            changed |= createdCanvas;
            changed |= ANiUiBuilder.EnsureEventSystem(scene);
            SessionHud hud = ANiUiBuilder.FindOrBuildHud(scene, canvas, out bool builtHud);
            changed |= builtHud;
            if (builtHud) notes.Add("ANi 用の画面 UI を生成しました。");

            changed |= SetReferenceIfMissing(controller, "analyzer", analyzer);
            changed |= SetReferenceIfMissing(controller, "stage", stage);
            changed |= SetReferenceIfMissing(controller, "expressions", expressions);
            changed |= SetReferenceIfMissing(controller, "motion", motion);
            changed |= SetReferenceIfMissing(expressions, "motion", motion);
            changed |= SetReferenceIfMissing(motion, "stage", stage);
            if (addedMotion) notes.Add("プロシージャルモーション（Avatar Motion Driver）を追加しました。");
            changed |= SetReferenceIfMissing(controller, "voice", voice);
            changed |= SetReferenceIfMissing(controller, "cameraShake", cameraShake);
            changed |= SetReferenceIfMissing(controller, "hud", hud);
            if (hud != null)
            {
                changed |= SetReferenceIfMissing(controller, "windLines", hud.GetComponentInChildren<WindLinesGraphic>(true));
            }

            // 5. バストアップ構図（初回とモデル差し替え時だけ。手で調整した構図は上書きしない）
            if (model != null && camera != null && (addedStage || modelChanged))
            {
                if (stage.ApplyFraming())
                {
                    changed = true;
                    notes.Add("アバターをバストアップ構図に合わせました。");
                }
                else
                {
                    notes.Add("バストアップ構図を適用できませんでした（モデルの描画範囲を取得できません）。");
                }
            }

            // 6. Player Settings
            bool changedSettings = ANiPlayerSettings.EnsureMicrophoneSettings();
            if (changedSettings) notes.Add("iOS のマイク利用目的（NSMicrophoneUsageDescription）を設定しました。");

            if (changed) EditorSceneManager.MarkSceneDirty(scene);

            if (scene.isDirty && !EditorSceneManager.SaveScene(scene))
            {
                Debug.LogError(LogPrefix + $"{scene.path} を保存できませんでした。");
                return null;
            }

            if (changedSettings) AssetDatabase.SaveAssets();

            string summary = changed
                ? $"\"{root.name}\" を構成して {scene.path} を保存しました。"
                : "シーンは構成済みです（変更なし）。";
            string details = notes.Count > 0 ? "\n- " + string.Join("\n- ", notes) : "";
            Debug.Log(
                LogPrefix + summary + details
                + "\n再生すると ANi のセッション演出が始まります。\"ANi\" を選択すると Inspector で進行状況の確認と調整ができます。",
                root);
            return root;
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

        /// <summary>シーン内の Live2D モデル。表示中のものを優先する（差し替え時に古いモデルが非表示で残っていてもよい）。</summary>
        private static CubismModel FindModel(Scene scene)
        {
            CubismModel fallback = null;
            foreach (CubismModel model in FindAll<CubismModel>(scene))
            {
                if (model.gameObject.activeInHierarchy) return model;
                if (fallback == null) fallback = model;
            }

            return fallback;
        }

        private static Camera FindCamera(Scene scene)
        {
            Camera fallback = null;
            foreach (Camera camera in FindAll<Camera>(scene))
            {
                if (!camera.gameObject.activeInHierarchy) continue;
                if (camera.CompareTag("MainCamera")) return camera;
                if (fallback == null) fallback = camera;
            }

            return fallback;
        }

        /// <summary>
        /// 音声用の AudioSource を決める。モデルに既にある AudioSource（リップシンクが参照している）を優先し、
        /// 無ければ "ANi" に追加してモデルのリップシンク入力へつなぐ。
        /// </summary>
        private static bool EnsureVoiceSource(GameObject root, VoiceLinePlayer voice, CubismModel model)
        {
            var serialized = new SerializedObject(voice);
            SerializedProperty property = serialized.FindProperty("voiceSource");
            if (property == null || property.objectReferenceValue != null) return false;

            AudioSource source = model != null ? model.GetComponent<AudioSource>() : null;
            if (source == null)
            {
                source = root.GetComponent<AudioSource>();
                if (source == null)
                {
                    source = Undo.AddComponent<AudioSource>(root);
                    source.playOnAwake = false;
                    source.spatialBlend = 0f;
                }

                CubismAudioMouthInput mouthInput = model != null ? model.GetComponent<CubismAudioMouthInput>() : null;
                if (mouthInput != null && mouthInput.AudioInput == null)
                {
                    Undo.RecordObject(mouthInput, "Wire ANi voice to lip sync");
                    mouthInput.AudioInput = source;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(mouthInput);
                }
            }

            property.objectReferenceValue = source;
            serialized.ApplyModifiedProperties();
            return true;
        }

        /// <summary>
        /// 新規インポートした Live2D モデルに、呼吸・自動まばたき・音声リップシンク・ParameterStore を自動構成する。
        /// </summary>
        private static bool EnsureLive2DDefaults(CubismModel model, VoiceLinePlayer voice, List<string> notes)
        {
            bool changed = false;
            GameObject modelObj = model.gameObject;

            // 1. ParameterStore（表情切り替え・フォールバック解除時に元の値へ戻す）
            if (modelObj.GetComponent<CubismParameterStore>() == null)
            {
                Undo.AddComponent<CubismParameterStore>(modelObj);
                changed = true;
            }

            // 2. 自動まばたき
            CubismEyeBlinkController eyeBlink = modelObj.GetComponent<CubismEyeBlinkController>();
            if (eyeBlink == null)
            {
                eyeBlink = Undo.AddComponent<CubismEyeBlinkController>(modelObj);
                eyeBlink.BlendMode = CubismParameterBlendMode.Override;
                changed = true;
            }

            if (modelObj.GetComponent<CubismAutoEyeBlinkInput>() == null)
            {
                Undo.AddComponent<CubismAutoEyeBlinkInput>(modelObj);
                changed = true;
            }

            // 3. 呼吸（HarmonicMotionController + ParamBreath）
            CubismHarmonicMotionController harmonic = modelObj.GetComponent<CubismHarmonicMotionController>();
            if (harmonic == null)
            {
                harmonic = Undo.AddComponent<CubismHarmonicMotionController>(modelObj);
                harmonic.BlendMode = CubismParameterBlendMode.Override;
                harmonic.ChannelTimescales = new[] { 1f };
                changed = true;
            }
            else if (harmonic.ChannelTimescales == null || harmonic.ChannelTimescales.Length == 0)
            {
                Undo.RecordObject(harmonic, "Configure HarmonicMotion timescales");
                harmonic.ChannelTimescales = new[] { 1f };
                changed = true;
            }

            CubismParameter breathParam = model.Parameters != null ? model.Parameters.FindById("ParamBreath") : null;
            if (breathParam != null && breathParam.GetComponent<CubismHarmonicMotionParameter>() == null)
            {
                CubismHarmonicMotionParameter breath = Undo.AddComponent<CubismHarmonicMotionParameter>(breathParam.gameObject);
                breath.Channel = 0;
                breath.Direction = CubismHarmonicMotionDirection.Centric;
                breath.NormalizedOrigin = 0.5f;
                breath.NormalizedRange = 0.5f;
                breath.Duration = 3.2f;
                changed = true;
            }

            // 4. 音声リップシンク（MouthController + AudioMouthInput）
            CubismMouthController mouth = modelObj.GetComponent<CubismMouthController>();
            if (mouth == null)
            {
                mouth = Undo.AddComponent<CubismMouthController>(modelObj);
                mouth.BlendMode = CubismParameterBlendMode.Override;
                changed = true;
            }
            else if (mouth.BlendMode == CubismParameterBlendMode.Multiply && MouthStaysClosedWithMultiply(model))
            {
                // 「乗算」は口パラメータの現在値に開き具合を掛けるので、既定値が 0 の口は永久に開かない。
                Undo.RecordObject(mouth, "Fix lip sync blend mode");
                mouth.BlendMode = CubismParameterBlendMode.Override;
                PrefabUtility.RecordPrefabInstancePropertyModifications(mouth);
                notes.Add("リップシンクの Blend Mode を Multiply から Override に変更しました（Multiply では口が開きません）。");
                changed = true;
            }

            CubismAudioMouthInput mouthInput = modelObj.GetComponent<CubismAudioMouthInput>();
            if (mouthInput == null)
            {
                mouthInput = Undo.AddComponent<CubismAudioMouthInput>(modelObj);
                mouthInput.Gain = 2.0f;
                mouthInput.Smoothing = 0.1f;
                changed = true;
            }

            if (voice != null)
            {
                var voiceSerialized = new SerializedObject(voice);
                SerializedProperty sourceProp = voiceSerialized.FindProperty("voiceSource");
                if (sourceProp != null && sourceProp.objectReferenceValue is AudioSource audioSource
                    && mouthInput.AudioInput != audioSource)
                {
                    Undo.RecordObject(mouthInput, "Wire ANi voice to lip sync");
                    mouthInput.AudioInput = audioSource;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(mouthInput);
                    changed = true;
                }
            }

            if (changed)
            {
                notes.Add($"Live2D モデル \"{modelObj.name}\" に呼吸・自動まばたき・リップシンクを構成しました。");
            }

            return changed;
        }

        /// <summary>リップシンク対象の口パラメータの既定値が、どれも 0 以下か（＝乗算では口が開かないか）。</summary>
        private static bool MouthStaysClosedWithMultiply(CubismModel model)
        {
            CubismMouthParameter[] targets = model.GetComponentsInChildren<CubismMouthParameter>(true);
            if (targets.Length == 0) return false;

            foreach (CubismMouthParameter target in targets)
            {
                CubismParameter parameter = target.GetComponent<CubismParameter>();
                if (parameter != null && parameter.DefaultValue > 0f) return false;
            }

            return true;
        }

        // ---- 共通ヘルパー（同じアセンブリの他の Editor クラスからも使う）----

        internal static IEnumerable<T> FindAll<T>(Scene scene) where T : Component
        {
            foreach (GameObject rootObject in scene.GetRootGameObjects())
            {
                foreach (T component in rootObject.GetComponentsInChildren<T>(true))
                {
                    yield return component;
                }
            }
        }

        internal static T FindFirst<T>(Scene scene) where T : Component
        {
            foreach (T component in FindAll<T>(scene)) return component;
            return null;
        }

        private static bool EnsureComponent<T>(GameObject target) where T : Component
        {
            return EnsureComponent<T>(target, out _);
        }

        private static bool EnsureComponent<T>(GameObject target, out bool added) where T : Component
        {
            added = target.GetComponent<T>() == null;
            if (added) Undo.AddComponent<T>(target);
            return added;
        }

        /// <summary>参照が空のときだけ設定する（手で差し替えた参照は残す）。</summary>
        internal static bool SetReferenceIfMissing(Object target, string propertyName, Object value)
        {
            if (target == null || value == null) return false;

            var serialized = new SerializedObject(target);
            SerializedProperty property = serialized.FindProperty(propertyName);
            if (property == null)
            {
                Debug.LogWarning(LogPrefix + $"{target.GetType().Name}.{propertyName} が見つかりません（フィールド名が変わった可能性があります）。", target);
                return false;
            }

            if (property.objectReferenceValue != null) return false;

            property.objectReferenceValue = value;
            serialized.ApplyModifiedProperties();
            return true;
        }

        /// <summary>
        /// シーン内オブジェクトへの参照を設定する。空のとき、または今の参照先が非表示（差し替え前の古いモデルなど）の
        /// ときに置き換える。表示中の別オブジェクトを手で指定してある場合は残す。
        /// </summary>
        private static bool SetSceneReference(Object target, string propertyName, Object value)
        {
            if (target == null || value == null) return false;

            var serialized = new SerializedObject(target);
            SerializedProperty property = serialized.FindProperty(propertyName);
            if (property == null)
            {
                Debug.LogWarning(LogPrefix + $"{target.GetType().Name}.{propertyName} が見つかりません（フィールド名が変わった可能性があります）。", target);
                return false;
            }

            Object current = property.objectReferenceValue;
            if (current == value) return false;

            if (current != null)
            {
                GameObject currentObject = current is Component component ? component.gameObject : current as GameObject;
                if (currentObject != null && currentObject.activeInHierarchy) return false;
            }

            property.objectReferenceValue = value;
            serialized.ApplyModifiedProperties();
            return true;
        }
    }

    /// <summary>
    /// FE-P0-4: 既存チャット（LLM / TTS / 入力欄）を ANi モードでは動かさないようにする。
    /// コンポーネントやオブジェクトは削除せず、無効化・非表示にするだけ（元に戻すときは Inspector で有効に戻す）。
    /// </summary>
    internal static class ANiChatModeSwitch
    {
        public static bool DisableChat(Scene scene, List<string> notes)
        {
            bool changed = false;
            int disabled = 0;

            foreach (LLMController llm in ANiSceneSetup.FindAll<LLMController>(scene))
            {
                if (Disable(llm)) disabled++;

                // 入力欄と送信ボタン（LLMController が参照しているもの）を非表示にする。
                var serialized = new SerializedObject(llm);
                changed |= Deactivate(serialized.FindProperty("inputField"));
                changed |= Deactivate(serialized.FindProperty("sendButton"));
            }

            foreach (SpeechController speech in ANiSceneSetup.FindAll<SpeechController>(scene))
            {
                if (Disable(speech)) disabled++;
            }

            foreach (AsrApiController asr in ANiSceneSetup.FindAll<AsrApiController>(scene))
            {
                if (Disable(asr)) disabled++;
            }

            // 既存の字幕パネルは LLM / ASR の応答表示用。ANi では専用の字幕を使うので非表示にする
            // （有効なままだと、ASR 未設定のエラーログが再生のたびに出る）。
            foreach (PresenterSubtitlePanel presenter in ANiSceneSetup.FindAll<PresenterSubtitlePanel>(scene))
            {
                changed |= Deactivate(presenter.gameObject);
            }

            if (disabled > 0 || changed)
            {
                notes.Add("既存チャット（LLMController / SpeechController / 入力欄 / 字幕パネル）を無効化・非表示にしました。");
            }

            return changed || disabled > 0;
        }

        private static bool Disable(Behaviour behaviour)
        {
            if (behaviour == null || !behaviour.enabled) return false;

            Undo.RecordObject(behaviour, "Disable chat for ANi mode");
            behaviour.enabled = false;
            PrefabUtility.RecordPrefabInstancePropertyModifications(behaviour);
            return true;
        }

        private static bool Deactivate(SerializedProperty reference)
        {
            if (reference == null) return false;

            var component = reference.objectReferenceValue as Component;
            return component != null && Deactivate(component.gameObject);
        }

        private static bool Deactivate(GameObject target)
        {
            if (target == null || !target.activeSelf) return false;

            Undo.RecordObject(target, "Hide chat UI for ANi mode");
            target.SetActive(false);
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

        public const string DefaultAppIconPath = "Assets/UI/AppIcon.png";

        /// <summary>必要な設定が欠けていれば補う。変更した場合 true。</summary>
        public static bool EnsureMicrophoneSettings()
        {
            bool changed = false;

            if (string.IsNullOrWhiteSpace(PlayerSettings.iOS.microphoneUsageDescription))
            {
                PlayerSettings.iOS.microphoneUsageDescription = DefaultMicrophoneUsageDescription;
                changed = true;
            }

            // iOS でマイク録音しながら AudioSource を再生するための Audio Session 設定を有効化する。
            changed |= EnsureSerializedBoolSetting("Prepare IOS For Recording", true);
            changed |= EnsureSerializedBoolSetting("Force IOS Speakers When Recording", true);
            changed |= EnsureAppIcon();

            return changed;
        }

        private static bool EnsureAppIcon()
        {
            Texture2D[] existing = PlayerSettings.GetIcons(NamedBuildTarget.Unknown, IconKind.Any);
            if (existing != null && existing.Length > 0 && existing[0] != null) return false;

            Texture2D icon = AssetDatabase.LoadAssetAtPath<Texture2D>(DefaultAppIconPath);
            if (icon == null) return false;

            PlayerSettings.SetIcons(NamedBuildTarget.Unknown, new[] { icon }, IconKind.Any);
            return true;
        }

        private static bool EnsureSerializedBoolSetting(string propertyName, bool expected)
        {
            Object[] assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset");
            if (assets == null || assets.Length == 0 || assets[0] == null) return false;

            var serialized = new SerializedObject(assets[0]);
            SerializedProperty prop = serialized.FindProperty(propertyName);
            if (prop == null || prop.propertyType != SerializedPropertyType.Boolean) return false;
            if (prop.boolValue == expected) return false;

            prop.boolValue = expected;
            serialized.ApplyModifiedPropertiesWithoutUndo();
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
                Debug.Log("[ANi][Build] iOS ビルド用の必須設定（マイク利用目的・録音設定・アイコン）を補完しました。");
            }
        }
    }

#if UNITY_IOS
    /// <summary>
    /// TestFlight アップロード時の輸出コンプライアンス確認を自動通過するため、
    /// iOS ビルド後の Info.plist に ITSAppUsesNonExemptEncryption = false を追記する。
    /// </summary>
    internal sealed class ANiIosBuildPostprocessor : IPostprocessBuildWithReport
    {
        public int callbackOrder => 100;

        public void OnPostprocessBuild(BuildReport report)
        {
            if (report.summary.platform != BuildTarget.iOS) return;

            string plistPath = Path.Combine(report.summary.outputPath, "Info.plist");
            if (!File.Exists(plistPath)) return;

            var plist = new UnityEditor.iOS.Xcode.PlistDocument();
            plist.ReadFromFile(plistPath);
            plist.root.SetBoolean("ITSAppUsesNonExemptEncryption", false);
            plist.WriteToFile(plistPath);
            Debug.Log("[ANi][Build] Info.plist に ITSAppUsesNonExemptEncryption = false を設定しました。");
        }
    }
#endif
}
