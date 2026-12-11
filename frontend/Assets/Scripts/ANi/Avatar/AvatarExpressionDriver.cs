using System;
using System.Collections.Generic;
using Live2D.Cubism.Core;
using Live2D.Cubism.Framework;
using Live2D.Cubism.Framework.Expression;
using UnityEngine;

namespace ANi.Avatar
{
    /// <summary>ANi のセッション演出で使う表情。</summary>
    public enum AvatarExpression
    {
        Normal,
        Smile,
        Surprised,
        Wind,
        Cry,
    }

    /// <summary>
    /// Live2D パラメータ 1 個ぶんの目標値。モデルに無い ID は無視される。
    /// </summary>
    [Serializable]
    public struct ParameterTarget
    {
        [Tooltip("Live2D パラメータ ID（例: ParamEyeLOpen）。モデルに無ければ無視します。")]
        public string id;

        [Tooltip("目標値。パラメータの最小〜最大に丸められます。")]
        public float value;

        public ParameterTarget(string id, float value)
        {
            this.id = id;
            this.value = value;
        }
    }

    /// <summary>
    /// 表情 1 つぶんの設定。.exp3 があればそれを再生し、無ければ <see cref="fallback"/> のパラメータ値で代用する。
    /// </summary>
    [Serializable]
    public sealed class ExpressionSlot
    {
        [Tooltip(".exp3 から生成された表情アセット（.exp3.asset）。複数入れるとランダムに 1 つ選びます。"
            + "空、またはモデルの Expressions List に入っていない場合はフォールバックを使います。")]
        public CubismExpressionData[] assets = Array.Empty<CubismExpressionData>();

        [Tooltip(".exp3 が目を閉じる・細める表情なら ON。まばたき制御が表情を上書きしないように止めます。")]
        public bool disableEyeBlink;

        [Tooltip(".exp3 が無いときに使うパラメータ値（フォールバック）。")]
        public ParameterTarget[] fallback = Array.Empty<ParameterTarget>();
    }

    /// <summary>
    /// FE-P0-3: セッション演出用の表情切替。
    ///
    /// - normal / smile は既存の <see cref="Live2DExpressionController"/> に任せる。
    /// - surprised / wind / cry は、Inspector に .exp3 アセットが設定されていればそれを再生し、
    ///   未設定ならフォールバックのパラメータ値を毎フレーム上書きして表情を作る。
    /// - モデルが無い・パラメータが無い・コントローラーが無い場合はその部分だけ何もしない（エラーにしない）。
    ///
    /// パラメータの上書きは、CubismUpdateController（表情 300 / まばたき 400 など）が走り終わった後の
    /// LateUpdate で行う。CubismModel がネイティブへ値を書き出すのは全 LateUpdate の後なので、同じフレームに反映される。
    /// </summary>
    [DefaultExecutionOrder(20000)]
    [DisallowMultipleComponent]
    [AddComponentMenu("ANi/Avatar Expression Driver")]
    public sealed class AvatarExpressionDriver : MonoBehaviour
    {
        private const string LogPrefix = "[ANi][Expression] ";
        private const int FallbackPoseCount = 4; // Smile, Surprised, Wind, Cry

        [Tooltip("Live2D モデルのルート（CubismModel が付いている GameObject）。空なら自動で探します。")]
        [SerializeField] private GameObject model;

        [Tooltip("プロシージャルモーション。これが動かしているパラメータは、フォールバック表情では上書きしません"
            + "（空なら同じ GameObject／シーンから探します）。")]
        [SerializeField] private AvatarMotionDriver motion;

        [Header("表情スロット（後から .exp3 を差し込めます）")]
        [SerializeField] private ExpressionSlot surprised = new ExpressionSlot
        {
            fallback = new[]
            {
                new ParameterTarget("ParamEyeLOpen", 1.2f),
                new ParameterTarget("ParamEyeROpen", 1.2f),
                new ParameterTarget("ParamEyeLSmile", 0f),
                new ParameterTarget("ParamEyeRSmile", 0f),
                new ParameterTarget("ParamBrowLForm", -0.3f),
                new ParameterTarget("ParamBrowRForm", -0.3f),
                new ParameterTarget("ParamMouthForm", -0.4f),
                new ParameterTarget("ParamMouthOpenY", 0.7f),
                new ParameterTarget("ParamAngleY", 8f),
                new ParameterTarget("teareyes", 0f),
                new ParameterTarget("arm", 0f),
            },
        };

        [SerializeField] private ExpressionSlot wind = new ExpressionSlot
        {
            disableEyeBlink = true,
            fallback = new[]
            {
                new ParameterTarget("ParamEyeLOpen", 0f),
                new ParameterTarget("ParamEyeROpen", 0.35f),
                new ParameterTarget("ParamEyeLSmile", 0f),
                new ParameterTarget("ParamEyeRSmile", 0f),
                new ParameterTarget("ParamBrowLForm", -0.9f),
                new ParameterTarget("ParamBrowRForm", -0.9f),
                new ParameterTarget("ParamMouthForm", -1f),
                new ParameterTarget("ParamMouthOpenY", 0.25f),
                new ParameterTarget("ParamAngleY", 6f),
                new ParameterTarget("ParamAngleZ", -8f),
                new ParameterTarget("ParamBodyAngleZ", -6f),
                new ParameterTarget("teareyes", 0.4f),
                new ParameterTarget("arm", 0f),
            },
        };

        // 口の開き（ParamMouthOpenY）は入れていない。泣き声のリップシンクを上書きしないため。
        [SerializeField] private ExpressionSlot cry = new ExpressionSlot
        {
            disableEyeBlink = true,
            fallback = new[]
            {
                new ParameterTarget("ParamEyeLOpen", 0.55f),
                new ParameterTarget("ParamEyeROpen", 0.55f),
                new ParameterTarget("ParamEyeLSmile", 0f),
                new ParameterTarget("ParamEyeRSmile", 0f),
                new ParameterTarget("ParamBrowLForm", -1f),
                new ParameterTarget("ParamBrowRForm", -1f),
                new ParameterTarget("ParamMouthForm", -1f),
                new ParameterTarget("ParamCheek", 1f),
                new ParameterTarget("ParamAngleY", -10f),
                new ParameterTarget("ParamAngleZ", 5f),
                new ParameterTarget("teareyes", 1f),
                new ParameterTarget("arm", 0f),
            },
        };

        [Header("フォールバック")]
        [Tooltip("Live2DExpressionController が無いモデルで smile（煽り）の代わりに使うパラメータ値。目は自動まばたき、腕は AvatarMotionDriver に任せます。")]
        [SerializeField] private ParameterTarget[] smileFallback =
        {
            new ParameterTarget("ParamEyeLSmile", 0.6f),
            new ParameterTarget("ParamEyeRSmile", 0.6f),
            new ParameterTarget("ParamMouthForm", 1f),
            new ParameterTarget("teareyes", 0f),
        };

        [Tooltip("フォールバック表情へ切り替わる速さ（時定数・秒）。")]
        [SerializeField] private float fallbackFadeSeconds = 0.1f;

        private sealed class DrivenParameter
        {
            public CubismParameter Parameter;
            public readonly float[] Targets = new float[FallbackPoseCount];
            public readonly bool[] HasTarget = new bool[FallbackPoseCount];
            public bool WroteLastFrame;
            public float LastWritten;
            public float LastBase;
        }

        private readonly float[] _poseWeights = new float[FallbackPoseCount];
        private readonly List<DrivenParameter> _driven = new List<DrivenParameter>();
        private CubismModel _cubismModel;
        private Live2DExpressionController _baseController;
        private CubismExpressionController _expressionController;
        private CubismEyeBlinkController _eyeBlinkController;
        private CubismAutoEyeBlinkInput _autoEyeBlinkInput;
        private bool _resolvedModel;
        private bool _resolvedParameters;
        private bool _warnedMissingAsset;
        private int _activePose = -1;

        /// <summary>現在の表情。</summary>
        public AvatarExpression Current { get; private set; } = AvatarExpression.Normal;

        /// <summary>直近の <see cref="SetExpression"/> がフォールバック（パラメータ上書き）で表現されているか。</summary>
        public bool IsUsingFallback => _activePose >= 0;

        /// <summary>対象モデルを差し替える（null で自動検索に戻す）。</summary>
        public void SetModel(GameObject newModel)
        {
            model = newModel;
            _resolvedModel = false;
            _resolvedParameters = false;
            _driven.Clear();
        }

        /// <summary>表情を切り替える。同じ表情を続けて指定しても再生し直さない。</summary>
        public void SetExpression(AvatarExpression expression, bool force = false)
        {
            if (!force && expression == Current && _resolvedModel) return;

            ResolveModel();
            Current = expression;

            switch (expression)
            {
                case AvatarExpression.Normal:
                    PlayBase("normal", eyeBlink: true);
                    _activePose = -1;
                    break;

                case AvatarExpression.Smile:
                    _activePose = PlayBase("smile", eyeBlink: true) ? -1 : 0;
                    break;

                case AvatarExpression.Surprised:
                    _activePose = PlaySlot(surprised) ? -1 : 1;
                    break;

                case AvatarExpression.Wind:
                    _activePose = PlaySlot(wind) ? -1 : 2;
                    break;

                case AvatarExpression.Cry:
                    _activePose = PlaySlot(cry) ? -1 : 3;
                    break;
            }

            // フォールバックは normal の上に重ねる（直前の smile などが残らないようにする）。
            if (_activePose >= 1) PlayBase("normal", eyeBlink: true);
        }

        private void OnDisable()
        {
            for (int i = 0; i < _poseWeights.Length; i++) _poseWeights[i] = 0f;
            for (int i = 0; i < _driven.Count; i++) _driven[i].WroteLastFrame = false;
        }

        private void LateUpdate()
        {
            float factor = SmoothingFactor(Time.unscaledDeltaTime, fallbackFadeSeconds);
            bool anyWeight = false;
            for (int i = 0; i < _poseWeights.Length; i++)
            {
                float target = i == _activePose ? 1f : 0f;
                _poseWeights[i] += (target - _poseWeights[i]) * factor;
                if (Mathf.Abs(target - _poseWeights[i]) < 0.001f) _poseWeights[i] = target;
                if (_poseWeights[i] > 0f) anyWeight = true;
            }

            if (!anyWeight)
            {
                for (int i = 0; i < _driven.Count; i++) _driven[i].WroteLastFrame = false;
                return;
            }

            ResolveModel();
            ResolveParameters();

            for (int i = 0; i < _driven.Count; i++)
            {
                DrivenParameter driven = _driven[i];
                CubismParameter parameter = driven.Parameter;
                if (parameter == null) continue;

                // モーション側が動かしているパラメータは任せる（二重に上書きすると、髪の物理演算に渡した
                // 角度と見た目がずれたり、涙・眉の動きが止まったりする）。
                if (motion != null && motion.Owns(parameter))
                {
                    driven.WroteLastFrame = false;
                    continue;
                }

                // 通常は CubismParameterStore が毎フレーム元の値へ戻してくれる。戻す仕組みが無いモデルでは
                // 前フレームに自分が書いた値がそのまま残るので、その場合は覚えておいた元の値を基準にする。
                float current = parameter.Value;
                float baseValue = driven.WroteLastFrame && Mathf.Approximately(current, driven.LastWritten)
                    ? driven.LastBase
                    : current;

                float value = baseValue;
                for (int pose = 0; pose < FallbackPoseCount; pose++)
                {
                    if (!driven.HasTarget[pose] || _poseWeights[pose] <= 0f) continue;
                    value = Mathf.Lerp(value, driven.Targets[pose], _poseWeights[pose]);
                }

                parameter.Value = value;
                driven.LastBase = baseValue;
                driven.LastWritten = value;
                driven.WroteLastFrame = true;
            }
        }

        /// <summary>既存の Live2DExpressionController 経由で normal / smile を再生する。無ければ false。</summary>
        private bool PlayBase(string expressionName, bool eyeBlink)
        {
            if (_baseController != null && _expressionController != null)
            {
                // まばたきの有効/無効も既存コントローラーが表情に合わせて切り替える。
                _baseController.ChangeExpressionon(expressionName);
                return true;
            }

            if (_expressionController != null) _expressionController.CurrentExpressionIndex = -1;
            SetEyeBlinkEnabled(eyeBlink);
            return false;
        }

        /// <summary>スロットの .exp3 アセットを再生する。使えるアセットが無ければ false。</summary>
        private bool PlaySlot(ExpressionSlot slot)
        {
            if (slot == null || slot.assets == null || slot.assets.Length == 0) return false;

            bool anyAssigned = false;
            for (int i = 0; i < slot.assets.Length; i++)
            {
                if (slot.assets[i] != null) anyAssigned = true;
            }
            if (!anyAssigned) return false;

            CubismExpressionData[] list = _expressionController != null && _expressionController.ExpressionsList != null
                ? _expressionController.ExpressionsList.CubismExpressionObjects
                : null;

            // 複数あればランダムに 1 つ。開始位置だけランダムにして、リストに入っている最初の 1 つを使う。
            int start = UnityEngine.Random.Range(0, slot.assets.Length);
            for (int offset = 0; offset < slot.assets.Length && list != null; offset++)
            {
                CubismExpressionData asset = slot.assets[(start + offset) % slot.assets.Length];
                if (asset == null) continue;

                int index = Array.IndexOf(list, asset);
                if (index < 0) continue;

                _expressionController.CurrentExpressionIndex = index;
                SetEyeBlinkEnabled(!slot.disableEyeBlink);
                return true;
            }

            if (!_warnedMissingAsset)
            {
                _warnedMissingAsset = true;
                Debug.LogWarning(
                    LogPrefix + "設定された .exp3 アセットがモデルの Expressions List に入っていない"
                    + "（または CubismExpressionController が無い）ため、パラメータのフォールバックで表情を作ります。",
                    this);
            }

            return false;
        }

        private void SetEyeBlinkEnabled(bool enable)
        {
            if (_autoEyeBlinkInput != null)
            {
                _autoEyeBlinkInput.enabled = enable;
                if (enable) _autoEyeBlinkInput.Reset();
            }

            if (_eyeBlinkController != null) _eyeBlinkController.enabled = enable;
        }

        private void ResolveModel()
        {
            if (_resolvedModel && _cubismModel != null) return;
            _resolvedModel = true;

            if (motion == null) motion = GetComponent<AvatarMotionDriver>();
            if (motion == null) motion = FindFirstObjectByType<AvatarMotionDriver>();

            _cubismModel = model != null ? model.GetComponentInChildren<CubismModel>(true) : null;
            if (_cubismModel == null) _cubismModel = FindFirstObjectByType<CubismModel>();

            if (_cubismModel == null)
            {
                _baseController = null;
                _expressionController = null;
                _eyeBlinkController = null;
                _autoEyeBlinkInput = null;
                return;
            }

            GameObject root = _cubismModel.gameObject;
            _baseController = root.GetComponent<Live2DExpressionController>();
            _expressionController = root.GetComponent<CubismExpressionController>();
            _eyeBlinkController = root.GetComponent<CubismEyeBlinkController>();
            _autoEyeBlinkInput = root.GetComponent<CubismAutoEyeBlinkInput>();
        }

        private void ResolveParameters()
        {
            if (_resolvedParameters) return;
            if (_cubismModel == null) return;

            CubismParameter[] parameters = _cubismModel.Parameters;
            if (parameters == null) return;

            _resolvedParameters = true;
            _driven.Clear();
            AddPose(parameters, 0, smileFallback);
            AddPose(parameters, 1, surprised != null ? surprised.fallback : null);
            AddPose(parameters, 2, wind != null ? wind.fallback : null);
            AddPose(parameters, 3, cry != null ? cry.fallback : null);
        }

        private void AddPose(CubismParameter[] parameters, int pose, ParameterTarget[] targets)
        {
            if (targets == null) return;

            for (int i = 0; i < targets.Length; i++)
            {
                string id = targets[i].id;
                if (string.IsNullOrEmpty(id)) continue;

                // 差し替え後のモデルに無いパラメータは黙って飛ばす。
                CubismParameter parameter = parameters.FindById(id);
                if (parameter == null) continue;

                DrivenParameter driven = null;
                for (int j = 0; j < _driven.Count; j++)
                {
                    if (_driven[j].Parameter == parameter)
                    {
                        driven = _driven[j];
                        break;
                    }
                }

                if (driven == null)
                {
                    driven = new DrivenParameter { Parameter = parameter };
                    _driven.Add(driven);
                }

                driven.Targets[pose] = Mathf.Clamp(targets[i].value, parameter.MinimumValue, parameter.MaximumValue);
                driven.HasTarget[pose] = true;
            }
        }

        private static float SmoothingFactor(float deltaTime, float timeConstant)
        {
            if (timeConstant <= 0f) return 1f;
            if (deltaTime <= 0f) return 0f;
            return 1f - Mathf.Exp(-deltaTime / timeConstant);
        }

        private void OnValidate()
        {
            fallbackFadeSeconds = Mathf.Max(fallbackFadeSeconds, 0f);
            // 再生中に Inspector でフォールバック値を変えたら、次のフレームで拾い直す。
            _resolvedParameters = false;
        }
    }
}
