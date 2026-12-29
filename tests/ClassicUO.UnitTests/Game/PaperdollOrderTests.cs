// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Game.Data;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game
{
    // Clothing a server equips on another clothing layer is drawn where its own (tiledata)
    // layer is drawn: a bartender NPC's skirt worn on the pants layer went under the shoes.
    public class PaperdollOrderTests
    {
        private static Layer[] DefaultOrder(Action<byte[]> wear)
        {
            Span<Layer> order = stackalloc Layer[PaperdollOrder.N];
            PaperdollOrder.Build(new ushort[PaperdollOrder.N], false, order);

            var layers = new Layer[PaperdollOrder.N];
            int count = PaperdollOrder.Filter(order, includeBackpack: false, layers);

            var natural = new byte[PaperdollOrder.N];
            wear(natural);
            PaperdollOrder.PlaceByNaturalLayer(layers, count, natural);

            return layers.AsSpan(0, count).ToArray();
        }

        [Fact]
        public void ASkirtWornOnThePantsLayerIsDrawnOverTheShoes()
        {
            Layer[] order = DefaultOrder(n =>
            {
                n[(int)Layer.Pants] = (byte)Layer.Skirt; // skirt 0x1516 on the pants layer
                n[(int)Layer.Shoes] = (byte)Layer.Shoes;
            });

            int pants = Array.IndexOf(order, Layer.Pants);
            Array.IndexOf(order, Layer.Shoes).Should().BeLessThan(pants);
            order[pants - 1].Should().Be(Layer.Skirt);
        }

        [Fact]
        public void ClothingOnItsOwnLayerKeepsTheUsualOrder()
        {
            Layer[] usual = DefaultOrder(_ => { });
            Layer[] worn = DefaultOrder(n =>
            {
                n[(int)Layer.Pants] = (byte)Layer.Pants;
                n[(int)Layer.Shoes] = (byte)Layer.Shoes;
                n[(int)Layer.Skirt] = (byte)Layer.Skirt;
                n[(int)Layer.Robe] = (byte)Layer.Robe;
            });

            worn.Should().Equal(usual);
        }

        [Fact]
        public void ADressWornOnTheShirtLayerIsDrawnWithTheRobes()
        {
            Layer[] order = DefaultOrder(n => n[(int)Layer.Shirt] = (byte)Layer.Robe);

            int shirt = Array.IndexOf(order, Layer.Shirt);
            order[shirt - 1].Should().Be(Layer.Robe);
            Array.IndexOf(order, Layer.Shoes).Should().BeLessThan(shirt);
        }

        [Fact]
        public void OnlyClothingIsMoved()
        {
            Layer[] usual = DefaultOrder(_ => { });

            // A shield on the one-handed layer, a cloak on the robe layer: left where worn.
            DefaultOrder(n => n[(int)Layer.OneHanded] = (byte)Layer.TwoHanded).Should().Equal(usual);
            DefaultOrder(n => n[(int)Layer.Robe] = (byte)Layer.Cloak).Should().Equal(usual);
        }
    }
}
