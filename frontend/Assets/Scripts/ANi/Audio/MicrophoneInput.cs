using System;
using System.Collections;
using UnityEngine;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
#endif

namespace ANi.Audio
{
    public enum MicrophoneStatus
    {
        /// <summary>未開始、または明示的に停止済み。</summary>
        Stopped,

        /// <summary>OS のマイク権限ダイアログへの応答待ち。</summary>
        RequestingPermission,

        /// <summary>マイク権限が拒否された（OS 設定で許可して復帰すると自動で再開する）。</summary>
        PermissionDenied,

        /// <summary>マイクデバイスが 1 つも見つからない（自動で再試行する）。</summary>
        NoDevice,

        /// <summary>デバイスを開き、最初の解析窓ぶんのサンプルが貯まるのを待っている。</summary>
        Starting,

        /// <summary>取得中。<see cref="MicrophoneInput.Samples"/> が有効。</summary>
        Running,

        /// <summary>録音開始の失敗・デバイス切断・サンプル供給の停止（自動で再試行する）。</summary>
        Error,
    }

    /// <summary>
    /// FE-P0-1: マイクから最新の解析窓ぶんのモノラル PCM（float, [-1, 1]）を毎フレーム取得する。
    ///
    /// - <see cref="Samples"/> は起動時に 1 度だけ確保して使い回す（毎フレームの配列確保なし）。
    /// - マイク未接続・権限拒否・切断はすべて <see cref="Status"/> / <see cref="StatusChanged"/> と
    ///   ログで通知し、例外は投げない。
    /// - 実行順を早めてあるので、通常の Update からは同一フレームの最新サンプルを読める。
    /// </summary>
    [DefaultExecutionOrder(-1000)]
    [DisallowMultipleComponent]
    [AddComponentMenu("ANi/Microphone Input")]
    public sealed class MicrophoneInput : MonoBehaviour
    {
        public const int MinWindowSize = 256;
        public const int MaxWindowSize = 16384;

        private const string LogPrefix = "[ANi][Mic] ";

        [Tooltip("有効化と同時に取得を始める。")]
        [SerializeField] private bool autoStart = true;

        [Tooltip("使用するマイク名。空なら OS の既定デバイス。見つからない場合も既定デバイスを使う。")]
        [SerializeField] private string preferredDevice = "";

        [Tooltip("要求サンプルレート (Hz)。端末が対応しない場合は実際のレートが SampleRate に入る。")]
        [SerializeField] private int requestedSampleRate = 44100;

        [Tooltip("毎フレーム取得する解析窓のサンプル数。共通契約の fft_size (2048) に合わせてある。")]
        [SerializeField] private int windowSize = 2048;

        [Tooltip("マイク無し・エラー時に再試行する間隔 (秒)。0 以下で再試行しない。")]
        [SerializeField] private float retryIntervalSeconds = 2f;

        [Tooltip("サンプルがこの秒数届かなければ切断とみなして開き直す。0 以下で無効。")]
        [SerializeField] private float stallTimeoutSeconds = 2f;

        private float[] _samples;
        private float[] _interleaved;
        private AudioClip _clip;
        private string _device;
        private Coroutine _startRoutine;
        private bool _isStarting;
        private bool _wantCapture;
        private int _window;
        private int _channels = 1;
        private int _clipSamples;
        private int _lastPosition;
        private int _captured;
        private float _stallSeconds;
        private float _retryTimer;

        /// <summary>現在の状態。</summary>
        public MicrophoneStatus Status { get; private set; } = MicrophoneStatus.Stopped;

        /// <summary>現在の状態の説明（画面表示・デバッグ用）。</summary>
        public string StatusMessage { get; private set; } = "";

        /// <summary>状態が変わったときに 1 度だけ呼ばれる。</summary>
        public event Action<MicrophoneStatus> StatusChanged;

        /// <summary>使用中のデバイス名（既定デバイスの場合は空文字）。</summary>
        public string DeviceName => _device ?? "";

        /// <summary>希望する入力デバイス名（空文字で OS 既定）。</summary>
        public string PreferredDevice => preferredDevice ?? "";

        /// <summary>
        /// 実際のサンプルレート (Hz)。要求値と異なることがあるので、周波数計算には必ずこの値を使う。
        /// </summary>
        public int SampleRate { get; private set; }

        /// <summary><see cref="Samples"/> の長さ。</summary>
        public int WindowSize => _samples != null ? _samples.Length : 0;

        /// <summary>
        /// 直近 <see cref="WindowSize"/> サンプルのモノラル PCM（末尾が最新）。
        /// 内部バッファをそのまま返すので、書き換えたり次フレーム以降まで保持したりしないこと。
        /// <see cref="Status"/> が Running でない間は全て 0。
        /// </summary>
        public float[] Samples => _samples ?? Array.Empty<float>();

        /// <summary>このフレームで <see cref="Samples"/> が更新されたか。</summary>
        public bool HasFreshFrame { get; private set; }

        /// <summary>このフレームで新しく届いたサンプル数（<see cref="Samples"/> 末尾側。最大 WindowSize）。</summary>
        public int NewSampleCount { get; private set; }

        /// <summary><see cref="Samples"/> を更新した累計回数。</summary>
        public int FrameCount { get; private set; }

        private void Awake()
        {
            EnsureBuffers(1);
        }

        private void OnEnable()
        {
            if (autoStart) StartCapture();
        }

        private void OnDisable()
        {
            StopCapture();
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            // OS の設定画面で許可して戻ってきた場合に自動で再開する。
            if (hasFocus && _wantCapture && Status == MicrophoneStatus.PermissionDenied && HasPermission())
            {
                BeginStart();
            }
        }

        private void OnValidate()
        {
            windowSize = Mathf.Clamp(windowSize, MinWindowSize, MaxWindowSize);
            requestedSampleRate = Mathf.Max(requestedSampleRate, 8000);
        }

        /// <summary>取得を開始する（権限が無ければ要求する）。取得中なら何もしない。</summary>
        public void StartCapture()
        {
            _wantCapture = true;
            if (!isActiveAndEnabled) return;
            if (_isStarting) return;
            if (Status == MicrophoneStatus.Starting || Status == MicrophoneStatus.Running) return;
            BeginStart();
        }

        /// <summary>使用するマイクを実行中に切り替える（空文字または null で OS 既定）。</summary>
        public void SetPreferredDevice(string deviceName)
        {
            string normalized = deviceName ?? "";
            if (string.Equals(preferredDevice ?? "", normalized, StringComparison.Ordinal)) return;

            preferredDevice = normalized;
            if (!isActiveAndEnabled) return;

            if (Status == MicrophoneStatus.Starting || Status == MicrophoneStatus.Running
                || Status == MicrophoneStatus.NoDevice || Status == MicrophoneStatus.Error)
            {
                OpenDevice();
            }
        }

        /// <summary>取得を止めてマイクを解放する。</summary>
        public void StopCapture()
        {
            _wantCapture = false;
            CancelStartRoutine();
            CloseDevice();
            SetStatus(MicrophoneStatus.Stopped, "停止しました。", false);
        }

        private void BeginStart()
        {
            CancelStartRoutine();
            // コルーチンが yield せず同期完了する場合があるため、進行中かどうかは参照ではなくフラグで持つ。
            _isStarting = true;
            _startRoutine = StartCoroutine(StartRoutine());
        }

        private void CancelStartRoutine()
        {
            if (_startRoutine != null) StopCoroutine(_startRoutine);
            _startRoutine = null;
            _isStarting = false;
        }

        private IEnumerator StartRoutine()
        {
            if (!HasPermission())
            {
                SetStatus(MicrophoneStatus.RequestingPermission, "マイク権限を要求しています。", false);

#if UNITY_ANDROID && !UNITY_EDITOR
                bool answered = false;
                var callbacks = new PermissionCallbacks();
                callbacks.PermissionGranted += _ => answered = true;
                callbacks.PermissionDenied += _ => answered = true;
                Permission.RequestUserPermission(Permission.Microphone, callbacks);
                while (!answered && !HasPermission()) yield return null;
#else
                yield return Application.RequestUserAuthorization(UserAuthorization.Microphone);
#endif

                if (!HasPermission())
                {
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
                    _isStarting = false;
                    SetStatus(
                        MicrophoneStatus.PermissionDenied,
                        "マイク権限が拒否されました。OS の設定でこのアプリのマイクを許可してください。",
                        true);
                    yield break;
#else
                    // デスクトップ / Editor では OS 側が録音開始時に確認するため、ここでは止めずに続行する。
                    Debug.LogWarning(LogPrefix + "マイク権限を確認できませんでした。値が常に 0 の場合は OS のマイク許可設定を確認してください。");
#endif
                }
            }

            _isStarting = false;
            OpenDevice();
        }

        private static bool HasPermission()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            return Permission.HasUserAuthorizedPermission(Permission.Microphone);
#else
            return Application.HasUserAuthorization(UserAuthorization.Microphone);
#endif
        }

        private void OpenDevice()
        {
            CloseDevice();
            _retryTimer = 0f;

            string[] devices = Microphone.devices;
            if (devices == null || devices.Length == 0)
            {
                SetStatus(MicrophoneStatus.NoDevice, "マイクが見つかりません。接続を確認してください。", true);
                return;
            }

            _device = null; // null = OS の既定デバイス
            if (!string.IsNullOrEmpty(preferredDevice))
            {
                if (Array.IndexOf(devices, preferredDevice) >= 0)
                {
                    _device = preferredDevice;
                }
                else
                {
                    Debug.LogWarning(LogPrefix + $"指定マイク \"{preferredDevice}\" が見つからないため既定デバイスを使います。");
                }
            }

            int rate = Mathf.Max(requestedSampleRate, 1);
            Microphone.GetDeviceCaps(_device, out int minRate, out int maxRate);
            if (minRate != 0 || maxRate != 0)
            {
                // (0, 0) は「任意のレートに対応」を意味する。
                rate = Mathf.Clamp(rate, minRate, maxRate);
            }

            int window = Mathf.Clamp(windowSize, MinWindowSize, MaxWindowSize);
            // ループ録音バッファは解析窓の 2 倍以上を確保する。
            int clipSeconds = Mathf.Max(1, Mathf.CeilToInt(2f * window / rate));

            try
            {
                _clip = Microphone.Start(_device, true, clipSeconds, rate);
            }
            catch (Exception e)
            {
                _clip = null;
                Debug.LogException(e, this);
            }

            if (_clip == null)
            {
                SetStatus(MicrophoneStatus.Error, "マイクの録音を開始できませんでした。", true);
                return;
            }

            SampleRate = _clip.frequency;
            _channels = Mathf.Max(1, _clip.channels);
            _clipSamples = _clip.samples;
            _window = Mathf.Min(window, _clipSamples);
            EnsureBuffers(_channels);

            _lastPosition = 0;
            _captured = 0;
            _stallSeconds = 0f;

            string deviceLabel = _device ?? "既定デバイス";
            SetStatus(
                MicrophoneStatus.Starting,
                $"録音を開始しました（{deviceLabel}, {SampleRate} Hz, {_channels} ch, 窓 {_window} サンプル）。",
                false);

            if (SampleRate != requestedSampleRate)
            {
                Debug.Log(LogPrefix + $"要求 {requestedSampleRate} Hz に対し実レートは {SampleRate} Hz です。周波数計算には実レートを使ってください。");
            }
        }

        private void CloseDevice()
        {
            if (_clip != null)
            {
                Microphone.End(_device);
                Destroy(_clip);
                _clip = null;
            }

            if (_samples != null) Array.Clear(_samples, 0, _samples.Length);
            HasFreshFrame = false;
            NewSampleCount = 0;
        }

        /// <summary>バッファを必要なときだけ確保する（Awake とデバイスを開いた時のみ呼ばれる）。</summary>
        private void EnsureBuffers(int channels)
        {
            int window = _window > 0 ? _window : Mathf.Clamp(windowSize, MinWindowSize, MaxWindowSize);
            _window = window;

            if (_samples == null || _samples.Length != window)
            {
                _samples = new float[window];
            }

            if (channels > 1)
            {
                int needed = window * channels;
                if (_interleaved == null || _interleaved.Length != needed)
                {
                    _interleaved = new float[needed];
                }
            }
            else
            {
                _interleaved = null;
            }
        }

        private void Update()
        {
            HasFreshFrame = false;
            NewSampleCount = 0;

            if (Status == MicrophoneStatus.Starting || Status == MicrophoneStatus.Running)
            {
                Pump(Time.unscaledDeltaTime);
                return;
            }

            bool retryable = Status == MicrophoneStatus.NoDevice || Status == MicrophoneStatus.Error;
            if (_wantCapture && retryable && retryIntervalSeconds > 0f)
            {
                _retryTimer += Time.unscaledDeltaTime;
                if (_retryTimer >= retryIntervalSeconds) OpenDevice();
            }
        }

        private void Pump(float deltaTime)
        {
            if (!Microphone.IsRecording(_device))
            {
                Fail("マイクの録音が停止しました（デバイス切断の可能性）。再接続を試みます。");
                return;
            }

            int position = Microphone.GetPosition(_device);
            int advanced = position - _lastPosition;
            if (advanced < 0) advanced += _clipSamples;

            if (advanced == 0)
            {
                // オーディオ側の更新周期より描画が速いフレームでは新着ゼロが普通に起こる。
                _stallSeconds += deltaTime;
                if (stallTimeoutSeconds > 0f && _stallSeconds >= stallTimeoutSeconds)
                {
                    Fail("マイクからサンプルが届きません。開き直します。");
                }

                return;
            }

            _stallSeconds = 0f;
            _lastPosition = position;

            if (_captured < _window)
            {
                _captured += advanced;
                if (_captured < _window) return;
            }

            if (!ReadWindow(position)) return;

            NewSampleCount = Mathf.Min(advanced, _window);
            HasFreshFrame = true;
            FrameCount++;

            if (Status == MicrophoneStatus.Starting)
            {
                SetStatus(MicrophoneStatus.Running, "マイク入力を取得中です。", false);
            }
        }

        /// <summary>書き込み位置の直前 <see cref="_window"/> フレームを <see cref="_samples"/> へ読む。</summary>
        private bool ReadWindow(int writePosition)
        {
            int start = writePosition - _window;
            if (start < 0) start += _clipSamples;

            // ループバッファの終端をまたぐ場合は 2 回に分けて読む。
            int firstFrames = Mathf.Min(_window, _clipSamples - start);
            int restFrames = _window - firstFrames;

            if (_channels == 1)
            {
                if (!_clip.GetData(_samples.AsSpan(0, firstFrames), start)) return false;
                if (restFrames > 0 && !_clip.GetData(_samples.AsSpan(firstFrames, restFrames), 0)) return false;
                return true;
            }

            int firstLength = firstFrames * _channels;
            if (!_clip.GetData(_interleaved.AsSpan(0, firstLength), start)) return false;
            if (restFrames > 0 && !_clip.GetData(_interleaved.AsSpan(firstLength, restFrames * _channels), 0)) return false;

            // 多チャンネル入力は平均してモノラルへ。
            float scale = 1f / _channels;
            for (int frame = 0, src = 0; frame < _window; frame++)
            {
                float sum = 0f;
                for (int c = 0; c < _channels; c++) sum += _interleaved[src++];
                _samples[frame] = sum * scale;
            }

            return true;
        }

        private void Fail(string message)
        {
            CloseDevice();
            _retryTimer = 0f;
            SetStatus(MicrophoneStatus.Error, message, true);
        }

        private void SetStatus(MicrophoneStatus status, string message, bool isProblem)
        {
            StatusMessage = message;
            if (Status == status) return;

            Status = status;
            if (isProblem) Debug.LogWarning(LogPrefix + message, this);
            else Debug.Log(LogPrefix + message, this);

            StatusChanged?.Invoke(status);
        }
    }
}
