using System.Collections.Generic;
using ANi.Session;
using NUnit.Framework;

namespace ANi.Tests
{
    /// <summary>
    /// セッションの 6 状態遷移と内部達成度を、決定的な入力列で確認する（docs/SPEC.md FE-P0-3 の合格条件）。
    /// </summary>
    public sealed class SessionStateMachineTests
    {
        private const float Dt = 0.01f;
        private const float VadStart = 0.015f;
        private const float Ambient = 0.005f;
        private const float NormalVoice = 0.04f;
        private const float LoudVoice = 0.12f;
        private const float Shout = 0.30f;

        private SessionSettings _settings;
        private SessionStateMachine _machine;
        private List<string> _transitions;

        [SetUp]
        public void SetUp()
        {
            _settings = new SessionSettings();
            _machine = new SessionStateMachine(_settings);
            _transitions = new List<string>();
            _machine.StateChanged += (previous, next) => _transitions.Add($"{previous}>{next}");
            _machine.Restart();
            _transitions.Clear();
        }

        private static SessionInput Voice(float rms, bool audioPlaying = false, bool lineBusy = false)
        {
            return new SessionInput
            {
                DeltaTime = Dt,
                IsSpeaking = true,
                Rms = rms,
                VadStartThresholdRms = VadStart,
                AudioPlaying = audioPlaying,
                LineBusy = lineBusy,
            };
        }

        private static SessionInput Silence(bool audioPlaying = false, bool lineBusy = false, float rms = Ambient)
        {
            return new SessionInput
            {
                DeltaTime = Dt,
                IsSpeaking = false,
                Rms = rms,
                VadStartThresholdRms = VadStart,
                AudioPlaying = audioPlaying,
                LineBusy = lineBusy,
            };
        }

        /// <summary>同じ入力を <paramref name="seconds"/> 秒ぶん流す。</summary>
        private void Feed(SessionInput input, float seconds)
        {
            int frames = (int)System.Math.Round(seconds / Dt);
            for (int i = 0; i < frames; i++) _machine.Tick(input);
        }

        /// <summary>条件が満たされるまで同じ入力を流し、かかった秒数を返す。満たされなければ -1。</summary>
        private float FeedUntil(SessionInput input, System.Func<bool> condition, float maxSeconds = 30f)
        {
            int frames = (int)System.Math.Round(maxSeconds / Dt);
            for (int i = 1; i <= frames; i++)
            {
                _machine.Tick(input);
                if (condition()) return i * Dt;
            }

            return -1f;
        }

        private void GoToTaunt()
        {
            Feed(Silence(), _settings.introDelaySeconds + _settings.entranceSeconds + 0.05f);
            Assert.AreEqual(SessionState.Taunt, _machine.State);
        }

        private void GoToImpact()
        {
            GoToTaunt();
            _machine.Tick(Voice(NormalVoice));
            Assert.AreEqual(SessionState.Impact, _machine.State);
        }

        private void GoToCry()
        {
            GoToImpact();
            Feed(Voice(Shout), _settings.secondsToFullAtCeiling + 0.1f);
            Feed(Silence(), _settings.speechEndGraceSeconds + 0.05f);
            Assert.AreEqual(SessionState.Cry, _machine.State);
        }

        private void GoToResult()
        {
            GoToCry();
            Feed(Silence(), _settings.cryMinSeconds + 0.05f);
            Assert.AreEqual(SessionState.Result, _machine.State);
        }

        // ---- 全体の流れ ----

        [Test]
        public void StartsInIntro_WithZeroProgress()
        {
            Assert.AreEqual(SessionState.Intro, _machine.State);
            Assert.AreEqual(0f, _machine.Progress);
            Assert.IsFalse(_machine.IsCleared);
            Assert.AreEqual(ImpactStage.None, _machine.Stage);
        }

        [Test]
        public void FullFlow_PassesThroughAllSixStatesInOrder()
        {
            GoToResult();
            Assert.IsTrue(_machine.End());

            CollectionAssert.AreEqual(
                new[] { "Intro>Taunt", "Taunt>Impact", "Impact>Cry", "Cry>Result", "Result>Ended" },
                _transitions);
        }

        [Test]
        public void Intro_MovesToTauntAfterDelayPlusEntrance()
        {
            float seconds = FeedUntil(Silence(), () => _machine.State == SessionState.Taunt);
            Assert.AreEqual(_settings.introDelaySeconds + _settings.entranceSeconds, seconds, Dt * 1.5f);
        }

        [Test]
        public void Intro_IgnoresVoice()
        {
            Feed(Voice(Shout), _settings.introDelaySeconds + _settings.entranceSeconds - 0.05f);
            Assert.AreEqual(SessionState.Intro, _machine.State);
            Assert.AreEqual(0f, _machine.Progress);
        }

        // ---- TAUNT: Audio Barge-in ----

        [Test]
        public void Taunt_WithoutVoice_StaysInTaunt()
        {
            GoToTaunt();
            Feed(Silence(), 10f);
            Assert.AreEqual(SessionState.Taunt, _machine.State);
        }

        [Test]
        public void Taunt_VoiceWhileAvatarIsSilent_BargesInImmediately()
        {
            GoToTaunt();
            _machine.Tick(Voice(NormalVoice));
            Assert.AreEqual(SessionState.Impact, _machine.State);
        }

        [Test]
        public void Taunt_SpeakerEchoBelowBoostedThreshold_DoesNotBargeIn()
        {
            GoToTaunt();
            // 再生中は VAD 開始閾値 × 倍率 が必要。それ未満の音（スピーカーの回り込み）では割り込まない。
            float echo = VadStart * _settings.bargeInPlaybackThresholdMultiplier * 0.8f;
            Feed(Voice(echo, audioPlaying: true), 3f);
            Assert.AreEqual(SessionState.Taunt, _machine.State);
        }

        [Test]
        public void Taunt_LoudVoiceDuringPlayback_BargesInAfterConfirmTime()
        {
            GoToTaunt();
            float voice = VadStart * _settings.bargeInPlaybackThresholdMultiplier * 1.5f;
            float seconds = FeedUntil(Voice(voice, audioPlaying: true), () => _machine.State == SessionState.Impact);
            Assert.AreEqual(_settings.bargeInPlaybackConfirmSeconds, seconds, Dt * 1.5f);
        }

        [Test]
        public void Taunt_BriefSpikeDuringPlayback_DoesNotBargeIn()
        {
            GoToTaunt();
            float voice = VadStart * _settings.bargeInPlaybackThresholdMultiplier * 1.5f;
            Feed(Voice(voice, audioPlaying: true), _settings.bargeInPlaybackConfirmSeconds * 0.5f);
            Feed(Silence(audioPlaying: true), 0.5f);
            Assert.AreEqual(SessionState.Taunt, _machine.State);
        }

        [Test]
        public void Taunt_BoostedThresholdLingersBrieflyAfterPlaybackStops()
        {
            GoToTaunt();
            float echo = VadStart * _settings.bargeInPlaybackThresholdMultiplier * 0.8f;
            Feed(Voice(echo, audioPlaying: true), 0.5f);

            // 再生が止まった直後（残響が残る時間）はまだ補正が効いている。
            Feed(Voice(echo), _settings.bargeInPlaybackTailSeconds * 0.5f);
            Assert.AreEqual(SessionState.Taunt, _machine.State);

            // 補正が切れたあとは通常の閾値で割り込める。
            Feed(Voice(echo), _settings.bargeInPlaybackTailSeconds);
            Assert.AreEqual(SessionState.Impact, _machine.State);
        }

        [Test]
        public void Taunt_VadHangoverBelowStartThreshold_DoesNotBargeIn()
        {
            GoToTaunt();
            // VAD が発声中のままでも、音量が開始閾値を下回っていれば割り込みにしない。
            Feed(Voice(VadStart * 0.8f), 2f);
            Assert.AreEqual(SessionState.Taunt, _machine.State);
        }

        // ---- IMPACT: 内部達成度 ----

        [Test]
        public void Impact_NormalVoice_ReachesFullProgressInTwoToThreeSeconds()
        {
            GoToImpact();
            float seconds = FeedUntil(Voice(NormalVoice), () => _machine.IsCleared);
            Assert.That(seconds, Is.InRange(2f, 3f));
            Assert.AreEqual(1f, _machine.Progress, 1e-4f);
        }

        [Test]
        public void Impact_LouderVoice_ReachesFullProgressFaster()
        {
            GoToImpact();
            float normal = FeedUntil(Voice(NormalVoice), () => _machine.IsCleared);

            SetUp();
            GoToImpact();
            float loud = FeedUntil(Voice(LoudVoice), () => _machine.IsCleared);

            SetUp();
            GoToImpact();
            float shout = FeedUntil(Voice(Shout), () => _machine.IsCleared);

            Assert.Less(loud, normal);
            Assert.Less(shout, loud);
            Assert.AreEqual(_settings.secondsToFullAtCeiling, shout, 0.05f);
        }

        [Test]
        public void Impact_ProgressNeverExceedsOne()
        {
            GoToImpact();
            Feed(Voice(Shout), 5f);
            Assert.AreEqual(1f, _machine.Progress);
        }

        [Test]
        public void Impact_ShortBurst_DoesNotClear_AndReturnsToTaunt()
        {
            GoToImpact();
            // 単発音: 0.3 秒だけ大きな音。
            Feed(Voice(Shout), 0.3f);
            Assert.IsFalse(_machine.IsCleared);
            Assert.Less(_machine.Progress, 0.5f);

            Feed(Silence(), _settings.speechEndGraceSeconds + 0.05f);
            Assert.AreEqual(SessionState.Taunt, _machine.State);
            Assert.AreEqual(1, _machine.FailedAttempts);
        }

        [Test]
        public void Impact_StaysInImpactDuringGrace_AndSpeechResumesAccumulation()
        {
            GoToImpact();
            Feed(Voice(NormalVoice), 1f);
            float before = _machine.Progress;

            Feed(Silence(), _settings.speechEndGraceSeconds * 0.5f);
            Assert.AreEqual(SessionState.Impact, _machine.State);
            Assert.AreEqual(before, _machine.Progress, 1e-5f, "猶予中は達成度を保持する");

            Feed(Voice(NormalVoice), 0.5f);
            Assert.AreEqual(SessionState.Impact, _machine.State);
            Assert.Greater(_machine.Progress, before);
        }

        [Test]
        public void Impact_Cleared_MovesToCryOnlyAfterSpeechEndsPlusGrace()
        {
            GoToImpact();
            Feed(Voice(Shout), _settings.secondsToFullAtCeiling + 0.2f);
            Assert.IsTrue(_machine.IsCleared);
            Assert.AreEqual(SessionState.Impact, _machine.State, "発声が続いている間は IMPACT のまま");

            float seconds = FeedUntil(Silence(), () => _machine.State == SessionState.Cry);
            Assert.AreEqual(_settings.speechEndGraceSeconds, seconds, Dt * 1.5f);
        }

        [Test]
        public void Impact_Cleared_ForcedToCryWhenSpeechNeverEnds()
        {
            GoToImpact();
            float seconds = FeedUntil(Voice(Shout), () => _machine.State == SessionState.Cry);
            Assert.AreEqual(_settings.secondsToFullAtCeiling + _settings.maxSecondsAfterClear, seconds, 0.1f);
        }

        [Test]
        public void Impact_ForcedCryCanBeDisabled()
        {
            _settings.maxSecondsAfterClear = 0f;
            GoToImpact();
            Feed(Voice(Shout), 25f);
            Assert.AreEqual(SessionState.Impact, _machine.State);
        }

        [Test]
        public void Impact_StageGoesFromSurprisedToWind_AndNeverBack()
        {
            GoToImpact();
            Assert.AreEqual(ImpactStage.Surprised, _machine.Stage);

            FeedUntil(Voice(NormalVoice), () => _machine.Stage == ImpactStage.Wind);
            Assert.AreEqual(_settings.windStageProgress, _machine.Progress, 0.02f);

            Feed(Voice(NormalVoice), 0.5f);
            Feed(Silence(), _settings.speechEndGraceSeconds * 0.5f);
            Assert.AreEqual(ImpactStage.Wind, _machine.Stage);
        }

        [Test]
        public void Impact_VoiceIntensityFollowsLoudness_AndIsZeroWhenSilent()
        {
            GoToImpact();
            _machine.Tick(Voice(NormalVoice));
            float normal = _machine.VoiceIntensity;
            _machine.Tick(Voice(Shout));
            float shout = _machine.VoiceIntensity;
            _machine.Tick(Silence());

            Assert.That(normal, Is.InRange(0.1f, 0.6f));
            Assert.AreEqual(1f, shout, 1e-4f);
            Assert.AreEqual(0f, _machine.VoiceIntensity);
            Assert.IsFalse(_machine.IsVoiceActive);
        }

        [Test]
        public void Retry_AfterFailedAttempt_KeepsProgressWithSlowDecay_AndAccumulatesFurther()
        {
            GoToImpact();
            Feed(Voice(NormalVoice), 1.5f);
            float reached = _machine.Progress;
            Feed(Silence(), _settings.speechEndGraceSeconds + 0.05f);
            Assert.AreEqual(SessionState.Taunt, _machine.State);

            // TAUNT に戻っている間はゆっくり減る（すぐには 0 にならない）。
            Feed(Silence(), 1f);
            Assert.Less(_machine.Progress, reached);
            Assert.Greater(_machine.Progress, reached - 0.1f);

            // 再発声で続きから加算され、残りぶんだけで達成できる。
            float kept = _machine.Progress;
            _machine.Tick(Voice(NormalVoice));
            Assert.AreEqual(SessionState.Impact, _machine.State);
            Assert.AreEqual(ImpactStage.Wind, _machine.Stage, "達成度が残っていれば強風段階から再開する");
            float seconds = FeedUntil(Voice(NormalVoice), () => _machine.IsCleared);
            Assert.Less(seconds, 2f);
            Assert.Greater(kept, 0.3f);
        }

        [Test]
        public void ProgressRate_IsWeakerBelowIntensityFloor()
        {
            float atFloor = _machine.ComputeProgressRate(_settings.intensityFloorRms);
            float half = _machine.ComputeProgressRate(_settings.intensityFloorRms * 0.5f);

            Assert.AreEqual(1f / _settings.secondsToFullAtFloor, atFloor, 1e-5f);
            Assert.AreEqual(atFloor * 0.5f, half, 1e-5f);
            Assert.AreEqual(0f, _machine.ComputeProgressRate(0f));
        }

        [Test]
        public void Intensity_IsLogarithmicBetweenFloorAndCeiling()
        {
            float middle = (float)System.Math.Sqrt(_settings.intensityFloorRms * _settings.intensityCeilingRms);

            Assert.AreEqual(0f, _machine.ComputeIntensity(_settings.intensityFloorRms));
            Assert.AreEqual(1f, _machine.ComputeIntensity(_settings.intensityCeilingRms));
            Assert.AreEqual(0.5f, _machine.ComputeIntensity(middle), 1e-4f);
            Assert.AreEqual(1f, _machine.ComputeIntensity(1f));
        }

        // ---- CRY / RESULT / ENDED: マイクでは再トリガーしない ----

        [Test]
        public void Cry_IgnoresVoice_AndWaitsForLineToFinish()
        {
            GoToCry();
            float progress = _machine.Progress;

            // 泣き声の再生中に大きな音が入っても IMPACT へは行かない。
            Feed(Voice(Shout, audioPlaying: true, lineBusy: true), _settings.cryMinSeconds + 1f);
            Assert.AreEqual(SessionState.Cry, _machine.State);
            Assert.AreEqual(progress, _machine.Progress);

            _machine.Tick(Voice(Shout));
            Assert.AreEqual(SessionState.Result, _machine.State);
        }

        [Test]
        public void Cry_WithoutAnyLine_FinishesAfterMinimumSeconds()
        {
            GoToCry();
            float alreadyInCry = _machine.StateSeconds;
            float seconds = FeedUntil(Silence(), () => _machine.State == SessionState.Result);
            Assert.AreEqual(_settings.cryMinSeconds, alreadyInCry + seconds, Dt * 1.5f);
        }

        [Test]
        public void Cry_LongLine_IsCutAtMaximumSeconds()
        {
            GoToCry();
            float alreadyInCry = _machine.StateSeconds;
            float seconds = FeedUntil(Silence(lineBusy: true), () => _machine.State == SessionState.Result);
            Assert.AreEqual(_settings.cryMaxSeconds, alreadyInCry + seconds, Dt * 1.5f);
        }

        [Test]
        public void Result_IgnoresVoice()
        {
            GoToResult();
            Feed(Voice(Shout), 5f);
            Assert.AreEqual(SessionState.Result, _machine.State);
        }

        [Test]
        public void Result_Retry_ResetsProgressAndReturnsToTaunt()
        {
            GoToResult();
            Assert.IsTrue(_machine.Retry());

            Assert.AreEqual(SessionState.Taunt, _machine.State);
            Assert.AreEqual(0f, _machine.Progress);
            Assert.IsFalse(_machine.IsCleared);

            // 2 周目も最初と同じように進む（短い音ではクリアにならない）。
            _machine.Tick(Voice(NormalVoice));
            Assert.AreEqual(SessionState.Impact, _machine.State);
            Assert.AreEqual(ImpactStage.Surprised, _machine.Stage);
        }

        [Test]
        public void Ended_IgnoresVoiceAndButtons()
        {
            GoToResult();
            _machine.End();
            Feed(Voice(Shout), 5f);

            Assert.AreEqual(SessionState.Ended, _machine.State);
            Assert.IsFalse(_machine.Retry());
            Assert.IsFalse(_machine.End());
            Assert.AreEqual(SessionState.Ended, _machine.State);
        }

        [Test]
        public void RetryAndEnd_AreRejectedOutsideResult()
        {
            Assert.IsFalse(_machine.Retry());
            Assert.IsFalse(_machine.End());

            GoToImpact();
            Assert.IsFalse(_machine.Retry());
            Assert.IsFalse(_machine.End());
            Assert.AreEqual(SessionState.Impact, _machine.State);
        }

        [Test]
        public void Restart_FromEnded_BeginsAgainFromIntro()
        {
            GoToResult();
            _machine.End();
            _machine.Restart();

            Assert.AreEqual(SessionState.Intro, _machine.State);
            Assert.AreEqual(0f, _machine.Progress);
            Assert.IsFalse(_machine.IsCleared);
            Assert.AreEqual(0f, _machine.StateSeconds);
        }

        // ---- 設定の補正 ----

        [Test]
        public void Settings_Sanitize_FixesInvalidValues()
        {
            var settings = new SessionSettings
            {
                bargeInPlaybackThresholdMultiplier = 0.2f,
                intensityFloorRms = 0.1f,
                intensityCeilingRms = 0.05f,
                secondsToFullAtFloor = 1f,
                secondsToFullAtCeiling = 2f,
                clearThreshold = 3f,
                speechEndGraceSeconds = -1f,
            };

            settings.Sanitize();

            Assert.AreEqual(1f, settings.bargeInPlaybackThresholdMultiplier);
            Assert.Greater(settings.intensityCeilingRms, settings.intensityFloorRms);
            Assert.GreaterOrEqual(settings.secondsToFullAtFloor, settings.secondsToFullAtCeiling);
            Assert.AreEqual(1f, settings.clearThreshold);
            Assert.AreEqual(0f, settings.speechEndGraceSeconds);
        }

        [Test]
        public void NegativeDeltaTime_IsTreatedAsZero()
        {
            GoToImpact();
            var input = Voice(Shout);
            input.DeltaTime = -1f;
            _machine.Tick(input);

            Assert.AreEqual(0f, _machine.Progress);
            Assert.AreEqual(0f, _machine.StateSeconds);
        }
    }
}
