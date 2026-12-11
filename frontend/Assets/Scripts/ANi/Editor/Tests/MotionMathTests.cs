using System;
using ANi.Avatar;
using NUnit.Framework;

namespace ANi.Tests
{
    /// <summary>
    /// プロシージャルモーションの部品（減衰ばね・なめらかな乱数・山形の関数）が、
    /// フレームレートに依らず、途切れず、発散しないことを確認する。
    /// </summary>
    public sealed class MotionMathTests
    {
        [Test]
        public void Spring_ConvergesToTarget()
        {
            var spring = new SpringValue();
            for (int i = 0; i < 600; i++) spring.Step(10f, 1f / 60f, 2f, 0.5f);

            Assert.AreEqual(10f, spring.Value, 1e-3f);
            Assert.AreEqual(0f, spring.Velocity, 1e-2f);
        }

        [TestCase(0.3f)]
        [TestCase(1f)]
        [TestCase(1.8f)]
        public void Spring_IsFrameRateIndependent(float damping)
        {
            var coarse = new SpringValue();
            var fine = new SpringValue();
            coarse.AddImpulse(30f);
            fine.AddImpulse(30f);

            for (int i = 0; i < 15; i++) coarse.Step(5f, 1f / 30f, 2.5f, damping);
            for (int i = 0; i < 120; i++) fine.Step(5f, 1f / 240f, 2.5f, damping);

            Assert.AreEqual(fine.Value, coarse.Value, 1e-3f);
            Assert.AreEqual(fine.Velocity, coarse.Velocity, 1e-2f);
        }

        [Test]
        public void Spring_UnderDampedOvershoots_CriticalDoesNot()
        {
            float bouncyPeak = Peak(damping: 0.35f, target: 1f);
            float criticalPeak = Peak(damping: 1f, target: 1f);

            Assert.Greater(bouncyPeak, 1.1f, "不足減衰は目標を行き過ぎる（髪を跳ねさせる元）");
            Assert.LessOrEqual(criticalPeak, 1.0005f, "臨界減衰は行き過ぎない");
        }

        [Test]
        public void Spring_HugeTimeStep_DoesNotExplode()
        {
            var spring = new SpringValue();
            spring.AddImpulse(1000f);
            spring.Step(3f, 10f, 3f, 0.3f);

            Assert.IsFalse(float.IsNaN(spring.Value) || float.IsInfinity(spring.Value));
            Assert.AreEqual(3f, spring.Value, 1e-2f);
        }

        [Test]
        public void Spring_ZeroOrNegativeTimeStep_DoesNothing()
        {
            var spring = new SpringValue { Value = 2f, Velocity = 5f };
            spring.Step(10f, 0f, 2f, 0.5f);
            spring.Step(10f, -1f, 2f, 0.5f);

            Assert.AreEqual(2f, spring.Value);
            Assert.AreEqual(5f, spring.Velocity);
        }

        [Test]
        public void Spring_ZeroFrequency_SnapsToTarget()
        {
            var spring = new SpringValue { Value = 2f, Velocity = 5f };
            spring.Step(7f, 0.016f, 0f, 0.5f);

            Assert.AreEqual(7f, spring.Value);
            Assert.AreEqual(0f, spring.Velocity);
        }

        [TestCase(0.34f)]
        [TestCase(0.7f)]
        [TestCase(1f)]
        public void ImpulseForPeak_ProducesRequestedSwing(float damping)
        {
            const float frequency = 2.8f;
            var spring = new SpringValue();
            spring.AddImpulse(SpringValue.ImpulseForPeak(13f, frequency, damping));

            float peak = 0f;
            for (int i = 0; i < 2000; i++)
            {
                spring.Step(0f, 1f / 1000f, frequency, damping);
                peak = Math.Max(peak, spring.Value);
            }

            Assert.AreEqual(13f, peak, 0.05f, "指定した角度ぶんだけ振れる");
            Assert.AreEqual(0f, spring.Value, 0.2f, "その後は元へ戻る");
        }

        [Test]
        public void SmoothNoise_StaysInRange_AndIsDeterministic()
        {
            float min = float.MaxValue;
            float max = float.MinValue;
            for (int i = 0; i < 20000; i++)
            {
                float t = i * 0.0137f - 40f;
                float value = SmoothNoise.Sample(t, 7);
                min = Math.Min(min, value);
                max = Math.Max(max, value);
                Assert.AreEqual(value, SmoothNoise.Sample(t, 7));

                float layered = SmoothNoise.Layered(t, 7);
                Assert.That(layered, Is.InRange(-1.01f, 1.01f));
            }

            Assert.That(min, Is.InRange(-1.01f, -0.3f));
            Assert.That(max, Is.InRange(0.3f, 1.01f));
        }

        [Test]
        public void SmoothNoise_IsContinuous_AcrossCellBoundaries()
        {
            const float step = 0.001f;
            float previous = SmoothNoise.Sample(-3f, 11);
            float previousSlope = 0f;
            bool first = true;

            for (int i = 1; i <= 6000; i++)
            {
                float value = SmoothNoise.Sample(-3f + i * step, 11);
                float slope = (value - previous) / step;

                // 勾配は最大でも ±1 × 2 × 補間の傾き程度。値が飛べばここで桁違いになる。
                Assert.Less(Math.Abs(slope), 6f, "値が途切れない");
                if (!first) Assert.Less(Math.Abs(slope - previousSlope), 0.2f, "速度も途切れない");

                previous = value;
                previousSlope = slope;
                first = false;
            }
        }

        [Test]
        public void SmoothNoise_DifferentSeeds_GiveDifferentWaves()
        {
            float difference = 0f;
            for (int i = 0; i < 200; i++)
            {
                difference += Math.Abs(SmoothNoise.Sample(i * 0.37f, 1) - SmoothNoise.Sample(i * 0.37f, 2));
            }

            Assert.Greater(difference / 200f, 0.1f);
        }

        [Test]
        public void Bump_RisesAndFalls_WithZeroSlopeAtBothEnds()
        {
            Assert.AreEqual(0f, MotionMath.Bump(-0.5f));
            Assert.AreEqual(0f, MotionMath.Bump(0f));
            Assert.AreEqual(1f, MotionMath.Bump(0.5f), 1e-5f);
            Assert.AreEqual(0f, MotionMath.Bump(1f));
            Assert.AreEqual(0f, MotionMath.Bump(1.5f));

            Assert.Less(MotionMath.Bump(0.01f), 0.002f, "始まりはなだらか");
            Assert.Less(MotionMath.Bump(0.99f), 0.002f, "終わりもなだらか");
        }

        [Test]
        public void MotionRandom_SameSeedSameSequence_AndRespectsRange()
        {
            var a = new MotionRandom(123u);
            var b = new MotionRandom(123u);
            var zero = new MotionRandom(0u);

            for (int i = 0; i < 1000; i++)
            {
                float value = a.Range(2f, 5f);
                Assert.AreEqual(value, b.Range(2f, 5f));
                Assert.That(value, Is.InRange(2f, 5f));
                Assert.That(zero.NextFloat(), Is.InRange(0f, 1f));
            }

            Assert.AreEqual(4f, a.Range(4f, 4f));
            Assert.AreEqual(4f, a.Range(4f, 1f), "最大が最小より小さいときは最小を返す");
        }

        [Test]
        public void SmoothingFactor_IsFrameRateIndependent()
        {
            float coarse = 0f;
            float fine = 0f;
            coarse += (1f - coarse) * MotionMath.SmoothingFactor(0.1f, 0.2f);
            for (int i = 0; i < 10; i++) fine += (1f - fine) * MotionMath.SmoothingFactor(0.01f, 0.2f);

            Assert.AreEqual(fine, coarse, 1e-4f);
            Assert.AreEqual(1f, MotionMath.SmoothingFactor(0.01f, 0f));
            Assert.AreEqual(0f, MotionMath.SmoothingFactor(0f, 0.2f));
        }

        private static float Peak(float damping, float target)
        {
            var spring = new SpringValue();
            float peak = 0f;
            for (int i = 0; i < 3000; i++)
            {
                spring.Step(target, 1f / 1000f, 2f, damping);
                peak = Math.Max(peak, spring.Value);
            }

            return peak;
        }
    }
}
