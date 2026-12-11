using System;
using ANi.Avatar;
using NUnit.Framework;

namespace ANi.Tests
{
    /// <summary>
    /// プロシージャルモーション本体（<see cref="AvatarMotionModel"/>）が、気分ごとに意図した動きを作り、
    /// 髪の物理演算に渡せる「途切れない・発散しない」値を出し続けることを確認する。
    /// Live2D・Transform を使わず、数値だけで検証する。
    /// </summary>
    public sealed class AvatarMotionModelTests
    {
        private const float Frame = 1f / 60f;

        private AvatarMotionSettings _settings;
        private AvatarMotionModel _model;

        [SetUp]
        public void SetUp()
        {
            _settings = new AvatarMotionSettings();
            _model = new AvatarMotionModel(_settings, 12345u);
        }

        // ---- 全体の性質 ----

        [Test]
        public void EveryMood_StaysFiniteAndWithinParameterRanges()
        {
            foreach (AvatarMood mood in Enum.GetValues(typeof(AvatarMood)))
            {
                var stats = Run(mood, 20f, intensity: 1f, progress: 1f);

                // 書き込み側で範囲に丸めるが、そもそも大きくはみ出さない値を出していること。
                Assert.That(stats.HeadX.Min, Is.GreaterThan(-45f), mood + " HeadX");
                Assert.That(stats.HeadX.Max, Is.LessThan(45f), mood + " HeadX");
                Assert.That(stats.HeadZ.Min, Is.GreaterThan(-45f), mood + " HeadZ");
                Assert.That(stats.HeadZ.Max, Is.LessThan(45f), mood + " HeadZ");
                Assert.That(stats.BodyX.Min, Is.GreaterThan(-15f), mood + " BodyX");
                Assert.That(stats.BodyX.Max, Is.LessThan(15f), mood + " BodyX");
                Assert.IsTrue(stats.AllFinite, mood + " は NaN / 無限大を出さない");
            }
        }

        [Test]
        public void FullSession_NeverJumps_EvenWhenMoodChanges()
        {
            // 髪の物理演算は入力の急な飛びで暴れるので、気分が切り替わる瞬間も含めて 1 フレームの変化量を抑える。
            float maxHeadStep = 0f;
            float maxBodyStep = 0f;
            MotionPose previous = Step(AvatarMood.Taunt);

            void Play(AvatarMood mood, float seconds, float intensity, float progress)
            {
                for (int i = 0; i < seconds / Frame; i++)
                {
                    MotionPose pose = Step(mood, voiceActive: true, intensity: intensity, progress: progress);
                    maxHeadStep = Math.Max(maxHeadStep, Math.Abs(pose.HeadX - previous.HeadX));
                    maxHeadStep = Math.Max(maxHeadStep, Math.Abs(pose.HeadY - previous.HeadY));
                    maxHeadStep = Math.Max(maxHeadStep, Math.Abs(pose.HeadZ - previous.HeadZ));
                    maxBodyStep = Math.Max(maxBodyStep, Math.Abs(pose.BodyX - previous.BodyX));
                    maxBodyStep = Math.Max(maxBodyStep, Math.Abs(pose.BodyY - previous.BodyY));
                    maxBodyStep = Math.Max(maxBodyStep, Math.Abs(pose.BodyZ - previous.BodyZ));
                    previous = pose;
                }
            }

            Play(AvatarMood.Taunt, 4f, 0f, 0f);
            Play(AvatarMood.Surprised, 0.8f, 0.3f, 0.2f);
            Play(AvatarMood.Wind, 2.5f, 1f, 0.9f);
            Play(AvatarMood.Cry, 3f, 0f, 1f);
            Play(AvatarMood.Result, 4f, 0f, 1f);
            Play(AvatarMood.Taunt, 2f, 0f, 0f);
            Play(AvatarMood.Idle, 2f, 0f, 0f);

            // 顔の角度は ±30 の範囲。1 フレーム（1/60 秒）で 8 度を超える変化は「飛び」とみなす。
            Assert.Less(maxHeadStep, 8f, "顔の角度が 1 フレームで飛ばない");
            Assert.Less(maxBodyStep, 3f, "体の角度が 1 フレームで飛ばない");
        }

        [Test]
        public void SameSeedAndInputs_GiveIdenticalMotion()
        {
            var other = new AvatarMotionModel(new AvatarMotionSettings(), 12345u);
            for (int i = 0; i < 600; i++)
            {
                var input = new MotionInput { DeltaTime = Frame, Mood = AvatarMood.Taunt, Speech = 0.2f };
                MotionPose a = _model.Step(input);
                MotionPose b = other.Step(input);
                Assert.AreEqual(a.HeadX, b.HeadX);
                Assert.AreEqual(a.EyeBallX, b.EyeBallX);
                Assert.AreEqual(a.BrowLY, b.BrowLY);
            }
        }

        [Test]
        public void InvalidDeltaTime_IsIgnored_AndHugeDeltaTimeIsClamped()
        {
            MotionPose before = Step(AvatarMood.Taunt);

            MotionPose zero = _model.Step(new MotionInput { DeltaTime = 0f, Mood = AvatarMood.Cry });
            MotionPose negative = _model.Step(new MotionInput { DeltaTime = -1f, Mood = AvatarMood.Cry });
            MotionPose nan = _model.Step(new MotionInput { DeltaTime = float.NaN, Mood = AvatarMood.Cry });
            Assert.AreEqual(before.HeadX, zero.HeadX);
            Assert.AreEqual(before.HeadX, negative.HeadX);
            Assert.AreEqual(before.HeadX, nan.HeadX);
            Assert.AreEqual(AvatarMood.Taunt, _model.Mood, "進まなかったフレームでは気分も切り替えない");

            // アプリ復帰直後のような大きな dt でも、値が壊れない。
            MotionPose huge = _model.Step(new MotionInput
            {
                DeltaTime = 30f, Mood = AvatarMood.Wind, VoiceActive = true, VoiceIntensity = float.NaN, Progress = float.NaN,
                Speech = float.NaN,
            });
            Assert.IsFalse(float.IsNaN(huge.HeadX) || float.IsNaN(huge.Tears) || float.IsNaN(huge.PhysicsWind));
            Assert.That(Math.Abs(huge.HeadX), Is.LessThan(45f));
        }

        [Test]
        public void ZeroStrength_KeepsThePoseButStopsTheMotion()
        {
            _settings.strength = 0f;
            Run(AvatarMood.Taunt, 2f);
            var stats = Run(AvatarMood.Taunt, 10f);

            Assert.Less(stats.HeadX.Range, 1e-3f);
            Assert.Less(stats.HeadZ.Range, 1e-3f);
            Assert.Less(stats.BodyX.Range, 1e-3f);
            Assert.AreEqual(_settings.tauntPose.headZ, stats.HeadZ.Mean, 1e-2f, "基本ポーズは残る");
            Assert.AreEqual(_settings.tauntPose.arm, stats.Arm.Mean, 1e-3f);
        }

        [Test]
        public void MissingNestedSettings_AreFilledWithDefaults()
        {
            _settings.wind = null;
            _settings.cryPose = null;
            _settings.springs = null;

            Assert.DoesNotThrow(() => Run(AvatarMood.Cry, 1f));
            Assert.IsNotNull(_settings.wind);
            Assert.IsNotNull(_settings.cryPose);
        }

        // ---- 煽り待機 ----

        [Test]
        public void Taunt_KeepsHeadAndBodyMoving_SoHairPhysicsStaysAlive()
        {
            var stats = Run(AvatarMood.Taunt, 30f);

            // 物理演算の入力（顔 X/Z・体 X/Z）が動き続けていること。
            Assert.Greater(stats.HeadX.Range, 8f, "顔の左右");
            Assert.Greater(stats.HeadZ.Range, 8f, "首の傾げ");
            Assert.Greater(stats.BodyX.Range, 4f, "体の左右");
            Assert.Greater(stats.BodyZ.Range, 3f, "体の傾き");
        }

        [Test]
        public void Taunt_HairBreeze_KeepsFlutteringGently()
        {
            var stats = Run(AvatarMood.Taunt, 20f);
            float limit = _settings.sway.hairBreeze * _settings.tauntPose.sway * 1.1f;

            Assert.Greater(stats.PhysicsWind.Range, _settings.sway.hairBreeze * 0.5f, "髪へのそよ風が揺らぎ続ける");
            Assert.That(stats.PhysicsWind.Min, Is.GreaterThanOrEqualTo(-limit));
            Assert.That(stats.PhysicsWind.Max, Is.LessThanOrEqualTo(limit));
            Assert.AreEqual(0f, stats.PhysicsWind.Mean, limit * 0.5f, "片側へ寄り続けない");
        }

        [Test]
        public void Taunt_HairBreeze_CanBeTurnedOff()
        {
            _settings.sway.hairBreeze = 0f;
            var stats = Run(AvatarMood.Taunt, 10f);

            Assert.AreEqual(0f, stats.PhysicsWind.Min, 1e-6f);
            Assert.AreEqual(0f, stats.PhysicsWind.Max, 1e-6f);
        }

        [Test]
        public void Taunt_MovesGazeAndBrows_AndRaisesTheTauntArm()
        {
            var stats = Run(AvatarMood.Taunt, 30f);

            Assert.Greater(stats.EyeBallX.Range, 0.5f, "時々よそ見をする");
            Assert.Greater(stats.BrowLY.Range, 0.3f, "眉がピクッと動く");
            Assert.Greater(stats.BrowLY.Mean, stats.BrowRY.Mean + 0.3f, "片眉を上げた表情");
            Assert.AreEqual(1f, stats.Arm.Mean, 1e-3f, "煽り腕は上げたまま（差分の切り替えなので中間値にしない）");
            Assert.Greater(stats.MouthForm.Mean, 0.9f, "ニヤリ");
        }

        [Test]
        public void Taunt_ArmBeat_OnlyMovesTheArmWhenEnabled()
        {
            _settings.taunt.armBeatAmount = 0.3f;
            var stats = Run(AvatarMood.Taunt, 10f);

            Assert.Less(stats.Arm.Min, 0.75f);
            Assert.LessOrEqual(stats.Arm.Max, 1.0001f);
        }

        [Test]
        public void Speech_MakesHeadAndBrowsBounce()
        {
            Run(AvatarMood.Taunt, 2f);
            var silent = Run(AvatarMood.Taunt, 6f, speech: 0f);

            SetUp();
            Run(AvatarMood.Taunt, 2f);
            var speaking = Run(AvatarMood.Taunt, 6f, speech: 0.8f);

            Assert.Less(speaking.HeadY.Mean, silent.HeadY.Mean - 2f, "声に合わせて顔が沈む");
            Assert.Greater(speaking.BrowRY.Mean, silent.BrowRY.Mean + 0.15f, "声に合わせて眉が上がる");
        }

        // ---- 驚き ----

        [Test]
        public void Surprised_JerksUpAndSideways_ThenSettles()
        {
            Run(AvatarMood.Taunt, 3f);
            MotionPose before = _model.Pose;
            var jolt = Run(AvatarMood.Surprised, 0.5f);

            Assert.Greater(jolt.HeadY.Max, _settings.surprisedPose.headY + 6f, "ビクッと顔が跳ね上がる");
            Assert.Greater(jolt.BodyY.Max, _settings.surprisedPose.bodyY + 3f, "体が引く");
            Assert.Greater(Math.Max(Math.Abs(jolt.HeadZ.Max - before.HeadZ), Math.Abs(jolt.HeadZ.Min - before.HeadZ)), 4f,
                "首が横へ振れる（髪とツインテールを跳ねさせる）");
            Assert.Greater(jolt.EyeLOpen.Max, 1.3f, "目を見開く");
            Assert.Greater(jolt.BrowLY.Max, 0.9f, "眉を跳ね上げる");
            Assert.Greater(jolt.MouthOpen.Max, 0.5f, "口が開く");
            Assert.Less(jolt.Arm.Min, 0.2f, "煽り腕を下ろす");

            var settled = Run(AvatarMood.Surprised, 4f);
            Assert.AreEqual(_settings.surprisedPose.headY, _model.Pose.HeadY, 2.5f, "余韻のあとは基本ポーズ付近に収まる");
            Assert.That(settled.EyeBallX.Range, Is.LessThan(0.2f), "視線はプレイヤーへ釘付け");
        }

        // ---- 強風 ----

        [Test]
        public void Wind_LeanFollowsVoiceIntensity()
        {
            Run(AvatarMood.Wind, 1.5f, intensity: 0f);
            var quiet = Run(AvatarMood.Wind, 6f, intensity: 0f);
            float quietLevel = _model.WindLevel;

            SetUp();
            Run(AvatarMood.Wind, 1.5f, intensity: 1f);
            var loud = Run(AvatarMood.Wind, 6f, intensity: 1f);
            float loudLevel = _model.WindLevel;

            Assert.AreEqual(_settings.wind.minimumLevel, quietLevel, 0.02f, "小さな声でも最低限の風は吹く");
            Assert.AreEqual(1f, loudLevel, 0.02f);

            // 既定では首・体が負の向き（画面左）へ流される。
            Assert.Less(loud.HeadZ.Mean, quiet.HeadZ.Mean - 5f, "声が大きいほど首が大きく傾く");
            Assert.Less(loud.BodyZ.Mean, quiet.BodyZ.Mean - 2f, "声が大きいほど体が大きく傾く");
            Assert.Greater(Math.Abs(loud.PhysicsWind.Mean), Math.Abs(quiet.PhysicsWind.Mean) * 1.8f, "髪にかかる風も強くなる");
        }

        [Test]
        public void Wind_TremblesMoreWithLouderVoice()
        {
            Run(AvatarMood.Wind, 1.5f, intensity: 0f);
            float quiet = MeanFrameStep(AvatarMood.Wind, 5f, intensity: 0f);

            SetUp();
            Run(AvatarMood.Wind, 1.5f, intensity: 1f);
            float loud = MeanFrameStep(AvatarMood.Wind, 5f, intensity: 1f);

            Assert.Greater(loud, quiet * 1.8f, "声が大きいほど細かく震える");
            Assert.Greater(loud, 0.3f, "1 フレームあたりの動きが十分ある（髪が激しくなびく）");
        }

        [Test]
        public void Wind_CalmsDown_WhenTheVoiceStops()
        {
            Run(AvatarMood.Wind, 3f, intensity: 1f);
            Assert.Greater(_model.WindLevel, 0.95f);

            Run(AvatarMood.Wind, 3f, voiceActive: false);
            Assert.Less(_model.WindLevel, 0.01f);
            float breeze = _settings.sway.hairBreeze * _settings.windPose.sway * 1.1f;
            Assert.LessOrEqual(Math.Abs(_model.Pose.PhysicsWind), breeze + 1e-3f, "髪にかける風も止む（そよ風だけが残る）");
            Assert.AreEqual(_settings.windPose.headZ, _model.Pose.HeadZ, 4f, "しかめっ面のまま、傾きは戻る");
        }

        [Test]
        public void Wind_TearsWellUpWithProgress()
        {
            WindTuning wind = _settings.wind;
            Run(AvatarMood.Wind, 4f, intensity: 0.5f, progress: wind.tearsStartProgress);
            float atStart = _model.Pose.Tears;

            Run(AvatarMood.Wind, 4f, intensity: 0.5f, progress: (wind.tearsStartProgress + 1f) * 0.5f);
            float halfway = _model.Pose.Tears;

            Run(AvatarMood.Wind, 4f, intensity: 0.5f, progress: 1f);
            float atFull = _model.Pose.Tears;

            Assert.AreEqual(wind.tearsAtStart, atStart, 0.02f);
            Assert.AreEqual(wind.tearsAtFull, atFull, 0.02f);
            Assert.That(halfway, Is.GreaterThan(atStart + 0.1f).And.LessThan(atFull - 0.1f), "進行度に応じてじわじわ増える");
        }

        [Test]
        public void Wind_SquintsAndFrowns()
        {
            Run(AvatarMood.Wind, 2f, intensity: 0.8f, progress: 0.6f);
            MotionPose pose = _model.Pose;

            Assert.Less(pose.EyeLOpen, 0.1f, "片目をつぶる");
            Assert.That(pose.EyeROpen, Is.InRange(0.2f, 0.7f), "もう片方は薄目");
            Assert.Less(pose.BrowLY, -0.5f, "眉を下げる");
            Assert.Less(pose.MouthForm, -0.8f, "口はへの字");
        }

        // ---- 泣き ----

        [Test]
        public void Cry_HangsHead_ShakesIt_AndSobs()
        {
            Run(AvatarMood.Cry, 2f);
            var stats = Run(AvatarMood.Cry, 12f);

            Assert.Less(stats.HeadY.Mean, -8f, "うつむく");
            Assert.Greater(stats.HeadX.Range, 6f, "いやいやと首を振る");
            Assert.Greater(stats.BodyY.Max - stats.BodyY.Mean, 1f, "しゃくり上げで肩が跳ねる");
            Assert.Less(stats.BrowAngle.Mean, -0.9f, "八の字の困り眉");
            Assert.Greater(stats.Tears.Min, 0.95f, "涙目は全開");
            Assert.Less(stats.EyeBallY.Mean, -0.3f, "伏し目");
            Assert.AreEqual(0f, stats.MouthOpen.Max, 1e-3f, "口の開きは泣き声のリップシンクに任せる");
        }

        [Test]
        public void Cry_TearsRiseFromWindLevel_WithoutDropping()
        {
            Run(AvatarMood.Wind, 4f, intensity: 1f, progress: 1f);
            float windTears = _model.Pose.Tears;

            float lowest = float.MaxValue;
            for (int i = 0; i < 120; i++) lowest = Math.Min(lowest, Step(AvatarMood.Cry).Tears);

            Assert.GreaterOrEqual(lowest, windTears - 1e-3f, "強風 → 泣きで涙が一度引いたりしない");
        }

        // ---- 労い ----

        [Test]
        public void Result_LiftsHead_Blushes_AndNods()
        {
            Run(AvatarMood.Cry, 3f);
            var stats = Run(AvatarMood.Result, 8f);

            Assert.Less(stats.HeadY.Min, _settings.resultPose.headY - 5f, "うなずく");
            Assert.Less(stats.EyeLOpen.Min, 0.4f, "うなずく瞬間に目を細める");
            Assert.Greater(_model.Pose.Cheek, 0.9f, "照れる");
            Assert.Less(_model.Pose.Tears, 0.05f, "涙は引く");
            Assert.Greater(_model.Pose.EyeSmile, 0.9f, "微笑む");
            Assert.Greater(_model.Pose.MouthForm, 0.8f);

            // うなずいていない間は、顔を上げている。
            Assert.Greater(stats.HeadY.Max, _settings.resultPose.headY - 1f);
        }

        // ---- 補助 ----

        private MotionPose Step(
            AvatarMood mood, bool voiceActive = true, float intensity = 0f, float progress = 0f, float speech = 0f)
        {
            return _model.Step(new MotionInput
            {
                DeltaTime = Frame,
                Mood = mood,
                VoiceActive = voiceActive,
                VoiceIntensity = intensity,
                Progress = progress,
                Speech = speech,
            });
        }

        private Stats Run(
            AvatarMood mood, float seconds, bool voiceActive = true, float intensity = 0f, float progress = 0f, float speech = 0f)
        {
            var stats = new Stats();
            int frames = (int)Math.Round(seconds / Frame);
            for (int i = 0; i < frames; i++) stats.Add(Step(mood, voiceActive, intensity, progress, speech));
            return stats;
        }

        /// <summary>顔の左右（ParamAngleX）が 1 フレームに動く量の平均。震えの激しさの目安。</summary>
        private float MeanFrameStep(AvatarMood mood, float seconds, float intensity)
        {
            float previous = _model.Pose.HeadX;
            float total = 0f;
            int frames = (int)Math.Round(seconds / Frame);
            for (int i = 0; i < frames; i++)
            {
                float current = Step(mood, intensity: intensity).HeadX;
                total += Math.Abs(current - previous);
                previous = current;
            }

            return total / frames;
        }

        private sealed class Track
        {
            public float Min = float.MaxValue;
            public float Max = float.MinValue;
            private double _sum;
            private int _count;

            public float Range => Max - Min;
            public float Mean => _count > 0 ? (float)(_sum / _count) : 0f;

            public bool Add(float value)
            {
                if (value < Min) Min = value;
                if (value > Max) Max = value;
                _sum += value;
                _count++;
                return !float.IsNaN(value) && !float.IsInfinity(value);
            }
        }

        private sealed class Stats
        {
            public readonly Track HeadX = new Track(), HeadY = new Track(), HeadZ = new Track();
            public readonly Track BodyX = new Track(), BodyY = new Track(), BodyZ = new Track();
            public readonly Track EyeBallX = new Track(), EyeBallY = new Track();
            public readonly Track BrowLY = new Track(), BrowRY = new Track(), BrowAngle = new Track();
            public readonly Track EyeLOpen = new Track(), MouthForm = new Track(), MouthOpen = new Track();
            public readonly Track Tears = new Track(), Arm = new Track(), PhysicsWind = new Track();
            public bool AllFinite = true;

            public void Add(in MotionPose pose)
            {
                bool finite = HeadX.Add(pose.HeadX) & HeadY.Add(pose.HeadY) & HeadZ.Add(pose.HeadZ)
                    & BodyX.Add(pose.BodyX) & BodyY.Add(pose.BodyY) & BodyZ.Add(pose.BodyZ)
                    & EyeBallX.Add(pose.EyeBallX) & EyeBallY.Add(pose.EyeBallY)
                    & BrowLY.Add(pose.BrowLY) & BrowRY.Add(pose.BrowRY) & BrowAngle.Add(pose.BrowAngle)
                    & EyeLOpen.Add(pose.EyeLOpen) & MouthForm.Add(pose.MouthForm) & MouthOpen.Add(pose.MouthOpen)
                    & Tears.Add(pose.Tears) & Arm.Add(pose.Arm) & PhysicsWind.Add(pose.PhysicsWind);
                finite &= !float.IsNaN(pose.Cheek) && !float.IsNaN(pose.EyeSmile) && !float.IsNaN(pose.EyeROpen)
                    && !float.IsNaN(pose.BrowX) && !float.IsNaN(pose.BrowForm);
                AllFinite &= finite;
            }
        }
    }
}
