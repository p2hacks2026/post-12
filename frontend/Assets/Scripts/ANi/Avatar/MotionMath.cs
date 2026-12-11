using System;

namespace ANi.Avatar
{
    /// <summary>
    /// 減衰ばね 1 本ぶんの状態（値と速度）。目標値へ「行き過ぎてから戻る」動きを作る。
    ///
    /// 厳密解で進めるので、フレームレートが変わっても同じ軌跡になり、dt が大きくても発散しない。
    /// UnityEngine に依存しない（EditMode テスト対象）。
    /// </summary>
    public struct SpringValue
    {
        /// <summary>現在の値。</summary>
        public float Value;

        /// <summary>現在の速度（値 / 秒）。</summary>
        public float Velocity;

        /// <summary>値を指定して静止させる。</summary>
        public void Reset(float value)
        {
            Value = value;
            Velocity = 0f;
        }

        /// <summary>速度を足す（ビクッとさせる・しゃくり上げさせる、などの瞬間的な力）。</summary>
        public void AddImpulse(float velocity)
        {
            Velocity += velocity;
        }

        /// <summary>
        /// 目標値 <paramref name="target"/> へ向けて <paramref name="deltaTime"/> 秒ぶん進める。
        /// </summary>
        /// <param name="target">目標値。</param>
        /// <param name="deltaTime">進める秒数。0 以下なら何もしない。</param>
        /// <param name="frequencyHz">ばねの速さ（1 秒あたりの振動回数）。0 以下なら即座に目標値へ移る。</param>
        /// <param name="dampingRatio">減衰比。1 で行き過ぎなし、1 未満で行き過ぎて揺れる、0 で揺れ続ける。</param>
        public void Step(float target, float deltaTime, float frequencyHz, float dampingRatio)
        {
            if (deltaTime <= 0f) return;

            if (frequencyHz <= 0f)
            {
                Value = target;
                Velocity = 0f;
                return;
            }

            float omega = 2f * MathF.PI * frequencyHz;
            float zeta = dampingRatio < 0f ? 0f : dampingRatio;
            float offset = Value - target;
            float velocity = Velocity;

            if (zeta < 0.999f)
            {
                // 不足減衰: 揺れながら収束する。
                float decay = zeta * omega;
                float dampedOmega = omega * MathF.Sqrt(1f - zeta * zeta);
                float envelope = MathF.Exp(-decay * deltaTime);
                float cos = MathF.Cos(dampedOmega * deltaTime);
                float sin = MathF.Sin(dampedOmega * deltaTime);

                Value = target + envelope * (offset * cos + (velocity + decay * offset) / dampedOmega * sin);
                Velocity = envelope * (velocity * cos - (decay * velocity + omega * omega * offset) / dampedOmega * sin);
            }
            else if (zeta <= 1.001f)
            {
                // 臨界減衰: 行き過ぎずに最短で収束する。
                float envelope = MathF.Exp(-omega * deltaTime);
                float slope = velocity + omega * offset;

                Value = target + envelope * (offset + slope * deltaTime);
                Velocity = envelope * (velocity - omega * slope * deltaTime);
            }
            else
            {
                // 過減衰: ゆっくり収束する。
                float root = omega * MathF.Sqrt(zeta * zeta - 1f);
                float slow = -zeta * omega + root;
                float fast = -zeta * omega - root;
                float fastWeight = (velocity - slow * offset) / (fast - slow);
                float slowWeight = offset - fastWeight;
                float slowTerm = slowWeight * MathF.Exp(slow * deltaTime);
                float fastTerm = fastWeight * MathF.Exp(fast * deltaTime);

                Value = target + slowTerm + fastTerm;
                Velocity = slow * slowTerm + fast * fastTerm;
            }
        }

        /// <summary>
        /// 静止したばねに与えると、ちょうど <paramref name="peak"/> だけ振れてから戻ってくる速度を返す。
        /// 「何度ぶんビクッとさせるか」を角度で指定できるようにするための換算。
        /// </summary>
        public static float ImpulseForPeak(float peak, float frequencyHz, float dampingRatio)
        {
            if (frequencyHz <= 0f) return 0f;

            float omega = 2f * MathF.PI * frequencyHz;
            float zeta = dampingRatio < 0f ? 0f : dampingRatio;
            if (zeta >= 0.999f)
            {
                // 臨界減衰の頂点は t = 1/ω、振れ幅は v / (e·ω)。
                return peak * omega * MathF.E;
            }

            float phase = MathF.Acos(zeta);
            return peak * omega * MathF.Exp(zeta * phase / MathF.Sqrt(1f - zeta * zeta));
        }
    }

    /// <summary>
    /// なめらかに変化する乱数（1 次元のグラディエントノイズ）。同じ入力には必ず同じ値を返す。
    /// 出力はおよそ -1〜1、平均 0。サイン波に混ぜて「機械的でない揺れ」を作るのに使う。
    /// </summary>
    public static class SmoothNoise
    {
        /// <summary>時刻 <paramref name="t"/> のノイズ値（-1〜1）。<paramref name="seed"/> が違えば無関係な波形になる。</summary>
        public static float Sample(float t, int seed)
        {
            float floor = MathF.Floor(t);
            int cell = (int)floor;
            float x = t - floor;

            float left = Gradient(cell, seed) * x;
            float right = Gradient(cell + 1, seed) * (x - 1f);

            // 5 次の補間（両端で 1 階・2 階微分が 0）なので、つなぎ目で速度も加速度も途切れない。
            float fade = x * x * x * (x * (x * 6f - 15f) + 10f);
            return (left + (right - left) * fade) * 2f;
        }

        /// <summary>細かい揺れを重ねたノイズ（-1〜1 程度）。</summary>
        public static float Layered(float t, int seed)
        {
            return (Sample(t, seed) + 0.5f * Sample(t * 2.03f + 17.1f, seed + 101)) / 1.5f;
        }

        private static float Gradient(int cell, int seed)
        {
            return Hash01(unchecked((uint)(cell * 374761393 + seed * 668265263))) * 2f - 1f;
        }

        private static float Hash01(uint n)
        {
            n ^= n >> 16;
            n *= 0x7feb352du;
            n ^= n >> 15;
            n *= 0x846ca68bu;
            n ^= n >> 16;
            return (n & 0xFFFFFFu) / 16777215f;
        }
    }

    /// <summary>
    /// 視線の移動や眉の動きの「いつ・どちらへ」を決めるための軽い乱数（xorshift）。
    /// 種が同じなら同じ並びになる（テストで再現できる）。
    /// </summary>
    public struct MotionRandom
    {
        private uint _state;

        public MotionRandom(uint seed)
        {
            _state = seed != 0u ? seed : 0x9E3779B9u;
        }

        /// <summary>0 以上 1 未満。</summary>
        public float NextFloat()
        {
            if (_state == 0u) _state = 0x9E3779B9u;
            _state ^= _state << 13;
            _state ^= _state >> 17;
            _state ^= _state << 5;
            return (_state & 0xFFFFFFu) / 16777216f;
        }

        /// <summary><paramref name="min"/> 以上 <paramref name="max"/> 未満（max が小さい場合は min を返す）。</summary>
        public float Range(float min, float max)
        {
            return max > min ? min + (max - min) * NextFloat() : min;
        }

        /// <summary>確率 <paramref name="probability"/>（0〜1）で true。</summary>
        public bool Chance(float probability)
        {
            return NextFloat() < probability;
        }
    }

    /// <summary>モーション計算で使う小さな補助関数（System のみに依存）。</summary>
    public static class MotionMath
    {
        public static float Clamp(float value, float min, float max)
        {
            return value < min ? min : (value > max ? max : value);
        }

        public static float Clamp01(float value)
        {
            return value < 0f ? 0f : (value > 1f ? 1f : value);
        }

        public static float Lerp(float a, float b, float t)
        {
            return a + (b - a) * Clamp01(t);
        }

        /// <summary>value が from〜to のどこにあるかを 0〜1 で返す（範囲外は丸める）。</summary>
        public static float InverseLerp(float from, float to, float value)
        {
            if (MathF.Abs(to - from) < 1e-6f) return value >= to ? 1f : 0f;
            return Clamp01((value - from) / (to - from));
        }

        /// <summary>0〜1 を、両端がなだらかな 0〜1 に変換する。</summary>
        public static float SmoothStep(float t)
        {
            t = Clamp01(t);
            return t * t * (3f - 2f * t);
        }

        /// <summary>
        /// 0 → 1 → 0 と動く山 1 つ（<paramref name="phase"/> が 0〜1 の間だけ値を持つ）。
        /// 始まりと終わりの速度が 0 なので、足し込んでも動きが途切れない。うなずき・眉の跳ね上げに使う。
        /// </summary>
        public static float Bump(float phase)
        {
            if (phase <= 0f || phase >= 1f) return 0f;
            float sin = MathF.Sin(MathF.PI * phase);
            return sin * sin;
        }

        /// <summary>時定数 <paramref name="timeConstant"/> 秒の 1 次ローパス係数（フレームレートに依らない）。</summary>
        public static float SmoothingFactor(float deltaTime, float timeConstant)
        {
            if (timeConstant <= 0f) return 1f;
            if (deltaTime <= 0f) return 0f;
            return 1f - MathF.Exp(-deltaTime / timeConstant);
        }
    }
}
