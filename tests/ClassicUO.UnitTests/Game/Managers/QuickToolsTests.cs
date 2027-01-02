using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Managers;
using Xunit;

namespace ClassicUO.UnitTests.Game.Managers
{
    public class QuickToolsTests
    {
        private const ushort DAGGER = 0x0F52, LONGSWORD = 0x0F61, KATANA = 0x13FF, HATCHET = 0x0F43, BAG = 0x0E76;

        private readonly World _world = new World();
        private readonly Mobile _player;
        private readonly Item _backpack;
        private uint _serial = 0x40000001;

        public QuickToolsTests()
        {
            _player = Mobile.Create(_world, 1);
            _backpack = Give(_player, 0x0E75, Layer.Backpack);
        }

        private Item Give(Entity to, ushort graphic, Layer layer = Layer.Invalid)
        {
            Item item = Item.Create(_world, _serial++);
            item.Graphic = graphic;
            item.Layer = layer;
            item.Container = to.Serial;
            to.PushToBack(item);
            _world.Items.Add(item);

            return item;
        }

        [Theory]
        [InlineData(0x00CF, true)]
        [InlineData(0x00DF, false)]
        [InlineData(0x00D8, false)]
        public void OnlyASheepWithItsCoatOnIsSheared(ushort body, bool wool)
        {
            Mobile sheep = Mobile.Create(_world, 2);
            sheep.Graphic = body;

            Assert.Equal(wool, QuickTools.CanShear(sheep));
        }

        [Theory]
        [InlineData(0x1078)]
        [InlineData(0x1079)]
        public void OnlyHidesThePlayerCarriesAreCut(ushort hides)
        {
            Item chest = Item.Create(_world, _serial++);
            chest.Graphic = 0x0E43;
            _world.Items.Add(chest);

            Assert.True(QuickTools.CanCut(Give(_backpack, hides), _player));
            Assert.True(QuickTools.CanCut(Give(Give(_backpack, BAG), hides), _player));
            Assert.False(QuickTools.CanCut(Give(chest, hides), _player));
            Assert.False(QuickTools.CanCut(Give(_backpack, DAGGER), _player));
        }
    }
}
