using ANi.Audio;
using NUnit.Framework;

namespace ANi.Tests
{
    /// <summary>
    /// ヒステリシス＋デバウンス付き VAD と連続発声秒数の振る舞いを、決定的な入力列で確認する。
    /// </summary>
    public sealed class VoiceActivityDetectorTests
    {
        private const float Dt = 0.01f;
        private const float Quiet = 0.002f;
        private const float Between = 0.012f; // 終了閾値と開始閾値の間
        private const float Loud = 0.1f;

        private static VadSettings Settings()
        {
            return new VadSettings
            {
                startThresholdRms = 0.015f,
                endThresholdRms = 0.010f,
                minVoicedSeconds = 0.10f,
                hangoverSeconds = 0.25f,
            };
        }

        /// <summary>同じ RMS を <paramref name="seconds"/> 秒ぶん流し、その間に起きた遷移回数を返す。</summary>
        private static void Feed(
            VoiceActivityDetector detector, VadSettings settings, float rms, float seconds,
            ref int started, ref int ended)
        {
            int frames = (int)System.Math.Round(seconds / Dt);
            for (int i = 0; i < frames; i++)
            {
                VadTransition transition = detector.Update(rms, Dt, settings);
                if (transition == VadTransition.SpeechStarted) started++;
                else if (transition == VadTransition.SpeechEnded) ended++;
            }
        }

        [Test]
        public void Silence_NeverStarts()
        {
            var detector = new VoiceActivityDetector();
            int started = 0, ended = 0;

            Feed(detector, Settings(), Quiet, 2f, ref started, ref ended);

            Assert.IsFalse(detector.IsSpeaking);
            Assert.AreEqual(0, started);
            Assert.AreEqual(0f, detector.VoicedSeconds);
        }

        [Test]
        public void ShortNoiseBursts_AreIgnored()
        {
            var detector = new VoiceActivityDetector();
            VadSettings settings = Settings();
            int started = 0, ended = 0;

            // minVoicedSeconds (0.10 s) に満たない 0.05 s の突発音を繰り返す。
            for (int i = 0; i < 10; i++)
            {
                Feed(detector, settings, Loud, 0.05f, ref started, ref ended);
                Feed(detector, settings, Quiet, 0.05f, ref started, ref ended);
            }

            Assert.AreEqual(0, started);
            Assert.AreEqual(0, ended);
            Assert.IsFalse(detector.IsSpeaking);
        }

        [Test]
        public void SustainedVoice_StartsOnceAndCountsDuration()
        {
            var detector = new VoiceActivityDetector();
            int started = 0, ended = 0;

            Feed(detector, Settings(), Loud, 1.5f, ref started, ref ended);

            Assert.IsTrue(detector.IsSpeaking);
            Assert.AreEqual(1, started);
            Assert.AreEqual(0, ended);
            // 開始確定までの待ち時間も発声時間に含める。
            Assert.AreEqual(1.5f, detector.VoicedSeconds, 0.02f);
        }

        [Test]
        public void LevelBetweenThresholds_DoesNotStartButKeepsSpeaking()
        {
            var detector = new VoiceActivityDetector();
            VadSettings settings = Settings();
            int started = 0, ended = 0;

            Feed(detector, settings, Between, 1f, ref started, ref ended);
            Assert.AreEqual(0, started, "開始閾値未満では始まらない");

            Feed(detector, settings, Loud, 0.5f, ref started, ref ended);
            Feed(detector, settings, Between, 1f, ref started, ref ended);

            Assert.AreEqual(1, started);
            Assert.AreEqual(0, ended, "終了閾値以上なら発声を維持する");
            Assert.IsTrue(detector.IsSpeaking);
            Assert.AreEqual(1.5f, detector.VoicedSeconds, 0.02f);
        }

        [Test]
        public void ShortDip_DoesNotSplitUtterance()
        {
            var detector = new VoiceActivityDetector();
            VadSettings settings = Settings();
            int started = 0, ended = 0;

            Feed(detector, settings, Loud, 0.5f, ref started, ref ended);
            Feed(detector, settings, Quiet, 0.10f, ref started, ref ended); // hangover (0.25 s) 未満の息継ぎ
            Feed(detector, settings, Loud, 0.5f, ref started, ref ended);

            Assert.AreEqual(1, started);
            Assert.AreEqual(0, ended);
            Assert.IsTrue(detector.IsSpeaking);
            // 途切れも同じ発声に含めるので、実時間どおり 1.1 秒。
            Assert.AreEqual(1.1f, detector.VoicedSeconds, 0.02f);
        }

        [Test]
        public void SilenceBeyondHangover_EndsAndReportsDurationWithoutTail()
        {
            var detector = new VoiceActivityDetector();
            VadSettings settings = Settings();
            int started = 0, ended = 0;

            Feed(detector, settings, Loud, 2f, ref started, ref ended);
            Feed(detector, settings, Quiet, 1f, ref started, ref ended);

            Assert.AreEqual(1, started);
            Assert.AreEqual(1, ended);
            Assert.IsFalse(detector.IsSpeaking);
            Assert.AreEqual(0f, detector.VoicedSeconds);
            // 末尾の無音（hangover）は発声時間に含めない。
            Assert.AreEqual(2f, detector.LastUtteranceSeconds, 0.02f);
        }

        [Test]
        public void FlutterAroundThresholds_DoesNotChatter()
        {
            var detector = new VoiceActivityDetector();
            VadSettings settings = Settings();
            int started = 0, ended = 0;

            Feed(detector, settings, Loud, 0.5f, ref started, ref ended);
            // 発声中にフレームごとに閾値の上下を行き来しても、1 つの発声のまま。
            for (int i = 0; i < 100; i++)
            {
                float rms = i % 2 == 0 ? Quiet : Loud;
                VadTransition transition = detector.Update(rms, Dt, settings);
                if (transition == VadTransition.SpeechStarted) started++;
                else if (transition == VadTransition.SpeechEnded) ended++;
            }

            Assert.AreEqual(1, started);
            Assert.AreEqual(0, ended);
            Assert.IsTrue(detector.IsSpeaking);
        }

        [Test]
        public void EndThresholdAboveStart_IsTreatedAsEqual()
        {
            var detector = new VoiceActivityDetector();
            var settings = new VadSettings
            {
                startThresholdRms = 0.010f,
                endThresholdRms = 0.050f, // 設定ミス
                minVoicedSeconds = 0f,
                hangoverSeconds = 0.25f,
            };
            int started = 0, ended = 0;

            Feed(detector, settings, 0.02f, 1f, ref started, ref ended);

            Assert.AreEqual(1, started);
            Assert.AreEqual(0, ended, "開始直後に終了判定へ落ちて発振しない");
        }

        [Test]
        public void Reset_ClearsState()
        {
            var detector = new VoiceActivityDetector();
            VadSettings settings = Settings();
            int started = 0, ended = 0;
            Feed(detector, settings, Loud, 1f, ref started, ref ended);

            detector.Reset();

            Assert.IsFalse(detector.IsSpeaking);
            Assert.AreEqual(0f, detector.VoicedSeconds);
            Assert.AreEqual(0f, detector.LastUtteranceSeconds);
        }
    }
}
