using System;

namespace ANi.Avatar
{
    /// <summary>1 フレームぶんの入力。</summary>
    public struct MotionInput
    {
        /// <summary>前フレームからの経過秒。</summary>
        public float DeltaTime;

        /// <summary>現在の気分。</summary>
        public AvatarMood Mood;

        /// <summary>プレイヤーがいま声を出しているか（強風の間だけ意味を持つ）。</summary>
        public bool VoiceActive;

        /// <summary>声の強さ 0〜1。</summary>
        public float VoiceIntensity;

        /// <summary>内部達成度 0〜1（強風の間、涙が増える量を決める）。</summary>
        public float Progress;

        /// <summary>アバター自身のセリフの音量 0〜1（リップシンクの口の開き）。</summary>
        public float Speech;
    }

    /// <summary>
    /// 1 フレームぶんの出力。角度は Live2D パラメータの単位（顔 ±30 / 体 ±10）、それ以外は -1〜1 または 0〜1。
    /// 範囲への丸めは書き込む側（<see cref="AvatarMotionDriver"/>）が行う。
    /// </summary>
    public struct MotionPose
    {
        public float HeadX, HeadY, HeadZ;
        public float BodyX, BodyY, BodyZ;
        public float EyeBallX, EyeBallY;
        public float BrowLY, BrowRY, BrowX, BrowAngle, BrowForm;

        /// <summary>目の開き具合の倍率（まばたきの結果に掛ける）。</summary>
        public float EyeLOpen, EyeROpen;

        public float EyeSmile;
        public float MouthForm;

        /// <summary>口の最低の開き（リップシンクのほうが大きければそちらを使う）。</summary>
        public float MouthOpen;

        public float Cheek, Tears, Arm;

        /// <summary>髪の物理演算にかける風（符号つき）。</summary>
        public float PhysicsWind;
    }

    /// <summary>
    /// プロシージャルモーションの計算本体。入力（気分・声の強さ・進行度）から、その瞬間のポーズを作る。
    ///
    /// 3 つの層を足し合わせる:
    /// 1. 基本ポーズ … 気分ごとの <see cref="MoodPose"/> へ、減衰ばねで移る（行き過ぎて戻るので髪が跳ねる）。
    /// 2. 反応 … ビクッ・しゃくり上げなど瞬間的な力を、別のばねに与えて余韻を残す。
    /// 3. ゆらぎ … 体の揺れ（サイン波）、不規則な揺らぎ（ノイズ）、視線、首傾げ、震え、うなずき。
    ///
    /// どの層も値と速度が途切れないように作ってあるので、Live2D の物理演算（髪・ツインテール）へ
    /// 滑らかな入力として渡せる。Live2D・Transform には触れない（EditMode テスト対象）。
    /// </summary>
    public sealed class AvatarMotionModel
    {
        private const int MoodCount = 6;
        private const float MaxDeltaTime = 0.1f;
        private const float TwoPi = 2f * MathF.PI;

        private readonly AvatarMotionSettings _settings;
        private MotionRandom _random;

        private bool _started;
        private AvatarMood _mood;
        private readonly float[] _moodWeights = new float[MoodCount];

        // 基本ポーズへ向かうばね
        private SpringValue _headX, _headY, _headZ, _bodyX, _bodyY, _bodyZ;
        private SpringValue _browLY, _browRY, _browX, _browAngle, _browForm;
        private SpringValue _eyeLOpen, _eyeROpen, _eyeSmile, _gazeBaseY, _mouthForm, _mouthOpen, _arm;
        private float _cheek, _tears;

        // 瞬間的な反応を受けるばね（目標は常に 0）
        private SpringValue _kickHeadX, _kickHeadY, _kickHeadZ, _kickBodyY, _kickBodyZ;

        // ゆらぎ
        private float _swayPhase, _noiseClock, _breezeClock;
        private float _swayAmount, _swaySpeed, _gazeAmount;
        private SpringValue _tilt;
        private float _tiltTarget, _tiltTimer;
        private SpringValue _gazeX, _gazeY, _gazeHeadX, _gazeHeadY;
        private float _gazeTargetX, _gazeTargetY, _gazeTimer;
        private float _speech;

        // 煽り
        private float _beatClock;
        private float _flickTimer, _flickPhaseL = 1f, _flickPhaseR = 1f;

        // 強風
        private float _windLevel, _windClock, _gustClock;

        // 泣き
        private float _cryClock, _cryTrembleClock, _sobTimer, _sobEchoTimer = -1f, _sobEnvelope;

        // 労い
        private float _nodTimer, _nodPhase = 1f;
        private int _nodsRemaining;

        public AvatarMotionModel(AvatarMotionSettings settings, uint seed = 0x2545F491u)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _random = new MotionRandom(seed);
        }

        /// <summary>現在の気分。</summary>
        public AvatarMood Mood => _mood;

        /// <summary>いま吹いている風の強さ 0〜1（声の強さをなめらかに追ったもの）。</summary>
        public float WindLevel => _windLevel;

        /// <summary>直近の <see cref="Step"/> の結果。</summary>
        public MotionPose Pose { get; private set; }

        /// <summary>次の <see cref="Step"/> で、その時点の気分のポーズから動かし直す（登場のやり直し用）。</summary>
        public void Restart()
        {
            _started = false;
        }

        /// <summary>1 フレーム進めて、その瞬間のポーズを返す。</summary>
        public MotionPose Step(in MotionInput input)
        {
            float deltaTime = input.DeltaTime;
            if (float.IsNaN(deltaTime) || deltaTime <= 0f) return Pose;
            if (deltaTime > MaxDeltaTime) deltaTime = MaxDeltaTime;

            AvatarMotionSettings s = _settings;
            s.Sanitize();
            float strength = s.strength;
            float motionDelta = deltaTime * s.speed;

            MoodPose pose = s.PoseFor(input.Mood);
            if (!_started)
            {
                Begin(input.Mood, pose);
            }
            else if (input.Mood != _mood)
            {
                EnterMood(input.Mood, strength);
            }

            UpdateWeights(deltaTime, pose, input.Speech);
            float gust = UpdateWind(deltaTime, motionDelta, input);
            float windDrive = _windLevel * (1f + s.wind.gustAmount * gust) * strength;

            // ---- 1. 基本ポーズ（＋強風の傾き）へ、ばねで移る ----
            SpringTuning springs = s.springs;
            _headX.Step(pose.headX + s.wind.headLeanX * windDrive, deltaTime, springs.headFrequency, springs.headDamping);
            _headY.Step(pose.headY + s.wind.headLeanY * windDrive, deltaTime, springs.headFrequency, springs.headDamping);
            _headZ.Step(pose.headZ + s.wind.headLeanZ * windDrive, deltaTime, springs.headFrequency, springs.headDamping);
            _bodyX.Step(pose.bodyX + s.wind.bodyLeanX * windDrive, deltaTime, springs.bodyFrequency, springs.bodyDamping);
            _bodyY.Step(pose.bodyY + s.wind.bodyLeanY * windDrive, deltaTime, springs.bodyFrequency, springs.bodyDamping);
            _bodyZ.Step(pose.bodyZ + s.wind.bodyLeanZ * windDrive, deltaTime, springs.bodyFrequency, springs.bodyDamping);

            _browLY.Step(pose.browLY, deltaTime, springs.faceFrequency, springs.faceDamping);
            _browRY.Step(pose.browRY, deltaTime, springs.faceFrequency, springs.faceDamping);
            _browX.Step(pose.browX, deltaTime, springs.faceFrequency, springs.faceDamping);
            _browAngle.Step(pose.browAngle, deltaTime, springs.faceFrequency, springs.faceDamping);
            _browForm.Step(pose.browForm, deltaTime, springs.faceFrequency, springs.faceDamping);
            _eyeLOpen.Step(pose.eyeLOpen, deltaTime, springs.faceFrequency, springs.faceDamping);
            _eyeROpen.Step(pose.eyeROpen, deltaTime, springs.faceFrequency, springs.faceDamping);
            _eyeSmile.Step(pose.eyeSmile, deltaTime, springs.faceFrequency, 1f);
            _gazeBaseY.Step(pose.gazeY, deltaTime, springs.faceFrequency, 1f);
            _mouthForm.Step(pose.mouthForm, deltaTime, springs.faceFrequency, 1f);
            _mouthOpen.Step(pose.mouthOpen, deltaTime, springs.faceFrequency, springs.faceDamping);
            // 腕は差分の切り替えなので、行き過ぎさせない。
            _arm.Step(pose.arm, deltaTime, springs.faceFrequency, 1f);

            float tearsTarget = pose.tears;
            if (input.Mood == AvatarMood.Wind)
            {
                float reach = MotionMath.SmoothStep(MotionMath.InverseLerp(s.wind.tearsStartProgress, 1f, input.Progress));
                float windTears = s.wind.tearsAtStart + (s.wind.tearsAtFull - s.wind.tearsAtStart) * reach;
                if (windTears > tearsTarget) tearsTarget = windTears;
            }

            _tears = Follow(_tears, tearsTarget, deltaTime, springs.blushSeconds, springs.drySeconds);
            _cheek = Follow(_cheek, pose.cheek, deltaTime, springs.blushSeconds, springs.drySeconds);

            // ---- 2. 瞬間的な反応の余韻 ----
            _kickHeadX.Step(0f, deltaTime, springs.reactionFrequency, springs.reactionDamping);
            _kickHeadY.Step(0f, deltaTime, springs.reactionFrequency, springs.reactionDamping);
            _kickHeadZ.Step(0f, deltaTime, springs.reactionFrequency, springs.reactionDamping);
            _kickBodyY.Step(0f, deltaTime, springs.reactionFrequency, springs.reactionDamping);
            _kickBodyZ.Step(0f, deltaTime, springs.reactionFrequency, springs.reactionDamping);

            var result = new MotionPose
            {
                HeadX = _headX.Value + _kickHeadX.Value,
                HeadY = _headY.Value + _kickHeadY.Value,
                HeadZ = _headZ.Value + _kickHeadZ.Value,
                BodyX = _bodyX.Value,
                BodyY = _bodyY.Value + _kickBodyY.Value,
                BodyZ = _bodyZ.Value + _kickBodyZ.Value,
                BrowLY = _browLY.Value,
                BrowRY = _browRY.Value,
                BrowX = _browX.Value,
                BrowAngle = _browAngle.Value,
                BrowForm = _browForm.Value,
                EyeLOpen = _eyeLOpen.Value,
                EyeROpen = _eyeROpen.Value,
                EyeSmile = _eyeSmile.Value,
                MouthForm = _mouthForm.Value,
                MouthOpen = _mouthOpen.Value,
                Cheek = _cheek,
                Tears = _tears,
                Arm = _arm.Value,
            };

            // ---- 3. ゆらぎ ----
            AddSway(ref result, deltaTime, motionDelta, strength);
            AddGaze(ref result, deltaTime, motionDelta, strength);
            AddSpeech(ref result, strength);
            AddTaunt(ref result, motionDelta, strength);
            AddWindTremble(ref result, motionDelta, gust, strength);
            AddCry(ref result, deltaTime, motionDelta, strength, input.Mood == AvatarMood.Cry);
            AddResult(ref result, motionDelta, strength, input.Mood == AvatarMood.Result);

            if (result.EyeLOpen < 0f) result.EyeLOpen = 0f;
            if (result.EyeROpen < 0f) result.EyeROpen = 0f;
            if (result.MouthOpen < 0f) result.MouthOpen = 0f;

            Pose = result;
            return result;
        }

        // ---- 気分の切り替え ----

        private void Begin(AvatarMood mood, MoodPose pose)
        {
            _started = true;
            _mood = mood;

            _headX.Reset(pose.headX);
            _headY.Reset(pose.headY);
            _headZ.Reset(pose.headZ);
            _bodyX.Reset(pose.bodyX);
            _bodyY.Reset(pose.bodyY);
            _bodyZ.Reset(pose.bodyZ);
            _browLY.Reset(pose.browLY);
            _browRY.Reset(pose.browRY);
            _browX.Reset(pose.browX);
            _browAngle.Reset(pose.browAngle);
            _browForm.Reset(pose.browForm);
            _eyeLOpen.Reset(pose.eyeLOpen);
            _eyeROpen.Reset(pose.eyeROpen);
            _eyeSmile.Reset(pose.eyeSmile);
            _gazeBaseY.Reset(pose.gazeY);
            _mouthForm.Reset(pose.mouthForm);
            _mouthOpen.Reset(pose.mouthOpen);
            _arm.Reset(pose.arm);
            _cheek = pose.cheek;
            _tears = pose.tears;

            _kickHeadX.Reset(0f);
            _kickHeadY.Reset(0f);
            _kickHeadZ.Reset(0f);
            _kickBodyY.Reset(0f);
            _kickBodyZ.Reset(0f);
            _tilt.Reset(0f);
            _gazeX.Reset(0f);
            _gazeY.Reset(0f);
            _gazeHeadX.Reset(0f);
            _gazeHeadY.Reset(0f);

            for (int i = 0; i < MoodCount; i++) _moodWeights[i] = i == (int)mood ? 1f : 0f;
            _swayAmount = pose.sway;
            _swaySpeed = pose.swaySpeed;
            _gazeAmount = pose.gaze;
            _windLevel = 0f;
            _speech = 0f;
            _sobEnvelope = 0f;
            _sobEchoTimer = -1f;
            _flickPhaseL = 1f;
            _flickPhaseR = 1f;
            _nodPhase = 1f;
            _nodsRemaining = 0;

            _tiltTimer = _random.Range(0.6f, 1.6f);
            _gazeTimer = _random.Range(0.4f, 1.2f);
            ScheduleMoodEvents(mood);
        }

        private void EnterMood(AvatarMood mood, float strength)
        {
            _mood = mood;
            ScheduleMoodEvents(mood);

            if (mood == AvatarMood.Surprised)
            {
                // ビクッ: 顔を跳ね上げ、体を引き、首を横へ振る。行き過ぎて戻る余韻で髪とツインテールが跳ねる。
                SurpriseTuning surprise = _settings.surprise;
                float side = _random.Chance(0.5f) ? 1f : -1f;
                Kick(ref _kickHeadY, surprise.headUp * strength);
                Kick(ref _kickBodyY, surprise.bodyBack * strength);
                Kick(ref _kickHeadZ, surprise.headSide * side * strength);
                Kick(ref _kickHeadX, surprise.headTurn * side * strength);
                Kick(ref _kickBodyZ, -surprise.bodySide * side * strength);

                // 視線はプレイヤーへ釘付け。
                _gazeTargetX = 0f;
                _gazeTargetY = 0f;
                _gazeTimer = 1.5f;
            }
        }

        private void ScheduleMoodEvents(AvatarMood mood)
        {
            switch (mood)
            {
                case AvatarMood.Taunt:
                    _flickTimer = _random.Range(0.5f, 1.2f);
                    break;
                case AvatarMood.Cry:
                    _sobTimer = 0.3f;
                    _sobEchoTimer = -1f;
                    break;
                case AvatarMood.Result:
                    _nodTimer = _settings.result.firstNodDelay;
                    break;
            }
        }

        private void Kick(ref SpringValue spring, float peak)
        {
            SpringTuning springs = _settings.springs;
            spring.AddImpulse(SpringValue.ImpulseForPeak(peak, springs.reactionFrequency, springs.reactionDamping));
        }

        // ---- なめらかに追従させる量 ----

        private void UpdateWeights(float deltaTime, MoodPose pose, float speech)
        {
            float weightFactor = MotionMath.SmoothingFactor(deltaTime, 0.25f);
            for (int i = 0; i < MoodCount; i++)
            {
                float target = i == (int)_mood ? 1f : 0f;
                _moodWeights[i] += (target - _moodWeights[i]) * weightFactor;
            }

            float amountFactor = MotionMath.SmoothingFactor(deltaTime, 0.35f);
            _swayAmount += (pose.sway - _swayAmount) * amountFactor;
            _swaySpeed += (pose.swaySpeed - _swaySpeed) * amountFactor;
            _gazeAmount += (pose.gaze - _gazeAmount) * amountFactor;

            speech = MotionMath.Clamp01(float.IsNaN(speech) ? 0f : speech);
            _speech += (speech - _speech) * MotionMath.SmoothingFactor(deltaTime, speech > _speech ? 0.05f : 0.16f);
        }

        /// <summary>風の強さを声の強さへ追従させ、突風の揺らぎ（-1〜1）を返す。</summary>
        private float UpdateWind(float deltaTime, float motionDelta, in MotionInput input)
        {
            WindTuning wind = _settings.wind;
            float target = 0f;
            if (input.Mood == AvatarMood.Wind && input.VoiceActive)
            {
                float intensity = MotionMath.Clamp01(float.IsNaN(input.VoiceIntensity) ? 0f : input.VoiceIntensity);
                target = wind.minimumLevel + (1f - wind.minimumLevel) * intensity;
            }

            float seconds = target > _windLevel ? wind.attackSeconds : wind.releaseSeconds;
            _windLevel += (target - _windLevel) * MotionMath.SmoothingFactor(deltaTime, seconds);
            if (target <= 0f && _windLevel < 0.0005f) _windLevel = 0f;

            _gustClock += motionDelta * wind.gustSpeed;
            _windClock += motionDelta * wind.trembleFrequency * 2f;
            return SmoothNoise.Layered(_gustClock, 31);
        }

        private static float Follow(float value, float target, float deltaTime, float riseSeconds, float fallSeconds)
        {
            float seconds = target > value ? riseSeconds : fallSeconds;
            return value + (target - value) * MotionMath.SmoothingFactor(deltaTime, seconds);
        }

        // ---- ゆらぎの各層 ----

        /// <summary>体の揺れ・不規則な揺らぎ・首傾げ。髪の物理演算を動かし続ける。</summary>
        private void AddSway(ref MotionPose pose, float deltaTime, float motionDelta, float strength)
        {
            SwayTuning sway = _settings.sway;
            float amount = _swayAmount * strength;

            _swayPhase += TwoPi * motionDelta / MathF.Max(sway.periodSeconds, 0.1f) * _swaySpeed;
            if (_swayPhase > TwoPi * 64f) _swayPhase -= TwoPi * 64f;
            _noiseClock += motionDelta * sway.headNoiseSpeed * _swaySpeed;

            // 体が先に動き、顔と首が少し遅れてついてくる（位相をずらす）。
            pose.BodyX += sway.bodySwayX * MathF.Sin(_swayPhase) * amount;
            pose.BodyZ += sway.bodySwayZ * MathF.Sin(_swayPhase - 0.7f) * amount;
            pose.BodyY += sway.bodyBobY * MathF.Sin(_swayPhase * 2f + 0.4f) * amount;
            pose.HeadX += (sway.headSwayX * MathF.Sin(_swayPhase - 1.0f)
                + sway.headNoise * SmoothNoise.Layered(_noiseClock, 3)) * amount;
            pose.HeadZ += (sway.headSwayZ * MathF.Sin(_swayPhase - 1.5f)
                + sway.headNoise * 0.5f * SmoothNoise.Layered(_noiseClock * 0.9f + 40f, 7)) * amount;
            pose.HeadY += sway.headNoise * 0.6f * SmoothNoise.Layered(_noiseClock * 0.8f + 80f, 5) * amount;

            // そよ風。顔や体を動かさずに、髪の物理演算へ直接ゆらぎを足す。
            _breezeClock += motionDelta * sway.hairBreezeSpeed;
            pose.PhysicsWind += sway.hairBreeze * SmoothNoise.Layered(_breezeClock, 9) * amount;

            // 時々、首を傾げる向きを変える。
            _tiltTimer -= motionDelta;
            if (_tiltTimer <= 0f)
            {
                _tiltTimer = _random.Range(sway.tiltIntervalMin, sway.tiltIntervalMax);
                if (_random.Chance(0.25f))
                {
                    _tiltTarget = 0f;
                }
                else
                {
                    // 同じ向きが続かないよう、前回と反対側を選びやすくする。
                    float side = _tiltTarget > 0f ? -1f : (_tiltTarget < 0f ? 1f : (_random.Chance(0.5f) ? 1f : -1f));
                    if (_random.Chance(0.2f)) side = -side;
                    _tiltTarget = side * _random.Range(0.55f, 1f);
                }
            }

            _tilt.Step(_tiltTarget, deltaTime, 1.1f, 0.6f);
            float tilt = _tilt.Value * sway.tiltDegrees * amount;
            pose.HeadZ += tilt;
            pose.HeadX += tilt * 0.35f;
            pose.BodyZ -= tilt * 0.12f;
        }

        /// <summary>視線。時々よそ見をして、またプレイヤーを見る。顔も少しついていく。</summary>
        private void AddGaze(ref MotionPose pose, float deltaTime, float motionDelta, float strength)
        {
            GazeTuning gaze = _settings.gaze;

            _gazeTimer -= motionDelta;
            if (_gazeTimer <= 0f)
            {
                _gazeTimer = _random.Range(gaze.intervalMin, gaze.intervalMax);
                if (_random.Chance(gaze.lookAtViewerChance))
                {
                    _gazeTargetX = _random.Range(-0.08f, 0.08f);
                    _gazeTargetY = _random.Range(-0.05f, 0.05f);
                }
                else
                {
                    _gazeTargetX = _random.Range(-gaze.rangeX, gaze.rangeX);
                    _gazeTargetY = _random.Range(-gaze.rangeY, gaze.rangeY);
                }
            }

            float amount = _gazeAmount * MathF.Min(strength, 1f);
            _gazeX.Step(_gazeTargetX * amount, deltaTime, gaze.frequency, 1f);
            _gazeY.Step(_gazeTargetY * amount, deltaTime, gaze.frequency, 1f);
            // 目玉は素早く、顔はゆっくり追う。
            _gazeHeadX.Step(_gazeTargetX * amount, deltaTime, 1.3f, 0.75f);
            _gazeHeadY.Step(_gazeTargetY * amount, deltaTime, 1.3f, 0.75f);

            pose.EyeBallX = _gazeX.Value;
            pose.EyeBallY = _gazeBaseY.Value + _gazeY.Value;
            pose.HeadX += _gazeHeadX.Value * gaze.headFollowDegrees * strength;
            pose.HeadY += _gazeHeadY.Value * gaze.headFollowDegrees * 0.6f * strength;
        }

        /// <summary>セリフの声に合わせて顔・眉・体が小さく弾む。</summary>
        private void AddSpeech(ref MotionPose pose, float strength)
        {
            TauntTuning taunt = _settings.taunt;
            float speech = _speech * strength;
            pose.HeadY -= taunt.speechNodDegrees * speech;
            pose.BodyY += taunt.speechBodyBob * speech;
            pose.BrowLY += taunt.speechBrow * speech;
            pose.BrowRY += taunt.speechBrow * speech;
        }

        /// <summary>煽り待機: くすくす笑いのリズムと、眉をピクッと上げる動き。</summary>
        private void AddTaunt(ref MotionPose pose, float motionDelta, float strength)
        {
            TauntTuning taunt = _settings.taunt;
            float weight = _moodWeights[(int)AvatarMood.Taunt];

            // くすくす笑いのリズム: クイクイと 2 回弾んで、半周期休む。
            _beatClock += motionDelta / MathF.Max(taunt.beatPeriod, 0.1f);
            if (_beatClock > 1024f) _beatClock -= 1024f;
            float beatPhase = _beatClock - MathF.Floor(_beatClock);
            float quarter = beatPhase * 4f;
            float beat = beatPhase < 0.5f ? MotionMath.Bump(quarter - MathF.Floor(quarter)) : 0f;
            // 2 回目は反対側へ小さく。
            float beatSide = beatPhase < 0.25f ? 1f : -0.6f;
            float beatAmount = beat * weight * strength;
            pose.BodyY += taunt.beatBodyBob * beatAmount;
            pose.HeadZ += taunt.beatHeadTilt * beatSide * beatAmount;
            pose.Arm -= taunt.armBeatAmount * beat * weight * MathF.Min(strength, 1f);

            // 眉: 両方、または片方だけをピクッと上げる。
            if (_mood == AvatarMood.Taunt || _mood == AvatarMood.Idle)
            {
                _flickTimer -= motionDelta;
                if (_flickTimer <= 0f)
                {
                    _flickTimer = _random.Range(taunt.browFlickIntervalMin, taunt.browFlickIntervalMax);
                    float pick = _random.NextFloat();
                    if (pick < 0.75f) _flickPhaseL = 0f;                  // 両方 50% + 左だけ 25%
                    if (pick < 0.5f || pick >= 0.75f) _flickPhaseR = 0f;  // 両方 50% + 右だけ 25%
                }
            }

            float flickStep = motionDelta / MathF.Max(taunt.browFlickSeconds, 0.05f);
            if (_flickPhaseL < 1f) _flickPhaseL += flickStep;
            if (_flickPhaseR < 1f) _flickPhaseR += flickStep;
            float flick = taunt.browFlickStrength * MathF.Min(strength, 1.5f);
            pose.BrowLY += flick * MotionMath.Bump(_flickPhaseL);
            pose.BrowRY += flick * MotionMath.Bump(_flickPhaseR);
        }

        /// <summary>強風: 声の強さに比例した細かい震えと、髪の物理演算にかける風。</summary>
        private void AddWindTremble(ref MotionPose pose, float motionDelta, float gust, float strength)
        {
            WindTuning wind = _settings.wind;
            if (_windLevel <= 0f) return;

            float tremble = wind.trembleDegrees * _windLevel * strength;
            pose.HeadX += tremble * SmoothNoise.Sample(_windClock, 11);
            pose.HeadZ += tremble * 0.7f * SmoothNoise.Sample(_windClock + 9.1f, 12);
            pose.HeadY += tremble * 0.4f * SmoothNoise.Sample(_windClock * 0.9f + 3.7f, 16);
            pose.BodyX += tremble * 0.4f * SmoothNoise.Sample(_windClock * 0.8f + 21.3f, 13);
            pose.BodyZ += tremble * 0.3f * SmoothNoise.Sample(_windClock * 0.7f + 33.9f, 14);

            float flutter = SmoothNoise.Sample(_windClock * 0.5f + 47.7f, 15);
            pose.PhysicsWind += wind.hairWind * _windLevel * (1f + wind.gustAmount * gust + 0.35f * flutter) * strength;
        }

        /// <summary>泣き: いやいやと首を振り、しゃくり上げ、しくしく震える。</summary>
        private void AddCry(ref MotionPose pose, float deltaTime, float motionDelta, float strength, bool crying)
        {
            CryTuning cry = _settings.cry;
            float weight = _moodWeights[(int)AvatarMood.Cry];

            if (crying)
            {
                _sobTimer -= motionDelta;
                if (_sobTimer <= 0f)
                {
                    _sobTimer = _random.Range(cry.sobIntervalMin, cry.sobIntervalMax);
                    _sobEchoTimer = 0.17f;
                    Sob(1f, strength);
                }

                // ひっ、ひっ、と 2 回続けてしゃくり上げる。
                if (_sobEchoTimer >= 0f)
                {
                    _sobEchoTimer -= motionDelta;
                    if (_sobEchoTimer < 0f) Sob(0.6f, strength);
                }
            }

            _sobEnvelope -= _sobEnvelope * MotionMath.SmoothingFactor(deltaTime, 0.35f);
            if (weight <= 0.0005f) return;

            _cryClock += motionDelta / MathF.Max(cry.headShakePeriod, 0.1f);
            if (_cryClock > 1024f) _cryClock -= 1024f;
            _cryTrembleClock += motionDelta * cry.trembleFrequency * 2f;

            float amount = weight * strength;
            pose.HeadX += cry.headShakeDegrees * MathF.Sin(TwoPi * _cryClock) * amount;

            float tremble = cry.trembleDegrees * (0.4f + 0.6f * _sobEnvelope) * amount;
            pose.HeadZ += tremble * SmoothNoise.Sample(_cryTrembleClock, 21);
            pose.HeadY += tremble * 0.5f * SmoothNoise.Sample(_cryTrembleClock + 13.3f, 23);
            pose.BodyX += tremble * 0.6f * SmoothNoise.Sample(_cryTrembleClock * 0.9f + 5.1f, 22);
        }

        private void Sob(float scale, float strength)
        {
            float degrees = _settings.cry.sobDegrees * scale * strength;
            Kick(ref _kickBodyY, degrees);
            Kick(ref _kickHeadY, degrees * 1.4f);
            _sobEnvelope = MathF.Max(_sobEnvelope, scale);
        }

        /// <summary>労い: こくこくと小さくうなずく。</summary>
        private void AddResult(ref MotionPose pose, float motionDelta, float strength, bool inResult)
        {
            ResultTuning result = _settings.result;

            if (inResult && _nodsRemaining == 0 && _nodPhase >= 1f)
            {
                _nodTimer -= motionDelta;
                if (_nodTimer <= 0f)
                {
                    _nodTimer = _random.Range(result.nodIntervalMin, result.nodIntervalMax);
                    _nodsRemaining = result.nodCount;
                    _nodPhase = 0f;
                }
            }

            if (_nodsRemaining <= 0) return;

            _nodPhase += motionDelta / MathF.Max(result.nodSeconds, 0.05f);
            if (_nodPhase >= 1f)
            {
                _nodsRemaining--;
                if (_nodsRemaining > 0) _nodPhase -= 1f;
                else _nodPhase = 1f;
            }

            if (_nodsRemaining <= 0) return;

            // 2 回目以降は少し浅く。
            float depth = _nodsRemaining == result.nodCount ? 1f : 0.65f;
            float bump = MotionMath.Bump(_nodPhase) * depth;
            float nod = result.nodDegrees * bump * strength;
            pose.HeadY -= nod;
            pose.BodyY -= nod * 0.2f;

            // うなずく瞬間に、にこっと目を細める。
            float squint = 1f - result.nodEyeClose * bump;
            pose.EyeLOpen *= squint;
            pose.EyeROpen *= squint;
        }
    }
}
