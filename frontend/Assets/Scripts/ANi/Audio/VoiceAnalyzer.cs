using System;
using UnityEngine;

namespace ANi.Audio
{
    /// <summary>
    /// 1 フレームぶんの解析結果スナップショット。
    /// </summary>
    public struct VoiceFeatures
    {
        /// <summary>マイクが取得中で、以下の値が実入力に基づいているか。false の間は無音扱いの値が入る。</summary>
        public bool HasSignal;

        /// <summary>解析窓の RMS（SPEC 3.1）。</summary>
        public float Rms;

        /// <summary>解析窓の最大振幅（SPEC 3.1）。</summary>
        public float Peak;

        /// <summary>解析窓の dBFS（SPEC 3.1）。無音時は -140。</summary>
        public float Dbfs;

        /// <summary>解析窓のクリッピング率 0〜1（SPEC 3.1）。</summary>
        public float ClippingRate;

        /// <summary>アタック/リリース付きで平滑化した RMS（表示・アバター駆動用）。</summary>
        public float SmoothedRms;

        /// <summary>音量変化率（線形）: RMS の時間微分 [1/秒]。正で増大。</summary>
        public float RmsChangeRate;

        /// <summary>音量変化率（対数）: dBFS の時間微分 [dB/秒]。正で増大。マイクゲインに依存しにくい。</summary>
        public float DbfsChangeRate;

        /// <summary>発声中か（ヒステリシス＋デバウンス付き VAD）。</summary>
        public bool IsSpeaking;

        /// <summary>現在の連続発声秒数。非発声時は 0。</summary>
        public float VoicedSeconds;

        /// <summary>直前に終了した発声の長さ（秒）。</summary>
        public float LastUtteranceSeconds;
    }

    /// <summary>
    /// FE-P0-2: <see cref="MicrophoneInput"/> の最新窓から RMS / Peak / dBFS / ClippingRate / 音量変化率、
    /// およびヒステリシス付き VAD と連続発声秒数を毎フレーム算出する。
    ///
    /// 通常の Update より先に実行されるので、利用側は Update 内で <see cref="Current"/> を読むだけでよい。
    /// 閾値・時定数はすべて未実測の初期値。Inspector か <see cref="SetVadThresholds"/> で差し替える。
    /// </summary>
    [DefaultExecutionOrder(-900)]
    [RequireComponent(typeof(MicrophoneInput))]
    [DisallowMultipleComponent]
    [AddComponentMenu("ANi/Voice Analyzer")]
    public sealed class VoiceAnalyzer : MonoBehaviour
    {
        [Header("VAD（発声区間検出）")]
        [SerializeField] private VadSettings vad = new VadSettings();

        [Header("平滑化")]
        [Tooltip("SmoothedRms が上昇に追従する時定数 (秒)。")]
        [SerializeField] private float attackSeconds = 0.02f;

        [Tooltip("SmoothedRms が下降に追従する時定数 (秒)。")]
        [SerializeField] private float releaseSeconds = 0.15f;

        [Header("音量変化率")]
        [Tooltip("変化率にかけるローパスの時定数 (秒)。0 で平滑化なし。")]
        [SerializeField] private float changeRateSmoothingSeconds = 0.08f;

        [Tooltip("dB 変化率の計算で dBFS をこの値で下限クリップする。ノイズフロア付近の無意味な揺れを抑える。")]
        [SerializeField] private float changeRateFloorDbfs = -80f;

        private readonly VoiceActivityDetector _detector = new VoiceActivityDetector();
        private MicrophoneInput _microphone;
        private VoiceFeatures _current;
        private bool _hasPrevious;
        private float _previousRms;
        private float _previousDbfs;
        private float _secondsSinceFrame;

        /// <summary>最新フレームの解析結果。</summary>
        public VoiceFeatures Current => _current;

        public bool HasSignal => _current.HasSignal;
        public float Rms => _current.Rms;
        public float Peak => _current.Peak;
        public float Dbfs => _current.Dbfs;
        public float ClippingRate => _current.ClippingRate;
        public float SmoothedRms => _current.SmoothedRms;
        public float RmsChangeRate => _current.RmsChangeRate;
        public float DbfsChangeRate => _current.DbfsChangeRate;
        public bool IsSpeaking => _current.IsSpeaking;
        public float VoicedSeconds => _current.VoicedSeconds;
        public float LastUtteranceSeconds => _current.LastUtteranceSeconds;

        /// <summary>入力元のマイク。</summary>
        public MicrophoneInput Source => _microphone;

        /// <summary>VAD 設定（実行中に書き換えてよい）。</summary>
        public VadSettings Vad => vad;

        /// <summary>発声開始が確定したフレームで呼ばれる。</summary>
        public event Action SpeechStarted;

        /// <summary>発声終了が確定したフレームで呼ばれる。引数はその発声の長さ（秒）。</summary>
        public event Action<float> SpeechEnded;

        /// <summary>VAD の開始/終了閾値を差し替える（キャリブレーション結果の反映用）。</summary>
        public void SetVadThresholds(float startThresholdRms, float endThresholdRms)
        {
            vad.startThresholdRms = startThresholdRms;
            vad.endThresholdRms = endThresholdRms;
            vad.Sanitize();
        }

        private void Awake()
        {
            _microphone = GetComponent<MicrophoneInput>();
            vad.Sanitize();
            _current.Dbfs = AudioFeatureMath.RmsToDbfs(0f);
        }

        private void OnDisable()
        {
            // 無効化中に発声状態が残らないようにする。
            _detector.Reset();
            _hasPrevious = false;
            _secondsSinceFrame = 0f;
            _current = default;
            _current.Dbfs = AudioFeatureMath.RmsToDbfs(0f);
        }

        private void OnValidate()
        {
            if (vad != null) vad.Sanitize();
            attackSeconds = Mathf.Max(attackSeconds, 0f);
            releaseSeconds = Mathf.Max(releaseSeconds, 0f);
            changeRateSmoothingSeconds = Mathf.Max(changeRateSmoothingSeconds, 0f);
        }

        private void Update()
        {
            float deltaTime = Time.unscaledDeltaTime;
            bool running = _microphone != null && _microphone.Status == MicrophoneStatus.Running;

            if (!running)
            {
                ApplySilence(deltaTime);
            }
            else
            {
                _secondsSinceFrame += deltaTime;
                if (_microphone.HasFreshFrame)
                {
                    ApplyLevels(AudioFeatureMath.ComputeLevels(_microphone.Samples), _secondsSinceFrame);
                    _secondsSinceFrame = 0f;
                }
                // 新着サンプルが無いフレームは直前の値を保持し、時間だけ進める。
            }

            float target = _current.Rms;
            float timeConstant = target > _current.SmoothedRms ? attackSeconds : releaseSeconds;
            _current.SmoothedRms += (target - _current.SmoothedRms) * SmoothingFactor(deltaTime, timeConstant);

            VadTransition transition = _detector.Update(_current.Rms, deltaTime, vad);
            _current.IsSpeaking = _detector.IsSpeaking;
            _current.VoicedSeconds = _detector.VoicedSeconds;
            _current.LastUtteranceSeconds = _detector.LastUtteranceSeconds;

            if (transition == VadTransition.SpeechStarted) SpeechStarted?.Invoke();
            else if (transition == VadTransition.SpeechEnded) SpeechEnded?.Invoke(_current.LastUtteranceSeconds);
        }

        private void ApplyLevels(LevelFeatures levels, float elapsedSeconds)
        {
            _current.HasSignal = true;
            _current.Rms = levels.Rms;
            _current.Peak = levels.Peak;
            _current.Dbfs = levels.Dbfs;
            _current.ClippingRate = levels.ClippingRate;

            float flooredDbfs = Mathf.Max(levels.Dbfs, changeRateFloorDbfs);
            if (_hasPrevious && elapsedSeconds > 0f)
            {
                float factor = SmoothingFactor(elapsedSeconds, changeRateSmoothingSeconds);
                float rmsRate = (levels.Rms - _previousRms) / elapsedSeconds;
                float dbfsRate = (flooredDbfs - _previousDbfs) / elapsedSeconds;
                _current.RmsChangeRate += (rmsRate - _current.RmsChangeRate) * factor;
                _current.DbfsChangeRate += (dbfsRate - _current.DbfsChangeRate) * factor;
            }

            _previousRms = levels.Rms;
            _previousDbfs = flooredDbfs;
            _hasPrevious = true;
        }

        /// <summary>マイクが動いていない間は無音として扱い、進行中の発声を自然に終了させる。</summary>
        private void ApplySilence(float deltaTime)
        {
            _current.HasSignal = false;
            _current.Rms = 0f;
            _current.Peak = 0f;
            _current.Dbfs = AudioFeatureMath.RmsToDbfs(0f);
            _current.ClippingRate = 0f;

            float factor = SmoothingFactor(deltaTime, changeRateSmoothingSeconds);
            _current.RmsChangeRate -= _current.RmsChangeRate * factor;
            _current.DbfsChangeRate -= _current.DbfsChangeRate * factor;

            _hasPrevious = false;
            _secondsSinceFrame = 0f;
        }

        /// <summary>時定数 <paramref name="timeConstant"/> の 1 次ローパスを、経過時間に依らず同じ応答にする係数。</summary>
        private static float SmoothingFactor(float deltaTime, float timeConstant)
        {
            if (timeConstant <= 0f) return 1f;
            if (deltaTime <= 0f) return 0f;
            return 1f - Mathf.Exp(-deltaTime / timeConstant);
        }
    }
}
