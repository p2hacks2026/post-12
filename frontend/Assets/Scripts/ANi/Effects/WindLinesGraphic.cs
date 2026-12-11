using UnityEngine;
using UnityEngine.UI;

namespace ANi.Effects
{
    /// <summary>
    /// FE-P0-3: 簡易風圧エフェクト（集中線）。画面の縁から中心へ向かう細い三角形を毎フレーム描き直す uGUI 描画。
    /// テクスチャもパーティクルも使わないので、追加アセット無しで動く。<see cref="Intensity"/> が 0 の間は何も描かない。
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    [AddComponentMenu("ANi/Wind Lines Graphic")]
    public sealed class WindLinesGraphic : MaskableGraphic
    {
        [Tooltip("強さ 1 のときの線の本数。")]
        [SerializeField, Range(4, 96)] private int maxLines = 40;

        [Tooltip("線の内側の端が来る位置（中心からその方向の画面端までを 1 とした割合）の最小・最大。小さいほど顔の近くまで線が伸びます。")]
        [SerializeField] private Vector2 innerRadiusRange = new Vector2(0.5f, 0.82f);

        [Tooltip("線の外側の太さ（ピクセル相当）の最小・最大。")]
        [SerializeField] private Vector2 thicknessRange = new Vector2(14f, 46f);

        [Tooltip("明るい背景でも見えるように混ぜる 2 色目（暗めの色）。1 色目は Graphic の Color です。")]
        [SerializeField] private Color accentColor = new Color(0.17f, 0.23f, 0.33f, 0.55f);

        [Tooltip("2 色目で描く線の割合（0 で 1 色目のみ）。")]
        [SerializeField, Range(0f, 1f)] private float accentRatio = 0.35f;

        [Tooltip("1 本の線が描き直されるまでの秒数の最小・最大（短いほど激しくちらつく）。")]
        [SerializeField] private Vector2 lifetimeRange = new Vector2(0.09f, 0.2f);

        [Tooltip("集中線の中心（描画範囲に対する割合。0.5, 0.5 が中央）。アバターの顔あたりに合わせます。")]
        [SerializeField] private Vector2 focus = new Vector2(0.5f, 0.62f);

        [Tooltip("強さが目標に追従する時定数（秒）。")]
        [SerializeField] private float smoothingSeconds = 0.08f;

        private float _intensityTarget;
        private float _intensity;
        private float _time;

        /// <summary>風の強さ 0〜1。0 で非表示。</summary>
        public float Intensity
        {
            get => _intensityTarget;
            set => _intensityTarget = Mathf.Clamp01(value);
        }

        protected override void Awake()
        {
            base.Awake();
            raycastTarget = false;
        }

        private void Update()
        {
            if (!Application.isPlaying) return;

            float deltaTime = Time.unscaledDeltaTime;
            float factor = smoothingSeconds > 0f ? 1f - Mathf.Exp(-deltaTime / smoothingSeconds) : 1f;
            float previous = _intensity;
            _intensity += (_intensityTarget - _intensity) * factor;
            if (_intensityTarget <= 0f && _intensity < 0.005f) _intensity = 0f;

            if (_intensity > 0f)
            {
                _time += deltaTime;
                SetVerticesDirty();
            }
            else if (previous > 0f)
            {
                // 消えるフレームで 1 度だけ描き直して、線を残さない。
                SetVerticesDirty();
            }
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (_intensity <= 0f) return;

            Rect rect = GetPixelAdjustedRect();
            Vector2 center = new Vector2(
                Mathf.LerpUnclamped(rect.xMin, rect.xMax, focus.x),
                Mathf.LerpUnclamped(rect.yMin, rect.yMax, focus.y));

            if (rect.width <= 0f || rect.height <= 0f) return;

            int lineCount = Mathf.Clamp(Mathf.CeilToInt(maxLines * Mathf.Sqrt(_intensity)), 1, maxLines);
            Color32 mainColor = color;
            Color32 secondColor = accentColor;
            float alphaScale = _intensity;

            for (int i = 0; i < lineCount; i++)
            {
                // 線ごとに寿命をずらし、寿命が切れるたびに角度・長さ・太さを引き直す（ちらつき）。
                float lifetime = Mathf.Lerp(lifetimeRange.x, lifetimeRange.y, Hash01((uint)i * 7919u + 13u));
                float clock = _time / Mathf.Max(lifetime, 0.01f) + Hash01((uint)i * 104729u + 7u);
                uint generation = (uint)Mathf.FloorToInt(clock);
                float phase = clock - generation;
                uint seed = (uint)i * 2654435761u + generation * 40503u;

                float angle = Hash01(seed) * Mathf.PI * 2f;
                float inner = Mathf.Lerp(innerRadiusRange.x, innerRadiusRange.y, Hash01(seed + 1u));
                // 強いほど線が中心へ食い込む。寿命の間に少し外へ流れる。
                inner = Mathf.Lerp(inner + 0.12f, inner, _intensity) + phase * 0.06f;
                float thickness = Mathf.Lerp(thicknessRange.x, thicknessRange.y, Hash01(seed + 2u));
                float alpha = alphaScale * (1f - phase * 0.6f) * Mathf.Lerp(0.55f, 1f, Hash01(seed + 3u));

                Vector2 direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                Vector2 normal = new Vector2(-direction.y, direction.x);
                // その方向の画面端までの距離を基準にする（縦長画面でも、どの方向の線も画面内に見える）。
                float reach = DistanceToEdge(rect, center, direction);
                Vector2 tip = center + direction * (reach * Mathf.Min(inner, 1f));
                Vector2 tail = center + direction * (reach + thickness);

                Color32 baseColor = Hash01(seed + 4u) < accentRatio ? secondColor : mainColor;
                Color32 tailColor = baseColor;
                tailColor.a = (byte)Mathf.Clamp(baseColor.a * alpha, 0f, 255f);
                Color32 tipColor = baseColor;
                tipColor.a = 0;

                int index = vh.currentVertCount;
                vh.AddVert(tip, tipColor, Vector2.zero);
                vh.AddVert(tail + normal * (thickness * 0.5f), tailColor, Vector2.zero);
                vh.AddVert(tail - normal * (thickness * 0.5f), tailColor, Vector2.zero);
                vh.AddTriangle(index, index + 1, index + 2);
            }
        }

        /// <summary>origin から direction へ進んで rect の縁に当たるまでの距離（origin が rect の外なら 0）。</summary>
        private static float DistanceToEdge(Rect rect, Vector2 origin, Vector2 direction)
        {
            float distance = float.PositiveInfinity;
            if (direction.x > 1e-5f) distance = Mathf.Min(distance, (rect.xMax - origin.x) / direction.x);
            else if (direction.x < -1e-5f) distance = Mathf.Min(distance, (rect.xMin - origin.x) / direction.x);
            if (direction.y > 1e-5f) distance = Mathf.Min(distance, (rect.yMax - origin.y) / direction.y);
            else if (direction.y < -1e-5f) distance = Mathf.Min(distance, (rect.yMin - origin.y) / direction.y);
            return float.IsInfinity(distance) ? 0f : Mathf.Max(distance, 0f);
        }

        /// <summary>整数から 0〜1 の擬似乱数を作る（同じ入力には同じ値）。</summary>
        private static float Hash01(uint n)
        {
            n ^= n >> 16;
            n *= 0x7feb352du;
            n ^= n >> 15;
            n *= 0x846ca68bu;
            n ^= n >> 16;
            return (n & 0xFFFFFFu) / 16777215f;
        }

#if UNITY_EDITOR
        protected override void OnValidate()
        {
            base.OnValidate();
            innerRadiusRange.x = Mathf.Clamp01(innerRadiusRange.x);
            innerRadiusRange.y = Mathf.Clamp(innerRadiusRange.y, innerRadiusRange.x, 1f);
            thicknessRange.x = Mathf.Max(thicknessRange.x, 0f);
            thicknessRange.y = Mathf.Max(thicknessRange.y, thicknessRange.x);
            lifetimeRange.x = Mathf.Max(lifetimeRange.x, 0.01f);
            lifetimeRange.y = Mathf.Max(lifetimeRange.y, lifetimeRange.x);
            smoothingSeconds = Mathf.Max(smoothingSeconds, 0f);
            focus.x = Mathf.Clamp01(focus.x);
            focus.y = Mathf.Clamp01(focus.y);
        }
#endif
    }
}
