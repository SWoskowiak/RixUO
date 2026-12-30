using ClassicUO.Network;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Network
{
    public class UpdateCheckTests
    {
        [Theory]
        [InlineData("1.2.4", "1.2.3", true)]
        [InlineData("1.2.4\n", "1.2.3", true)]
        [InlineData("1.10.0", "1.9.9", true)]
        [InlineData("1.2.3", "1.2.3", false)]
        [InlineData("1.2.2", "1.2.3", false)]
        [InlineData("<html>Not Found</html>", "1.2.3", false)]
        [InlineData("", "1.2.3", false)]
        [InlineData(null, "1.2.3", false)]
        public void OnlyAHigherVersionIsNews(string released, string current, bool expected)
        {
            UpdateCheck.IsNewer(released, current).Should().Be(expected);
        }

        [Theory]
        [InlineData("1.0.0", true)]
        [InlineData("0.0.0", false)]
        [InlineData("", false)]
        public void LocalBuildsDoNotAsk(string version, bool expected)
        {
            UpdateCheck.IsReleaseBuild(version).Should().Be(expected);
        }
    }
}
