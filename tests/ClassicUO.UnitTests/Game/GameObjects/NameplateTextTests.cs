using ClassicUO.Game;
using ClassicUO.Game.GameObjects;
using Xunit;

namespace ClassicUO.UnitTests.Game.GameObjects
{
    public class NameplateTextTests
    {
        private readonly ClassicUO.Game.GameObjects.Mobile _sheep = ClassicUO.Game.GameObjects.Mobile.Create(new World(), 1);

        [Theory]
        [InlineData("a sheep", true)]
        [InlineData("A Sheep ", true)]
        [InlineData("(tame)", false)]
        [InlineData("a sheep corpse", false)]
        [InlineData(null, false)]
        public void OnlyTheSameNameIsARepeat(string text, bool repeat)
        {
            _sheep.NameplateText = "a sheep";

            Assert.Equal(repeat, _sheep.IsOnNameplate(text));
        }

        [Fact]
        public void NothingIsARepeatWithoutANameplate()
        {
            Assert.False(_sheep.IsOnNameplate("a sheep"));
            Assert.False(_sheep.IsOnNameplate(null));
        }
    }
}
