using System;
using ANi.Audio;
using ANi.Avatar;
using ANi.Effects;
using ANi.UI;
using UnityEngine;

namespace ANi.Session
{
    /// <summary>
    /// FE-P0-3 / FE-P0-4: ANi モードのセッション進行役。
    ///
    /// <see cref="VoiceAnalyzer"/> の解析結果を <see cref="SessionStateMachine"/> へ毎フレーム渡し、状態と内部達成度に
    /// 応じてアバター（登場・表情・傾き/揺れ）、エフェクト（風圧ライン・カメラシェイク）、音声/字幕、画面 UI を動かす。
    /// LLM・音声認識・外部サーバーは使わない。
    ///
    /// 参照はメニュー「ANi > Setup Scene」が紐づける。空のまま再生しても同じ GameObject／シーン内から探し、
    /// 見つからない要素はその演出だけ省いて進行する（クリップ未設定・表情アセット未設定でも完走する）。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("ANi/Session Controller")]
    public sealed class ANiSessionController : MonoBehaviour
    {
        private const string LogPrefix = "[ANi][Session] ";
        private const string PrefVadStart = "ANi.Settings.VadStartRms";
        private const string PrefScreamSeconds = "ANi.Settings.ScreamSeconds";
        private const string PrefLoudRms = "ANi.Settings.LoudRms";
        private const string PrefGuardMultiplier = "ANi.Settings.GuardMultiplier";
        private const string PrefMicDevice = "ANi.Settings.MicDevice";
        private const string PrefOutputMode = "ANi.Settings.OutputMode";

        /// <summary>1 フレームで進める時間の上限。アプリ復帰直後などに状態が一気に飛ぶのを防ぐ。</summary>
        private const float MaxDeltaTime = 0.1f;

        [SerializeField] private SessionSettings settings = new SessionSettings();

        [Header("参照（空なら自動で探します）")]
        [SerializeField] private VoiceAnalyzer analyzer;
        [SerializeField] private AvatarStage stage;
        [SerializeField] private AvatarExpressionDriver expressions;
        [SerializeField] private AvatarMotionDriver motion;
        [SerializeField] private VoiceLinePlayer voice;
        [SerializeField] private SessionHud hud;
        [SerializeField] private WindLinesGraphic windLines;
        [SerializeField] private CameraShake cameraShake;

        [Header("TAUNT")]
        [Tooltip("煽りの台詞が終わってから、次の煽りを言うまでの秒数。0 以下で繰り返しません。")]
        [SerializeField] private float tauntRepeatIntervalSeconds = 6f;

        [Header("IMPACT の演出の強さ（0〜1）")]
        [Tooltip("「驚き」段階の揺れの強さ（軽い揺れ）。")]
        [SerializeField, Range(0f, 1f)] private float surprisedShake = 0.3f;

        [Tooltip("「強風」段階で、声が小さくても出す傾き・揺れ・風圧エフェクトの最低の強さ。声が大きいほど 1 に近づきます。")]
        [SerializeField, Range(0f, 1f)] private float windMinimumLevel = 0.35f;

        [Tooltip("演出の強さが声の強さに追従する時定数（秒）。")]
        [SerializeField] private float effectSmoothingSeconds = 0.12f;

        [Header("RESULT")]
        [Tooltip("ON にすると RESULT 時に笑顔＋労い台詞を再生します。OFF なら泣き演出のまま Good! とボタンを表示します。")]
        [SerializeField] private bool playResultPraise = false;

        [Header("ENDED")]
        [SerializeField, TextArea(1, 3)] private string endedMessage = "おつかれさま！\nまたいつでも叫びにきてね。";

        [Tooltip("終了画面をタップすると最初（INTRO）からやり直せるようにする。OFF なら終了画面のまま待機します。")]
        [SerializeField] private bool allowRestartFromEnded = true;

        [Header("情報ポップアップ（クレジット・プライバシー）")]
        [SerializeField] private string infoPopupTitle = "ANi について";

        [SerializeField, TextArea(4, 10)] private string infoPopupBody =
            "物理的な消音デバイスと妹アバターを組み合わせた、新しい発声体験アプリです。\n"
            + "声の大きさや長さに合わせて妹がリアルタイムに反応します。\n\n"
            + "【クレジット】\n"
            + "・音声：COEIROINK:リリンちゃん\n"
            + "・アバター：オリジナルモデル（Live2D Cubism SDK）\n\n"
            + "【プライバシーについて】\n"
            + "マイクから取得した音声は、演出のため端末内でのみリアルタイム処理されます。"
            + "外部サーバーへの送信・保存は一切行いません。";

        [Header("その他")]
        [Tooltip("有効化と同時にセッションを始める。")]
        [SerializeField] private bool autoStart = true;

        [Tooltip("右上ボタンを押したときに仮のお知らせ（マイク状態など）を出す。P1 / P2 で中身を差し込んだら OFF に。")]
        [SerializeField] private bool showPlaceholderToasts = true;

        [Tooltip("状態遷移を Console に出す。")]
        [SerializeField] private bool logStateChanges = true;

        private SessionStateMachine _machine;
        private bool _started;
        private bool _entranceStarted;
        private bool _introLineStarted;
        private float _tauntIdleSeconds;
        private float _effectLevel;
        private ImpactStage _shownStage = ImpactStage.None;
        private bool _hasVoiceOverride;
        private float _voiceOverrideRms;
        private float _defaultVadStartRms;
        private float _defaultScreamSeconds;
        private float _defaultLoudRms;
        private float _defaultGuardMultiplier;
        private AudioOutputMode _outputMode = AudioOutputMode.AutoPreferHeadphones;

        /// <summary>現在の状態。</summary>
        public SessionState State => _machine != null ? _machine.State : SessionState.Intro;

        /// <summary>内部達成度 0〜1（画面には出さない。デバッグ・調整用）。</summary>
        public float Progress => _machine != null ? _machine.Progress : 0f;

        /// <summary>内部達成度が達成閾値に届いたか。</summary>
        public bool IsCleared => _machine != null && _machine.IsCleared;

        /// <summary>IMPACT 中のリアクション段階。</summary>
        public ImpactStage Stage => _machine != null ? _machine.Stage : ImpactStage.None;

        /// <summary>IMPACT 中、いま出ている声の強度 0〜1。</summary>
        public float VoiceIntensity => _machine != null ? _machine.VoiceIntensity : 0f;

        /// <summary>現在の状態に入ってからの秒数。</summary>
        public float StateSeconds => _machine != null ? _machine.StateSeconds : 0f;

        /// <summary>調整値（実行中に書き換えてよい）。</summary>
        public SessionSettings Settings => settings;

        /// <summary>マイクの代わりに模擬音量を入力しているか。</summary>
        public bool HasVoiceOverride => _hasVoiceOverride;

        /// <summary>状態が変わったときに呼ばれる。引数は（前の状態, 新しい状態）。</summary>
        public event Action<SessionState, SessionState> StateChanged;

        /// <summary>セッションを最初（INTRO）から始める。ENDED からの再開にも使う。</summary>
        public void RestartSession()
        {
            EnsureMachine();
            _started = true;

            SetCapture(true);
            SetListening(true);
            if (voice != null)
            {
                voice.Stop();
                voice.ResetOrder();
            }

            if (hud != null)
            {
                hud.ResetAll();
                hud.SetMuted(voice != null && voice.IsMuted);
            }
            if (stage != null) stage.HideImmediate();
            if (motion != null) motion.Restart();
            ResetEffects();

            _machine.Restart();
        }

        /// <summary>「もう一度」: RESULT から、達成度をリセットして TAUNT に戻る。</summary>
        public void Retry()
        {
            if (_machine != null) _machine.Retry();
        }

        /// <summary>「終了」: RESULT から ENDED へ進む。</summary>
        public void EndSession()
        {
            if (_machine != null) _machine.End();
        }

        /// <summary>
        /// マイクの代わりに、指定した RMS の声が出ているものとして扱う（Editor での動作確認、
        /// および FE-P2-3 体験モードのボタン操作用）。<see cref="ClearVoiceOverride"/> で解除。
        /// </summary>
        public void SetVoiceOverride(float rms)
        {
            _hasVoiceOverride = true;
            _voiceOverrideRms = Mathf.Max(rms, 0f);
        }

        /// <summary>模擬音量を解除してマイク入力に戻す。</summary>
        public void ClearVoiceOverride()
        {
            _hasVoiceOverride = false;
            _voiceOverrideRms = 0f;
        }

        private void Awake()
        {
            ResolveReferences();
            CaptureDefaultTuning();
            LoadSavedTuning();
            EnsureMachine();
        }

        private void OnEnable()
        {
            if (hud != null)
            {
                hud.RetryClicked += Retry;
                hud.EndClicked += EndSession;
                hud.RestartClicked += OnRestartClicked;
                hud.CornerButtonClicked += OnCornerButtonClicked;
                hud.SettingsChanged += OnSettingsChanged;
                hud.SettingsResetClicked += OnSettingsResetClicked;
                hud.MicDeviceStepClicked += OnMicDeviceStepClicked;
                hud.OutputModeStepClicked += OnOutputModeStepClicked;
            }

            if (voice != null) voice.SubtitleChanged += OnSubtitleChanged;
        }

        private void OnDisable()
        {
            if (hud != null)
            {
                hud.RetryClicked -= Retry;
                hud.EndClicked -= EndSession;
                hud.RestartClicked -= OnRestartClicked;
                hud.CornerButtonClicked -= OnCornerButtonClicked;
                hud.SettingsChanged -= OnSettingsChanged;
                hud.SettingsResetClicked -= OnSettingsResetClicked;
                hud.MicDeviceStepClicked -= OnMicDeviceStepClicked;
                hud.OutputModeStepClicked -= OnOutputModeStepClicked;
            }

            if (voice != null) voice.SubtitleChanged -= OnSubtitleChanged;

            ResetEffects();
        }

        private void Start()
        {
            if (autoStart) RestartSession();
        }

        private void Update()
        {
            if (!_started) return;

            // ポップアップ表示中はセッション進行・発声遷移を一時停止する。
            if (hud != null && hud.IsModalOpen)
            {
                if (hud.IsSettingsPopupOpen)
                {
                    bool running = analyzer != null && analyzer.Source != null && analyzer.Source.Status == MicrophoneStatus.Running;
                    float rms = analyzer != null ? analyzer.Rms : 0f;
                    float dbfs = analyzer != null ? analyzer.Dbfs : -140f;
                    hud.UpdateSettingsMeter(rms, dbfs, running);
                }
                return;
            }

            float deltaTime = Mathf.Min(Time.unscaledDeltaTime, MaxDeltaTime);
            _machine.Tick(BuildInput(deltaTime));

            switch (_machine.State)
            {
                case SessionState.Intro:
                    UpdateIntro();
                    break;
                case SessionState.Taunt:
                    UpdateTaunt(deltaTime);
                    break;
                case SessionState.Impact:
                    UpdateImpactStage();
                    break;
            }

            UpdateEffects(deltaTime);
        }

        private SessionInput BuildInput(float deltaTime)
        {
            var input = new SessionInput
            {
                DeltaTime = deltaTime,
                AudioPlaying = voice != null && voice.IsAudioPlaying,
                LineBusy = voice != null && voice.IsBusy,
            };

            float startThreshold = analyzer != null ? analyzer.Vad.startThresholdRms : settings.intensityFloorRms;
            input.VadStartThresholdRms = startThreshold;

            if (_hasVoiceOverride)
            {
                input.Rms = _voiceOverrideRms;
                input.IsSpeaking = _voiceOverrideRms >= startThreshold;
            }
            else if (analyzer != null && analyzer.isActiveAndEnabled)
            {
                input.Rms = analyzer.Rms;
                input.IsSpeaking = analyzer.IsSpeaking;
            }

            return input;
        }

        // ---- 状態ごとの継続処理 ----

        private void UpdateIntro()
        {
            float seconds = _machine.StateSeconds;

            if (!_entranceStarted && seconds >= settings.introDelaySeconds)
            {
                _entranceStarted = true;
                if (stage != null) stage.PlayEntrance(settings.entranceSeconds);
            }

            // 登場の途中から出迎え・煽りを話し始める。
            if (!_introLineStarted && seconds >= settings.introDelaySeconds + settings.introVoiceDelaySeconds)
            {
                _introLineStarted = true;
                PlayLine(VoiceCue.Taunt);
            }
        }

        private void UpdateTaunt(float deltaTime)
        {
            if (tauntRepeatIntervalSeconds <= 0f || voice == null || voice.IsBusy)
            {
                _tauntIdleSeconds = 0f;
                return;
            }

            _tauntIdleSeconds += deltaTime;
            if (_tauntIdleSeconds >= tauntRepeatIntervalSeconds)
            {
                _tauntIdleSeconds = 0f;
                PlayLine(VoiceCue.Taunt);
            }
        }

        private void UpdateImpactStage()
        {
            ImpactStage current = _machine.Stage;
            if (current == _shownStage) return;

            _shownStage = current;

            if (current == ImpactStage.Wind)
            {
                if (expressions != null) expressions.SetExpression(AvatarExpression.Wind);
                if (motion != null) motion.SetMood(AvatarMood.Wind);
            }
            else if (current == ImpactStage.Surprised)
            {
                if (expressions != null) expressions.SetExpression(AvatarExpression.Surprised);
                if (motion != null) motion.SetMood(AvatarMood.Surprised);
            }
        }

        /// <summary>傾き・揺れ・風圧ライン・カメラシェイクの強さを、状態と声の強さから決める。</summary>
        private void UpdateEffects(float deltaTime)
        {
            float tiltTarget = 0f;
            float shakeTarget = 0f;
            float windTarget = 0f;

            if (_machine.State == SessionState.Impact && _machine.IsVoiceActive)
            {
                if (_machine.Stage == ImpactStage.Wind)
                {
                    // 強風: 声の強さに連動。小さめの声でも最低限は動かす。
                    float level = Mathf.Lerp(windMinimumLevel, 1f, _machine.VoiceIntensity);
                    tiltTarget = level;
                    shakeTarget = level;
                    windTarget = level;
                }
                else
                {
                    // 驚き: 軽い揺れだけ。
                    shakeTarget = surprisedShake;
                }
            }

            _effectLevel += (windTarget - _effectLevel) * Easing.SmoothingFactor(deltaTime, effectSmoothingSeconds);
            if (windTarget <= 0f && _effectLevel < 0.001f) _effectLevel = 0f;

            if (stage != null) stage.SetReaction(tiltTarget, shakeTarget);
            if (motion != null)
            {
                // 顔・体の傾き、震え、髪にかかる風、涙目の量は、声の強さと内部達成度にリアルタイムで連動させる。
                bool voiceActive = _machine.State == SessionState.Impact && _machine.IsVoiceActive;
                motion.SetVoice(voiceActive, voiceActive ? _machine.VoiceIntensity : 0f, _machine.Progress);
            }

            if (windLines != null) windLines.Intensity = _effectLevel;
            if (cameraShake != null) cameraShake.Intensity = _effectLevel;
        }

        // ---- 状態遷移時の処理 ----

        private void OnStateChanged(SessionState previous, SessionState next)
        {
            if (logStateChanges)
            {
                Debug.Log($"{LogPrefix}{previous} → {next}（progress={_machine.Progress:0.00}）", this);
            }

            switch (next)
            {
                case SessionState.Intro:
                    EnterIntro();
                    break;
                case SessionState.Taunt:
                    EnterTaunt(previous);
                    break;
                case SessionState.Impact:
                    EnterImpact();
                    break;
                case SessionState.Cry:
                    EnterCry();
                    break;
                case SessionState.Result:
                    EnterResult();
                    break;
                case SessionState.Ended:
                    EnterEnded();
                    break;
            }

            StateChanged?.Invoke(previous, next);
        }

        private void EnterIntro()
        {
            _entranceStarted = false;
            _introLineStarted = false;
            _shownStage = ImpactStage.None;
            if (expressions != null) expressions.SetExpression(AvatarExpression.Smile);
            if (motion != null) motion.SetMood(AvatarMood.Taunt);
        }

        private void EnterTaunt(SessionState previous)
        {
            _tauntIdleSeconds = 0f;
            _shownStage = ImpactStage.None;

            if (stage != null && !stage.IsEntrancePlaying) stage.ShowImmediate();
            if (expressions != null) expressions.SetExpression(AvatarExpression.Smile);
            if (motion != null) motion.SetMood(AvatarMood.Taunt);

            if (hud != null)
            {
                hud.HideResult();
                hud.SetCornerButtonsVisible(true);
            }

            switch (previous)
            {
                case SessionState.Intro:
                    // 出迎えは登場中に始まっている。登場より音声の遅延が長い設定なら、ここで始める。
                    if (!_introLineStarted)
                    {
                        _introLineStarted = true;
                        PlayLine(VoiceCue.Taunt);
                    }
                    break;

                case SessionState.Impact:
                    // 未達で戻ってきた: 再挑戦を促す。
                    PlayLine(VoiceCue.Retry);
                    break;

                default:
                    // 「もう一度」: マイク判定を再開して煽り直す。
                    SetListening(true);
                    PlayLine(VoiceCue.Taunt);
                    break;
            }
        }

        private void EnterImpact()
        {
            // Audio Barge-in: 煽り音声を即停止し、字幕も消す。
            if (voice != null) voice.Stop();

            if (hud != null)
            {
                hud.SetSubtitle("");
                hud.SetCornerButtonsVisible(false);
            }

            _shownStage = ImpactStage.None;
            UpdateImpactStage();
            if (stage != null && _machine.Stage == ImpactStage.Surprised) stage.Punch();
        }

        private void EnterCry()
        {
            // ここからマイクの発声判定を止める（泣き声の再生音で再トリガーしないように）。
            SetListening(false);

            if (expressions != null) expressions.SetExpression(AvatarExpression.Cry);
            if (motion != null) motion.SetMood(AvatarMood.Cry);
            PlayLine(VoiceCue.Cry);
        }

        private void EnterResult()
        {
            if (playResultPraise)
            {
                if (expressions != null) expressions.SetExpression(AvatarExpression.Smile);
                if (motion != null) motion.SetMood(AvatarMood.Result);
                PlayLine(VoiceCue.Result);
            }
            else if (hud != null)
            {
                hud.SetSubtitle("");
            }

            if (hud != null)
            {
                hud.PlayResult();
                hud.SetCornerButtonsVisible(true);
            }
        }

        private void EnterEnded()
        {
            // マイク入力を完全に止める。アプリは終了しない（iOS / TestFlight 準拠）。
            SetListening(false);
            SetCapture(false);

            if (voice != null) voice.Stop();
            if (expressions != null) expressions.SetExpression(AvatarExpression.Normal);
            if (motion != null) motion.SetMood(AvatarMood.Idle);

            if (hud != null)
            {
                hud.HideResult();
                hud.SetSubtitle("");
                hud.SetCornerButtonsVisible(false);
                hud.ShowEnded(endedMessage, allowRestartFromEnded);
            }
        }

        // ---- 補助 ----

        private void PlayLine(VoiceCue cue)
        {
            if (voice != null) voice.Play(cue);
        }

        private void OnSubtitleChanged(string text)
        {
            if (hud != null) hud.SetSubtitle(text);
        }

        private void OnRestartClicked()
        {
            if (allowRestartFromEnded && State == SessionState.Ended) RestartSession();
        }

        private void OnCornerButtonClicked(CornerButton button)
        {
            if (hud == null) return;

            switch (button)
            {
                case CornerButton.Mute:
                    if (voice != null)
                    {
                        bool muted = voice.ToggleMute();
                        hud.SetMuted(muted);
                        hud.ShowToast(muted ? "音声をミュートにしました" : "音声ミュートを解除しました", 1.5f);
                    }
                    break;
                case CornerButton.Info:
                    hud.ShowInfoPopup(infoPopupTitle, infoPopupBody);
                    break;
                case CornerButton.Adjust:
                    float vadStart = analyzer != null ? analyzer.Vad.startThresholdRms : _defaultVadStartRms;
                    hud.ShowSettingsPopup(
                        vadStart,
                        settings.secondsToFullAtFloor,
                        settings.intensityCeilingRms,
                        settings.bargeInPlaybackThresholdMultiplier);
                    RefreshAudioDeviceLabels();
                    break;
                case CornerButton.Experience:
                    if (showPlaceholderToasts) hud.ShowToast("体験モードは準備中です。");
                    break;
            }
        }

        private void CaptureDefaultTuning()
        {
            _defaultVadStartRms = analyzer != null ? analyzer.Vad.startThresholdRms : 0.015f;
            _defaultScreamSeconds = settings != null ? settings.secondsToFullAtFloor : 3.0f;
            _defaultLoudRms = settings != null ? settings.intensityCeilingRms : 0.25f;
            _defaultGuardMultiplier = settings != null ? settings.bargeInPlaybackThresholdMultiplier : 3.0f;
        }

        private void LoadSavedTuning()
        {
            if (PlayerPrefs.HasKey(PrefVadStart))
            {
                float vad = PlayerPrefs.GetFloat(PrefVadStart, _defaultVadStartRms);
                float sec = PlayerPrefs.GetFloat(PrefScreamSeconds, _defaultScreamSeconds);
                float loud = PlayerPrefs.GetFloat(PrefLoudRms, _defaultLoudRms);
                float guard = PlayerPrefs.GetFloat(PrefGuardMultiplier, _defaultGuardMultiplier);
                ApplyTuning(vad, sec, loud, guard, save: false);
            }

            if (PlayerPrefs.HasKey(PrefMicDevice))
            {
                string savedMic = PlayerPrefs.GetString(PrefMicDevice, "");
                MicrophoneInput mic = analyzer != null ? analyzer.GetComponent<MicrophoneInput>() : null;
                if (mic != null) mic.SetPreferredDevice(savedMic);
            }

            if (PlayerPrefs.HasKey(PrefOutputMode))
            {
                int savedMode = PlayerPrefs.GetInt(PrefOutputMode, 0);
                _outputMode = savedMode == (int)AudioOutputMode.ForceSpeaker
                    ? AudioOutputMode.ForceSpeaker
                    : AudioOutputMode.AutoPreferHeadphones;
                AudioRouteController.ApplyOutputMode(_outputMode);
            }
        }

        private void OnSettingsChanged(float vadStartRms, float screamSeconds, float loudRms, float guardMultiplier)
        {
            ApplyTuning(vadStartRms, screamSeconds, loudRms, guardMultiplier, save: true);
        }

        private void OnSettingsResetClicked()
        {
            ApplyTuning(_defaultVadStartRms, _defaultScreamSeconds, _defaultLoudRms, _defaultGuardMultiplier, save: false);
            PlayerPrefs.DeleteKey(PrefVadStart);
            PlayerPrefs.DeleteKey(PrefScreamSeconds);
            PlayerPrefs.DeleteKey(PrefLoudRms);
            PlayerPrefs.DeleteKey(PrefGuardMultiplier);
            PlayerPrefs.DeleteKey(PrefMicDevice);
            PlayerPrefs.DeleteKey(PrefOutputMode);
            PlayerPrefs.Save();

            MicrophoneInput mic = analyzer != null ? analyzer.GetComponent<MicrophoneInput>() : null;
            if (mic != null) mic.SetPreferredDevice("");
            _outputMode = AudioOutputMode.AutoPreferHeadphones;
            AudioRouteController.ApplyOutputMode(_outputMode);

            if (hud != null)
            {
                hud.SyncSettingsValues(_defaultVadStartRms, _defaultScreamSeconds, _defaultLoudRms, _defaultGuardMultiplier);
                RefreshAudioDeviceLabels();
                hud.ShowToast("設定を初期値に戻しました", 1.5f);
            }
        }

        private void OnMicDeviceStepClicked(int delta)
        {
            MicrophoneInput mic = analyzer != null ? analyzer.GetComponent<MicrophoneInput>() : null;
            if (mic == null) return;

            string[] devices = Microphone.devices ?? Array.Empty<string>();
            // 先頭に ""（OS 既定）を置いた一覧を巡回する。
            int total = devices.Length + 1;
            int currentIndex = 0;
            if (!string.IsNullOrEmpty(mic.PreferredDevice))
            {
                int found = Array.IndexOf(devices, mic.PreferredDevice);
                if (found >= 0) currentIndex = found + 1;
            }

            int nextIndex = ((currentIndex + delta) % total + total) % total;
            string nextDevice = nextIndex == 0 ? "" : devices[nextIndex - 1];
            mic.SetPreferredDevice(nextDevice);
            PlayerPrefs.SetString(PrefMicDevice, nextDevice);
            PlayerPrefs.Save();
            RefreshAudioDeviceLabels();
        }

        private void OnOutputModeStepClicked(int delta)
        {
            _outputMode = _outputMode == AudioOutputMode.AutoPreferHeadphones
                ? AudioOutputMode.ForceSpeaker
                : AudioOutputMode.AutoPreferHeadphones;
            AudioRouteController.ApplyOutputMode(_outputMode);
            PlayerPrefs.SetInt(PrefOutputMode, (int)_outputMode);
            PlayerPrefs.Save();
            RefreshAudioDeviceLabels();
        }

        private void RefreshAudioDeviceLabels()
        {
            if (hud == null) return;

            MicrophoneInput mic = analyzer != null ? analyzer.GetComponent<MicrophoneInput>() : null;
            string micLabel = "OS 既定（自動）";
            if (mic != null && !string.IsNullOrEmpty(mic.PreferredDevice))
            {
                micLabel = mic.PreferredDevice;
            }
            else if (Microphone.devices != null && Microphone.devices.Length > 0)
            {
                micLabel = $"OS 既定（{Microphone.devices[0]}）";
            }

            string outLabel = AudioRouteController.GetCurrentOutputLabel(_outputMode);
            hud.SetAudioDeviceLabels(micLabel, outLabel);
        }

        private void ApplyTuning(float vadStartRms, float screamSeconds, float loudRms, float guardMultiplier, bool save)
        {
            vadStartRms = Mathf.Clamp(vadStartRms, 0.003f, 0.2f);
            screamSeconds = Mathf.Clamp(screamSeconds, 0.8f, 8.0f);
            loudRms = Mathf.Clamp(loudRms, Mathf.Max(vadStartRms + 0.02f, 0.05f), 0.5f);
            guardMultiplier = Mathf.Clamp(guardMultiplier, 1.0f, 10.0f);

            if (analyzer != null)
            {
                analyzer.SetVadThresholds(vadStartRms, vadStartRms * 0.67f);
            }

            if (settings != null)
            {
                settings.intensityFloorRms = vadStartRms;
                settings.intensityCeilingRms = loudRms;
                settings.secondsToFullAtFloor = screamSeconds;
                settings.secondsToFullAtCeiling = Mathf.Max(0.5f, screamSeconds * 0.4f);
                settings.bargeInPlaybackThresholdMultiplier = guardMultiplier;
                settings.Sanitize();
            }

            if (save)
            {
                PlayerPrefs.SetFloat(PrefVadStart, vadStartRms);
                PlayerPrefs.SetFloat(PrefScreamSeconds, screamSeconds);
                PlayerPrefs.SetFloat(PrefLoudRms, loudRms);
                PlayerPrefs.SetFloat(PrefGuardMultiplier, guardMultiplier);
                PlayerPrefs.Save();
            }
        }

        /// <summary>マイクの状態と現在の入力レベル（「調整」ボタンの仮の反応）。</summary>
        private string DescribeMicrophone()
        {
            MicrophoneInput microphone = analyzer != null ? analyzer.Source : null;
            if (microphone == null) return "マイクが見つかりません。";

            if (microphone.Status != MicrophoneStatus.Running)
            {
                return string.IsNullOrEmpty(microphone.StatusMessage)
                    ? $"マイク: {microphone.Status}"
                    : $"マイク: {microphone.StatusMessage}";
            }

            return $"マイク: 取得中（{microphone.SampleRate} Hz）\n入力レベル: {analyzer.Dbfs:0} dBFS";
        }

        /// <summary>マイクの発声判定（解析）の ON / OFF。OFF の間は発声中にならない。</summary>
        private void SetListening(bool listening)
        {
            if (analyzer != null && analyzer.enabled != listening) analyzer.enabled = listening;
        }

        /// <summary>マイク入力そのものの開始 / 停止。</summary>
        private void SetCapture(bool capture)
        {
            MicrophoneInput microphone = analyzer != null ? analyzer.GetComponent<MicrophoneInput>() : null;
            if (microphone == null) return;

            if (capture)
            {
                if (microphone.Status == MicrophoneStatus.Stopped) microphone.StartCapture();
            }
            else
            {
                microphone.StopCapture();
            }
        }

        private void ResetEffects()
        {
            _effectLevel = 0f;
            if (stage != null) stage.SetReaction(0f, 0f);
            if (motion != null) motion.SetVoice(false, 0f, 0f);
            if (windLines != null) windLines.Intensity = 0f;
            if (cameraShake != null) cameraShake.Intensity = 0f;
        }

        private void EnsureMachine()
        {
            if (_machine != null) return;

            _machine = new SessionStateMachine(settings);
            _machine.StateChanged += OnStateChanged;
        }

        private void ResolveReferences()
        {
            if (analyzer == null) analyzer = GetComponent<VoiceAnalyzer>();
            if (analyzer == null) analyzer = FindFirstObjectByType<VoiceAnalyzer>();
            if (stage == null) stage = GetComponent<AvatarStage>();
            if (stage == null) stage = FindFirstObjectByType<AvatarStage>();
            if (expressions == null) expressions = GetComponent<AvatarExpressionDriver>();
            if (expressions == null) expressions = FindFirstObjectByType<AvatarExpressionDriver>();
            if (motion == null) motion = GetComponent<AvatarMotionDriver>();
            if (motion == null) motion = FindFirstObjectByType<AvatarMotionDriver>();
            if (voice == null) voice = GetComponent<VoiceLinePlayer>();
            if (voice == null) voice = FindFirstObjectByType<VoiceLinePlayer>();
            if (hud == null) hud = FindFirstObjectByType<SessionHud>();
            if (windLines == null) windLines = FindFirstObjectByType<WindLinesGraphic>();
            if (cameraShake == null) cameraShake = GetComponent<CameraShake>();
            if (cameraShake == null) cameraShake = FindFirstObjectByType<CameraShake>();

            if (analyzer == null)
            {
                Debug.LogWarning(
                    LogPrefix + "VoiceAnalyzer が見つかりません。マイク入力なしで進行します"
                    + "（メニュー「ANi > Setup Scene」を実行してください）。",
                    this);
            }
        }

        private void OnValidate()
        {
            if (settings != null) settings.Sanitize();
            effectSmoothingSeconds = Mathf.Max(effectSmoothingSeconds, 0f);
        }
    }
}
