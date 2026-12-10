using System;

namespace ANi.Audio
{
    /// <summary>
    /// 1 解析窓ぶんの音量特徴量（docs/SPEC.md 3.1 節）。
    /// </summary>
    public readonly struct LevelFeatures
    {
        /// <summary>RMS = sqrt(mean(x^2))。</summary>
        public readonly float Rms;

        /// <summary>Peak = max(|x|)。</summary>
        public readonly float Peak;

        /// <summary>dBFS = 20 * log10(max(RMS, 1e-7))。</summary>
        public readonly float Dbfs;

        /// <summary>|x| >= 0.99 のサンプル割合（0〜1）。</summary>
        public readonly float ClippingRate;

        public LevelFeatures(float rms, float peak, float dbfs, float clippingRate)
        {
            Rms = rms;
            Peak = peak;
            Dbfs = dbfs;
            ClippingRate = clippingRate;
        }
    }

    /// <summary>
    /// フロント ⇔ バックエンド共通の DSP 定義（docs/SPEC.md 3.1 節）。
    /// backend/ の Python 実装と同じ式を使うこと。UnityEngine に依存しない純粋関数のみを置く。
    /// </summary>
    public static class AudioFeatureMath
    {
        /// <summary>dBFS 算出時の RMS 下限（共通契約値。-140 dBFS に相当）。</summary>
        public const float DbfsFloorRms = 1e-7f;

        /// <summary>クリッピングとみなす振幅（共通契約値）。</summary>
        public const float ClippingThreshold = 0.99f;

        /// <summary>RMS を dBFS に変換する。</summary>
        public static float RmsToDbfs(float rms)
        {
            return 20f * MathF.Log10(MathF.Max(rms, DbfsFloorRms));
        }

        /// <summary>
        /// RMS / Peak / dBFS / ClippingRate を 1 パスで算出する（ヒープ確保なし）。
        /// 空の入力は無音として扱う。
        /// </summary>
        public static LevelFeatures ComputeLevels(ReadOnlySpan<float> samples)
        {
            int count = samples.Length;
            if (count == 0)
            {
                return new LevelFeatures(0f, 0f, RmsToDbfs(0f), 0f);
            }

            // float32 の累積誤差を避けるため二乗和は double で持つ。
            double sumSquares = 0.0;
            float peak = 0f;
            int clipped = 0;

            for (int i = 0; i < count; i++)
            {
                float x = samples[i];
                float abs = MathF.Abs(x);
                sumSquares += (double)x * x;
                if (abs > peak) peak = abs;
                if (abs >= ClippingThreshold) clipped++;
            }

            float rms = (float)Math.Sqrt(sumSquares / count);
            return new LevelFeatures(rms, peak, RmsToDbfs(rms), (float)clipped / count);
        }
    }
}
