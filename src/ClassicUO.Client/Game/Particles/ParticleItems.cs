// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.Particles
{
    /// <summary>
    /// Keeps item bindings' effects on world objects with their graphics: ground items (spell
    /// fields, moongates, house addons), map statics and custom house pieces (a town smithy's
    /// forge). The tiles in view are scanned a few times a second; each match gets its own
    /// attached effect, which stops when the object goes (its particles finish their lives).
    /// Held bindings instead follow items characters hold (a lit lantern), moved every frame.
    /// </summary>
    internal sealed class ParticleItems
    {
        /// <summary>Seconds between scans of the world's items.</summary>
        public const float SCAN_SECONDS = 0.25f;

        /// <summary>Soonest a lit object without its effect yet (see <see cref="ReplacesLight"/>) brings the next scan forward.</summary>
        public const float RESCAN_SECONDS = 0.05f;

        private sealed class Running
        {
            public BindingDefinition Binding;
            public string Effect;
            public ParticleHandle Handle;
            public Vector3 Item;
            public bool Seen;
        }

        /// <summary>
        /// A world object as the scan sees it. <see cref="Key"/> tells objects apart between scans:
        /// an item's serial, or <see cref="PlaceKey"/> for statics, which have none.
        /// </summary>
        public readonly struct ItemInfo
        {
            public readonly ulong Key;
            public readonly ushort Graphic;
            public readonly Vector3 Position;

            /// <summary>Height of the lowest thing over the object (see <see cref="ParticleSystem.SetCover"/>); float.MaxValue for nothing.</summary>
            public readonly float CoverZ;

            /// <summary>Nothing cuts the top of the object's art off (a floor above): its chimney shows.</summary>
            public readonly bool Open;

            public ItemInfo(ulong key, ushort graphic, Vector3 position, float coverZ = float.MaxValue, bool open = true)
            {
                Key = key;
                Graphic = graphic;
                Position = position;
                CoverZ = coverZ;
                Open = open;
            }
        }

        private readonly ParticleSystem _particles;
        // Keyed by object and by which of its graphic's bindings: one object can carry several effects.
        private readonly Dictionary<(ulong Key, int Binding), Running> _running = new Dictionary<(ulong, int), Running>();
        private readonly Dictionary<int, BindingDefinition[]> _byGraphic = new Dictionary<int, BindingDefinition[]>();
        private readonly HashSet<int> _chimneys = new HashSet<int>();
        // Held bindings (BindingDefinition.Held), apart from the ground ones on the same graphics.
        private readonly Dictionary<int, BindingDefinition[]> _heldByGraphic = new Dictionary<int, BindingDefinition[]>();
        private readonly Dictionary<(ulong Key, int Binding), Running> _held = new Dictionary<(ulong, int), Running>();
        private readonly List<(ulong, int)> _gone = new List<(ulong, int)>();
        private IReadOnlyList<BindingDefinition> _indexed;
        private float _sinceScan = SCAN_SECONDS;

        public ParticleItems(ParticleSystem particles)
        {
            _particles = particles;
        }

        public int Count => _running.Count;

        /// <summary>True when a scan is due; then call <see cref="Scan"/> with the ground items.</summary>
        public bool Due(float dt)
        {
            _sinceScan += dt;

            return _sinceScan >= SCAN_SECONDS;
        }

        /// <summary>True if any item binding is loaded, so a scan can find something.</summary>
        public bool HasBindings
        {
            get
            {
                Index();

                return _byGraphic.Count != 0;
            }
        }

        /// <summary>True if any held binding is loaded, so <see cref="UpdateHeld"/> is worth calling.</summary>
        public bool HasHeldBindings
        {
            get
            {
                Index();

                return _heldByGraphic.Count != 0;
            }
        }

        /// <summary>The held binding for a graphic, or null.</summary>
        public BindingDefinition HeldFor(ushort graphic)
        {
            Index();

            return _heldByGraphic.TryGetValue(graphic, out BindingDefinition[] list) ? list[0] : null;
        }

        /// <summary>
        /// An item a character holds (a lit lantern) as the per-frame update sees it: its serial, the
        /// character's feet as drawn (absolute screen pixels, smooth while walking) and height.
        /// </summary>
        public readonly struct HeldInfo
        {
            public readonly ulong Key;
            public readonly ushort Graphic;
            public readonly Vector2 Feet;
            public readonly float Z;
            public readonly float CoverZ;

            public HeldInfo(ulong key, ushort graphic, Vector2 feet, float z, float coverZ = float.MaxValue)
            {
                Key = key;
                Graphic = graphic;
                Feet = feet;
                Z = z;
                CoverZ = coverZ;
            }
        }

        /// <summary>
        /// Every frame: keeps held bindings' effects on the held items given, moved with their
        /// characters, and stops those no longer held.
        /// </summary>
        public void UpdateHeld(IReadOnlyList<HeldInfo> items)
        {
            Index();

            foreach (Running r in _held.Values)
            {
                r.Seen = false;
            }

            for (int i = 0; i < items.Count; i++)
            {
                HeldInfo item = items[i];

                if (!_heldByGraphic.TryGetValue(item.Graphic, out BindingDefinition[] list))
                {
                    continue;
                }

                for (int n = 0; n < list.Length; n++)
                {
                    BindingDefinition b = list[n];

                    if (!_particles.HasEffect(b.Attach))
                    {
                        continue;
                    }

                    Vector3 at = ParticleBuffs.Anchor(b, item.Feet, item.Z);

                    if (!_held.TryGetValue((item.Key, n), out Running r))
                    {
                        r = new Running();
                        _held[(item.Key, n)] = r;
                    }

                    r.Seen = true;
                    r.Binding = b;
                    r.Item = at;

                    if (r.Effect != b.Attach || !r.Handle.IsValid)
                    {
                        _particles.Stop(r.Handle);
                        r.Effect = b.Attach;
                        r.Handle = _particles.Attach(b.Attach, at);
                    }
                    else
                    {
                        _particles.Move(r.Handle, at);
                    }

                    _particles.SetCover(r.Handle, item.CoverZ, item.Z);
                }
            }

            _gone.Clear();

            foreach (KeyValuePair<(ulong, int), Running> kv in _held)
            {
                if (!kv.Value.Seen)
                {
                    _particles.Stop(kv.Value.Handle);
                    _gone.Add(kv.Key);
                }
            }

            foreach ((ulong, int) key in _gone)
            {
                _held.Remove(key);
            }
        }

        /// <summary>
        /// Whether a held item's effect draws a light, which then replaces the client's light for
        /// it (see <see cref="ReplacesLight"/>). Held effects start the frame they are first seen,
        /// so a binding whose effect has a light counts at once.
        /// </summary>
        public bool ReplacesHeldLight(ushort graphic, ulong key)
        {
            Index();

            if (!_heldByGraphic.TryGetValue(graphic, out BindingDefinition[] list))
            {
                return false;
            }

            for (int n = 0; n < list.Length; n++)
            {
                if (_held.TryGetValue((key, n), out Running r) ? _particles.DrawsLight(r.Handle) : _particles.EffectDrawsLight(list[n].Attach))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>A key for an object without a serial (a static): its place and graphic.</summary>
        public static ulong PlaceKey(int x, int y, int z, ushort graphic)
        {
            return (1UL << 63) | ((ulong)(ushort)x << 40) | ((ulong)(ushort)y << 24) | ((ulong)(byte)(sbyte)z << 16) | graphic;
        }

        /// <summary>The binding for a graphic, or null. Lets the caller skip items cheaply.</summary>
        public BindingDefinition For(ushort graphic)
        {
            Index();

            return _byGraphic.TryGetValue(graphic, out BindingDefinition[] list) ? list[0] : null;
        }

        /// <summary>True if a chimney binding is on the graphic, so the scan should tell whether its top shows (<see cref="ItemInfo.Open"/>).</summary>
        public bool HasChimney(ushort graphic)
        {
            Index();

            return _chimneys.Contains(graphic);
        }

        /// <summary>Starts effects on new matching items and stops those whose item is gone.</summary>
        public void Scan(IEnumerable<ItemInfo> items)
        {
            _sinceScan = 0f;
            Index();

            foreach (Running r in _running.Values)
            {
                r.Seen = false;
            }

            if (_byGraphic.Count != 0)
            {
                foreach (ItemInfo item in items)
                {
                    if (!_byGraphic.TryGetValue(item.Graphic, out BindingDefinition[] list))
                    {
                        continue;
                    }

                    for (int n = 0; n < list.Length; n++)
                    {
                        BindingDefinition b = list[n];

                        // A chimney's smoke needs the chimney top to show; it rises above any roof, so nothing covers it.
                        if (!_particles.HasEffect(b.Attach) || b.Chimney && !item.Open)
                        {
                            continue;
                        }

                        Vector3 at = Anchor(b, item.Position);

                        if (!_running.TryGetValue((item.Key, n), out Running r))
                        {
                            r = new Running();
                            _running[(item.Key, n)] = r;
                        }

                        r.Seen = true;
                        r.Binding = b;
                        r.Item = item.Position;

                        if (r.Effect != b.Attach || !r.Handle.IsValid)
                        {
                            _particles.Stop(r.Handle);
                            r.Effect = b.Attach;
                            r.Handle = _particles.Attach(b.Attach, at);
                        }
                        else
                        {
                            _particles.Move(r.Handle, at);
                        }

                        _particles.SetCover(r.Handle, b.Chimney ? float.MaxValue : item.CoverZ, b.Chimney ? float.MaxValue : item.Position.Z);
                    }
                }
            }

            _gone.Clear();

            foreach (KeyValuePair<(ulong, int), Running> kv in _running)
            {
                if (!kv.Value.Seen)
                {
                    _particles.Stop(kv.Value.Handle);
                    _gone.Add(kv.Key);
                }
            }

            foreach ((ulong, int) key in _gone)
            {
                _running.Remove(key);
            }
        }

        /// <summary>
        /// Whether the effect on this object draws a light of its own, which then replaces the
        /// client's light for the object (a lit torch or candle): only one of the two is drawn.
        /// An object whose binding has a light but whose effect has not started yet (a candle
        /// relit a moment ago) counts too, so its old light never flashes before the effect's
        /// fades in; the next update then scans at once to start it.
        /// </summary>
        public bool ReplacesLight(ushort graphic, ulong key)
        {
            Index();

            if (!_byGraphic.TryGetValue(graphic, out BindingDefinition[] list))
            {
                return false;
            }

            for (int n = 0; n < list.Length; n++)
            {
                BindingDefinition b = list[n];

                if (b.Chimney)
                {
                    continue;
                }

                if (_running.Count != 0 && _running.TryGetValue((key, n), out Running r))
                {
                    if (_particles.DrawsLight(r.Handle))
                    {
                        return true;
                    }

                    continue;
                }

                if (_particles.EffectDrawsLight(b.Attach))
                {
                    if (_sinceScan >= RESCAN_SECONDS)
                    {
                        _sinceScan = SCAN_SECONDS;
                    }

                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Whether an item effect with a light runs near a place, on its floor: within <paramref name="range"/>
        /// tiles either way, from 4 below to 20 above. Lets windows glow from effects' lights too.
        /// </summary>
        public bool HasLightNear(int x, int y, int z, int range)
        {
            foreach (Running r in _running.Values)
            {
                if (!r.Binding.Chimney
                    && Math.Abs(r.Item.X - x) <= range && Math.Abs(r.Item.Y - y) <= range && r.Item.Z >= z - 4 && r.Item.Z < z + 20
                    && _particles.DrawsLight(r.Handle))
                {
                    return true;
                }
            }

            foreach (Running r in _held.Values)
            {
                if (Math.Abs(r.Item.X - x) <= range && Math.Abs(r.Item.Y - y) <= range && r.Item.Z >= z - 4 && r.Item.Z < z + 20
                    && _particles.DrawsLight(r.Handle))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Adds the lights of running item and held effects to <paramref name="into"/>: where they
        /// are (tiles), their radius (pixels) and live intensity. Lets windows glow by them.
        /// </summary>
        public void AppendLights(List<LightPoint> into)
        {
            foreach (Running r in _running.Values)
            {
                if (!r.Binding.Chimney && _particles.TryGetLight(r.Handle, out float radius, out float intensity))
                {
                    into.Add(new LightPoint(r.Item.X, r.Item.Y, r.Item.Z, radius, intensity));
                }
            }

            foreach (Running r in _held.Values)
            {
                if (_particles.TryGetLight(r.Handle, out float radius, out float intensity))
                {
                    into.Add(new LightPoint(r.Item.X, r.Item.Y, r.Item.Z, radius, intensity));
                }
            }
        }

        /// <summary>The key the scan gives a world object: an item's serial, or its place for statics and house pieces.</summary>
        public static ulong KeyOf(GameObjects.GameObject o)
        {
            return o is GameObjects.Item item ? item.Serial : PlaceKey(o.X, o.Y, o.Z, o.Graphic);
        }

        public void Stop()
        {
            foreach (Running r in _running.Values)
            {
                _particles.Stop(r.Handle);
            }

            foreach (Running r in _held.Values)
            {
                _particles.Stop(r.Handle);
            }

            _running.Clear();
            _held.Clear();
            _sinceScan = SCAN_SECONDS;
        }

        /// <summary>The item's tile raised by the binding's height and nudged by its screen offset.</summary>
        public static Vector3 Anchor(BindingDefinition b, Vector3 item)
        {
            if (b.Offset == Vector2.Zero)
            {
                return new Vector3(item.X, item.Y, item.Z + b.Height);
            }

            float sx = (item.X - item.Y) * 22f + b.Offset.X;
            float sy = (item.X + item.Y) * 22f - item.Z * 4f + b.Offset.Y;

            return ParticleSystem.ScreenToWorld(sx, sy - b.Height * 4f, item.Z + b.Height);
        }

        private void Index()
        {
            IReadOnlyList<BindingDefinition> bindings = _particles.ItemBindings;

            if (ReferenceEquals(bindings, _indexed))
            {
                return;
            }

            _indexed = bindings;
            _byGraphic.Clear();
            _heldByGraphic.Clear();
            _chimneys.Clear();

            var lists = new Dictionary<int, List<BindingDefinition>>();
            var heldLists = new Dictionary<int, List<BindingDefinition>>();

            foreach (BindingDefinition b in bindings)
            {
                foreach (int g in b.Items)
                {
                    if (b.Held)
                    {
                        if (!heldLists.TryGetValue(g, out List<BindingDefinition> held))
                        {
                            heldLists[g] = held = new List<BindingDefinition>();
                        }

                        if (!held.Contains(b))
                        {
                            held.Add(b);
                        }

                        continue;
                    }

                    if (!lists.TryGetValue(g, out List<BindingDefinition> list))
                    {
                        lists[g] = list = new List<BindingDefinition>();
                    }

                    if (!list.Contains(b))
                    {
                        list.Add(b);
                    }

                    if (b.Chimney)
                    {
                        _chimneys.Add(g);
                    }
                }
            }

            foreach (KeyValuePair<int, List<BindingDefinition>> kv in lists)
            {
                _byGraphic[kv.Key] = kv.Value.ToArray();
            }

            foreach (KeyValuePair<int, List<BindingDefinition>> kv in heldLists)
            {
                _heldByGraphic[kv.Key] = kv.Value.ToArray();
            }
        }
    }
}
