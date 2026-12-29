// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Game.Lighting;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Lighting
{
    // Shadows fall away from the sun by day and from the lights around at night. On screen, north
    // is up and right, east down and right, south down and left, west up and left.
    public class ObjectShadowsTests
    {
        private static readonly ShadowSettings Full = new ShadowSettings { SunOpacity = 1f, LightOpacity = 1f };

        private static ObjectShadows Shadows(float daylight, float? hours, ShadowSettings settings = null)
        {
            var shadows = new ObjectShadows();
            shadows.BeginFrame(settings ?? Full, daylight, hours);

            return shadows;
        }

        private static readonly Vector3 Here = new Vector3(10, 10, 0);

        [Fact]
        public void WithoutAnHourTheSunCastsTheClassicDirection()
        {
            ShadowCast cast = Shadows(1f, null).Sample(Here).Cast;

            cast.Shear.X.Should().BeGreaterThan(0f, "north: up and right");
            cast.Shear.Y.Should().BeApproximately(-cast.Shear.X, 0.001f);
            cast.Shear.Length().Should().BeApproximately(Full.SunLengthClassic, 0.01f);
            cast.Opacity.Should().BeApproximately(1f, 0.001f);
        }

        [Fact]
        public void TheSunsShadowSwingsFromWestToEastAndIsShortestAtNoon()
        {
            ShadowCast morning = ObjectShadows.Sun(Full, 1f, 7f);
            ShadowCast noon = ObjectShadows.Sun(Full, 1f, 13f);
            ShadowCast evening = ObjectShadows.Sun(Full, 1f, 19f);

            morning.Shear.X.Should().BeLessThan(0f, "in the morning it falls west: up and left");
            morning.Shear.Y.Should().BeLessThan(0f);
            noon.Shear.X.Should().BeGreaterThan(0f, "at noon north: up and right");
            noon.Shear.Y.Should().BeLessThan(0f);
            evening.Shear.X.Should().BeGreaterThan(0f, "in the evening east: down and right");
            evening.Shear.Y.Should().BeGreaterThan(0f);

            noon.Shear.Length().Should().BeLessThan(morning.Shear.Length());
            noon.Shear.Length().Should().BeLessThan(evening.Shear.Length());
        }

        [Fact]
        public void WhereBuildingsCastShadowsTheSunsShareIsLeftForThemToTakeAway()
        {
            var shadows = new ObjectShadows { Covered = (x, y, z) => true };
            shadows.BeginFrame(Full, 0.8f, 12f, 0.6f);
            ShadowCast cast = shadows.Sample(Here).Cast;

            cast.Opacity.Should().BeApproximately(0.6f, 0.001f, "as much as the sun is out, a roof or not");
            cast.Sun.Should().Be(1f);

            shadows.AddLight(8, 10, 5, 400f, 1f);
            shadows.Sample(Here).Cast.Sun.Should().BeInRange(0.1f, 0.9f, "the lamp's part stays in a building's shadow");

            shadows.BeginFrame(Full, 0.8f, 12f);
            shadows.Covered = null;
            shadows.Sample(Here).Cast.Sun.Should().Be(0f, "buildings cast none: it stays whole");
        }

        [Theory]
        [InlineData(0f, -1f)]
        [InlineData(1f, 0f)]
        [InlineData(-1f, 0.2f)]
        [InlineData(0.5f, 0.5f)]
        public void AShadowIsAsWideWhicheverWayItFalls(float x, float y)
        {
            Vector2 across = ObjectShadows.Across(new Vector2(x, y) * 40f);

            across.Length().Should().BeApproximately(1f, 0.001f);
            Vector2.Dot(across, new Vector2(x, y)).Should().BeApproximately(0f, 0.001f);
            across.X.Should().BeGreaterThanOrEqualTo(0f, "its left stays left");
        }

        [Fact]
        public void UnderARoofTheSunCastsNoShadowButTheDaylightStillGroundsThem()
        {
            ObjectShadows shadows = Shadows(1f, 12f);
            shadows.Covered = (x, y, z) => true;

            ShadowSample sample = shadows.Sample(Here);

            sample.Cast.Opacity.Should().Be(0f);
            sample.Light.Should().Be(1f, "the contact shadow is as dark as the spot is lit");
        }

        [Fact]
        public void InTheDarkThereIsNoShadowAtAll()
        {
            ShadowSample sample = Shadows(0f, null).Sample(Here);

            sample.Cast.Opacity.Should().Be(0f);
            sample.Light.Should().Be(0f);
            ObjectShadows.Sun(Full, 1f, 23f).Opacity.Should().Be(0f, "the sun is down");
        }

        [Fact]
        public void ALightsShadowFallsAwayFromItAndFadesWithDistance()
        {
            ObjectShadows shadows = Shadows(0f, null);
            shadows.AddLight(8, 10, 8, 200f, 1f); // two tiles west

            ShadowSample near = shadows.Sample(Here);
            near.Cast.Shear.X.Should().BeGreaterThan(0f, "away from it, east: down and right");
            near.Cast.Shear.Y.Should().BeGreaterThan(0f);

            ShadowSample far = shadows.Sample(new Vector3(12, 10, 0));
            far.Cast.Opacity.Should().BeLessThan(near.Cast.Opacity);
            far.Light.Should().BeLessThan(near.Light);
            far.Cast.Shear.Length().Should().BeGreaterThan(near.Cast.Shear.Length(), "longer further from the light");

            ShadowSample outOfReach = shadows.Sample(new Vector3(20, 10, 0));
            outOfReach.Cast.Opacity.Should().Be(0f);
            outOfReach.Light.Should().Be(0f);
        }

        [Fact]
        public void WallsStopALightsShadowAndItsLight()
        {
            ObjectShadows shadows = Shadows(0f, null);
            shadows.AddLight(8, 10, 8, 200f, 1f);
            shadows.Transmission = (light, at) => 0f;

            ShadowSample sample = shadows.Sample(Here);

            sample.Cast.Opacity.Should().Be(0f);
            sample.Light.Should().Be(0f);
        }

        [Fact]
        public void ACarriedLanternLightsTheFeetButCastsNoShadow()
        {
            ObjectShadows shadows = Shadows(0f, null);
            shadows.AddLight(10, 10, 8, 200f, 0.8f);

            ShadowSample sample = shadows.Sample(Here);

            sample.Cast.Opacity.Should().Be(0f, "right overhead: no direction to fall in");
            sample.Light.Should().BeApproximately(0.8f, 0.001f);
        }

        [Fact]
        public void TwoLightsCastOneShadowBetweenTheirs()
        {
            ObjectShadows shadows = Shadows(0f, null);
            shadows.AddLight(8, 10, 8, 200f, 1f); // west: alone it falls east, down and right
            shadows.AddLight(10, 8, 8, 200f, 1f); // north: alone it falls south, down and left

            ShadowCast cast = shadows.Sample(Here).Cast;

            cast.Shear.X.Should().BeApproximately(0f, 0.001f, "between east and south: straight down");
            cast.Shear.Y.Should().BeGreaterThan(0f);
            cast.Opacity.Should().BeGreaterThan(0f).And.BeLessThan(shadows.Sample(new Vector3(10, 10, 0)).Light);
        }

        [Fact]
        public void TwoOppositeLightsCancelTheShadow()
        {
            ObjectShadows shadows = Shadows(0f, null);
            shadows.AddLight(8, 10, 8, 200f, 1f);
            shadows.AddLight(12, 10, 8, 200f, 1f);

            shadows.Sample(Here).Cast.Opacity.Should().BeApproximately(0f, 0.001f);
        }

        [Fact]
        public void AShadowEasesToANewLightAndSnapsAfterBeingAway()
        {
            var state = new ShadowState();
            var east = new ShadowCast(new Vector2(1f, 1f), 1f);
            var west = new ShadowCast(new Vector2(-1f, -1f), 1f);

            ObjectShadows.Ease(ref state, east, 1f, 1000, 0.25f);
            state.Shear.Should().Be(east.Shear, "first drawn: it takes the light at once");

            ObjectShadows.Ease(ref state, west, 1f, 1050, 0.25f);
            state.Shear.X.Should().BeGreaterThan(0f, "50 ms later it has only begun to turn");

            ObjectShadows.Ease(ref state, east, 1f, 1050, 0.25f);
            state.Shear.X.Should().BeLessThan(1f, "once per frame: a second draw that frame changes nothing");

            ObjectShadows.Ease(ref state, west, 1f, 5000, 0.25f);
            state.Shear.Should().Be(west.Shear, "not drawn for seconds: it takes the light at once");
        }

        [Fact]
        public void SoftCopiesTogetherAreAsDarkAsOneShadow()
        {
            float one = ObjectShadows.Layer(1f, 1) * 0.4f;
            float each = ObjectShadows.Layer(1f, 4) * 0.4f;

            (1f - MathF.Pow(1f - each, 4)).Should().BeApproximately(one, 0.0001f);
            each.Should().BeLessThan(one);
        }
    }
}
