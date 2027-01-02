// SPDX-License-Identifier: BSD-2-Clause

using System.Linq;
using ClassicUO.Game.Particles;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Particles
{
    public class BloodTests
    {
        [Theory]
        [InlineData(0f, 0)] // not known: as the effect is
        [InlineData(1f, 1)]
        [InlineData(3f, 1)]
        [InlineData(20f, 10)]
        [InlineData(5000f, 60)]
        public void ADropForEveryTwoDamage(float damage, int drops) => Blows.DropsFor(damage).Should().Be(drops);

        [Theory]
        [InlineData(0.5f)] // on foot, with a step in it
        [InlineData(3f)] // right over it
        public void SixStepsAfterAPoolAreBloodyAndTheLastOnesLess(float stride)
        {
            var blood = new Blood(null, new ParticleSystem(new ParticleTestLibrary(), new FlatParticleTerrain()));
            blood.Spill(new Vector3(100f, 100f, 0f), 0.8f, Color.Red, 0.5f);
            blood.Update(1f);

            var feet = new BloodyFeet();
            float[] prints = Enumerable.Range(0, 30).Select(i =>
            {
                (feet, float strength) = blood.Step(feet, new Vector3(98.5f + i * stride, 100f, 0f));

                return strength;
            }).Where(s => s > 0f).ToArray();

            prints.Should().HaveCount(Blood.STEPS).And.BeInDescendingOrder();
            prints[1].Should().Be(1f);
            prints[2].Should().BeLessThan(1f);
            prints[^1].Should().BeGreaterThan(0.2f);
        }
    }
}
