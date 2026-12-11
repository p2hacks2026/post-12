using System;
using UnityEngine;

namespace ANi.Session
{
    /// <summary>台詞の種類。</summary>
    public enum VoiceCue
    {
        /// <summary>出迎え・煽り（INTRO / TAUNT）。</summary>
        Taunt,

        /// <summary>未達で TAUNT に戻ったときの再挑戦の促し。</summary>
        Retry,

        /// <summary>泣き・悔しがり（CRY）。</summary>
        Cry,

        /// <summary>労い・励まし（RESULT）。</summary>
        Result,
    }

    /// <summary>
    /// FE-P0-3: 事前書き出し音声（AudioClip）と字幕の再生。外部 TTS は使わない。
    ///
    /// 音声は種類ごとの <c>AudioClip[]</c> スロットへ後から差し込む。字幕は同じ並びの <c>string[]</c>。
    /// クリップが未設定（空・null）でも、字幕を文字数に応じた秒数だけ表示して「再生中」として振る舞うので、
    /// 音声ファイルが 1 つも無い状態で演出フロー全体が完走する。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("ANi/Voice Line Player")]
    public sealed class VoiceLinePlayer : MonoBehaviour
    {
        [Tooltip("音声を鳴らす AudioSource。モデルのリップシンク（CubismAudioMouthInput）が参照しているものを使うと口が動きます。"
            + "空なら実行時にこの GameObject へ追加します。")]
        [SerializeField] private AudioSource voiceSource;

        [Tooltip("音声の音量。")]
        [SerializeField, Range(0f, 1f)] private float volume = 1f;

        [Tooltip("ON にすると音声のみ無音にし、字幕と演出はそのまま進行します。")]
        [SerializeField] private bool isMuted;

        [Header("出迎え・煽り（INTRO / TAUNT）")]
        [Tooltip("先頭から順に再生し、最後まで行ったら先頭へ戻ります。")]
        [SerializeField] private AudioClip[] tauntClips = Array.Empty<AudioClip>();

        [Tooltip("tauntClips と同じ並びの字幕。クリップより多くても少なくてもかまいません。")]
        [SerializeField, TextArea(1, 3)] private string[] tauntSubtitles =
        {
            "おかえり！\n今日もガマンしてきたの？",
            "ほら、叫んでみなよ。\nどうせ出せないでしょ〜？",
            "え〜、まだ黙ってるの？\n言いたいこと、あるくせに。",
        };

        [Header("再挑戦の促し（未達で TAUNT に戻ったとき）")]
        [SerializeField] private AudioClip[] retryClips = Array.Empty<AudioClip>();

        [SerializeField, TextArea(1, 3)] private string[] retrySubtitles =
        {
            "それだけ？\nもっとお腹から声出して！",
            "まだまだ〜。\nもう一回やってみなよ！",
        };

        [Header("泣き・悔しがり（CRY）")]
        [SerializeField] private AudioClip[] cryClips = Array.Empty<AudioClip>();

        [SerializeField, TextArea(1, 3)] private string[] crySubtitles =
        {
            "うぅ…そんなに大きな声\n出さなくてもいいじゃん…！",
            "ぐすっ…くやしい〜！",
        };

        [Header("労い・励まし（RESULT）")]
        [SerializeField] private AudioClip[] resultClips = Array.Empty<AudioClip>();

        [SerializeField, TextArea(1, 3)] private string[] resultSubtitles =
        {
            "…でも、すっきりした？\nよくがんばったね。",
            "ちゃんと出せたじゃん。\nえらい、えらい。",
        };

        [Header("字幕の表示時間")]
        [Tooltip("クリップが無い台詞を表示する秒数 = 文字数 × この値（下の最短秒数を下回らない）。")]
        [SerializeField] private float secondsPerCharacter = 0.12f;

        [Tooltip("クリップが無い台詞の最短表示秒数。")]
        [SerializeField] private float minSubtitleSeconds = 1.8f;

        [Tooltip("クリップの再生が終わってから字幕を消すまでの秒数。")]
        [SerializeField] private float holdAfterClipSeconds = 0.4f;

        private readonly int[] _nextIndex = new int[4];
        private float _remainingSeconds;
        private bool _audioStarted;

        /// <summary>台詞（音声または字幕）を提示している最中か。</summary>
        public bool IsBusy => _remainingSeconds > 0f;

        /// <summary>実際に音声がスピーカーから出ているか（マイクが拾いうる状態か）。</summary>
        public bool IsAudioPlaying => !isMuted && _audioStarted && voiceSource != null && voiceSource.isPlaying;

        /// <summary>ミュート中か。</summary>
        public bool IsMuted => isMuted;

        /// <summary>ミュートを設定する（再生中の音声にも即座に反映）。</summary>
        public void SetMuted(bool muted)
        {
            isMuted = muted;
            if (voiceSource != null) voiceSource.mute = isMuted;
        }

        /// <summary>ミュートを切り替えて、切り替え後の状態を返す。</summary>
        public bool ToggleMute()
        {
            SetMuted(!isMuted);
            return isMuted;
        }

        /// <summary>いま表示すべき字幕。無ければ空文字。</summary>
        public string CurrentSubtitle { get; private set; } = "";

        /// <summary>字幕が変わったときに呼ばれる（空文字は「消す」）。</summary>
        public event Action<string> SubtitleChanged;

        /// <summary>
        /// 指定した種類の台詞を 1 つ再生する（再生中の台詞は止める）。クリップも字幕も無ければ何もしない。
        /// </summary>
        public void Play(VoiceCue cue)
        {
            StopAudio();

            GetLines(cue, out AudioClip[] clips, out string[] subtitles);
            int clipCount = clips != null ? clips.Length : 0;
            int subtitleCount = subtitles != null ? subtitles.Length : 0;
            int lineCount = Mathf.Max(clipCount, subtitleCount);
            if (lineCount == 0)
            {
                SetSubtitle("");
                _remainingSeconds = 0f;
                return;
            }

            int index = _nextIndex[(int)cue] % lineCount;
            _nextIndex[(int)cue] = (index + 1) % lineCount;

            AudioClip clip = index < clipCount ? clips[index] : null;
            string subtitle = index < subtitleCount && subtitles[index] != null ? subtitles[index] : "";

            if (clip != null)
            {
                EnsureSource();
                voiceSource.clip = clip;
                voiceSource.volume = volume;
                voiceSource.mute = isMuted;
                voiceSource.loop = false;
                voiceSource.Play();
                _audioStarted = true;
                _remainingSeconds = clip.length + holdAfterClipSeconds;
            }
            else
            {
                _remainingSeconds = subtitle.Length > 0
                    ? Mathf.Max(minSubtitleSeconds, subtitle.Length * secondsPerCharacter)
                    : 0f;
            }

            SetSubtitle(subtitle);
        }

        /// <summary>再生中の台詞を即座に止め、字幕も消す（Audio Barge-in）。</summary>
        public void Stop()
        {
            StopAudio();
            _remainingSeconds = 0f;
            SetSubtitle("");
        }

        /// <summary>次に再生する台詞を先頭へ戻す（セッションを最初からやり直すとき）。</summary>
        public void ResetOrder()
        {
            for (int i = 0; i < _nextIndex.Length; i++) _nextIndex[i] = 0;
        }

        private void Update()
        {
            if (_remainingSeconds <= 0f) return;

            _remainingSeconds -= Time.unscaledDeltaTime;
            if (_remainingSeconds > 0f) return;

            _remainingSeconds = 0f;
            _audioStarted = false;
            SetSubtitle("");
        }

        private void OnDisable()
        {
            Stop();
        }

        private void StopAudio()
        {
            if (_audioStarted && voiceSource != null) voiceSource.Stop();
            _audioStarted = false;
        }

        private void EnsureSource()
        {
            if (voiceSource != null) return;

            voiceSource = gameObject.AddComponent<AudioSource>();
            voiceSource.playOnAwake = false;
            voiceSource.spatialBlend = 0f;
        }

        private void SetSubtitle(string text)
        {
            if (text == CurrentSubtitle) return;

            CurrentSubtitle = text;
            SubtitleChanged?.Invoke(text);
        }

        private void GetLines(VoiceCue cue, out AudioClip[] clips, out string[] subtitles)
        {
            switch (cue)
            {
                case VoiceCue.Taunt:
                    clips = tauntClips;
                    subtitles = tauntSubtitles;
                    break;
                case VoiceCue.Retry:
                    clips = retryClips;
                    subtitles = retrySubtitles;
                    break;
                case VoiceCue.Cry:
                    clips = cryClips;
                    subtitles = crySubtitles;
                    break;
                default:
                    clips = resultClips;
                    subtitles = resultSubtitles;
                    break;
            }
        }

        private void OnValidate()
        {
            secondsPerCharacter = Mathf.Max(secondsPerCharacter, 0f);
            minSubtitleSeconds = Mathf.Max(minSubtitleSeconds, 0f);
            holdAfterClipSeconds = Mathf.Max(holdAfterClipSeconds, 0f);
        }
    }
}
