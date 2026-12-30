// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using System;

namespace ClassicUO.Game.Managers
{
    /// <summary>
    /// Uses the right tool the player carries on something in one go, the cursor it brings up answered: shears a
    /// sheep from the button under its nameplate, skins a corpse that is right clicked and cuts up hides that are
    /// double clicked. Nothing is remembered about what has been skinned or cut already, the server says so.
    /// </summary>
    internal static class QuickTools
    {
        // A shorn sheep is given the other body, 0x00DF, until its wool has grown back.
        private const ushort WOOLLY_SHEEP = 0x00CF;

        // How many tiles away servers usually let a tool be used on something. The server has the last word: it
        // says so itself when a thing is too far off.
        private const int REACH = 2;

        // Servers turn down an item used too soon after another, most within half a second and some within one.
        private const uint USE_DELAY = 1000;

        // How long a click may take to come to something.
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

        // What a click is waiting to use a tool on, 0 for nothing.
        private static uint _target;
        private static uint _lastTarget;
        private static uint _giveUp;
        private static uint _nextUse;

        /// <summary>Whether it is a sheep with its wool on.</summary>
        public static bool CanShear(Entity entity) => entity is Mobile { Graphic: WOOLLY_SHEEP, IsDead: false };

        /// <summary>
        /// Whether it is a corpse to try a blade on. People are left alone, cutting them up can be a crime.
        /// </summary>
        public static bool CanSkin(Entity entity)
        {
            return entity is Item { IsCorpse: true, IsDestroyed: false } corpse && !Mobile.IsHumanBody(corpse.Amount);
        }

        /// <summary>Whether it is a pile of hides the player carries.</summary>
        public static bool CanCut(Entity entity, Mobile player)
        {
            return entity is Item { Graphic: 0x1078 or 0x1079, IsDestroyed: false } hides
                && player != null
                && hides.RootContainer == player.Serial;
        }

        /// <summary>Whether a right click on it would skin it: near enough, and with a blade to do it.</summary>
        public static bool ReadyToSkin(World world, Entity entity)
        {
            return CanSkin(entity)
                && InReach(entity)
                && world.Player is { IsDead: false }
                && !world.TargetManager.IsTargeting
                && FindBlade(world.Player) != null;
        }

        public static bool InReach(Entity entity)
        {
            return entity.Distance <= REACH;
        }

        private static bool CanUseOn(World world, Entity entity)
        {
            return world.Player is { IsDead: false }
                && (CanCut(entity, world.Player) || (CanShear(entity) || CanSkin(entity)) && InReach(entity));
        }

        private static Item FindTool(World world, Entity entity)
        {
            return CanCut(entity, world.Player) ? FindScissors(world.Player) : FindBlade(world.Player);
        }

        /// <summary>
        /// Shears, skins or cuts it, as soon as the server will have it.
        /// </summary>
        public static void Use(World world, uint serial)
        {
            Entity entity = world.Get(serial);

            // clicking again right away is the same click
            if (!CanUseOn(world, entity) || serial == _lastTarget && Time.Ticks < _nextUse)
            {
                return;
            }

            if (FindTool(world, entity) == null)
            {
                string tool = CanCut(entity, world.Player) ? "scissors" : "a blade";

                GameActions.Print(
                    world,
                    $"You need {tool} in hand or in your backpack. If you keep any in a bag you haven't opened yet, open that first."
                );

                return;
            }

            _target = serial;
            _giveUp = Time.Ticks + GIVE_UP;

            Update(world);
        }

        /// <summary>
        /// Carries a click through: waits its turn.
        /// </summary>
        public static void Update(World world)
        {
            if (_target == 0)
            {
                return;
            }

            Entity entity = world.Get(_target);

            if (
                world.TargetManager.IsTargeting
                || !CanUseOn(world, entity)
                || Time.Ticks > _giveUp
            )
            {
                _target = 0;

                return;
            }

            if (Time.Ticks < _nextUse)
            {
                return;
            }

            Item tool = FindTool(world, entity);
            _target = 0;

            if (tool == null)
            {
                return;
            }

            _lastTarget = entity;
            _nextUse = Time.Ticks + USE_DELAY;
            world.TargetManager.AnswerNextCursor(entity);

            // the player's last object stays what they last used themselves
            uint lastObject = world.LastObject;
            GameActions.DoubleClick(world, tool);
            world.LastObject = lastObject;
        }

        /// <summary>
        /// The blade in hand, or else the best one in the backpack and the bags in it.
        /// </summary>
        public static Item FindBlade(Mobile player) => Find(player, _blades);

        public static Item FindScissors(Mobile player) => Find(player, _scissors);

        private static Item Find(Mobile player, ushort[] tools)
        {
            Item held = player.FindItemByLayer(Layer.OneHanded);

            if (Rank(held, tools) >= 0)
            {
                return held;
            }

            held = player.FindItemByLayer(Layer.TwoHanded);

            if (Rank(held, tools) >= 0)
            {
                return held;
            }

            Item best = null;
            FindIn(player.FindItemByLayer(Layer.Backpack), tools, ref best);

            return best;
        }

        private static void FindIn(Item container, ushort[] tools, ref Item best)
        {
            for (LinkedObject i = container?.Items; i != null; i = i.Next)
            {
                Item item = (Item)i;
                int rank = Rank(item, tools);

                if (rank >= 0 && (best == null || rank < Rank(best, tools)))
                {
                    best = item;
                }

                FindIn(item, tools, ref best);
            }
        }

        private static int Rank(Item item, ushort[] tools)
        {
            return item == null || item.IsDestroyed ? -1 : Array.IndexOf(tools, item.Graphic);
        }
    }
}
