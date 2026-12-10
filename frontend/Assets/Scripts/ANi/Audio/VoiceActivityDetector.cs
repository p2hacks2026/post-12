using System;

namespace ANi.Audio
{
    /// <summary>
    /// VAD（発声区間検出）の調整値。閾値は未実測の初期仮説なので必ず差し替え可能にしておく
    /// （Inspector、または FE-P1-1 のキャリブレーション結果から上書き）。
    /// 既定値は docs/SPEC.md 3.2 節 calibration_profile.json の例に合わせている。
    /// </summary>
    [Serializable]
    public sealed class VadSettings
    {
        /// <summary>この RMS 以上が続くと発声開始とみなす（vadStartThresholdRms）。</summary>
        public float startThresholdRms = 0.015f;

        /// <summary>発声中、この RMS を下回り続けると発声終了とみなす（vadEndThresholdRms）。</summary>
        public float endThresholdRms = 0.010f;

        /// <summary>発声開始と確定するまでに開始閾値以上が連続すべき秒数。クリック等の短いノイズを無視する。</summary>
        public float minVoicedSeconds = 0.10f;

        /// <summary>発声終了と確定するまでに終了閾値未満が連続すべき秒数。息継ぎ等の短い途切れで発声を切らない。</summary>
        public float hangoverSeconds = 0.25f;

        /// <summary>不正な組み合わせ（負値、終了閾値 > 開始閾値）を補正する。</summary>
        public void Sanitize()
        {
            startThresholdRms = MathF.Max(startThresholdRms, 0f);
            endThresholdRms = MathF.Min(MathF.Max(endThresholdRms, 0f), startThresholdRms);
            minVoicedSeconds = MathF.Max(minVoicedSeconds, 0f);
            hangoverSeconds = MathF.Max(hangoverSeconds, 0f);
        }
    }

    public enum VadTransition
    {
        None,
        SpeechStarted,
        SpeechEnded,
    }

    /// <summary>
    /// ヒステリシス（開始/終了の 2 閾値）＋時間方向のデバウンス付き VAD と、連続発声秒数の計測。
    /// UnityEngine に依存しない純粋ロジック（EditMode テスト対象）。
    /// </summary>
    public sealed class VoiceActivityDetector
    {
        private float _onsetSeconds;
        private float _silenceSeconds;

        /// <summary>発声中か（開始確定〜終了確定まで true）。</summary>
        public bool IsSpeaking { get; private set; }

        /// <summary>
        /// 現在の連続発声秒数。発声開始の確定待ち時間を含み、末尾の無音（ハングオーバー）は含まない。
        /// 非発声時は 0。
        /// </summary>
        public float VoicedSeconds { get; private set; }

        /// <summary>直前に終了した発声の長さ（秒）。まだ 1 度も発声が無ければ 0。</summary>
        public float LastUtteranceSeconds { get; private set; }

        public void Reset()
        {
            IsSpeaking = false;
            VoicedSeconds = 0f;
            LastUtteranceSeconds = 0f;
            _onsetSeconds = 0f;
            _silenceSeconds = 0f;
        }

        /// <summary>
        /// 1 フレームぶん状態を進める。
        /// </summary>
        /// <param name="rms">現フレームの RMS。</param>
        /// <param name="deltaTime">前フレームからの経過秒。</param>
        /// <param name="settings">閾値・デバウンス時間。</param>
        public VadTransition Update(float rms, float deltaTime, VadSettings settings)
        {
            if (deltaTime < 0f) deltaTime = 0f;

            float startThreshold = settings.startThresholdRms;
            // 終了閾値が開始閾値を上回る設定ミスでも発振しないようにする。
            float endThreshold = MathF.Min(settings.endThresholdRms, startThreshold);

            if (!IsSpeaking)
            {
                if (rms < startThreshold)
                {
                    _onsetSeconds = 0f;
                    return VadTransition.None;
                }

                _onsetSeconds += deltaTime;
                if (_onsetSeconds < settings.minVoicedSeconds)
                {
                    return VadTransition.None;
                }

                IsSpeaking = true;
                VoicedSeconds = _onsetSeconds;
                _onsetSeconds = 0f;
                _silenceSeconds = 0f;
                return VadTransition.SpeechStarted;
            }

            if (rms >= endThreshold)
            {
                // 途切れが許容時間内に回復したら、その途切れも同じ発声に含める。
                VoicedSeconds += deltaTime + _silenceSeconds;
                _silenceSeconds = 0f;
                return VadTransition.None;
            }

            _silenceSeconds += deltaTime;
            if (_silenceSeconds < settings.hangoverSeconds)
            {
                return VadTransition.None;
            }

            LastUtteranceSeconds = VoicedSeconds;
            IsSpeaking = false;
            VoicedSeconds = 0f;
            _silenceSeconds = 0f;
            return VadTransition.SpeechEnded;
        }
    }
}
