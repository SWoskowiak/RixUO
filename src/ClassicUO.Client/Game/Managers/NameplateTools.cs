// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using System;
using System.Collections.Generic;

namespace ClassicUO.Game.Managers
{
    internal enum NameplateTool
    {
        None,
        Shear,
        Skin,
        CutHides
    }

    /// <summary>
    /// The button under a nameplate that does the obvious thing with a tool the player carries: shears a sheep,
    /// skins a corpse, cuts the hides on it into leather. The tool is used and the cursor it brings up answered
    /// in one go.
    /// </summary>
    internal static class NameplateTools
    {
        private const ushort CORPSE = 0x2006;

        // A shorn sheep is given the other body, 0x00DF, until its wool has grown back.
        private const ushort WOOLLY_SHEEP = 0x00CF;

        // How many tiles away servers usually let a tool be used on something. The server has the last word: it
        // says so itself when a thing is too far off.
        private const int REACH = 2;

        // Servers turn down an item used too soon after another, most within half a second and some within one.
        private const uint USE_DELAY = 1000;

        // How long a click may take to come to something, and how long a skinned corpse is waited to be heard of.
        private const uint GIVE_UP = 5000;

        // Anything here gives the "what do you want to use this on" cursor when used. Knives come first, so a
        // sword is only taken out of the pack for want of one. Axes and polearms chop wood instead.
        private static readonly ushort[] _blades =
        {
            0x0EC4, 0x0EC5, // skinning knife
            0x0F51, 0x0F52, // dagger
            0x13F6, 0x13F7, // butcher knife
            0x0EC2, 0x0EC3, // cleaver
            0x1400, 0x1401, // kryss
            0x1440, 0x1441, // cutlass
            0x13FE, 0x13FF, // katana
            0x13B5, 0x13B6, // scimitar
            0x0F5E, 0x0F5F, // broadsword
            0x0F60, 0x0F61, // longsword
            0x13B7, 0x13B8, // long sword
            0x13B9, 0x13BA, // viking sword
            0x26BB, 0x26C5, // bone harvester
            0x26C1, 0x26CB  // crescent blade
        };

        private static readonly ushort[] _scissors = { 0x0F9E, 0x0F9F };
        private static readonly ushort[] _hides = { 0x1078, 0x1079 };
        private static readonly ushort[] _leather = { 0x1081, 0x1082 };

        // The bodies of the creatures that give hides. The client is never told, so this is what they are on the
        // servers there is source for; one that turns out to give nothing loses its button when that is said.
        private static readonly HashSet<ushort> _hidebound = new HashSet<ushort>
        {
            23, 25, 27, 34, 37, 99, 100, 225, 250, 277,   // wolves, familiars, cu sidhe
            167, 211, 212, 213,                           // bears
            63, 64, 65, 127, 201, 214,                    // cougar, leopards, hell cats, panther
            216, 231, 232, 233, 248, 263,                 // cows, bulls, gaman, minotaur
            88, 209, 234, 237,                            // goats, deer
            200, 204, 226, 228, 291, 116, 178, 179,       // horses, nightmares
            122, 132, 101,                                // unicorn, ki-rin, centaur
            220, 187, 188, 243, 276, 794, 799,            // llama, ridgebacks, hiryu, reptalon, swamp dragons
            21, 89, 90, 150, 202, 206, 221,               // serpents, alligator, lava lizard, walrus
            80, 81, 205, 215, 29, 246,                    // toad, frog, rabbits, giant rat, gorilla, bake kitsune
            35, 36, 42, 142, 143,                         // lizardmen, ratmen
            39, 74, 128, 242, 249, 777, 779,              // mongbats, imp, pixie, beetle, yamandon, doppelganger, bogling
            12, 46, 49, 59, 60, 61, 62, 103, 104, 106, 180, 265 // dragons, drakes, wyverns, wyrms, hydra
        };

        // What the server says when a corpse is cut up, or had been already.
        private const int HIDES_ON_CORPSE = 500471;
        private static readonly int[] _carved = { HIDES_ON_CORPSE, 500485, 500467, 500479, 500483, 1073555 };

        private static NameplateTool _tool;
        private static uint _target;
        private static uint _giveUp;
        private static uint _nextUse;
        private static bool _opened;
        private static uint _carving;
        private static uint _carvingUntil;

        public static NameplateTool For(Entity entity)
        {
            // as an object, or the switch would take it for the serial it converts to
            switch ((object)entity)
            {
                case Mobile { Graphic: WOOLLY_SHEEP, IsDead: false }:
                    return NameplateTool.Shear;

                case Item { Graphic: CORPSE, OnGround: true } corpse:
                    if (FindOn(corpse, _hides) != null)
                    {
                        // what can be seen on it needs no remembering
                        corpse.IsCarved = true;
                        corpse.HasUnseenHides = false;

                        return NameplateTool.CutHides;
                    }

                    if (corpse.HasUnseenHides)
                    {
                        return NameplateTool.CutHides;
                    }

                    return corpse.IsCarved || !_hidebound.Contains(corpse.Amount) || FindOn(corpse, _leather) != null
                        ? NameplateTool.None
                        : NameplateTool.Skin;

                default:
                    return NameplateTool.None;
            }
        }

        public static bool InReach(Entity entity)
        {
            return entity.Distance <= REACH;
        }

        /// <summary>
        /// Uses the tool on what the nameplate is of, as soon as the server will have it.
        /// </summary>
        public static void Use(World world, uint serial)
        {
            Entity entity = world.Get(serial);
            NameplateTool tool = For(entity);

            if (world.Player == null || world.Player.IsDead || tool == NameplateTool.None || !InReach(entity))
            {
                return;
            }

            if (FindTool(world.Player, tool) == null)
            {
                string name = tool == NameplateTool.CutHides ? "scissors" : "blade";

                GameActions.Print(
                    world,
                    $"You have no {name} in hand or in your backpack. If you keep one in a bag you haven't opened yet, open that first."
                );

                return;
            }

            _tool = tool;
            _target = serial;
            _giveUp = Time.Ticks + GIVE_UP;
            _opened = false;

            Update(world);
        }

        /// <summary>
        /// Carries a click through: waits its turn, and has a corpse opened when its hides have only been heard of.
        /// </summary>
        public static void Update(World world)
        {
            if (_tool == NameplateTool.None)
            {
                return;
            }

            Entity entity = world.Get(_target);

            if (
                world.Player == null
                || world.Player.IsDead
                || world.TargetManager.IsTargeting
                || For(entity) != _tool
                || !InReach(entity)
            )
            {
                _tool = NameplateTool.None;

                return;
            }

            if (Time.Ticks > _giveUp)
            {
                if (_opened)
                {
                    // it was opened and there were none
                    ((Item)entity).HasUnseenHides = false;
                }

                _tool = NameplateTool.None;

                return;
            }

            if (Time.Ticks < _nextUse)
            {
                return;
            }

            Entity target = _tool == NameplateTool.CutHides ? FindOn((Item)entity, _hides) : entity;

            if (target == null)
            {
                if (!_opened)
                {
                    _opened = true;
                    _nextUse = Time.Ticks + USE_DELAY;
                    GameActions.OpenCorpse(world, _target);
                }

                return;
            }

            Item item = FindTool(world.Player, _tool);
            _tool = NameplateTool.None;

            if (item == null)
            {
                return;
            }

            _nextUse = Time.Ticks + USE_DELAY;
            world.TargetManager.AnswerNextCursor(target);

            // the player's last object stays what they last used themselves
            uint lastObject = world.LastObject;
            GameActions.DoubleClick(world, item);
            world.LastObject = lastObject;
        }

        /// <summary>
        /// Something was targeted, by the button or by hand. If it's a corpse, what the server says next may be
        /// that it has been skinned.
        /// </summary>
        public static void OnTargeted(Entity entity)
        {
            if (entity is Item { Graphic: CORPSE })
            {
                _carving = entity.Serial;
                _carvingUntil = Time.Ticks + GIVE_UP;
            }
        }

        public static void OnMessage(World world, string text)
        {
            if (_carving == 0)
            {
                return;
            }

            if (Time.Ticks > _carvingUntil)
            {
                _carving = 0;

                return;
            }

            foreach (int cliloc in _carved)
            {
                if (text == Client.Game.UO.FileManager.Clilocs.GetString(cliloc))
                {
                    OnCarved(world.Items.Get(_carving), cliloc == HIDES_ON_CORPSE);

                    return;
                }
            }
        }

        public static void OnCarved(Item corpse, bool hides)
        {
            if (corpse == null)
            {
                return;
            }

            corpse.IsCarved = true;
            corpse.HasUnseenHides |= hides && FindOn(corpse, _hides) == null;
        }

        /// <summary>
        /// The tool in hand, or else the best one in the backpack and the bags in it.
        /// </summary>
        public static Item FindTool(Mobile player, NameplateTool tool)
        {
            ushort[] kinds = tool == NameplateTool.CutHides ? _scissors : _blades;
            Item held = player.FindItemByLayer(Layer.OneHanded);

            if (Rank(held, kinds) >= 0)
            {
                return held;
            }

            held = player.FindItemByLayer(Layer.TwoHanded);

            if (Rank(held, kinds) >= 0)
            {
                return held;
            }

            Item best = null;
            FindIn(player.FindItemByLayer(Layer.Backpack), kinds, ref best);

            return best;
        }

        private static void FindIn(Item container, ushort[] kinds, ref Item best)
        {
            for (LinkedObject i = container?.Items; i != null; i = i.Next)
            {
                Item item = (Item)i;
                int rank = Rank(item, kinds);

                if (rank >= 0 && (best == null || rank < Rank(best, kinds)))
                {
                    best = item;
                }

                FindIn(item, kinds, ref best);
            }
        }

        private static Item FindOn(Item corpse, ushort[] kinds)
        {
            for (LinkedObject i = corpse.Items; i != null; i = i.Next)
            {
                if (Rank((Item)i, kinds) >= 0)
                {
                    return (Item)i;
                }
            }

            return null;
        }

        private static int Rank(Item item, ushort[] kinds)
        {
            return item == null || item.IsDestroyed ? -1 : Array.IndexOf(kinds, item.Graphic);
        }
    }
}
