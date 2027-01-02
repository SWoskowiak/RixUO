using System;
using ClassicUO.Game.Materials;
using ClassicUO.Renderer;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Materials
{
    public class BodyWeatherTests
    {
        private static BodyWeather After(BodyWeather body, float seconds, BodyWeather.Around around)
        {
            for (float t = 0f; t < seconds - 0.05f; t += 0.1f)
            {
                body.Pass(0.1f, around);
            }

            return body;
        }

        [Fact]
        public void SnowAndWetGatherOutsideAndAreGoneSoonInside()
        {
            var inside = new BodyWeather.Around(0f, 0f, false, true, false);
            var heavySnow = new BodyWeather.Around(1f, 0f, false, false, false);
            var pouring = new BodyWeather.Around(0f, 1f, true, false, false);

            BodyWeather snowy = After(default, 60f, heavySnow);
            snowy.Snow.Should().Be(1f);
            After(default, 60f, heavySnow with { Snow = 0.5f }).Snow.Should().Be(0.5f, "light snow leaves less");
            snowy.FlecksLeft.Should().Be(1f);
            BodyWeather melting = After(snowy, 1.9f, inside);
            (melting.Snow, melting.FlecksLeft < 0.1f).Should().Be((1f, true), "the flecks melt before what is on head and shoulders");
            After(snowy, 3.5f, inside).Snow.Should().BeInRange(0.4f, 0.6f);
            After(melting, 20f, heavySnow).FlecksLeft.Should().Be(1f);
            After(snowy, 5.2f, inside).Snow.Should().Be(0f);
            After(snowy, 5.2f, heavySnow with { Warm = true }).Snow.Should().Be(0f, "a fire melts it, too");

            BodyWeather wet = After(default, 10f, pouring);
            wet.Wet.Should().Be(1f);
            After(wet, 5f, inside).Wet.Should().BeInRange(0.4f, 0.6f);
            After(wet, 10.2f, inside).Wet.Should().Be(0f);
        }

        [Fact]
        public void TheShaderCanTakeALookApart()
        {
            var look = new BodyLook(1f, 0.5f, Vector2.Zero, new Point(-3, 255), 70, 7, BodyStuff.MetalHat, true, 7, 0f);
            float code = -1000f - look.Code, rest = look.Look - 1f;

            MathF.Floor(code / 1048576f).Should().Be(7f);
            (MathF.Floor(code % 1048576f / 4096f), MathF.Floor(code % 4096f / 64f), code % 64f).Should().Be((255f, 32f, 63f));
            (MathF.Floor(rest / 8388608f), MathF.Floor(rest % 8388608f / 131072f)).Should().Be((1f, 63f));
            (MathF.Floor(rest % 131072f / 4096f) - 16f, MathF.Floor(rest % 4096f / 512f), rest % 512f).Should().Be((-3f, 5f, 70f));
        }

        [Fact]
        public void MailAndPlateAreMetalAndRobesAreNot()
        {
            foreach (string name in new[] { "platemail legs", "chainmail  coif", "ringmail tunic", "plate armor", "close helm", "bronze shield" })
            {
                WornStuff.IsMetal(name).Should().BeTrue(name);
            }

            foreach (string name in new[] { "robe", "fancy dress", "leather tunic", "bone helmet", "wooden shield", "" })
            {
                WornStuff.IsMetal(name).Should().BeFalse(name);
            }
        }

        [Fact]
        public void TheHeadIsFoundUnderWhatIsHeldUp()
        {
            // A spear's point beside a head of five pixels.
            const int W = 18, H = 12;
            var pixels = new uint[W * H];

            for (int y = 0; y < H; y++)
            {
                pixels[y * W + 3] = 1;

                for (int x = 10; x < 15 && y >= 4; x++)
                {
                    pixels[y * W + x] = 1;
                }
            }

            ClassicUO.Renderer.Animations.Animations.FindHead(pixels, W, H, 12).Should().Be(new Point(12, 4));
        }
    }
}
