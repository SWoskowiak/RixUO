using ClassicUO.Configuration;
using Xunit;

namespace ClassicUO.UnitTests.Configuration
{
    public class GraphicsCardsTests
    {
        private static readonly string[] Cards = { "Fast", "Thrifty" };

        [Theory]
        [InlineData("", GraphicsCards.NEW, null)]
        [InlineData("Thrifty", GraphicsCards.NEW, "Thrifty")]
        [InlineData("Thrifty", GraphicsCards.WORKS, "Thrifty")]
        [InlineData("Taken out", GraphicsCards.WORKS, null)]
        public void TheCardChosenIsUsedIfItIsThere(string chosen, int state, string used)
        {
            Settings settings = new Settings { GraphicsCard = chosen, GraphicsCardState = state };

            Assert.Equal(used, GraphicsCards.Pick(settings, Cards));
            Assert.Equal(chosen, settings.GraphicsCard);
        }

        [Fact]
        public void ACardTheClientDidNotStartWithIsGivenUp()
        {
            Settings settings = new Settings { GraphicsCard = "Thrifty", GraphicsCardState = GraphicsCards.TRYING };

            Assert.Null(GraphicsCards.Pick(settings, Cards));
            Assert.Equal(string.Empty, settings.GraphicsCard);
        }
    }
}
