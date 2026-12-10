using ANi.Audio;
using UnityEditor;
using UnityEngine;

namespace ANi.EditorTools
{
    /// <summary>
    /// VoiceAnalyzer の Inspector に、再生中のマイク状態と解析値をリアルタイム表示する。
    /// 表示は Editor 側だけで行うので、実行時（プレイヤー側）の処理・GC には影響しない。
    /// </summary>
    [CustomEditor(typeof(VoiceAnalyzer))]
    public sealed class VoiceAnalyzerEditor : Editor
    {
        private const float MeterFloorDbfs = -80f;

        public override bool RequiresConstantRepaint()
        {
            return Application.isPlaying;
        }

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Live Monitor", EditorStyles.boldLabel);

            if (!Application.isPlaying)
            {
                EditorGUILayout.HelpBox("再生中、ここにマイク状態と解析値がリアルタイム表示されます。", MessageType.Info);
                return;
            }

            var analyzer = (VoiceAnalyzer)target;
            MicrophoneInput mic = analyzer.Source;
            if (mic == null)
            {
                EditorGUILayout.HelpBox("MicrophoneInput が見つかりません。", MessageType.Warning);
                return;
            }

            DrawMicrophone(mic);
            EditorGUILayout.Space();
            DrawFeatures(analyzer.Current, analyzer.Vad);
        }

        private static void DrawMicrophone(MicrophoneInput mic)
        {
            MessageType type = MessageType.Info;
            if (mic.Status == MicrophoneStatus.PermissionDenied
                || mic.Status == MicrophoneStatus.NoDevice
                || mic.Status == MicrophoneStatus.Error)
            {
                type = MessageType.Warning;
            }

            EditorGUILayout.HelpBox($"Mic: {mic.Status}\n{mic.StatusMessage}", type);

            string device = string.IsNullOrEmpty(mic.DeviceName) ? "(OS 既定デバイス)" : mic.DeviceName;
            EditorGUILayout.LabelField("Device", device);
            EditorGUILayout.LabelField("Sample Rate", $"{mic.SampleRate} Hz");
            EditorGUILayout.LabelField("Window", $"{mic.WindowSize} samples  (+{mic.NewSampleCount} new, frame #{mic.FrameCount})");

            // 原因切り分け用の診断情報（権限・検出デバイス・録音位置）
            string[] devices = Microphone.devices;
            string deviceList = (devices == null || devices.Length == 0)
                ? "(none)"
                : string.Join(", ", devices);
            string queryDevice = string.IsNullOrEmpty(mic.DeviceName) ? null : mic.DeviceName;
            bool isRecording = Microphone.IsRecording(queryDevice);
            int writePos = Microphone.GetPosition(queryDevice);
            bool hasAuth = Application.HasUserAuthorization(UserAuthorization.Microphone);

            EditorGUILayout.LabelField("Unity Mic Auth", hasAuth ? "Authorized" : "Not Authorized");
            EditorGUILayout.LabelField("Recording / Pos", $"{isRecording} / {writePos}");
            EditorGUILayout.LabelField("Detected Devices", deviceList);
        }

        private static void DrawFeatures(VoiceFeatures features, VadSettings vad)
        {
            Meter("RMS", DbfsToMeter(features.Dbfs), $"{features.Rms:F4}   {features.Dbfs:F1} dBFS");
            Meter("Smoothed RMS", DbfsToMeter(AudioFeatureMath.RmsToDbfs(features.SmoothedRms)), $"{features.SmoothedRms:F4}");
            Meter("Peak", Mathf.Clamp01(features.Peak), $"{features.Peak:F4}");
            Meter("Clipping Rate", Mathf.Clamp01(features.ClippingRate), $"{features.ClippingRate * 100f:F1} %");

            EditorGUILayout.LabelField("RMS Change Rate", $"{features.RmsChangeRate:+0.000;-0.000} /s");
            EditorGUILayout.LabelField("dBFS Change Rate", $"{features.DbfsChangeRate:+0.0;-0.0} dB/s");

            EditorGUILayout.Space();
            EditorGUILayout.LabelField(
                "VAD",
                features.IsSpeaking ? "SPEAKING" : "silent",
                features.IsSpeaking ? EditorStyles.boldLabel : EditorStyles.label);
            EditorGUILayout.LabelField("Voiced Seconds", $"{features.VoicedSeconds:F2} s");
            EditorGUILayout.LabelField("Last Utterance", $"{features.LastUtteranceSeconds:F2} s");
            EditorGUILayout.LabelField(
                "Thresholds (RMS)",
                $"start {vad.startThresholdRms:F4} / end {vad.endThresholdRms:F4}");
        }

        private static float DbfsToMeter(float dbfs)
        {
            return Mathf.InverseLerp(MeterFloorDbfs, 0f, dbfs);
        }

        private static void Meter(string label, float value01, string text)
        {
            Rect row = EditorGUILayout.GetControlRect(false, EditorGUIUtility.singleLineHeight);
            Rect content = EditorGUI.PrefixLabel(row, new GUIContent(label));

            if (content.width <= 1f) return;

            float clamped = Mathf.Clamp01(value01);
            // Unity 6 の EditorGUI.ProgressBar は幅が狭いとき内部 Substring で例外を出すため自前描画する。
            EditorGUI.DrawRect(content, new Color(0.16f, 0.16f, 0.16f, 1f));
            if (clamped > 0f)
            {
                Rect fill = new Rect(content.x, content.y, content.width * clamped, content.height);
                EditorGUI.DrawRect(fill, new Color(0.24f, 0.58f, 0.92f, 0.85f));
            }

            if (content.width >= 24f)
            {
                GUI.Label(content, text, EditorStyles.centeredGreyMiniLabel);
            }
        }
    }
}
