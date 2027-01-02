// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Scenes;
using ClassicUO.Game.UI.Gumps;
using ClassicUO.Utility.Logging;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Statics
{
    /// <summary>
    /// Shows houses, doors, wall torches and the like once seen, also further away than the server tells of them. They stand on
    /// their tiles as the real ones do, but only to be seen: they are not among <see cref="World.Items"/> and can't be clicked.
    /// A thing is either real or remembered. The real one takes over as soon as the server tells of it, and what
    /// it does not tell of close by is forgotten.
    /// </summary>
    internal sealed class StaticsCache
    {
        // Servers tell of things this far away, or less if the client asks for less.
        private const int SERVER_RANGE = 18;

        // Tiles past the view where things are put already: they may be tall, or part of a big house.
        private const int PAST_VIEW = 16;
        private const int MAX_REACH = 140;

        private const uint UPDATE_EVERY = 100, SAVE_EVERY = 5 * 60 * 1000;

        // Before you change facets the server deletes all in view, which is not gone for that. In milliseconds.
        private const uint LEAVING = 1000;

        private sealed class Shown
        {
            public RememberedStatic What;
            public Item Item;
            public List<Multi> Pieces;

            public bool IsDestroyed => Item?.IsDestroyed ?? Pieces.Exists(p => p.IsDestroyed);

            public void Destroy()
            {
                Item?.Destroy();
                Pieces?.ForEach(p => p.Destroy());
            }
        }

        private readonly World _world;
        private readonly Dictionary<uint, Shown> _shown = new Dictionary<uint, Shown>();
        // Houses that are real now, as they were remembered: until the server sends its design, a house has none.
        private readonly Dictionary<uint, RememberedStatic> _realHouses = new Dictionary<uint, RememberedStatic>();
        private readonly HashSet<uint> _designed = new HashSet<uint>();
        private readonly List<(RememberedStatic What, Rectangle? House, uint At)> _deleted = new List<(RememberedStatic, Rectangle?, uint)>();
        // Where boats were when they left: what lies on deck may leave later.
        private readonly Dictionary<uint, (Rectangle Area, uint At)> _boatsLeft = new Dictionary<uint, (Rectangle, uint)>();
        private readonly List<RememberedStatic> _found = new List<RememberedStatic>();
        private readonly List<uint> _drop = new List<uint>();
        private StaticsMemory _memory = new StaticsMemory();
        private int _facet = -1;
        private string _path;
        private uint _nextUpdate, _nextSave;
        private Point _serverAt;
        private RememberedStatic _arrived;
        private byte _arrivedAlpha;
        private bool _arrivedShown;
        private Task _writing = Task.CompletedTask;

        public StaticsCache(World world)
        {
            _world = world;
        }

        private static bool IsOn => ProfileManager.CurrentProfile?.StaticsCacheOn ?? false;

        private int KnownRange => Math.Min((int)_world.ClientViewRange, SERVER_RANGE);

        /// <summary>Every frame.</summary>
        public void Update()
        {
            if (!IsOn || !_world.InGame)
            {
                Leave();

                return;
            }

            if (_facet != _world.MapIndex)
            {
                Leave();
                Enter(_world.MapIndex);
            }

            uint now = Time.Ticks;
            Point at = _world.RangeSize;

            // Some shards delete all in view for a jump on the same facet too.
            if (Math.Max(Math.Abs(at.X - _serverAt.X), Math.Abs(at.Y - _serverAt.Y)) > SERVER_RANGE)
            {
                KeepDeleted(now);
            }

            _serverAt = at;
            _deleted.RemoveAll(d => now - d.At > LEAVING);

            if (now < _nextUpdate)
            {
                return;
            }

            _nextUpdate = now + UPDATE_EVERY;
            ForgetBoatsLeft(now);
            ForgetGone(now);
            ShowNear();

            if (now >= _nextSave)
            {
                _nextSave = now + SAVE_EVERY;
                Save();
            }
        }

        /// <summary>Remembers all in view and stops showing the rest: call it while the facet and what is on it are still there.</summary>
        public void Leave()
        {
            if (_facet < 0)
            {
                return;
            }

            KeepDeleted(Time.Ticks);

            foreach (Item item in _world.Items.Values)
            {
                if (Describe(item) is { } what)
                {
                    _memory.Put(what);
                }
            }

            Save();
            _writing.Wait();
            HideAll();
            _memory = new StaticsMemory();
            _realHouses.Clear();
            _designed.Clear();
            _boatsLeft.Clear();
            _arrived = null;
            _facet = -1;
        }

        /// <summary>Forgets all of this shard.</summary>
        public void Clear()
        {
            HideAll();
            _memory = new StaticsMemory();
            _realHouses.Clear();
            _deleted.Clear();
            _arrived = null;
            _writing.Wait();

            try
            {
                string folder = Folder();

                if (Directory.Exists(folder))
                {
                    foreach (string file in Directory.GetFiles(folder, "facet*.bin"))
                    {
                        File.Delete(file);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"statics cache: can't clear: {ex.Message}");
            }
        }

        /// <summary>The server told of an item there was not before: it is real from now on, wherever it is.</summary>
        public void Arrived(uint serial)
        {
            if (_facet < 0)
            {
                return;
            }

            _boatsLeft.Remove(serial);
            _arrivedShown = _shown.TryGetValue(serial, out Shown shown);
            _arrivedAlpha = shown?.Item?.AlphaHue ?? 0;
            Hide(serial);
            _arrived = _memory.Remove(serial);

            if (_arrived is { IsHouse: true })
            {
                _realHouses[serial] = _arrived;
            }
        }

        /// <summary>A real item was put on the ground, or changed there.</summary>
        public void Placed(Item item)
        {
            if (_facet < 0)
            {
                return;
            }

            if (_arrived != null && _arrived.Serial == item.Serial)
            {
                if (_arrivedShown)
                {
                    // It was in sight already, and does not fade in.
                    item.AlphaHue = Math.Max(item.AlphaHue, _arrivedAlpha);
                }

                BuildDesign(item, _arrived);
            }

            _arrived = null;
            ForgetSame(item);
        }

        /// <summary>A real item is out of range now. Call it before the item, or the house it is, is removed.</summary>
        public void Left(Item item)
        {
            if (_facet < 0)
            {
                return;
            }

            NoteBoatLeft(item);
            RememberedStatic what = Describe(item);
            byte alpha = item.AlphaHue;
            _realHouses.Remove(item.Serial);
            _designed.Remove(item.Serial);

            if (what == null)
            {
                _memory.Remove(item.Serial);

                return;
            }

            _memory.Put(what);

            // At once: it would be gone for some frames else.
            if (what.DistanceTo(_world.Player.X, _world.Player.Y) <= Reach())
            {
                Show(what, alpha);
            }
        }

        /// <summary>The server deleted a real item. Call it before the item, or the house it is, is removed.</summary>
        public void Deleted(Item item)
        {
            if (_facet < 0 || !item.OnGround)
            {
                return;
            }

            // Some servers do that to all that goes out of range.
            if (item.Distance >= KnownRange)
            {
                Left(item);

                return;
            }

            NoteBoatLeft(item);

            if (Describe(item) is { } what)
            {
                _deleted.Add((what, Area(item), Time.Ticks));
            }

            _realHouses.Remove(item.Serial);
            _designed.Remove(item.Serial);
            _memory.Remove(item.Serial);
        }

        /// <summary>
        /// Whether a house got its design from here, not from the server, since it came into range. Only says so once.
        /// </summary>
        public bool TakeDesigned(uint serial) => _designed.Remove(serial);

        private void Enter(int facet)
        {
            _facet = facet;
            _path = Path.Combine(Folder(), $"facet{facet}.bin");
            _serverAt = _world.RangeSize;
            _nextUpdate = 0;
            _nextSave = Time.Ticks + SAVE_EVERY;
            _deleted.Clear();

            foreach (RememberedStatic it in StaticsFile.Load(_path))
            {
                _memory.Put(it);
            }

            // What the server told of before.
            foreach (Item item in _world.Items.Values)
            {
                Arrived(item.Serial);

                if (item.OnGround && _arrived != null)
                {
                    BuildDesign(item, _arrived);
                }
            }

            _arrived = null;
        }

        // Made when first written to.
        private string Folder()
        {
            string shard = $"{_world.ServerName} {Settings.GlobalSettings.IP} {Settings.GlobalSettings.Port}";

            return Path.Combine
            (
                CUOEnviroment.ExecutablePath,
                "Data",
                "Client",
                "StaticsCache",
                string.Concat(shard.Split(Path.GetInvalidFileNameChars())).Trim()
            );
        }

        private void Save()
        {
            var all = new List<RememberedStatic>(_memory.All);
            var gone = new HashSet<uint>(_memory.Removed);

            foreach (Item item in _world.Items.Values)
            {
                if (_memory.Contains(item.Serial))
                {
                    continue;
                }

                if (Describe(item) is { } what)
                {
                    all.Add(what);
                }
                else
                {
                    gone.Add(item.Serial);
                }
            }

            string path = _path;
            Task before = _writing;

            _writing = Task.Run(() =>
            {
                before.Wait();
                StaticsFile.Save(path, all, gone);
            });
        }

        private void KeepDeleted(uint now)
        {
            foreach ((RememberedStatic what, _, uint at) in _deleted)
            {
                if (now - at <= LEAVING && !_world.Items.ContainsKey(what.Serial))
                {
                    _memory.Put(what);
                }
            }

            _deleted.Clear();
        }

        private int Reach()
        {
            int view = Client.Game.GetScene<GameScene>()?.ViewReach() ?? _world.ClientViewRange;

            return Math.Min(Math.Max(view, _world.ClientViewRange) + PAST_VIEW, MAX_REACH);
        }

        private void ForgetGone(uint now)
        {
            _found.Clear();
            _memory.AddGone(_world.RangeSize.X, _world.RangeSize.Y, KnownRange - 2, now, _found);

            foreach (RememberedStatic it in _found)
            {
                Forget(it.Serial);
            }
        }

        private void ShowNear()
        {
            int x = _world.Player.X, y = _world.Player.Y, reach = Reach();
            _drop.Clear();

            foreach ((uint serial, Shown shown) in _shown)
            {
                // Tiles may be loaded anew, without what stood on them.
                if (shown.IsDestroyed || shown.What.DistanceTo(x, y) > reach + 8)
                {
                    _drop.Add(serial);
                }
            }

            foreach (uint serial in _drop)
            {
                Hide(serial);
            }

            _found.Clear();
            _memory.AddNear(x, y, reach, _found);

            foreach (RememberedStatic it in _found)
            {
                if (!_shown.ContainsKey(it.Serial))
                {
                    Show(it, 0);
                }
            }
        }

        private void Show(RememberedStatic what, byte alpha)
        {
            Hide(what.Serial);

            // The game's files may have changed since.
            if (what.Graphic >= Client.Game.UO.FileManager.TileData.StaticData.Length && !what.IsHouse)
            {
                return;
            }

            var shown = new Shown { What = what };

            if (what.IsHouse)
            {
                shown.Pieces = Build(what);
            }
            else
            {
                Item item = shown.Item = Item.Create(_world, what.Serial);
                item.IsRemembered = true;
                item.Graphic = what.Graphic;
                item.Hue = what.Hue;
                item.Amount = what.Amount;
                item.LightID = what.LightId;
                item.Flags = what.Flags;
                item.AlphaHue = alpha;
                item.CheckGraphicChange();
                item.SetInWorldTile(what.X, what.Y, what.Z);
            }

            _shown[what.Serial] = shown;
        }

        /// <summary>The pieces of a house on their tiles, as <see cref="Item"/> has them for a real one.</summary>
        private List<Multi> Build(RememberedStatic house)
        {
            var pieces = new List<Multi>();

            void Add(ushort graphic, ushort hue, int x, int y, int z)
            {
                if (graphic >= Client.Game.UO.FileManager.TileData.StaticData.Length)
                {
                    return;
                }

                Multi m = Multi.Create(_world, graphic);
                m.Hue = hue;
                m.AlphaHue = 255;
                m.SetInWorldTile((ushort)(house.X + x), (ushort)(house.Y + y), (sbyte)z);
                pieces.Add(m);
            }

            if (house.Design != null)
            {
                foreach (HousePiece p in house.Design)
                {
                    Add(p.Graphic, p.Hue, p.X, p.Y, p.Z);
                }

                return pieces;
            }

            List<MultiInfo> all = Client.Game.UO.FileManager.Multis.GetMultis(house.Graphic);

            for (int i = 0; i < all.Count; i++)
            {
                // The first, when not to be seen as a piece, is what the item itself looks like.
                if (all[i].IsVisible || i == 0 && all[i].ID > 2)
                {
                    Add(all[i].ID, house.Hue, all[i].X, all[i].Y, house.Z + all[i].Z);
                }
            }

            return pieces;
        }

        /// <summary>
        /// Gives a house that just came into range the design it had, instead of none until the server sends it, which it is
        /// only asked for when it says there is a newer one.
        /// </summary>
        private void BuildDesign(Item item, RememberedStatic was)
        {
            if (was.Design == null || !item.IsMulti || !IsAt(was, item) || !_world.HouseManager.TryGetHouse(item, out House house) || house.IsCustom)
            {
                return;
            }

            house.Revision = was.Revision;
            house.IsCustom = true;
            house.ClearCustomHouseComponents(0);

            foreach (HousePiece p in was.Design)
            {
                if (p.Custom)
                {
                    house.Add(p.Graphic, p.Hue, (ushort)(item.X + p.X), (ushort)(item.Y + p.Y), p.Z, true, false).AlphaHue = 255;
                }
            }

            _designed.Add(item.Serial);
            HouseChanged(item);
        }

        private void HouseChanged(Item house)
        {
            Managers.UIManager.GetGump<MiniMapGump>()?.RequestUpdateContents();

            if (_world.HouseManager.EntityIntoHouse(house, _world.Player))
            {
                Client.Game.GetScene<GameScene>()?.UpdateMaxDrawZ(true);
            }
        }

        private static bool IsAt(RememberedStatic it, Item item) =>
            it.Graphic == item.Graphic && it.X == item.X && it.Y == item.Y && it.Z == item.Z;

        /// <summary>Forgets what a real item stands in for: things may be made anew, with another serial.</summary>
        private void ForgetSame(Item item)
        {
            _drop.Clear();

            if (item.IsMulti)
            {
                foreach ((uint serial, Shown shown) in _shown)
                {
                    if (shown.What.IsHouse && shown.What.X == item.X && shown.What.Y == item.Y)
                    {
                        _drop.Add(serial);
                    }
                }
            }
            else
            {
                for (GameObject o = _world.Map?.GetTile(item.X, item.Y, false); o != null; o = o.TNext)
                {
                    if (o is Item { IsRemembered: true } other && other.Graphic == item.Graphic && other.Z == item.Z)
                    {
                        _drop.Add(other.Serial);
                    }
                }
            }

            foreach (uint serial in _drop)
            {
                Forget(serial);
            }
        }

        private void Forget(uint serial)
        {
            Hide(serial);
            _memory.Remove(serial);
        }

        private void Hide(uint serial)
        {
            if (_shown.Remove(serial, out Shown shown))
            {
                shown.Destroy();
            }
        }

        private void HideAll()
        {
            foreach (Shown shown in _shown.Values)
            {
                shown.Destroy();
            }

            _shown.Clear();
        }

        /// <summary>A real item as it is to be remembered, or null when it is not.</summary>
        private RememberedStatic Describe(Item item)
        {
            if (item.IsDestroyed || !item.OnGround || !SerialHelper.IsValid(item.Serial) || item.IsDamageable || item.IsCorpse)
            {
                return null;
            }

            if (item.IsMulti)
            {
                return DescribeHouse(item);
            }

            if (item.Graphic >= Client.Game.UO.FileManager.TileData.StaticData.Length || item.ItemData.IsInternal)
            {
                return null;
            }

            if (IsOnBoat(item))
            {
                return null;
            }

            bool inHouse = false;

            for (GameObject o = _world.Map?.GetTile(item.X, item.Y, false); o != null; o = o.TNext)
            {
                inHouse |= o is Multi { IsPlaced: true, IsDestroyed: false };
            }

            foreach ((_, Rectangle? house, _) in _deleted)
            {
                inHouse |= house is { } h && h.Contains(item.X, item.Y);
            }

            return !StaticsRules.IsKept(item.Graphic, item.Flags, item.ItemData.Name, inHouse) ? null : new RememberedStatic
            {
                Serial = item.Serial,
                Graphic = item.Graphic,
                Hue = item.Hue,
                X = item.X,
                Y = item.Y,
                Z = item.Z,
                Amount = item.Amount,
                LightId = item.LightID,
                Flags = item.Flags
            };
        }

        private bool IsBoat(Item item) =>
            item.IsMulti && (StaticsRules.IsBoat(item.Graphic) || _world.HouseManager.TryGetHouse(item, out House house) && house.Components.Exists(m => m.IsMovable));

        private static Rectangle? Area(Item item) => item.IsMulti && item.MultiInfo is { } m
            ? new Rectangle(item.X + m.X, item.Y + m.Y, m.Width - m.X + 1, m.Height - m.Y + 1)
            : null;

        private void NoteBoatLeft(Item item)
        {
            if (IsBoat(item) && Area(item) is { } area)
            {
                _boatsLeft[item.Serial] = (area, Time.Ticks);
            }
        }

        private void ForgetBoatsLeft(uint now)
        {
            _drop.Clear();

            foreach ((uint serial, (Rectangle area, uint at)) in _boatsLeft)
            {
                int distance = Math.Max(Math.Abs(area.Center.X - _serverAt.X), Math.Abs(area.Center.Y - _serverAt.Y));

                // Close by the server would tell of it, so it sailed.
                if (now - at > LEAVING && (distance <= KnownRange - 2 || distance > MAX_REACH))
                {
                    _drop.Add(serial);
                }
            }

            foreach (uint serial in _drop)
            {
                _boatsLeft.Remove(serial);
            }
        }

        private bool IsOnBoat(Item item)
        {
            foreach (House house in _world.HouseManager.Houses)
            {
                if (_world.Items.Get(house.Serial) is { } boat && Area(boat) is { } area && area.Contains(item.X, item.Y) && IsBoat(boat))
                {
                    return true;
                }
            }

            foreach ((Rectangle area, _) in _boatsLeft.Values)
            {
                if (area.Contains(item.X, item.Y))
                {
                    return true;
                }
            }

            return false;
        }
        private RememberedStatic DescribeHouse(Item item)
        {
            _realHouses.TryGetValue(item.Serial, out RememberedStatic was);

            if (was != null && !IsAt(was, item))
            {
                was = null;
            }

            // Not while it is being changed.
            if (_world.CustomHouseManager?.Serial == item.Serial)
            {
                return was;
            }

            if (!_world.HouseManager.TryGetHouse(item, out House house) || house.Components.Count == 0)
            {
                return was;
            }

            if (IsBoat(item))
            {
                return null;
            }

            // Its design may not have come yet, or be the one known.
            if (was?.Design != null && (!house.IsCustom || house.Revision == was.Revision))
            {
                return was;
            }

            HousePiece[] design = null;

            if (house.IsCustom)
            {
                var pieces = new List<HousePiece>(house.Components.Count);

                foreach (Multi m in house.Components)
                {
                    if (m.IsPlaced && !m.IsDestroyed)
                    {
                        pieces.Add(new HousePiece(m.OriginalGraphic, m.Hue, (short)(m.X - item.X), (short)(m.Y - item.Y), m.Z, m.IsCustom));
                    }
                }

                design = pieces.ToArray();
            }

            return new RememberedStatic
            {
                Serial = item.Serial,
                Graphic = item.Graphic,
                Hue = item.Hue,
                X = item.X,
                Y = item.Y,
                Z = item.Z,
                IsHouse = true,
                Revision = house.Revision,
                Design = design
            };
        }
    }
}
