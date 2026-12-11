using System;

namespace ANi.Session
{
    /// <summary>
    /// 1 フレームぶんの入力。マイク解析結果と、アバター音声の再生状況。
    /// </summary>
    public struct SessionInput
    {
        /// <summary>前フレームからの経過秒。</summary>
        public float DeltaTime;

        /// <summary>VAD が発声中と判定しているか。</summary>
        public bool IsSpeaking;

        /// <summary>現フレームの RMS。</summary>
        public float Rms;

        /// <summary>VAD の開始閾値（RMS）。割り込み判定の基準に使う。</summary>
        public float VadStartThresholdRms;

        /// <summary>アバター音声がスピーカーから出ているか（割り込み閾値の補正に使う）。</summary>
        public bool AudioPlaying;

        /// <summary>台詞（音声または字幕）の提示がまだ続いているか（CRY の長さに使う）。</summary>
        public bool LineBusy;
    }

    /// <summary>
    /// FE-P0-3: セッションの 6 状態遷移と内部達成度（progress）の計算。
    /// UnityEngine に依存しない純粋ロジック（EditMode テスト対象）。演出はこのクラスの状態を読む側が行う。
    ///
    /// INTRO → TAUNT ⇄ IMPACT → CRY → RESULT → ENDED、RESULT からは「もう一度」で TAUNT に戻れる。
    /// マイク入力を見るのは TAUNT と IMPACT だけで、CRY 以降は入力が何であっても IMPACT へは進まない。
    /// </summary>
    public sealed class SessionStateMachine
    {
        private readonly SessionSettings _settings;
        private float _bargeInSeconds;
        private float _playbackTailSeconds;
        private float _silenceSeconds;
        private float _clearedSpeakingSeconds;

        public SessionStateMachine(SessionSettings settings)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _settings.Sanitize();
        }

        /// <summary>調整値（実行中に書き換えてよい）。</summary>
        public SessionSettings Settings => _settings;

        /// <summary>現在の状態。</summary>
        public SessionState State { get; private set; } = SessionState.Intro;

        /// <summary>現在の状態に入ってからの秒数。</summary>
        public float StateSeconds { get; private set; }

        /// <summary>内部達成度 0〜1（画面には出さない）。</summary>
        public float Progress { get; private set; }

        /// <summary>内部達成度が達成閾値に届いたか。届いたあとは「もう一度」まで下がらない。</summary>
        public bool IsCleared { get; private set; }

        /// <summary>IMPACT 中のリアクション段階。IMPACT 以外は None。</summary>
        public ImpactStage Stage { get; private set; } = ImpactStage.None;

        /// <summary>IMPACT 中、いま出ている声の強度 0〜1。発声していない間と IMPACT 以外は 0。</summary>
        public float VoiceIntensity { get; private set; }

        /// <summary>IMPACT 中、いま発声しているか。</summary>
        public bool IsVoiceActive { get; private set; }

        /// <summary>未達で TAUNT に戻った回数（「もう一度」でリセット）。</summary>
        public int FailedAttempts { get; private set; }

        /// <summary>状態が変わったときに呼ばれる。引数は（前の状態, 新しい状態）。</summary>
        public event Action<SessionState, SessionState> StateChanged;

        /// <summary>すべてをリセットして INTRO から始める（起動時、および ENDED からの再開）。</summary>
        public void Restart()
        {
            ResetProgress();
            Enter(SessionState.Intro);
        }

        /// <summary>「もう一度」: RESULT のときだけ、達成度をリセットして TAUNT に戻る。</summary>
        public bool Retry()
        {
            if (State != SessionState.Result) return false;

            ResetProgress();
            Enter(SessionState.Taunt);
            return true;
        }

        /// <summary>「終了」: RESULT のときだけ ENDED へ進む。</summary>
        public bool End()
        {
            if (State != SessionState.Result) return false;

            Enter(SessionState.Ended);
            return true;
        }

        /// <summary>1 フレームぶん状態を進める。1 回の呼び出しで起きる遷移は最大 1 つ。</summary>
        public void Tick(in SessionInput input)
        {
            _settings.Sanitize();

            float deltaTime = input.DeltaTime > 0f ? input.DeltaTime : 0f;
            StateSeconds += deltaTime;

            if (input.AudioPlaying) _playbackTailSeconds = _settings.bargeInPlaybackTailSeconds;
            else _playbackTailSeconds = MathF.Max(_playbackTailSeconds - deltaTime, 0f);

            switch (State)
            {
                case SessionState.Intro:
                    if (StateSeconds >= _settings.introDelaySeconds + _settings.entranceSeconds)
                    {
                        Enter(SessionState.Taunt);
                    }
                    break;

                case SessionState.Taunt:
                    TickTaunt(input, deltaTime);
                    break;

                case SessionState.Impact:
                    TickImpact(input, deltaTime);
                    break;

                case SessionState.Cry:
                    bool lineDone = StateSeconds >= _settings.cryMinSeconds && !input.LineBusy;
                    bool timedOut = _settings.cryMaxSeconds > 0f && StateSeconds >= _settings.cryMaxSeconds;
                    if (lineDone || timedOut) Enter(SessionState.Result);
                    break;

                case SessionState.Result:
                case SessionState.Ended:
                    // ボタン入力（Retry / End / Restart）だけを待つ。マイク入力は見ない。
                    break;
            }
        }

        /// <summary>RMS を発声強度 0〜1 に変換する（対数スケール。聴感上の大きさに近づけるため）。</summary>
        public float ComputeIntensity(float rms)
        {
            float floor = _settings.intensityFloorRms;
            float ceiling = _settings.intensityCeilingRms;
            if (rms <= floor) return 0f;
            if (rms >= ceiling) return 1f;
            return MathF.Log(rms / floor) / MathF.Log(ceiling / floor);
        }

        /// <summary>
        /// その RMS で発声し続けたときの、内部達成度の 1 秒あたりの増加量（発声強度 × 継続時間の「強度」側）。
        /// 強度 0 で 1/secondsToFullAtFloor、強度 1 で 1/secondsToFullAtCeiling。
        /// 強度の下限 RMS を下回る区間（息継ぎ・語尾）は RMS に比例して弱める。
        /// </summary>
        public float ComputeProgressRate(float rms)
        {
            if (rms <= 0f) return 0f;

            float intensity = ComputeIntensity(rms);
            float secondsToFull = _settings.secondsToFullAtFloor
                + (_settings.secondsToFullAtCeiling - _settings.secondsToFullAtFloor) * intensity;
            float rate = 1f / secondsToFull;

            float floor = _settings.intensityFloorRms;
            return rms < floor ? rate * (rms / floor) : rate;
        }

        private void TickTaunt(in SessionInput input, float deltaTime)
        {
            // スピーカーから出たアバター音声をマイクが拾っても割り込みにならないよう、再生中は閾値を上げる。
            bool playing = input.AudioPlaying || _playbackTailSeconds > 0f;
            float threshold = input.VadStartThresholdRms
                * (playing ? _settings.bargeInPlaybackThresholdMultiplier : 1f);
            bool candidate = input.IsSpeaking && input.Rms >= threshold;

            if (candidate)
            {
                _bargeInSeconds += deltaTime;
                float confirmSeconds = playing ? _settings.bargeInPlaybackConfirmSeconds : 0f;
                if (_bargeInSeconds >= confirmSeconds)
                {
                    Enter(SessionState.Impact);
                    return;
                }
            }
            else
            {
                _bargeInSeconds = 0f;
            }

            if (!IsCleared && Progress > 0f)
            {
                Progress = MathF.Max(Progress - _settings.tauntProgressDecayPerSecond * deltaTime, 0f);
            }
        }

        private void TickImpact(in SessionInput input, float deltaTime)
        {
            IsVoiceActive = input.IsSpeaking;

            if (input.IsSpeaking)
            {
                _silenceSeconds = 0f;
                VoiceIntensity = ComputeIntensity(input.Rms);
                Progress = MathF.Min(Progress + ComputeProgressRate(input.Rms) * deltaTime, 1f);
                if (Progress >= _settings.clearThreshold) IsCleared = true;

                if (IsCleared)
                {
                    _clearedSpeakingSeconds += deltaTime;
                    if (_settings.maxSecondsAfterClear > 0f
                        && _clearedSpeakingSeconds >= _settings.maxSecondsAfterClear)
                    {
                        Enter(SessionState.Cry);
                        return;
                    }
                }
            }
            else
            {
                VoiceIntensity = 0f;
                _silenceSeconds += deltaTime;
                if (_silenceSeconds >= _settings.speechEndGraceSeconds)
                {
                    if (IsCleared)
                    {
                        Enter(SessionState.Cry);
                    }
                    else
                    {
                        FailedAttempts++;
                        Enter(SessionState.Taunt);
                    }
                    return;
                }
            }

            // 段階は進む一方（Wind に入ったら、その IMPACT 中は Surprised に戻さない）。
            if (Stage != ImpactStage.Wind && Progress >= _settings.windStageProgress)
            {
                Stage = ImpactStage.Wind;
            }
        }

        private void ResetProgress()
        {
            Progress = 0f;
            IsCleared = false;
            FailedAttempts = 0;
        }

        private void Enter(SessionState next)
        {
            SessionState previous = State;
            State = next;
            StateSeconds = 0f;
            _bargeInSeconds = 0f;
            _silenceSeconds = 0f;
            _clearedSpeakingSeconds = 0f;
            VoiceIntensity = 0f;
            IsVoiceActive = false;

            if (next == SessionState.Impact)
            {
                Stage = Progress >= _settings.windStageProgress ? ImpactStage.Wind : ImpactStage.Surprised;
            }
            else
            {
                Stage = ImpactStage.None;
            }

            StateChanged?.Invoke(previous, next);
        }
    }
}
