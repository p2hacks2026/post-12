using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace ANi.Audio
{
    /// <summary>アプリ内から選択する音声出力モード。</summary>
    public enum AudioOutputMode
    {
        /// <summary>自動（Type-C イヤホン等を接続していればイヤホン優先）。</summary>
        AutoPreferHeadphones = 0,

        /// <summary>本体スピーカーへ強制出力（iOS 実機で有効）。</summary>
        ForceSpeaker = 1,
    }

    /// <summary>
    /// iOS 実機では AVAudioSession を使って「自動（イヤホン優先）」⇔「本体スピーカー」を切り替える。
    /// Unity Editor / 他プラットフォームでは例外を出さず安全にフォールバックする。
    /// </summary>
    public static class AudioRouteController
    {
#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern bool ANiAudioRoute_SetForceSpeaker(bool forceSpeaker);

        [DllImport("__Internal")]
        private static extern string ANiAudioRoute_GetCurrentOutputName();
#endif

        public static bool IsOutputSelectionSupported
        {
            get
            {
#if UNITY_IOS && !UNITY_EDITOR
                return true;
#else
                return false;
#endif
            }
        }

        public static bool ApplyOutputMode(AudioOutputMode mode)
        {
#if UNITY_IOS && !UNITY_EDITOR
            try
            {
                return ANiAudioRoute_SetForceSpeaker(mode == AudioOutputMode.ForceSpeaker);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[ANi][AudioRoute] 出力先切替に失敗しました: {e.Message}");
                return false;
            }
#else
            return false;
#endif
        }

        public static string GetCurrentOutputLabel(AudioOutputMode mode)
        {
            string modeLabel = mode == AudioOutputMode.ForceSpeaker
                ? "本体スピーカー"
                : "自動（イヤホン優先）";

#if UNITY_IOS && !UNITY_EDITOR
            try
            {
                string port = ANiAudioRoute_GetCurrentOutputName();
                if (!string.IsNullOrEmpty(port))
                {
                    return $"{modeLabel} [{port}]";
                }
            }
            catch (Exception)
            {
                // 取得失敗時はモード名のみ返す
            }
            return modeLabel;
#else
            return $"{modeLabel}（iOS 実機で有効）";
#endif
        }
    }
}
