// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ClassicUO.Game.Data;
using ClassicUO.Game.Statics;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests.Game.Statics
{
    // Houses, doors and torches seen before keep showing where the server does not tell of them.
    public class StaticsMemoryTests : IDisposable
    {
        private const ushort TORCH = 0x0A05;

        private readonly string _folder = Path.Combine(Path.GetTempPath(), $"statics-{Guid.NewGuid():N}");

        public void Dispose()
        {
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, true);
            }
        }

        private static RememberedStatic Torch(uint serial, int x, int y, ushort hue = 0) => new RememberedStatic
        {
            Serial = serial, Graphic = TORCH, Hue = hue, X = (ushort)x, Y = (ushort)y, Z = -5, Amount = 1, LightId = 29, Flags = Flags.Poisoned
        };

        private static uint[] Near(StaticsMemory memory, int x, int y, int within)
        {
            var into = new List<RememberedStatic>();
            memory.AddNear(x, y, within, into);

            return into.Select(i => i.Serial).OrderBy(s => s).ToArray();
        }

        private static uint[] Gone(StaticsMemory memory, int x, int y, uint now)
        {
            var into = new List<RememberedStatic>();
            memory.AddGone(x, y, 16, now, into);

            return into.Select(i => i.Serial).ToArray();
        }

        [Fact]
        public void ThingsAreFoundByWhereTheyAre()
        {
            var memory = new StaticsMemory();
            memory.Put(Torch(1, 100, 100));
            memory.Put(Torch(2, 130, 100));
            memory.Put(Torch(3, 131, 100));
            memory.Put(Torch(4, 0, 0));

            Near(memory, 100, 100, 30).Should().Equal(1u, 2u);
            Near(memory, 3, 3, 10).Should().Equal(4u);

            // Moved, it is only where it is now.
            memory.Put(Torch(1, 500, 500));
            Near(memory, 100, 100, 5).Should().BeEmpty();
            Near(memory, 500, 500, 0).Should().Equal(1u);
            memory.Count.Should().Be(4);
        }

        [Fact]
        public void WhatTheServerDoesNotTellOfCloseByIsForgottenAfterAWhile()
        {
            var memory = new StaticsMemory();
            memory.Put(Torch(1, 100, 100));
            memory.Put(Torch(2, 140, 100));

            Gone(memory, 100, 100, 1000).Should().BeEmpty("the server may be about to tell");
            Gone(memory, 100, 100, 1000 + StaticsMemory.GRACE - 1).Should().BeEmpty();
            Gone(memory, 100, 100, 1000 + StaticsMemory.GRACE).Should().Equal(new[] { 1u }, "the other one is out of the server's range");
        }

        [Fact]
        public void WalkingAwayStartsTheWaitAnew()
        {
            var memory = new StaticsMemory();
            memory.Put(Torch(1, 100, 100));

            Gone(memory, 100, 100, 1000);
            Gone(memory, 200, 100, 2000);
            Gone(memory, 100, 100, 3000);
            Gone(memory, 100, 100, 1000 + StaticsMemory.GRACE).Should().BeEmpty();
            Gone(memory, 100, 100, 3000 + StaticsMemory.GRACE).Should().Equal(1u);
        }

        [Fact]
        public void AFileHasAllOfIt()
        {
            RememberedStatic[] all =
            {
                Torch(0x40000001, 1234, 4000, 0x8021),
                new RememberedStatic { Serial = 0x40000002, Graphic = 0x64, X = 10, Y = 20, Z = 3, IsHouse = true },
                new RememberedStatic
                {
                    Serial = 0x40000003, Graphic = 0x1404, X = 6000, Y = 30, Z = -20, IsHouse = true, Revision = 77,
                    Design = new[] { new HousePiece(0x66, 5, -9, 8, -13, true), new HousePiece(0x67, 0, 9, -8, 100, false) }
                }
            };

            using var file = new MemoryStream();
            StaticsFile.Write(file, all);
            file.Position = 0;
            StaticsFile.Read(file).Should().BeEquivalentTo(all, o => o.WithStrictOrdering());
        }

        [Fact]
        public void SavingKeepsWhatAnotherClientSawButNotWhatIsGone()
        {
            string path = Path.Combine(_folder, "facet0.bin");
            StaticsFile.Save(path, new[] { Torch(1, 1, 1), Torch(2, 2, 2), Torch(3, 3, 3) }, new HashSet<uint>());
            StaticsFile.Save(path, new[] { Torch(2, 50, 50) }, new HashSet<uint> { 3 });

            List<RememberedStatic> now = StaticsFile.Load(path);
            now.Select(i => i.Serial).Should().BeEquivalentTo(new[] { 1u, 2u });
            now.Single(i => i.Serial == 2).X.Should().Be(50);
            Directory.GetFiles(_folder).Should().ContainSingle("nothing half written is left behind");
        }

        [Fact]
        public void WhatIsPutBackIsNotGone()
        {
            var memory = new StaticsMemory();
            memory.Remove(1);
            memory.Put(Torch(2, 5, 5));
            memory.Remove(2).Should().NotBeNull();
            memory.Removed.Should().BeEquivalentTo(new[] { 1u, 2u });

            memory.Put(Torch(1, 5, 5));
            memory.Removed.Should().BeEquivalentTo(new[] { 2u });
        }

        [Fact]
        public void ABrokenFileIsAsGoodAsNone()
        {
            Directory.CreateDirectory(_folder);
            string path = Path.Combine(_folder, "facet0.bin");

            File.WriteAllText(path, "not one of ours");
            StaticsFile.Load(path).Should().BeEmpty();

            StaticsFile.Save(path, Enumerable.Range(1, 500).Select(i => Torch((uint)i, i, i * 7)).ToArray(), new HashSet<uint>());
            StaticsFile.Load(path).Should().HaveCount(500);
            File.WriteAllBytes(path, File.ReadAllBytes(path).Take(200).ToArray());
            StaticsFile.Load(path).Should().BeEmpty("it was cut short");
            StaticsFile.Load(Path.Combine(_folder, "facet1.bin")).Should().BeEmpty();
        }

        [Theory]
        [InlineData(0x0000, true)]
        [InlineData(0x0017, true)]
        [InlineData(0x0064, false)] // a small house
        [InlineData(0x13EC, false)] // a foundation
        public void BoatsAreToldFromHouses(int multi, bool boat)
        {
            StaticsRules.IsBoat((ushort)multi).Should().Be(boat);
        }

        [Theory]
        [InlineData(TORCH, Flags.None, "wall torch", false, true)]
        [InlineData(TORCH, Flags.Movable, "wall torch", false, false)] // somebody dropped it
        [InlineData(TORCH, Flags.Movable, "wall torch", true, true)] // locked down
        [InlineData(TORCH, Flags.Hidden, "wall torch", true, false)]
        [InlineData(0x06A5, Flags.None, "wooden door", false, true)]
        [InlineData(0x2006, Flags.None, "corpse", true, false)]
        [InlineData(0x398C, Flags.None, "fire field", false, false)]
        [InlineData(0x0082, Flags.None, "stone wall", false, false)] // Wall of Stone
        [InlineData(0x0F6C, Flags.None, "moongate", false, false)]
        [InlineData(0x122A, Flags.None, "blood", false, false)]
        [InlineData(0x3EB1, Flags.None, "gang plank", false, false)] // of a boat
        public void OnlyWhatStaysIsKept(int graphic, object flags, string name, bool inHouse, bool kept)
        {
            StaticsRules.IsKept((ushort)graphic, (Flags)flags, name, inHouse).Should().Be(kept);
        }
    }
}