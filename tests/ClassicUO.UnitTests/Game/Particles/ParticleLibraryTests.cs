// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Game.Particles;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;

namespace ClassicUO.UnitTests.Game.Particles
{
    public class ParticleLibraryTests
    {
        private readonly ITestOutputHelper _output;

        public ParticleLibraryTests(ITestOutputHelper output)
        {
            _output = output;
        }

        [Fact]
        public void LoadsTheShippedFolderIncludingPngTextures()
        {
            ParticleLibrary.LoadResult result = ParticleLibrary.LoadFromDisk(ParticleTestLibrary.ShippedDataDirectory());

            result.Errors.Should().BeEmpty();
            result.Retry.Should().BeFalse();
            result.Effects.Should().HaveCountGreaterThanOrEqualTo(2);
            result.Bindings.Should().NotBeEmpty();

            result.Images.Should().ContainKey("ember3");
            result.Images["ember3"].Width.Should().Be(3);
            result.Images.Should().ContainKey("flame5");
            result.Images["flame5"].Width.Should().Be(20, "four 5-pixel frames");
            result.Images.Should().ContainKey("light", "built-ins are always present");
        }
    }
}
