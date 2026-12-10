using System;
using ANi.Audio;
using NUnit.Framework;

namespace ANi.Tests
{
    /// <summary>
    /// docs/SPEC.md 3.1 節の共通 DSP 定義どおりに算出されることを合成信号で確認する。
    /// Unity: Window > General > Test Runner > EditMode から実行。
    /// </summary>
    public sealed class AudioFeatureMathTests
    {
        private const int SampleRate = 44100;
        private const int WindowSize = 2048;

        private static float[] Sine(float amplitude, float frequencyHz, int count = WindowSize)
        {
            var samples = new float[count];
            for (int i = 0; i < count; i++)
            {
                samples[i] = amplitude * (float)Math.Sin(2.0 * Math.PI * frequencyHz * i / SampleRate);
            }

            return samples;
        }

        [Test]
        public void Silence_GivesZeroLevelsAndFloorDbfs()
        {
            LevelFeatures levels = AudioFeatureMath.ComputeLevels(new float[WindowSize]);

            Assert.AreEqual(0f, levels.Rms);
            Assert.AreEqual(0f, levels.Peak);
            Assert.AreEqual(0f, levels.ClippingRate);
            Assert.AreEqual(-140f, levels.Dbfs, 1e-3f);
        }

        [Test]
        public void EmptyInput_IsTreatedAsSilence()
        {
            LevelFeatures levels = AudioFeatureMath.ComputeLevels(ReadOnlySpan<float>.Empty);

            Assert.AreEqual(0f, levels.Rms);
            Assert.AreEqual(0f, levels.Peak);
            Assert.AreEqual(0f, levels.ClippingRate);
            Assert.AreEqual(-140f, levels.Dbfs, 1e-3f);
        }

        [Test]
        public void Sine_RmsIsAmplitudeOverRootTwo()
        {
            const float amplitude = 0.5f;
            // 窓内にちょうど整数周期が入る周波数（ビン 32）にして端数誤差を避ける。
            float frequency = 32f * SampleRate / WindowSize;

            LevelFeatures levels = AudioFeatureMath.ComputeLevels(Sine(amplitude, frequency));

            float expectedRms = amplitude / (float)Math.Sqrt(2.0);
            Assert.AreEqual(expectedRms, levels.Rms, 1e-4f);
            Assert.AreEqual(amplitude, levels.Peak, 1e-3f);
            Assert.AreEqual(20f * (float)Math.Log10(expectedRms), levels.Dbfs, 1e-2f);
            Assert.AreEqual(0f, levels.ClippingRate);
        }

        [Test]
        public void FullScaleSquare_IsZeroDbfsAndFullyClipped()
        {
            var samples = new float[WindowSize];
            for (int i = 0; i < samples.Length; i++) samples[i] = i % 2 == 0 ? 1f : -1f;

            LevelFeatures levels = AudioFeatureMath.ComputeLevels(samples);

            Assert.AreEqual(1f, levels.Rms, 1e-6f);
            Assert.AreEqual(1f, levels.Peak);
            Assert.AreEqual(0f, levels.Dbfs, 1e-4f);
            Assert.AreEqual(1f, levels.ClippingRate);
        }

        [Test]
        public void ClippingRate_CountsSamplesAtOrAboveThreshold()
        {
            // 0.99 ちょうど・負側・閾値未満を混ぜる: 8 サンプル中 3 つがクリップ。
            var samples = new[] { 0.99f, -1f, 1f, 0.98f, -0.5f, 0f, 0.1f, -0.98f };

            LevelFeatures levels = AudioFeatureMath.ComputeLevels(samples);

            Assert.AreEqual(3f / 8f, levels.ClippingRate, 1e-6f);
            Assert.AreEqual(1f, levels.Peak);
        }

        [Test]
        public void RmsToDbfs_MatchesContract()
        {
            Assert.AreEqual(0f, AudioFeatureMath.RmsToDbfs(1f), 1e-5f);
            Assert.AreEqual(-20f, AudioFeatureMath.RmsToDbfs(0.1f), 1e-4f);
            Assert.AreEqual(-140f, AudioFeatureMath.RmsToDbfs(0f), 1e-3f);
            Assert.AreEqual(-140f, AudioFeatureMath.RmsToDbfs(1e-9f), 1e-3f);
        }
    }
}
