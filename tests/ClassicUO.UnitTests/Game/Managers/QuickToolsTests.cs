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

        [Fact]
        public void TheBladeInHandComesFirst()
        {
            Give(_backpack, DAGGER);
            Item held = Give(_player, KATANA, Layer.OneHanded);

            Assert.Same(held, QuickTools.FindBlade(_player));
        }

        [Fact]
        public void AKnifeInABagIsTakenBeforeASword()
        {
            Give(_player, HATCHET, Layer.TwoHanded);
            Give(_backpack, LONGSWORD);
            Item dagger = Give(Give(_backpack, BAG), DAGGER);

            Assert.Same(dagger, QuickTools.FindBlade(_player));
        }

        [Fact]
        public void AnAxeIsNoBlade()
        {
            Give(_player, HATCHET, Layer.TwoHanded);

            Assert.Null(QuickTools.FindBlade(_player));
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
        [InlineData(0x00D8, true)] // a cow
        [InlineData(0x0190, false)] // people
        [InlineData(0x0191, false)]
        [InlineData(0x025D, false)] // elves
        public void AnythingButPeopleIsSkinned(ushort body, bool skinned)
        {
            Item corpse = Item.Create(_world, _serial++);
            corpse.Graphic = 0x2006;
            corpse.Amount = body;

            Assert.Equal(skinned, QuickTools.CanSkin(corpse));
        }

        [Fact]
        public void OnlyACorpseIsSkinned()
        {
            Item cow = Item.Create(_world, _serial++);
            cow.Graphic = 0x2103;
            cow.Amount = 0x00D8;

            Assert.False(QuickTools.CanSkin(cow));
            Assert.False(QuickTools.CanSkin(null));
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

        [Fact]
        public void ScissorsAndBladesAreNotTakenForEachOther()
        {
            Item dagger = Give(_backpack, DAGGER);
            Assert.Null(QuickTools.FindScissors(_player));

            Item scissors = Give(Give(_backpack, BAG), 0x0F9F);
            Assert.Same(scissors, QuickTools.FindScissors(_player));
            Assert.Same(dagger, QuickTools.FindBlade(_player));
        }
    }
}
