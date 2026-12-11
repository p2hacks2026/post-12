using System;

namespace ANi.Session
{
    /// <summary>
    /// 演出用のイージング関数。入力 t は 0〜1（範囲外は丸める）、出力は 0 で始まり 1 で終わる。
    /// UnityEngine に依存しない純粋関数（EditMode テスト対象）。
    /// </summary>
    public static class Easing
    {
        /// <summary>EaseOutBack の標準的な行き過ぎ量。</summary>
        public const float DefaultOvershoot = 1.70158f;

        public static float Clamp01(float t)
        {
            return t < 0f ? 0f : (t > 1f ? 1f : t);
        }

        /// <summary>減速しながら 1 に届く。</summary>
        public static float EaseOutCubic(float t)
        {
            float u = 1f - Clamp01(t);
            return 1f - u * u * u;
        }

        /// <summary>いったん 1 を少し行き過ぎてから戻る（登場アニメーション用）。</summary>
        public static float EaseOutBack(float t, float overshoot = DefaultOvershoot)
        {
            float u = Clamp01(t) - 1f;
            return 1f + (overshoot + 1f) * u * u * u + overshoot * u * u;
        }

        /// <summary>
        /// 減衰ばね。1 を行き過ぎて揺れながら収束する（ボタン出現用）。
        /// </summary>
        /// <param name="t">正規化時間 0〜1。</param>
        /// <param name="damping">減衰の強さ。大きいほど早く収まる。</param>
        /// <param name="oscillations">t が 0 → 1 の間に揺れる回数。</param>
        public static float Spring(float t, float damping = 6f, float oscillations = 2f)
        {
            t = Clamp01(t);
            if (t >= 1f) return 1f;

            float envelope = MathF.Exp(-damping * t);
            // 終端でちょうど 1 になるよう、残った振れ幅を線形に打ち消す。
            float residual = MathF.Exp(-damping) * MathF.Cos(2f * MathF.PI * oscillations);
            return 1f - envelope * MathF.Cos(2f * MathF.PI * oscillations * t) + residual * t;
        }

        /// <summary>
        /// 時定数 <paramref name="timeConstant"/> の 1 次ローパスを、フレームレートに依らず同じ応答にする係数。
        /// value += (target - value) * 係数 として使う。
        /// </summary>
        public static float SmoothingFactor(float deltaTime, float timeConstant)
        {
            if (timeConstant <= 0f) return 1f;
            if (deltaTime <= 0f) return 0f;
            return 1f - MathF.Exp(-deltaTime / timeConstant);
        }
    }
}
