using System;
using ANi.Session;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ANi.UI
{
    /// <summary>右上の操作ボタン。</summary>
    public enum CornerButton
    {
        /// <summary>調整（P1: キャリブレーション）。</summary>
        Adjust,

        /// <summary>音声ミュート切替。</summary>
        Mute,

        /// <summary>体験（P2: ハード未所持者向け体験モード）。</summary>
        Experience,

        /// <summary>情報（クレジット・プライバシー案内）。</summary>
        Info,
    }

    /// <summary>
    /// FE-P0-3 / FE-P0-4: ANi モードの画面 UI（字幕・右上ボタン・Good!・「もう一度」「終了」・終了メッセージ）の
    /// 表示とアニメーション。状態遷移は知らず、呼ばれた演出を再生してボタン入力をイベントで返すだけ。
    ///
    /// UI オブジェクトはメニュー「ANi > Setup Scene」がシーンに生成して参照を紐づける。位置・大きさ・色・文言は
    /// シーン上で自由に調整してよい（表示位置はシーンに置いた位置を基準にアニメーションする）。
    /// 参照が欠けている要素はその部分だけ飛ばす。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("ANi/Session HUD")]
    public sealed class SessionHud : MonoBehaviour
    {
        [Header("字幕（既存の ViewSubtitlePanel を流用）")]
        [SerializeField] private ViewSubtitlePanel subtitle;
        [SerializeField] private CanvasGroup subtitleGroup;

        [Header("右上ボタン（調整 / ミュート / 情報）")]
        [SerializeField] private CanvasGroup cornerGroup;
        [SerializeField] private Button adjustButton;
        [SerializeField] private Button muteButton;
        [SerializeField] private Image muteIconImage;
        [SerializeField] private Sprite volumeOnSprite;
        [SerializeField] private Sprite volumeOffSprite;
        [SerializeField] private Button experienceButton;
        [SerializeField] private Button infoButton;

        [Header("情報ポップアップ（クレジット・プライバシー）")]
        [SerializeField] private CanvasGroup infoPopupGroup;
        [SerializeField] private TMP_Text infoPopupTitle;
        [SerializeField] private TMP_Text infoPopupBody;
        [SerializeField] private Button infoPopupCloseButton;
        [SerializeField] private Button infoPopupBackdropButton;

        [Header("設定ポップアップ（感度・叫び量調整）")]
        [SerializeField] private CanvasGroup settingsPopupGroup;
        [SerializeField] private Button settingsPopupCloseButton;
        [SerializeField] private Button settingsPopupBackdropButton;
        [SerializeField] private Button settingsResetButton;
        [SerializeField] private Image settingsMeterFill;
        [SerializeField] private TMP_Text settingsMeterText;
        [SerializeField] private Slider vadThresholdSlider;
        [SerializeField] private TMP_Text vadThresholdValueText;
        [SerializeField] private Slider screamDurationSlider;
        [SerializeField] private TMP_Text screamDurationValueText;
        [SerializeField] private Slider loudRmsSlider;
        [SerializeField] private TMP_Text loudRmsValueText;
        [SerializeField] private Slider bargeInGuardSlider;
        [SerializeField] private TMP_Text bargeInGuardValueText;
        [SerializeField] private Button micPrevButton;
        [SerializeField] private Button micNextButton;
        [SerializeField] private TMP_Text micDeviceText;
        [SerializeField] private Button outputPrevButton;
        [SerializeField] private Button outputNextButton;
        [SerializeField] private TMP_Text outputDeviceText;
        [SerializeField] private TMP_Text settingsSummaryText;

        [Header("お知らせ（右上ボタンの仮の反応など）")]
        [SerializeField] private CanvasGroup toastGroup;
        [SerializeField] private TMP_Text toastText;

        [Header("RESULT")]
        [SerializeField] private RectTransform goodRect;
        [SerializeField] private CanvasGroup goodGroup;
        [SerializeField] private Button retryButton;
        [SerializeField] private Button endButton;

        [Header("ENDED")]
        [SerializeField] private CanvasGroup endedGroup;
        [SerializeField] private TMP_Text endedText;
        [SerializeField] private Button restartButton;
        [SerializeField] private GameObject restartHint;

        [Header("セーフエリア（ノッチ・ホームバー回避）")]
        [Tooltip("この RectTransform を端末のセーフエリアに合わせます。空なら何もしません。")]
        [SerializeField] private RectTransform safeArea;

        [Header("アニメーション")]
        [Tooltip("フェード（字幕・右上ボタン・お知らせ・終了メッセージ）の秒数。")]
        [SerializeField] private float fadeSeconds = 0.25f;

        [Tooltip("Good! が画面右外からスライドインする秒数。")]
        [SerializeField] private float goodSlideSeconds = 0.45f;

        [Tooltip("Good! のスライドイン完了から、最初のボタンが出るまでの秒数。")]
        [SerializeField] private float buttonDelaySeconds = 0.15f;

        [Tooltip("「もう一度」と「終了」の出現をずらす秒数（Stagger）。")]
        [SerializeField] private float buttonStaggerSeconds = 0.12f;

        [Tooltip("ボタンが Spring で出現する秒数。")]
        [SerializeField] private float springSeconds = 0.6f;

        [Tooltip("Spring の減衰。大きいほど早く収まります。")]
        [SerializeField] private float springDamping = 6f;

        [Tooltip("Spring が収まるまでに揺れる回数。")]
        [SerializeField] private float springOscillations = 2f;

        private Vector2 _goodRestPosition;
        private Vector3 _retryRestScale = Vector3.one;
        private Vector3 _endRestScale = Vector3.one;
        private bool _resultPlaying;
        private float _resultTime;
        private float _goodStartX;

        private float _subtitleAlphaTarget;
        private float _cornerAlphaTarget;
        private float _toastAlphaTarget;
        private float _toastRemaining;
        private float _endedAlphaTarget;
        private float _infoPopupAlphaTarget;
        private bool _infoPopupVisible;
        private float _settingsPopupAlphaTarget;
        private bool _settingsPopupVisible;
        private bool _suppressSliderEvents;
        private Rect _appliedSafeArea;
        private Vector2Int _appliedScreenSize;

        /// <summary>「もう一度」が押された。</summary>
        public event Action RetryClicked;

        /// <summary>「終了」が押された。</summary>
        public event Action EndClicked;

        /// <summary>終了画面がタップされた（最初からやり直す）。</summary>
        public event Action RestartClicked;

        /// <summary>右上ボタンが押された。P1 / P2 の機能はここを購読して差し込む。</summary>
        public event Action<CornerButton> CornerButtonClicked;

        /// <summary>設定ポップアップのスライダーが変更された（vadStart, screamSec, loudRms, guardMult）。</summary>
        public event Action<float, float, float, float> SettingsChanged;

        /// <summary>設定ポップアップの「初期値に戻す」が押された。</summary>
        public event Action SettingsResetClicked;

        /// <summary>マイク切替ボタン（-1: 前 / +1: 次）が押された。</summary>
        public event Action<int> MicDeviceStepClicked;

        /// <summary>スピーカー出力切替ボタン（-1: 前 / +1: 次）が押された。</summary>
        public event Action<int> OutputModeStepClicked;

        /// <summary>情報または設定ポップアップが開いているか（開いている間は進行を一時停止する）。</summary>
        public bool IsModalOpen => _infoPopupVisible || _settingsPopupVisible;

        /// <summary>設定ポップアップが開いているか。</summary>
        public bool IsSettingsPopupOpen => _settingsPopupVisible;

        /// <summary>字幕を表示する。空文字（または null）で消す。</summary>
        public void SetSubtitle(string text)
        {
            bool visible = !string.IsNullOrEmpty(text);
            // 消すときは文字を残したままフェードアウトさせる（次の表示で上書きされる）。
            if (visible && subtitle != null) subtitle.Show(text);
            _subtitleAlphaTarget = visible ? 1f : 0f;

            // 背景パネルが無い構成では、文字そのものを消す。
            if (!visible && subtitleGroup == null && subtitle != null) subtitle.Show("");
        }

        /// <summary>右上ボタン（調整 / 体験 / 情報）を表示・非表示にする（フェード）。</summary>
        public void SetCornerButtonsVisible(bool visible)
        {
            _cornerAlphaTarget = visible ? 1f : 0f;
            SetInteractable(cornerGroup, visible);
        }

        /// <summary>ミュートボタンのアイコン表示を更新する。</summary>
        public void SetMuted(bool muted)
        {
            if (muteIconImage == null) return;

            Sprite target = muted ? volumeOffSprite : volumeOnSprite;
            if (target != null) muteIconImage.sprite = target;

            Color c = muteIconImage.color;
            c.a = muted ? 0.5f : 1f;
            muteIconImage.color = c;
        }

        /// <summary>情報ポップアップ（クレジット・プライバシー案内）を表示する。</summary>
        public void ShowInfoPopup(string title, string body)
        {
            if (infoPopupGroup == null)
            {
                ShowToast(body, 5f);
                return;
            }

            HideSettingsPopup();
            if (infoPopupTitle != null) infoPopupTitle.text = title ?? "";
            if (infoPopupBody != null) infoPopupBody.text = body ?? "";

            _infoPopupVisible = true;
            _infoPopupAlphaTarget = 1f;
            infoPopupGroup.gameObject.SetActive(true);
            SetInteractable(infoPopupGroup, true);
        }

        /// <summary>情報ポップアップを閉じる。</summary>
        public void HideInfoPopup()
        {
            _infoPopupVisible = false;
            _infoPopupAlphaTarget = 0f;
            if (infoPopupGroup == null) return;

            SetInteractable(infoPopupGroup, false);
            infoPopupGroup.alpha = 0f;
            infoPopupGroup.gameObject.SetActive(false);
        }

        /// <summary>設定ポップアップを表示し、現在値をスライダーへ反映する。</summary>
        public void ShowSettingsPopup(float vadStartRms, float screamSeconds, float loudRms, float guardMultiplier)
        {
            if (settingsPopupGroup == null) return;

            HideInfoPopup();
            SyncSettingsValues(vadStartRms, screamSeconds, loudRms, guardMultiplier);

            _settingsPopupVisible = true;
            _settingsPopupAlphaTarget = 1f;
            settingsPopupGroup.gameObject.SetActive(true);
            SetInteractable(settingsPopupGroup, true);
        }

        /// <summary>設定ポップアップを閉じる。</summary>
        public void HideSettingsPopup()
        {
            _settingsPopupVisible = false;
            _settingsPopupAlphaTarget = 0f;
            if (settingsPopupGroup == null) return;

            SetInteractable(settingsPopupGroup, false);
            settingsPopupGroup.alpha = 0f;
            settingsPopupGroup.gameObject.SetActive(false);
        }

        /// <summary>設定ポップアップのスライダーと数値表示を同期する。</summary>
        public void SyncSettingsValues(float vadStartRms, float screamSeconds, float loudRms, float guardMultiplier)
        {
            _suppressSliderEvents = true;
            if (vadThresholdSlider != null) vadThresholdSlider.value = vadStartRms;
            if (screamDurationSlider != null) screamDurationSlider.value = screamSeconds;
            if (loudRmsSlider != null) loudRmsSlider.value = loudRms;
            if (bargeInGuardSlider != null) bargeInGuardSlider.value = guardMultiplier;
            _suppressSliderEvents = false;

            UpdateSettingsLabels(vadStartRms, screamSeconds, loudRms, guardMultiplier);
        }

        /// <summary>設定ポップアップのマイク／スピーカー表示を更新する。</summary>
        public void SetAudioDeviceLabels(string micLabel, string outputLabel)
        {
            if (micDeviceText != null) micDeviceText.text = string.IsNullOrEmpty(micLabel) ? "OS 既定（自動）" : micLabel;
            if (outputDeviceText != null) outputDeviceText.text = string.IsNullOrEmpty(outputLabel) ? "自動（イヤホン優先）" : outputLabel;
        }

        /// <summary>設定ポップアップ内のリアルタイム音量メーターを更新する。</summary>
        public void UpdateSettingsMeter(float rms, float dbfs, bool micRunning)
        {
            if (!_settingsPopupVisible) return;

            float level01 = micRunning ? Mathf.InverseLerp(-70f, 0f, dbfs) : 0f;
            if (settingsMeterFill != null) settingsMeterFill.fillAmount = Mathf.Clamp01(level01);
            if (settingsMeterText != null)
            {
                settingsMeterText.text = micRunning
                    ? $"現在の入力: RMS {rms:F3} ({dbfs:F0} dBFS)"
                    : "現在の入力: マイク待機中 / 未許可";
            }
        }

        /// <summary>画面上部にお知らせを一定時間表示する。</summary>
        public void ShowToast(string message, float seconds = 2.5f)
        {
            if (toastText != null) toastText.text = message ?? "";
            _toastRemaining = Mathf.Max(seconds, 0f);
            _toastAlphaTarget = string.IsNullOrEmpty(message) ? 0f : 1f;
        }

        /// <summary>RESULT 演出: Good! のスライドイン → 「もう一度」「終了」を時間差の Spring で出す。</summary>
        public void PlayResult()
        {
            _resultPlaying = true;
            _resultTime = 0f;

            if (goodRect != null)
            {
                // 親の右端のさらに外から入ってくる。
                float parentWidth = goodRect.parent is RectTransform parent ? parent.rect.width : Screen.width;
                _goodStartX = _goodRestPosition.x + parentWidth * 0.5f + goodRect.rect.width;
            }

            ApplyResult();
        }

        /// <summary>RESULT の表示（Good! とボタン）を消す。</summary>
        public void HideResult()
        {
            _resultPlaying = false;
            _resultTime = 0f;
            ApplyResult();
        }

        /// <summary>ENDED の終了メッセージを表示する。</summary>
        /// <param name="message">表示する文言。</param>
        /// <param name="allowRestart">画面タップで最初からやり直せるようにするか。</param>
        public void ShowEnded(string message, bool allowRestart)
        {
            if (endedGroup == null) return;

            if (endedText != null) endedText.text = message ?? "";
            if (restartButton != null) restartButton.gameObject.SetActive(allowRestart);
            if (restartHint != null) restartHint.SetActive(allowRestart);

            endedGroup.gameObject.SetActive(true);
            endedGroup.alpha = 0f;
            _endedAlphaTarget = 1f;
            SetInteractable(endedGroup, true);
        }

        /// <summary>ENDED の表示を消す。</summary>
        public void HideEnded()
        {
            if (endedGroup == null) return;

            _endedAlphaTarget = 0f;
            endedGroup.alpha = 0f;
            SetInteractable(endedGroup, false);
            endedGroup.gameObject.SetActive(false);
        }

        /// <summary>すべての表示を初期状態（何も出ていない）へ戻す。</summary>
        public void ResetAll()
        {
            SetSubtitle("");
            SetAlpha(subtitleGroup, 0f);

            _cornerAlphaTarget = 0f;
            SetAlpha(cornerGroup, 0f);
            SetInteractable(cornerGroup, false);

            _toastAlphaTarget = 0f;
            _toastRemaining = 0f;
            SetAlpha(toastGroup, 0f);

            HideResult();
            HideEnded();
            HideInfoPopup();
            HideSettingsPopup();
        }

        private void Awake()
        {
            if (goodRect != null) _goodRestPosition = goodRect.anchoredPosition;
            if (retryButton != null) _retryRestScale = retryButton.transform.localScale;
            if (endButton != null) _endRestScale = endButton.transform.localScale;

            AddListener(retryButton, OnRetryClicked);
            AddListener(endButton, OnEndClicked);
            AddListener(restartButton, OnRestartClicked);
            AddListener(adjustButton, OnAdjustClicked);
            AddListener(muteButton, OnMuteClicked);
            AddListener(experienceButton, OnExperienceClicked);
            AddListener(infoButton, OnInfoClicked);
            AddListener(infoPopupCloseButton, HideInfoPopup);
            AddListener(infoPopupBackdropButton, HideInfoPopup);
            AddListener(settingsPopupCloseButton, HideSettingsPopup);
            AddListener(settingsPopupBackdropButton, HideSettingsPopup);
            AddListener(settingsResetButton, OnSettingsResetClicked);
            AddListener(micPrevButton, OnMicPrevClicked);
            AddListener(micNextButton, OnMicNextClicked);
            AddListener(outputPrevButton, OnOutputPrevClicked);
            AddListener(outputNextButton, OnOutputNextClicked);
            AddSliderListener(vadThresholdSlider, OnAnySettingsSliderChanged);
            AddSliderListener(screamDurationSlider, OnAnySettingsSliderChanged);
            AddSliderListener(loudRmsSlider, OnAnySettingsSliderChanged);
            AddSliderListener(bargeInGuardSlider, OnAnySettingsSliderChanged);

            // 字幕・お知らせは操作を受けないので、下の UI へのタップを遮らない。
            SetInteractable(subtitleGroup, false);
            SetInteractable(toastGroup, false);

            ResetAll();
            ApplySafeArea();
        }

        private void OnDestroy()
        {
            RemoveListener(retryButton, OnRetryClicked);
            RemoveListener(endButton, OnEndClicked);
            RemoveListener(restartButton, OnRestartClicked);
            RemoveListener(adjustButton, OnAdjustClicked);
            RemoveListener(muteButton, OnMuteClicked);
            RemoveListener(experienceButton, OnExperienceClicked);
            RemoveListener(infoButton, OnInfoClicked);
            RemoveListener(infoPopupCloseButton, HideInfoPopup);
            RemoveListener(infoPopupBackdropButton, HideInfoPopup);
            RemoveListener(settingsPopupCloseButton, HideSettingsPopup);
            RemoveListener(settingsPopupBackdropButton, HideSettingsPopup);
            RemoveListener(settingsResetButton, OnSettingsResetClicked);
            RemoveListener(micPrevButton, OnMicPrevClicked);
            RemoveListener(micNextButton, OnMicNextClicked);
            RemoveListener(outputPrevButton, OnOutputPrevClicked);
            RemoveListener(outputNextButton, OnOutputNextClicked);
            RemoveSliderListener(vadThresholdSlider, OnAnySettingsSliderChanged);
            RemoveSliderListener(screamDurationSlider, OnAnySettingsSliderChanged);
            RemoveSliderListener(loudRmsSlider, OnAnySettingsSliderChanged);
            RemoveSliderListener(bargeInGuardSlider, OnAnySettingsSliderChanged);
        }

        private void Update()
        {
            float deltaTime = Time.unscaledDeltaTime;
            float step = fadeSeconds > 0f ? deltaTime / fadeSeconds : 1f;

            if (_toastRemaining > 0f)
            {
                _toastRemaining -= deltaTime;
                if (_toastRemaining <= 0f) _toastAlphaTarget = 0f;
            }

            Fade(subtitleGroup, _subtitleAlphaTarget, step);
            Fade(cornerGroup, _cornerAlphaTarget, step);
            Fade(toastGroup, _toastAlphaTarget, step);
            if (endedGroup != null && endedGroup.gameObject.activeSelf) Fade(endedGroup, _endedAlphaTarget, step);
            if (infoPopupGroup != null && infoPopupGroup.gameObject.activeSelf) Fade(infoPopupGroup, _infoPopupAlphaTarget, step);
            if (settingsPopupGroup != null && settingsPopupGroup.gameObject.activeSelf) Fade(settingsPopupGroup, _settingsPopupAlphaTarget, step);

            if (_resultPlaying)
            {
                _resultTime += deltaTime;
                ApplyResult();
            }

            ApplySafeArea();
        }

        private void ApplyResult()
        {
            float slide = _resultPlaying
                ? (goodSlideSeconds > 0f ? Mathf.Clamp01(_resultTime / goodSlideSeconds) : 1f)
                : 0f;

            if (goodRect != null)
            {
                float x = Mathf.Lerp(_goodStartX, _goodRestPosition.x, Easing.EaseOutCubic(slide));
                goodRect.anchoredPosition = _resultPlaying
                    ? new Vector2(x, _goodRestPosition.y)
                    : _goodRestPosition;
            }

            if (goodGroup != null)
            {
                // スライドの前半でフェードインを終える。
                goodGroup.alpha = Mathf.Clamp01(slide * 2f);
                SetInteractable(goodGroup, false);
            }

            float firstButtonTime = goodSlideSeconds + buttonDelaySeconds;
            ApplySpringButton(retryButton, _retryRestScale, firstButtonTime);
            ApplySpringButton(endButton, _endRestScale, firstButtonTime + buttonStaggerSeconds);
        }

        private void ApplySpringButton(Button button, Vector3 restScale, float startTime)
        {
            if (button == null) return;

            float t = 0f;
            if (_resultPlaying)
            {
                t = springSeconds > 0f ? Mathf.Clamp01((_resultTime - startTime) / springSeconds) : 1f;
                if (_resultTime < startTime) t = 0f;
            }

            bool visible = _resultPlaying && t > 0f;
            float scale = visible ? Easing.Spring(t, springDamping, springOscillations) : 0f;
            button.transform.localScale = restScale * Mathf.Max(scale, 0f);

            // 出現し始めたらすぐ押せるようにする（揺れている間も押せる）。
            button.interactable = visible;
            if (button.targetGraphic != null) button.targetGraphic.raycastTarget = visible;
        }

        private void ApplySafeArea()
        {
            if (safeArea == null) return;

            Rect area = Screen.safeArea;
            var screenSize = new Vector2Int(Screen.width, Screen.height);
            if (area == _appliedSafeArea && screenSize == _appliedScreenSize) return;
            if (screenSize.x <= 0 || screenSize.y <= 0) return;

            _appliedSafeArea = area;
            _appliedScreenSize = screenSize;

            safeArea.anchorMin = new Vector2(area.xMin / screenSize.x, area.yMin / screenSize.y);
            safeArea.anchorMax = new Vector2(area.xMax / screenSize.x, area.yMax / screenSize.y);
            safeArea.offsetMin = Vector2.zero;
            safeArea.offsetMax = Vector2.zero;
        }

        private void OnRetryClicked() => RetryClicked?.Invoke();
        private void OnEndClicked() => EndClicked?.Invoke();
        private void OnRestartClicked() => RestartClicked?.Invoke();
        private void OnAdjustClicked() => CornerButtonClicked?.Invoke(CornerButton.Adjust);
        private void OnMuteClicked() => CornerButtonClicked?.Invoke(CornerButton.Mute);
        private void OnExperienceClicked() => CornerButtonClicked?.Invoke(CornerButton.Experience);
        private void OnInfoClicked() => CornerButtonClicked?.Invoke(CornerButton.Info);
        private void OnSettingsResetClicked() => SettingsResetClicked?.Invoke();
        private void OnMicPrevClicked() => MicDeviceStepClicked?.Invoke(-1);
        private void OnMicNextClicked() => MicDeviceStepClicked?.Invoke(1);
        private void OnOutputPrevClicked() => OutputModeStepClicked?.Invoke(-1);
        private void OnOutputNextClicked() => OutputModeStepClicked?.Invoke(1);

        private void OnAnySettingsSliderChanged(float _)
        {
            if (_suppressSliderEvents) return;

            float vad = vadThresholdSlider != null ? vadThresholdSlider.value : 0.015f;
            float sec = screamDurationSlider != null ? screamDurationSlider.value : 3.0f;
            float loud = loudRmsSlider != null ? loudRmsSlider.value : 0.25f;
            float guard = bargeInGuardSlider != null ? bargeInGuardSlider.value : 3.0f;

            UpdateSettingsLabels(vad, sec, loud, guard);
            SettingsChanged?.Invoke(vad, sec, loud, guard);
        }

        private void UpdateSettingsLabels(float vad, float sec, float loud, float guard)
        {
            if (vadThresholdValueText != null) vadThresholdValueText.text = $"{vad:F3}";
            if (screamDurationValueText != null) screamDurationValueText.text = $"{sec:F1} 秒";
            if (loudRmsValueText != null) loudRmsValueText.text = $"{loud:F2}";
            if (bargeInGuardValueText != null) bargeInGuardValueText.text = $"{guard:F1}x";
            if (settingsSummaryText != null)
            {
                settingsSummaryText.text = $"現在値: start={vad:F3} / sec={sec:F1} / ceil={loud:F2} / guard={guard:F1}x";
            }
        }

        private static void AddSliderListener(Slider slider, UnityEngine.Events.UnityAction<float> action)
        {
            if (slider != null) slider.onValueChanged.AddListener(action);
        }

        private static void RemoveSliderListener(Slider slider, UnityEngine.Events.UnityAction<float> action)
        {
            if (slider != null) slider.onValueChanged.RemoveListener(action);
        }

        private static void AddListener(Button button, UnityEngine.Events.UnityAction action)
        {
            if (button != null) button.onClick.AddListener(action);
        }

        private static void RemoveListener(Button button, UnityEngine.Events.UnityAction action)
        {
            if (button != null) button.onClick.RemoveListener(action);
        }

        private static void Fade(CanvasGroup group, float target, float step)
        {
            if (group == null || Mathf.Approximately(group.alpha, target)) return;
            group.alpha = Mathf.MoveTowards(group.alpha, target, step);
        }

        private static void SetAlpha(CanvasGroup group, float alpha)
        {
            if (group != null) group.alpha = alpha;
        }

        private static void SetInteractable(CanvasGroup group, bool interactable)
        {
            if (group == null) return;
            group.interactable = interactable;
            group.blocksRaycasts = interactable;
        }

        private void OnValidate()
        {
            fadeSeconds = Mathf.Max(fadeSeconds, 0f);
            goodSlideSeconds = Mathf.Max(goodSlideSeconds, 0f);
            buttonDelaySeconds = Mathf.Max(buttonDelaySeconds, 0f);
            buttonStaggerSeconds = Mathf.Max(buttonStaggerSeconds, 0f);
            springSeconds = Mathf.Max(springSeconds, 0f);
        }
    }
}
