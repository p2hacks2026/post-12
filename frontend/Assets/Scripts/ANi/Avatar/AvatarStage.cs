using ANi.Session;
using Live2D.Cubism.Rendering;
using UnityEngine;

namespace ANi.Avatar
{
    /// <summary>
    /// バストアップ構図の指定。モデルの見た目の大きさ（Renderer の外接範囲）から位置とスケールを決めるので、
    /// モデルを差し替えても同じ数値で近い構図になる。
    /// </summary>
    [System.Serializable]
    public sealed class BustUpFraming
    {
        [Tooltip("モデルの全高のうち、頭のてっぺんから何割を画面に入れるか。小さいほど顔が大きく映ります。")]
        [Range(0.15f, 1f)] public float visibleFraction = 0.46f;

        [Tooltip("頭の上に空ける余白（画面の高さに対する割合）。")]
        [Range(0f, 0.4f)] public float headroom = 0.08f;

        [Tooltip("左右の位置ずらし（画面の高さに対する割合。右が正）。")]
        [Range(-0.5f, 0.5f)] public float horizontalOffset;
    }

    /// <summary>
    /// FE-P0-3: アバター全体の Transform 演出。髪や服の物理揺れに頼らず、モデル全体の拡大・傾き・小刻みな揺れと
    /// 不透明度だけで登場と被弾リアクションを作る（オリジナルモデルへ差し替えても成立させるため）。
    ///
    /// 位置・スケールは開始時の Transform を基準にして毎フレーム上書きする。構図を変えるときは、再生を止めて
    /// モデルの Transform を直接動かすか、<see cref="ApplyFraming"/>（Inspector のボタン）を使う。
    /// </summary>
    // CubismUpdateController（実行順 0）の LateUpdate より先に動かし、不透明度が同じフレームに反映されるようにする。
    [DefaultExecutionOrder(-100)]
    [DisallowMultipleComponent]
    [AddComponentMenu("ANi/Avatar Stage")]
    public sealed class AvatarStage : MonoBehaviour
    {
        private const string LogPrefix = "[ANi][Stage] ";

        [Tooltip("アバターのルート Transform（Live2D モデルのルート）。空なら CubismRenderController を探します。")]
        [SerializeField] private Transform modelRoot;

        [Tooltip("構図の基準にするカメラ。空なら Main Camera。")]
        [SerializeField] private Camera viewCamera;

        [Header("バストアップ構図（再生していないときに適用）")]
        [SerializeField] private BustUpFraming framing = new BustUpFraming();

        [Header("登場（INTRO）")]
        [Tooltip("登場開始時のスケール（1 が通常）。画面下端の中央を基点に拡大します。")]
        [SerializeField] private float entranceStartScale = 0.5f;

        [Tooltip("EaseOutBack の行き過ぎ量。0 で行き過ぎなし。")]
        [SerializeField] private float entranceOvershoot = Easing.DefaultOvershoot;

        [Tooltip("フェードイン（不透明度 0 → 1）の秒数。")]
        [SerializeField] private float fadeInSeconds = 0.3f;

        [Header("被弾リアクション（IMPACT）")]
        [Tooltip("強風時の最大の傾き（度）。負で反対向き。")]
        [SerializeField] private float maxTiltDegrees = 3f;

        [Tooltip("強風時に押されて縮む割合（0.04 で 4% 小さくなる）。")]
        [SerializeField] private float pushBackScale = 0.04f;

        [Tooltip("小刻みな揺れの最大振れ幅（画面の高さに対する割合）。")]
        [SerializeField] private float shakeAmplitude = 0.012f;

        [Tooltip("小刻みな揺れの速さ。")]
        [SerializeField] private float shakeFrequency = 18f;

        [Tooltip("驚いた瞬間に一瞬大きくなる割合。")]
        [SerializeField] private float punchScale = 0.06f;

        [Tooltip("驚いた瞬間の拡大が収まるまでの秒数。")]
        [SerializeField] private float punchSeconds = 0.25f;

        [Tooltip("傾き・揺れが目標に追従する時定数（秒）。")]
        [SerializeField] private float reactionSmoothingSeconds = 0.08f;

        private CubismRenderController _renderController;
        private bool _resolved;
        private bool _hasBasePose;
        private Vector3 _basePosition;
        private Quaternion _baseRotation;
        private Vector3 _baseScale;
        private Vector3 _pivot;
        private float _viewHeight = 1f;

        private bool _visible = true;
        private float _entranceTime;
        private float _entranceDuration;
        private bool _entrancePlaying;
        private float _opacity = 1f;

        private float _tiltTarget;
        private float _shakeTarget;
        private float _tilt;
        private float _shake;
        private float _punchRemaining;
        private float _noiseTime;
        private Vector2 _motionOffset;
        private float _motionTilt;

        /// <summary>アバターのルート。</summary>
        public Transform ModelRoot => modelRoot;

        /// <summary>構図設定。</summary>
        public BustUpFraming Framing => framing;

        /// <summary>登場アニメーション中か。</summary>
        public bool IsEntrancePlaying => _entrancePlaying;

        /// <summary>対象モデルを差し替える（null で自動検索に戻す）。</summary>
        public void SetModelRoot(Transform newRoot)
        {
            modelRoot = newRoot;
            _resolved = false;
            _hasBasePose = false;
        }

        /// <summary>アバターを即座に隠す（INTRO の「背景のみ」）。</summary>
        public void HideImmediate()
        {
            EnsureBasePose();
            _visible = false;
            _entrancePlaying = false;
            _opacity = 0f;
            ResetReaction();
            ApplyPose();
        }

        /// <summary>アバターを即座に通常表示へ戻す。</summary>
        public void ShowImmediate()
        {
            EnsureBasePose();
            _visible = true;
            _entrancePlaying = false;
            _opacity = 1f;
            ApplyPose();
        }

        /// <summary>登場アニメーション（下部中央基点の拡大＋フェードイン）を始める。</summary>
        public void PlayEntrance(float durationSeconds)
        {
            EnsureBasePose();
            CaptureViewMetrics();
            _visible = true;
            _entranceTime = 0f;
            _entranceDuration = Mathf.Max(durationSeconds, 0f);
            _entrancePlaying = _entranceDuration > 0f;
            _opacity = _entrancePlaying && fadeInSeconds > 0f ? 0f : 1f;
            ApplyPose();
        }

        /// <summary>被弾リアクションの強さ（どちらも 0〜1）。内部で滑らかに追従する。</summary>
        public void SetReaction(float tilt, float shake)
        {
            _tiltTarget = Mathf.Clamp01(tilt);
            _shakeTarget = Mathf.Clamp01(shake);
        }

        /// <summary>驚いた瞬間の「びくっ」。</summary>
        public void Punch()
        {
            _punchRemaining = punchSeconds;
        }

        /// <summary>
        /// モーション由来の「体ごとの動き」を重ねる（<see cref="AvatarMotionDriver"/> が毎フレーム呼ぶ）。
        /// 体や顔の上下のパラメータを持たないモデルでも、うなずき・しゃくり上げ・体の揺れが見えるようにするためのもの。
        /// </summary>
        /// <param name="offset">位置のずれ（画面の高さに対する割合。右・上が正）。</param>
        /// <param name="tiltDegrees">画面下端の中央を基点にした傾き（度。反時計回りが正）。</param>
        public void SetMotionOffset(Vector2 offset, float tiltDegrees)
        {
            _motionOffset = offset;
            _motionTilt = tiltDegrees;
        }

        /// <summary>
        /// バストアップ構図を適用する（モデルのスケールと位置を書き換える）。再生していないときに使う。
        /// </summary>
        /// <returns>適用できたら true。モデルやカメラ、描画範囲が見つからなければ false。</returns>
        public bool ApplyFraming()
        {
            Resolve();
            Camera cam = viewCamera != null ? viewCamera : Camera.main;
            if (modelRoot == null || cam == null) return false;
            if (!TryGetRendererBounds(modelRoot, out Bounds bounds) || bounds.size.y <= 1e-6f) return false;

            GetViewAt(cam, modelRoot.position, out Vector3 viewCenter, out float viewHeight);
            if (viewHeight <= 1e-6f) return false;

            // 頭のてっぺん（描画範囲の上端）から visibleFraction ぶんが、余白を除いた画面の高さに収まる大きさにする。
            float targetModelHeight = viewHeight * (1f - framing.headroom) / Mathf.Max(framing.visibleFraction, 0.01f);
            float scaleFactor = targetModelHeight / bounds.size.y;

#if UNITY_EDITOR
            if (!Application.isPlaying) UnityEditor.Undo.RecordObject(modelRoot, "Apply ANi bust-up framing");
#endif
            Vector3 position = modelRoot.position;
            float topOffset = (bounds.max.y - position.y) * scaleFactor;
            modelRoot.localScale *= scaleFactor;

            float targetTop = viewCenter.y + viewHeight * 0.5f - viewHeight * framing.headroom;
            position.x = viewCenter.x + viewHeight * framing.horizontalOffset;
            position.y = targetTop - topOffset;
            modelRoot.position = position;

#if UNITY_EDITOR
            // プレハブインスタンスのルートでも、変更がシーンの上書きとして保存されるようにする。
            if (!Application.isPlaying) UnityEditor.PrefabUtility.RecordPrefabInstancePropertyModifications(modelRoot);
#endif
            _hasBasePose = false;
            return true;
        }

        private void Awake()
        {
            Resolve();
        }

        private void Start()
        {
            EnsureBasePose();
        }

        private void OnDisable()
        {
            // 無効化されたら元の姿勢へ戻しておく（傾いたまま・透明なまま残さない）。
            if (!_hasBasePose || modelRoot == null) return;

            modelRoot.SetPositionAndRotation(_basePosition, _baseRotation);
            modelRoot.localScale = _baseScale;
            if (_renderController != null) _renderController.Opacity = 1f;
        }

        private void LateUpdate()
        {
            if (!_hasBasePose || modelRoot == null) return;

            float deltaTime = Time.unscaledDeltaTime;

            if (_entrancePlaying)
            {
                _entranceTime += deltaTime;
                _opacity = fadeInSeconds > 0f ? Mathf.Clamp01(_entranceTime / fadeInSeconds) : 1f;
                if (_entranceTime >= _entranceDuration)
                {
                    _entrancePlaying = false;
                    _opacity = 1f;
                }
            }

            float factor = Easing.SmoothingFactor(deltaTime, reactionSmoothingSeconds);
            _tilt += (_tiltTarget - _tilt) * factor;
            _shake += (_shakeTarget - _shake) * factor;
            if (_tiltTarget <= 0f && _tilt < 0.001f) _tilt = 0f;
            if (_shakeTarget <= 0f && _shake < 0.001f) _shake = 0f;

            _punchRemaining = Mathf.Max(_punchRemaining - deltaTime, 0f);
            _noiseTime += deltaTime * shakeFrequency;

            ApplyPose();
        }

        private void ApplyPose()
        {
            if (!_hasBasePose || modelRoot == null) return;

            float scale = 1f;
            if (_entrancePlaying && _entranceDuration > 0f)
            {
                float eased = Easing.EaseOutBack(_entranceTime / _entranceDuration, entranceOvershoot);
                scale = Mathf.LerpUnclamped(entranceStartScale, 1f, eased);
            }
            else if (!_visible)
            {
                // 不透明度を制御できないモデルでも隠せるよう、非表示中はスケール 0 にする。
                scale = _renderController != null ? entranceStartScale : 0f;
            }

            float punch = punchSeconds > 0f ? _punchRemaining / punchSeconds : 0f;
            scale *= 1f - pushBackScale * _tilt + punchScale * punch * punch;

            float angle = maxTiltDegrees * _tilt + _motionTilt;
            Vector3 jitter = new Vector3(_motionOffset.x, _motionOffset.y, 0f) * _viewHeight;
            if (_shake > 0f)
            {
                float amplitude = shakeAmplitude * _viewHeight * _shake;
                jitter.x = (Mathf.PerlinNoise(_noiseTime, 0.37f) - 0.5f) * 2f * amplitude;
                jitter.y = (Mathf.PerlinNoise(0.81f, _noiseTime) - 0.5f) * 2f * amplitude;
                angle += (Mathf.PerlinNoise(_noiseTime * 0.7f, 5.3f) - 0.5f) * 2f * _shake;
            }

            // 画面下端の中央（_pivot）を基点に、拡大と傾きをかける。
            Quaternion tilt = Quaternion.AngleAxis(angle, Vector3.forward);
            Vector3 position = _pivot + tilt * ((_basePosition - _pivot) * scale) + jitter;
            modelRoot.SetPositionAndRotation(position, tilt * _baseRotation);
            modelRoot.localScale = _baseScale * scale;

            if (_renderController != null) _renderController.Opacity = _opacity;
        }

        private void ResetReaction()
        {
            _tiltTarget = 0f;
            _shakeTarget = 0f;
            _tilt = 0f;
            _shake = 0f;
            _punchRemaining = 0f;
            _motionOffset = Vector2.zero;
            _motionTilt = 0f;
        }

        private void Resolve()
        {
            if (_resolved && modelRoot != null) return;
            _resolved = true;

            if (modelRoot == null)
            {
                CubismRenderController found = FindFirstObjectByType<CubismRenderController>();
                if (found != null) modelRoot = found.transform;
            }

            _renderController = modelRoot != null ? modelRoot.GetComponent<CubismRenderController>() : null;

            if (modelRoot == null && Application.isPlaying)
            {
                Debug.LogWarning(LogPrefix + "アバターのモデルが見つかりません。Transform 演出なしで進行します。", this);
            }
        }

        private void EnsureBasePose()
        {
            Resolve();
            if (_hasBasePose || modelRoot == null) return;

            _basePosition = modelRoot.position;
            _baseRotation = modelRoot.rotation;
            _baseScale = modelRoot.localScale;
            _hasBasePose = true;
            CaptureViewMetrics();
        }

        /// <summary>拡大・傾きの基点（画面下端の中央）と、揺れ幅の基準にする画面の高さを取り直す。</summary>
        private void CaptureViewMetrics()
        {
            Camera cam = viewCamera != null ? viewCamera : Camera.main;
            if (cam == null || !_hasBasePose)
            {
                _pivot = _basePosition;
                _viewHeight = 1f;
                return;
            }

            GetViewAt(cam, _basePosition, out Vector3 viewCenter, out float viewHeight);
            _viewHeight = viewHeight > 1e-6f ? viewHeight : 1f;
            _pivot = viewCenter - cam.transform.up * (_viewHeight * 0.5f);
        }

        /// <summary>カメラから見て <paramref name="worldPoint"/> の奥行きにある画面中心と、そこでの画面の高さ。</summary>
        private static void GetViewAt(Camera cam, Vector3 worldPoint, out Vector3 viewCenter, out float viewHeight)
        {
            Transform t = cam.transform;
            float depth = Vector3.Dot(worldPoint - t.position, t.forward);
            viewCenter = t.position + t.forward * depth;
            viewHeight = cam.orthographic
                ? cam.orthographicSize * 2f
                : 2f * Mathf.Abs(depth) * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
        }

        private static bool TryGetRendererBounds(Transform root, out Bounds bounds)
        {
            bounds = default;
            bool any = false;
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(false);
            for (int i = 0; i < renderers.Length; i++)
            {
                Bounds b = renderers[i].bounds;
                if (b.size.sqrMagnitude <= 0f) continue;

                if (!any)
                {
                    bounds = b;
                    any = true;
                }
                else
                {
                    bounds.Encapsulate(b);
                }
            }

            return any;
        }

        private void OnValidate()
        {
            entranceStartScale = Mathf.Max(entranceStartScale, 0f);
            fadeInSeconds = Mathf.Max(fadeInSeconds, 0f);
            shakeAmplitude = Mathf.Max(shakeAmplitude, 0f);
            shakeFrequency = Mathf.Max(shakeFrequency, 0f);
            punchSeconds = Mathf.Max(punchSeconds, 0f);
            reactionSmoothingSeconds = Mathf.Max(reactionSmoothingSeconds, 0f);
        }
    }
}
