using ClassicUO.Game;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Managers;
using Xunit;

namespace ClassicUO.UnitTests.Game.Managers
{
    public class NameplateToolsTests
    {
        private const ushort DAGGER = 0x0F52, LONGSWORD = 0x0F61, KATANA = 0x13FF, HATCHET = 0x0F43, BAG = 0x0E76;
        private const ushort SCISSORS = 0x0F9F, HIDES = 0x1079, LEATHER = 0x1081;
        private const ushort DEER = 234, HUMAN = 400;

        private readonly World _world = new World();
        private readonly Mobile _player;
        private readonly Item _backpack;
        private uint _serial = 0x40000001;

        public NameplateToolsTests()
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

            return item;
        }

        private Item Corpse(ushort body)
        {
            Item corpse = Item.Create(_world, _serial++);
            corpse.Graphic = 0x2006;
            corpse.Amount = body;
            corpse.Container = 0xFFFF_FFFF;

            return corpse;
        }

        [Fact]
        public void TheBladeInHandComesFirst()
        {
            Give(_backpack, DAGGER);
            Item held = Give(_player, KATANA, Layer.OneHanded);

            Assert.Same(held, NameplateTools.FindTool(_player, NameplateTool.Shear));
        }

        [Fact]
        public void AKnifeInABagIsTakenBeforeASword()
        {
            Give(_player, HATCHET, Layer.TwoHanded);
            Give(_backpack, LONGSWORD);
            Item dagger = Give(Give(_backpack, BAG), DAGGER);

            Assert.Same(dagger, NameplateTools.FindTool(_player, NameplateTool.Skin));
        }

        [Fact]
        public void OnlyScissorsCutHides()
        {
            Give(_player, KATANA, Layer.OneHanded);
            Assert.Null(NameplateTools.FindTool(_player, NameplateTool.CutHides));

            Item scissors = Give(_backpack, SCISSORS);
            Assert.Same(scissors, NameplateTools.FindTool(_player, NameplateTool.CutHides));
        }

        [Fact]
        public void AnAxeIsNoBlade()
        {
            Give(_player, HATCHET, Layer.TwoHanded);

            Assert.Null(NameplateTools.FindTool(_player, NameplateTool.Skin));
        }

        [Theory]
        [InlineData(0x00CF, true)]
        [InlineData(0x00DF, false)]
        [InlineData(0x00D8, false)]
        public void OnlyASheepWithItsCoatOnIsSheared(ushort body, bool wool)
        {
            Mobile sheep = Mobile.Create(_world, 2);
            sheep.Graphic = body;

            Assert.Equal(wool, NameplateTools.For(sheep) == NameplateTool.Shear);
        }

        [Fact]
        public void ACorpseIsSkinnedThenItsHidesCutThenLeftAlone()
        {
            Item corpse = Corpse(DEER);
            Assert.Equal(NameplateTool.Skin, NameplateTools.For(corpse));

            Item hides = Give(corpse, HIDES);
            Assert.Equal(NameplateTool.CutHides, NameplateTools.For(corpse));

            corpse.Remove(hides);
            Give(corpse, LEATHER);
            Assert.Equal(NameplateTool.None, NameplateTools.For(corpse));
        }

        [Fact]
        public void HidesTheServerOnlySpokeOfCanBeCut()
        {
            Item corpse = Corpse(DEER);
            NameplateTools.OnCarved(corpse, hides: true);

            Assert.Equal(NameplateTool.CutHides, NameplateTools.For(corpse));
        }

        [Fact]
        public void ACorpseWithNothingToCarveLosesItsButton()
        {
            Item corpse = Corpse(DEER);
            NameplateTools.OnCarved(corpse, hides: false);

            Assert.Equal(NameplateTool.None, NameplateTools.For(corpse));
        }

        [Fact]
        public void PeopleAreNotSkinned()
        {
            Assert.Equal(NameplateTool.None, NameplateTools.For(Corpse(HUMAN)));
        }
    }
}
