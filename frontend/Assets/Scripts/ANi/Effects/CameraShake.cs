using UnityEngine;

namespace ANi.Effects
{
    /// <summary>
    /// FE-P0-3: カメラの微小シェイク。カメラ位置に小さなずれを足し、次のフレームで必ず引き戻すので、
    /// カメラの元の位置や <see cref="ResponsiveCamera"/> の画角調整（orthographicSize）には干渉しない。
    /// </summary>
    [DefaultExecutionOrder(200)]
    [DisallowMultipleComponent]
    [AddComponentMenu("ANi/Camera Shake")]
    public sealed class CameraShake : MonoBehaviour
    {
        [Tooltip("揺らすカメラ。空なら Main Camera。")]
        [SerializeField] private Camera targetCamera;

        [Tooltip("最大の振れ幅（画面の高さに対する割合）。")]
        [SerializeField] private float amplitude = 0.006f;

        [Tooltip("揺れの速さ。")]
        [SerializeField] private float frequency = 26f;

        [Tooltip("強さが目標に追従する時定数（秒）。")]
        [SerializeField] private float smoothingSeconds = 0.06f;

        private Transform _target;
        private Vector3 _appliedOffset;
        private float _intensityTarget;
        private float _intensity;
        private float _noiseTime;

        /// <summary>揺れの強さ 0〜1。0 で停止。</summary>
        public float Intensity
        {
            get => _intensityTarget;
            set => _intensityTarget = Mathf.Clamp01(value);
        }

        private void Awake()
        {
            if (targetCamera == null) targetCamera = Camera.main;
            _target = targetCamera != null ? targetCamera.transform : null;
        }

        private void OnDisable()
        {
            RemoveOffset();
            _intensity = 0f;
        }

        private void LateUpdate()
        {
            if (_target == null) return;

            RemoveOffset();

            float deltaTime = Time.unscaledDeltaTime;
            float factor = smoothingSeconds > 0f ? 1f - Mathf.Exp(-deltaTime / smoothingSeconds) : 1f;
            _intensity += (_intensityTarget - _intensity) * factor;
            if (_intensityTarget <= 0f && _intensity < 0.001f) _intensity = 0f;
            if (_intensity <= 0f) return;

            _noiseTime += deltaTime * frequency;
            float viewHeight = targetCamera.orthographic ? targetCamera.orthographicSize * 2f : 1f;
            float range = amplitude * viewHeight * _intensity;
            Vector3 offset = _target.right * ((Mathf.PerlinNoise(_noiseTime, 1.7f) - 0.5f) * 2f * range)
                + _target.up * ((Mathf.PerlinNoise(9.2f, _noiseTime) - 0.5f) * 2f * range);

            _target.position += offset;
            _appliedOffset = offset;
        }

        private void RemoveOffset()
        {
            if (_target != null && _appliedOffset != Vector3.zero) _target.position -= _appliedOffset;
            _appliedOffset = Vector3.zero;
        }

        private void OnValidate()
        {
            amplitude = Mathf.Max(amplitude, 0f);
            frequency = Mathf.Max(frequency, 0f);
            smoothingSeconds = Mathf.Max(smoothingSeconds, 0f);
        }
    }
}
