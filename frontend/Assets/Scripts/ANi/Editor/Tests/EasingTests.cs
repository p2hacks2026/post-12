using ANi.Session;
using NUnit.Framework;

namespace ANi.Tests
{
    /// <summary>
    /// 演出用イージング（登場の EaseOutBack、Good! の EaseOut、ボタンの Spring）の端点と形を確認する。
    /// </summary>
    public sealed class EasingTests
    {
        private const float Tolerance = 1e-4f;

        [Test]
        public void AllCurves_StartAtZeroAndEndAtOne()
        {
            Assert.AreEqual(0f, Easing.EaseOutCubic(0f), Tolerance);
            Assert.AreEqual(1f, Easing.EaseOutCubic(1f), Tolerance);
            Assert.AreEqual(0f, Easing.EaseOutBack(0f), Tolerance);
            Assert.AreEqual(1f, Easing.EaseOutBack(1f), Tolerance);
            Assert.AreEqual(0f, Easing.Spring(0f), Tolerance);
            Assert.AreEqual(1f, Easing.Spring(1f), Tolerance);
        }

        [Test]
        public void AllCurves_ClampInputOutsideZeroToOne()
        {
            Assert.AreEqual(0f, Easing.EaseOutCubic(-2f), Tolerance);
            Assert.AreEqual(1f, Easing.EaseOutCubic(3f), Tolerance);
            Assert.AreEqual(0f, Easing.EaseOutBack(-2f), Tolerance);
            Assert.AreEqual(1f, Easing.EaseOutBack(3f), Tolerance);
            Assert.AreEqual(0f, Easing.Spring(-2f), Tolerance);
            Assert.AreEqual(1f, Easing.Spring(3f), Tolerance);
        }

        [Test]
        public void EaseOutCubic_IsMonotonicAndDecelerates()
        {
            float previous = 0f;
            for (int i = 1; i <= 100; i++)
            {
                float value = Easing.EaseOutCubic(i / 100f);
                Assert.GreaterOrEqual(value, previous);
                previous = value;
            }

            // 減速: 前半のほうが大きく進む。
            Assert.Greater(Easing.EaseOutCubic(0.5f), 0.5f);
        }

        [Test]
        public void EaseOutBack_OvershootsOnceThenSettles()
        {
            float max = 0f;
            for (int i = 0; i <= 100; i++) max = System.Math.Max(max, Easing.EaseOutBack(i / 100f));

            // 標準の行き過ぎ量ではおよそ 10% 行き過ぎる。
            Assert.That(max, Is.InRange(1.05f, 1.15f));
        }

        [Test]
        public void EaseOutBack_WithZeroOvershoot_DoesNotOvershoot()
        {
            for (int i = 0; i <= 100; i++)
            {
                Assert.LessOrEqual(Easing.EaseOutBack(i / 100f, 0f), 1f + Tolerance);
            }
        }

        [Test]
        public void Spring_OvershootsAndOscillatesAroundOne()
        {
            float max = float.MinValue;
            float minAfterPeak = float.MaxValue;
            bool peaked = false;
            float previous = 0f;
            for (int i = 1; i <= 200; i++)
            {
                float value = Easing.Spring(i / 200f);
                if (value > max) max = value;
                if (!peaked && value < previous) peaked = true;
                if (peaked && value < minAfterPeak) minAfterPeak = value;
                previous = value;
            }

            Assert.Greater(max, 1.1f, "1 を行き過ぎる");
            Assert.Less(max, 1.6f);
            Assert.Less(minAfterPeak, 1f, "戻りすぎてから収束する");
            Assert.Greater(minAfterPeak, 0.7f);
        }

        [Test]
        public void Spring_IsContinuousAtTheEnd()
        {
            Assert.AreEqual(1f, Easing.Spring(0.999f), 0.01f);
        }

        [Test]
        public void SmoothingFactor_IsFrameRateIndependent()
        {
            // 同じ時間を 1 回で進めても、半分ずつ 2 回で進めても、残る差は同じ。
            float once = 1f - Easing.SmoothingFactor(0.1f, 0.2f);
            float half = 1f - Easing.SmoothingFactor(0.05f, 0.2f);
            Assert.AreEqual(once, half * half, Tolerance);

            Assert.AreEqual(1f, Easing.SmoothingFactor(0.1f, 0f));
            Assert.AreEqual(0f, Easing.SmoothingFactor(0f, 0.2f));
        }
    }
}
