// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Game.Scenes;
using ClassicUO.Renderer.Lighting;
using FluentAssertions;
using Microsoft.Xna.Framework;
using Xunit;

namespace ClassicUO.UnitTests.Game.Scenes
{
    public class CutFadeTests
    {
        private static readonly CutFade.Cut Outdoors = new CutFade.Cut(127, 127, false), Upstairs = new CutFade.Cut(40, 127, true), Indoors = new CutFade.Cut(20, 127, true);
        private static readonly Vector2 Size = new Vector2(1000, 500);

        private readonly CutFade _fade = new CutFade();
        private Vector2 _at = new Vector2(5000, 7000);
        private int _map;
        private float _scale = 1f;

        private CutFadeView? Frame(CutFade.Cut cut, float passed = 0.016f, bool can = true)
        {
            _fade.Begin(cut, new CutFade.Place(_at, _scale, _map), Size, passed, can);
            _fade.End();

            return _fade.View;
        }

        [Fact]
        public void NothingFadesUntilSomethingIsHidden()
        {
            Frame(Outdoors).Should().BeNull();
            Frame(Outdoors).Should().BeNull();
            _fade.Keeps.Should().BeFalse();
        }

        [Fact]
        public void GoingInsideFadesThePictureBeforeItOutInTime()
        {
            Frame(Outdoors);
            CutFadeView view = Frame(Indoors).Value;
            _fade.Keeps.Should().BeTrue();
            view.Strength.Should().Be(1f);   // just as it was, in the first frame
            view.HiddenFrom.Should().Be(20f);
            view.HidesRoofs.Should().BeTrue();

            float last = 1f, passed = 0f;

            while (Frame(Indoors) is { } next)
            {
                _fade.Keeps.Should().BeFalse();
                next.Strength.Should().BeLessThan(last);
                last = next.Strength;
                passed += 0.016f;
            }

            passed.Should().BeApproximately(CutFade.SECONDS, 0.02f);
        }

        [Fact]
        public void WhatWasHiddenIsThereAtOnceOnlyWhenThatChanges()
        {
            Frame(Outdoors);
            _fade.Restores.Should().BeFalse();
            Frame(Indoors);
            Frame(Indoors);
            _fade.Restores.Should().BeFalse();
            Frame(Outdoors).Value.HiddenFrom.Should().Be(20f);
            _fade.Restores.Should().BeTrue();
        }

        [Fact]
        public void TurningBackHalfwayGoesOnFromWhatIsSeen()
        {
            Frame(Outdoors);
            Frame(Indoors);
            Frame(Indoors, 0.05f);
            CutFadeView view = Frame(Upstairs).Value;
            _fade.WasFading.Should().BeTrue();
            view.Strength.Should().Be(1f);
            Frame(Outdoors).Value.HiddenFrom.Should().Be(20f);   // the first storey is still coming in
        }

        [Fact]
        public void ThePictureKeptStaysWhereItWasInTheWorld()
        {
            Frame(Outdoors);
            Frame(Indoors);
            _at += new Vector2(100, 50);
            CutFadeView view = Frame(Indoors).Value;
            view.Move.Should().Be(new Vector2(0.1f, 0.1f));
            view.Scale.Should().Be(Vector2.One);

            _scale = 2f;
            view = Frame(Indoors).Value;
            view.Scale.Should().Be(new Vector2(2f));
        }

        [Fact]
        public void ASlowFrameDoesNotSkipIt()
        {
            Frame(Outdoors);
            Frame(Indoors);
            Frame(Indoors, 2f).Value.Strength.Should().BeGreaterThan(0.8f);
        }

        [Fact]
        public void ElsewhereNothingFades()
        {
            Frame(Outdoors);
            _at += new Vector2(400, 0);
            Frame(Indoors).Should().BeNull();
            _map = 1;
            Frame(Outdoors).Should().BeNull();
        }

        [Fact]
        public void WithoutItEachPieceIsLeftToItself()
        {
            Frame(Outdoors, can: false);
            Frame(Indoors, can: false).Should().BeNull();
            _fade.AtOnce.Should().BeFalse();
            _fade.Restores.Should().BeFalse();

            // The picture before the first that can is not one to fade.
            Frame(Outdoors).Should().BeNull();
            Frame(Indoors).Should().NotBeNull();
        }
    }
}