using System;
using System.Collections.Generic;
using System.Reflection;
using Live2D.Cubism.Core;
using Live2D.Cubism.Framework;
using Live2D.Cubism.Framework.MouthMovement;
using Live2D.Cubism.Framework.Physics;
using UnityEngine;

namespace ANi.Avatar
{
    /// <summary>
    /// モーションが書き込む Live2D パラメータの ID。標準の ID を初期値にしてあるので、通常は変更不要。
    /// モデルに無い ID（空欄を含む）は無視され、その動きだけが省かれる。
    /// </summary>
    [Serializable]
    public sealed class MotionParameterIds
    {
        [Header("顔・体の向き")]
        public string angleX = "ParamAngleX";
        public string angleY = "ParamAngleY";
        public string angleZ = "ParamAngleZ";
        public string bodyAngleX = "ParamBodyAngleX";
        public string bodyAngleY = "ParamBodyAngleY";
        public string bodyAngleZ = "ParamBodyAngleZ";

        [Header("目")]
        public string eyeLOpen = "ParamEyeLOpen";
        public string eyeROpen = "ParamEyeROpen";
        public string eyeLSmile = "ParamEyeLSmile";
        public string eyeRSmile = "ParamEyeRSmile";
        public string eyeBallX = "ParamEyeBallX";
        public string eyeBallY = "ParamEyeBallY";

        [Header("眉")]
        public string browLY = "ParamBrowLY";
        public string browRY = "ParamBrowRY";
        public string browLX = "ParamBrowLX";
        public string browRX = "ParamBrowRX";
        public string browLAngle = "ParamBrowLAngle";
        public string browRAngle = "ParamBrowRAngle";
        public string browLForm = "ParamBrowLForm";
        public string browRForm = "ParamBrowRForm";

        [Header("口・頬・専用")]
        public string mouthForm = "ParamMouthForm";
        public string mouthOpen = "ParamMouthOpenY";
        public string cheek = "ParamCheek";
        public string tears = "teareyes";
        public string arm = "arm";
    }

    /// <summary>
    /// プロシージャル Live2D モーション。<see cref="AvatarMotionModel"/> が作ったポーズを Live2D パラメータへ書き込み、
    /// 髪・ツインテールの物理演算を「滑らかに動き続ける顔と体」で揺らす。
    ///
    /// 既存の仕組みと共存させるため、書き込みを 2 段に分けている:
    ///
    /// 1. Update（基礎モーション）… 顔・体の角度、視線、眉、口の形、頬、涙、腕。
    ///    Cubism の更新（CubismUpdateController の LateUpdate）より前なので、Animator のモーションと同じ
    ///    「下地」として扱われ、その上に表情(.exp3)・まばたき・リップシンク・呼吸が重なり、最後に物理演算が
    ///    この角度を入力として髪を揺らす。
    /// 2. LateUpdate（後乗せ）… 目の開き具合（まばたきの結果に倍率を掛ける）と、口の最低の開き
    ///    （リップシンクより大きいときだけ上書き）。まばたきとリップシンクを止めずに表情だけ変える。
    ///
    /// 呼吸（ParamBreath）と、物理演算の出力（髪揺れのパラメータ）には書き込まない。
    /// モデル・パラメータ・各コントローラーが無い場合は、その部分だけ何もしない。
    /// </summary>
    // Update は ANiSessionController（実行順 0）の後に、LateUpdate は CubismUpdateController（実行順 0）の後・
    // AvatarExpressionDriver（20000）の前に動かす。
    [DefaultExecutionOrder(15000)]
    [DisallowMultipleComponent]
    [AddComponentMenu("ANi/Avatar Motion Driver")]
    public sealed class AvatarMotionDriver : MonoBehaviour
    {
        private const string LogPrefix = "[ANi][Motion] ";
        private const float MaxDeltaTime = 0.1f;

        [Tooltip("Live2D モデルのルート（CubismModel が付いている GameObject）。空なら自動で探します。")]
        [SerializeField] private GameObject model;

        [Tooltip("体ごとの動き（うなずき・弾み）を渡す先。空なら同じ GameObject／シーンから探します。")]
        [SerializeField] private AvatarStage stage;

        [Tooltip("眉・目・口の形・頬・涙・腕もこのコンポーネントで動かす。"
            + ".exp3 の表情アセットで顔を作るモデルでは OFF にして、顔と体の向き・視線だけを動かします。")]
        [SerializeField] private bool driveFace = true;

        [Tooltip("セリフの声（リップシンクの口の開き）を、顔や眉の弾みに変えるときの感度。0 で声に反応しません。")]
        [SerializeField, Range(0f, 4f)] private float speechSensitivity = 1.6f;

        [SerializeField] private AvatarMotionSettings settings = new AvatarMotionSettings();

        [Header("パラメータ ID（通常は変更不要）")]
        [SerializeField] private MotionParameterIds parameterIds = new MotionParameterIds();

        private AvatarMotionModel _motion;
        private MotionPose _pose;

        private AvatarMood _mood = AvatarMood.Idle;
        private bool _voiceActive;
        private float _voiceIntensity;
        private float _progress;

        private bool _previewing;
        private AvatarMood _previewMood;
        private float _previewIntensity;
        private float _previewProgress;

        // モデルの解決結果
        private bool _bound;
        private bool _warnedNoModel;
        private CubismModel _cubismModel;
        private CubismParameterStore _store;
        private CubismEyeBlinkController _eyeBlink;
        private CubismMouthController _mouth;
        private CubismAudioMouthInput _audioMouthInput;
        private CubismPhysicsRig _physicsRig;
        private Vector2 _basePhysicsWind;
        private bool _appliedRootMotion;

        private CubismParameter _angleX, _angleY, _angleZ, _bodyX, _bodyY, _bodyZ;
        private CubismParameter _eyeBallX, _eyeBallY;
        private CubismParameter _browLY, _browRY, _browLX, _browRX, _browLAngle, _browRAngle, _browLForm, _browRForm;
        private CubismParameter _eyeLOpen, _eyeROpen, _eyeLSmile, _eyeRSmile;
        private CubismParameter _mouthForm, _mouthOpen, _cheek, _tears, _arm;

        private readonly List<CubismParameter> _motionParameters = new List<CubismParameter>();
        private readonly List<CubismParameter> _faceParameters = new List<CubismParameter>();
        private readonly HashSet<CubismParameter> _motionSet = new HashSet<CubismParameter>();
        private readonly HashSet<CubismParameter> _faceSet = new HashSet<CubismParameter>();
        private float _nextBindTime;

        /// <summary>現在の気分（プレビュー中はプレビューの気分）。</summary>
        public AvatarMood Mood => _previewing ? _previewMood : _mood;

        /// <summary>いま吹いている風の強さ 0〜1。</summary>
        public float WindLevel => _motion != null ? _motion.WindLevel : 0f;

        /// <summary>直近に計算したポーズ（デバッグ・調整用）。</summary>
        public MotionPose CurrentPose => _pose;

        /// <summary>調整値（実行中に書き換えてよい）。</summary>
        public AvatarMotionSettings Settings => settings;

        /// <summary>調整値をすべて既定値に戻す（状態ごとの基本ポーズも含む）。</summary>
        public void ResetSettings()
        {
            settings = new AvatarMotionSettings();
            _motion = null; // 次の Update で、新しい調整値から作り直す
        }

        /// <summary>Inspector から気分を固定して確認しているか。</summary>
        public bool IsPreviewing => _previewing;

        /// <summary>モデルが見つかり、パラメータへ書き込めているか。</summary>
        public bool IsBound => _bound;

        /// <summary>気分を切り替える。動きは内部でなめらかに移る。</summary>
        public void SetMood(AvatarMood mood)
        {
            _mood = mood;
        }

        /// <summary>
        /// プレイヤーの声の状態を渡す（強風の間だけ使う）。
        /// </summary>
        /// <param name="active">いま声が出ているか。</param>
        /// <param name="intensity">声の強さ 0〜1。風の強さ・傾き・震えに連動する。</param>
        /// <param name="progress">内部達成度 0〜1。涙目の量に連動する。</param>
        public void SetVoice(bool active, float intensity, float progress)
        {
            _voiceActive = active;
            _voiceIntensity = Mathf.Clamp01(intensity);
            _progress = Mathf.Clamp01(progress);
        }

        /// <summary>現在の気分のポーズから動かし直す（登場のやり直しなど）。</summary>
        public void Restart()
        {
            if (_motion != null) _motion.Restart();
        }

        /// <summary>対象モデルを差し替える（null で自動検索に戻す）。</summary>
        public void SetModel(GameObject newModel)
        {
            Unbind();
            model = newModel;
            _warnedNoModel = false;
            _nextBindTime = 0f;
        }

        /// <summary>
        /// 指定したパラメータを、いまこのコンポーネントが動かしているか。
        /// <see cref="AvatarExpressionDriver"/> のフォールバック表情が同じパラメータを上書きしないための問い合わせ。
        /// </summary>
        public bool Owns(CubismParameter parameter)
        {
            if (!_bound || !isActiveAndEnabled || parameter == null) return false;
            return _motionSet.Contains(parameter) || (driveFace && _faceSet.Contains(parameter));
        }

        /// <summary>気分・声の強さ・進行度を固定して動きを確認する（Inspector のプレビュー用）。</summary>
        public void SetPreview(AvatarMood mood, float intensity, float progress)
        {
            _previewing = true;
            _previewMood = mood;
            _previewIntensity = Mathf.Clamp01(intensity);
            _previewProgress = Mathf.Clamp01(progress);
        }

        /// <summary>プレビューをやめて、セッションの進行に従う。</summary>
        public void ClearPreview()
        {
            _previewing = false;
        }

        private void Awake()
        {
            if (stage == null) stage = GetComponent<AvatarStage>();
            if (stage == null) stage = FindFirstObjectByType<AvatarStage>();
        }

        private void OnDisable()
        {
            ReleaseModel();
        }

        private void Update()
        {
            if (!EnsureBound()) return;

            settings ??= new AvatarMotionSettings();
            _motion ??= new AvatarMotionModel(settings);

            var input = new MotionInput
            {
                DeltaTime = Mathf.Min(Time.deltaTime, MaxDeltaTime),
                Mood = Mood,
                VoiceActive = _previewing || _voiceActive,
                VoiceIntensity = _previewing ? _previewIntensity : _voiceIntensity,
                Progress = _previewing ? _previewProgress : _progress,
                Speech = ReadSpeech(),
            };

            _pose = _motion.Step(input);

            WriteMotion(_pose);
            if (driveFace) WriteFace(_pose);
            ApplyPhysicsWind(_pose.PhysicsWind);
            ApplyRootMotion(_pose);
        }

        private void LateUpdate()
        {
            if (!_bound || !driveFace) return;

            // 目: まばたきの結果（このフレームに CubismEyeBlinkController が書いた値）に倍率を掛ける。
            // 値を毎フレーム元へ戻す仕組みが無いモデルでは掛け算が積み重なるので、その場合は直接指定する。
            bool restoredEveryFrame = (_store != null && _store.enabled)
                || (_eyeBlink != null && _eyeBlink.enabled && _eyeBlink.BlendMode == CubismParameterBlendMode.Override);
            ScaleEye(_eyeLOpen, _pose.EyeLOpen, restoredEveryFrame);
            ScaleEye(_eyeROpen, _pose.EyeROpen, restoredEveryFrame);

            // 口: リップシンクが開けた量より大きいときだけ、ポーズの開きを使う（声を止めない）。
            if (_mouthOpen != null && _pose.MouthOpen > 0f)
            {
                float open = Mathf.Clamp(_pose.MouthOpen, _mouthOpen.MinimumValue, _mouthOpen.MaximumValue);
                if (open > _mouthOpen.Value) _mouthOpen.Value = open;
            }
        }

        // ---- 書き込み ----

        private void WriteMotion(in MotionPose pose)
        {
            Write(_angleX, pose.HeadX);
            Write(_angleY, pose.HeadY);
            Write(_angleZ, pose.HeadZ);
            Write(_bodyX, pose.BodyX);
            Write(_bodyY, pose.BodyY);
            Write(_bodyZ, pose.BodyZ);
            Write(_eyeBallX, pose.EyeBallX);
            Write(_eyeBallY, pose.EyeBallY);
        }

        private void WriteFace(in MotionPose pose)
        {
            Write(_browLY, pose.BrowLY);
            Write(_browRY, pose.BrowRY);
            Write(_browLX, pose.BrowX);
            Write(_browRX, pose.BrowX);
            Write(_browLAngle, pose.BrowAngle);
            Write(_browRAngle, pose.BrowAngle);
            Write(_browLForm, pose.BrowForm);
            Write(_browRForm, pose.BrowForm);
            Write(_eyeLSmile, pose.EyeSmile);
            Write(_eyeRSmile, pose.EyeSmile);
            Write(_mouthForm, pose.MouthForm);
            Write(_cheek, pose.Cheek);
            Write(_tears, pose.Tears);
            Write(_arm, pose.Arm);
        }

        private static void Write(CubismParameter parameter, float value)
        {
            if (parameter == null || float.IsNaN(value)) return;
            parameter.Value = Mathf.Clamp(value, parameter.MinimumValue, parameter.MaximumValue);
        }

        private static void ScaleEye(CubismParameter parameter, float scale, bool restoredEveryFrame)
        {
            if (parameter == null || float.IsNaN(scale)) return;

            float value = restoredEveryFrame ? parameter.Value * scale : parameter.DefaultValue * scale;
            parameter.Value = Mathf.Clamp(value, parameter.MinimumValue, parameter.MaximumValue);
        }

        private float ReadSpeech()
        {
            // CubismAudioMouthInput が無いと MouthOpening は初期値（1）のままなので、声として扱わない。
            if (_mouth == null || _audioMouthInput == null || !_audioMouthInput.isActiveAndEnabled) return 0f;
            return Mathf.Clamp01(_mouth.MouthOpening * speechSensitivity);
        }

        private void ApplyPhysicsWind(float wind)
        {
            if (_physicsRig == null) return;
            _physicsRig.Wind = _basePhysicsWind + new Vector2(float.IsNaN(wind) ? 0f : wind, 0f);
        }

        private void ApplyRootMotion(in MotionPose pose)
        {
            if (stage == null) return;

            RootMotionTuning root = settings.rootMotion;
            float lift = pose.BodyY + pose.HeadY * root.headShare;
            var offset = new Vector2(
                pose.BodyX * root.horizontalPercentPerDegree * 0.01f,
                lift * root.verticalPercentPerDegree * 0.01f);

            // Live2D の傾きは時計回りが正、Transform の回転は反時計回りが正なので符号を反転する。
            stage.SetMotionOffset(offset, -pose.BodyZ * root.tiltPerDegree);
            _appliedRootMotion = true;
        }

        // ---- モデルの解決 ----

        private bool EnsureBound()
        {
            if (_bound && _cubismModel != null) return true;
            if (_bound) Unbind();

            // 見つからない間、毎フレーム探し続けない。
            if (Time.unscaledTime < _nextBindTime) return false;
            _nextBindTime = Time.unscaledTime + 0.25f;

            CubismModel found = model != null ? model.GetComponentInChildren<CubismModel>(true) : null;
            if (found == null) found = FindFirstObjectByType<CubismModel>();
            if (found == null)
            {
                if (!_warnedNoModel)
                {
                    _warnedNoModel = true;
                    Debug.LogWarning(LogPrefix + "Live2D モデルが見つかりません。モーションなしで進行します。", this);
                }

                return false;
            }

            // モデルの初期化が終わるまでパラメータは取れない。取れるようになるまで待つ。
            CubismParameter[] parameters = found.Parameters;
            if (parameters == null || parameters.Length == 0) return false;

            _cubismModel = found;
            parameterIds ??= new MotionParameterIds();
            MotionParameterIds ids = parameterIds;

            _motionParameters.Clear();
            _faceParameters.Clear();
            _motionSet.Clear();
            _faceSet.Clear();

            _angleX = Find(parameters, ids.angleX, _motionParameters);
            _angleY = Find(parameters, ids.angleY, _motionParameters);
            _angleZ = Find(parameters, ids.angleZ, _motionParameters);
            _bodyX = Find(parameters, ids.bodyAngleX, _motionParameters);
            _bodyY = Find(parameters, ids.bodyAngleY, _motionParameters);
            _bodyZ = Find(parameters, ids.bodyAngleZ, _motionParameters);
            _eyeBallX = Find(parameters, ids.eyeBallX, _motionParameters);
            _eyeBallY = Find(parameters, ids.eyeBallY, _motionParameters);

            _browLY = Find(parameters, ids.browLY, _faceParameters);
            _browRY = Find(parameters, ids.browRY, _faceParameters);
            _browLX = Find(parameters, ids.browLX, _faceParameters);
            _browRX = Find(parameters, ids.browRX, _faceParameters);
            _browLAngle = Find(parameters, ids.browLAngle, _faceParameters);
            _browRAngle = Find(parameters, ids.browRAngle, _faceParameters);
            _browLForm = Find(parameters, ids.browLForm, _faceParameters);
            _browRForm = Find(parameters, ids.browRForm, _faceParameters);
            _eyeLSmile = Find(parameters, ids.eyeLSmile, _faceParameters);
            _eyeRSmile = Find(parameters, ids.eyeRSmile, _faceParameters);
            _mouthForm = Find(parameters, ids.mouthForm, _faceParameters);
            _cheek = Find(parameters, ids.cheek, _faceParameters);
            _tears = Find(parameters, ids.tears, _faceParameters);
            _arm = Find(parameters, ids.arm, _faceParameters);

            // 目の開きと口の開きは LateUpdate で後乗せするだけなので、止めたときに戻す対象には入れない。
            _eyeLOpen = Find(parameters, ids.eyeLOpen, null);
            _eyeROpen = Find(parameters, ids.eyeROpen, null);
            _mouthOpen = Find(parameters, ids.mouthOpen, null);

            for (int i = 0; i < _motionParameters.Count; i++) _motionSet.Add(_motionParameters[i]);
            for (int i = 0; i < _faceParameters.Count; i++) _faceSet.Add(_faceParameters[i]);
            if (_eyeLOpen != null) _faceSet.Add(_eyeLOpen);
            if (_eyeROpen != null) _faceSet.Add(_eyeROpen);
            if (_mouthOpen != null) _faceSet.Add(_mouthOpen);

            GameObject root = found.gameObject;
            _store = root.GetComponent<CubismParameterStore>();
            _eyeBlink = root.GetComponent<CubismEyeBlinkController>();
            _mouth = root.GetComponent<CubismMouthController>();
            _audioMouthInput = root.GetComponent<CubismAudioMouthInput>();
            BindPhysicsWind(root.GetComponent<CubismPhysicsController>());

            _bound = true;
            return true;
        }

        private static CubismParameter Find(CubismParameter[] parameters, string id, List<CubismParameter> collect)
        {
            if (string.IsNullOrEmpty(id)) return null;

            // 差し替え後のモデルに無いパラメータは黙って飛ばす。
            CubismParameter parameter = parameters.FindById(id);
            if (parameter != null && collect != null && !collect.Contains(parameter)) collect.Add(parameter);
            return parameter;
        }

        /// <summary>
        /// 髪の物理演算の「風」を書き換えられるようにする。CubismPhysicsController は物理リグを公開していないので、
        /// 非公開フィールドを 1 度だけ取り出す。取れなければ風は使わず、顔と体の動きだけで髪を揺らす。
        /// </summary>
        private void BindPhysicsWind(CubismPhysicsController physics)
        {
            _physicsRig = null;
            if (physics == null) return;

            try
            {
                FieldInfo field = typeof(CubismPhysicsController).GetField(
                    "_rig", BindingFlags.Instance | BindingFlags.NonPublic);
                _physicsRig = field != null ? field.GetValue(physics) as CubismPhysicsRig : null;
            }
            catch (Exception)
            {
                _physicsRig = null;
            }

            if (_physicsRig != null) _basePhysicsWind = _physicsRig.Wind;
        }

        /// <summary>無効化・モデル差し替えのときに、書き込んだものを元へ戻す。</summary>
        private void ReleaseModel()
        {
            if (_physicsRig != null) _physicsRig.Wind = _basePhysicsWind;

            if (_appliedRootMotion && stage != null) stage.SetMotionOffset(Vector2.zero, 0f);
            _appliedRootMotion = false;

            if (_bound && _cubismModel != null)
            {
                // 基礎モーションとして書いた値は CubismParameterStore に「下地」として保存されている。
                // いったん下地へ戻し、自分が動かしたパラメータだけ既定値にしてから保存し直す。
                bool hasStore = _store != null && _store.enabled;
                if (hasStore) _store.RestoreParameters();

                ResetToDefault(_motionParameters);
                ResetToDefault(_faceParameters);

                if (hasStore) _store.SaveParameters();
            }

            if (_motion != null) _motion.Restart();
        }

        private static void ResetToDefault(List<CubismParameter> parameters)
        {
            for (int i = 0; i < parameters.Count; i++)
            {
                CubismParameter parameter = parameters[i];
                if (parameter != null) parameter.Value = parameter.DefaultValue;
            }
        }

        private void Unbind()
        {
            if (_bound) ReleaseModel();

            _bound = false;
            _cubismModel = null;
            _store = null;
            _eyeBlink = null;
            _mouth = null;
            _audioMouthInput = null;
            _physicsRig = null;
            _motionParameters.Clear();
            _faceParameters.Clear();
            _motionSet.Clear();
            _faceSet.Clear();
        }

        private void OnValidate()
        {
            if (settings != null) settings.Sanitize();
        }
    }
}
