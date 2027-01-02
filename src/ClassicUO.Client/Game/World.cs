// SPDX-License-Identifier: BSD-2-Clause

using System.Collections.Generic;
using System.Linq;
using ClassicUO.IO.Audio;
using ClassicUO.Game.Biomes;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Managers;
using ClassicUO.Game.Map;
using ClassicUO.Game.Materials;
using ClassicUO.Game.Particles;
using ClassicUO.Game.UI.Gumps;
using ClassicUO.Utility.Platforms;
using Microsoft.Xna.Framework;
using MathHelper = ClassicUO.Utility.MathHelper;
using ClassicUO.Configuration;
using ClassicUO.Game.Scenes;
using ClassicUO.Utility.Logging;
using ClassicUO.Assets;
using ClassicUO.Network;
using ClassicUO.Renderer;

namespace ClassicUO.Game
{
    internal sealed class World
    {
        private readonly EffectManager _effectManager;
        private readonly List<uint> _toRemove = new List<uint>();
        private uint _timeToDelete;

        public World()
        {
            WMapManager = new WorldMapEntityManager(this);
            CorpseManager = new CorpseManager(this);
            Party = new PartyManager(this);
            HouseManager = new HouseManager(this);
            WorldTextManager = new WorldTextManager(this);
            _effectManager = new EffectManager(this);
            MessageManager = new MessageManager(this);
            ContainerManager = new ContainerManager(this);
            IgnoreManager = new IgnoreManager(this);
            SkillsGroupManager = new SkillsGroupManager(this);
            ChatManager = new ChatManager(this);
            AuraManager = new AuraManager(this);
            UoAssist = new UoAssist(this);
            TargetManager = new TargetManager(this);
            DelayedObjectClickManager = new DelayedObjectClickManager(this);
            BoatMovingManager = new BoatMovingManager(this);
            NameOverHeadManager = new NameOverHeadManager(this);
            Macros = new MacroManager(this);
            CommandManager = new CommandManager(this);
            Weather = new Weather(this);
            InfoBars = new InfoBarManager(this);
            ParticleTerrain = new WorldParticleTerrain(this);
            Particles = new ParticleSystem(ParticleLibrary.Instance, ParticleTerrain);
            Tiles = new TileGrid(new WorldTilePieces(this, MaterialLibrary.Instance));
            ParticleWeather = new ParticleWeather(Particles);
            ParticleBuffs = new ParticleBuffs(Particles);
            ParticleItems = new ParticleItems(Particles);
            Walkers = new Walkers(this);
            LeafFall = new LeafFall(this, Particles);
            Rustle = new Plants.Rustle(this);
            Chops = new Plants.Chops(this);
            Blows = new Blows(this, Particles);
            Blood = new Blood(this, Particles);
            Footsteps = new Footsteps(this, Particles);
            StaticsCache = new Statics.StaticsCache(this);
        }

        /// <summary>Particle effects and the dynamic lights they carry.</summary>
        public ParticleSystem Particles { get; }

        /// <summary>Everyone who walks now.</summary>
        public Walkers Walkers { get; }

        /// <summary>Plants that give way to them.</summary>
        public Plants.Rustle Rustle { get; }

        /// <summary>Trees that shake as they are chopped.</summary>
        public Plants.Chops Chops { get; }

        /// <summary>Leaves that fall from trees, and lie about.</summary>
        public LeafFall LeafFall { get; }

        /// <summary>Blows that hit, and what flies off whoever they hit.</summary>
        public Blows Blows { get; }

        /// <summary>How fast the moves the server has people make go.</summary>
        public ActionPace ActionPace { get; } = new ActionPace();

        /// <summary>The server has someone make a move, of so many frames as it says: how long each stays (percent), and how long it waits first.</summary>
        public (int Pace, uint Wait) BeginAction(Mobile who, byte group, int frames) => ActionPace.Begin
        (
            who.Serial,
            Client.Game.UO.FileManager.Animations.GetGroupIndex(who.Graphic, Client.Game.UO.Animations.GetAnimType(who.Graphic)),
            group,
            frames,
            Time.Ticks
        );

        /// <summary>Pools of it where someone died, and the prints of feet that went through them.</summary>
        public Blood Blood { get; }

        /// <summary>Prints that feet leave in the snow, and what they splash up in the rain.</summary>
        public Footsteps Footsteps { get; }

        /// <summary>Map surfaces and walls particles collide with.</summary>
        public WorldParticleTerrain ParticleTerrain { get; }

        /// <summary>Walls, light blockers and surface materials per tile (see Game.Materials).</summary>
        public TileGrid Tiles { get; }

        /// <summary>Rain and snow drawn with particle effects (see <see cref="Weather"/> for the server state).</summary>
        public ParticleWeather ParticleWeather { get; }

        /// <summary>The weather of the biomes painted on the map (Data/Weather).</summary>
        public BiomeWeather BiomeWeather { get; } = new BiomeWeather();

        /// <summary>The weather round the player: one everywhere, or each nearby biome's, mixed where they meet.</summary>
        public WeatherBlend WeatherBlend { get; } = new WeatherBlend();

        /// <summary>Who wades through swamps, and what floats there.</summary>
        public Water.SwampLife Swamp { get; } = new Water.SwampLife();

        /// <summary>Effects shown on the player while a buff is up (buff bindings).</summary>
        public ParticleBuffs ParticleBuffs { get; }

        /// <summary>Recent sounds and where they played, so bindings can tell spells apart by sound.</summary>
        public ParticleSoundLog ParticleSounds { get; } = new ParticleSoundLog();

        /// <summary>Houses, doors, torches and such seen before, shown where the server does not tell of them.</summary>
        public Statics.StaticsCache StaticsCache { get; }

        /// <summary>Effects on ground items: spell fields, Wall of Stone, moongates.</summary>
        public ParticleItems ParticleItems { get; }

        private readonly List<ParticleItems.ItemInfo> _particleItemScan = new List<ParticleItems.ItemInfo>();
        private readonly List<ParticleItems.HeldInfo> _particleHeld = new List<ParticleItems.HeldInfo>();

        /// <summary>
        /// Every frame: lit items characters in view hold (a lantern) for held bindings, at the
        /// character's smooth-walk position, so their effects and lights move with them.
        /// </summary>
        private void UpdateParticleHeld()
        {
            _particleHeld.Clear();

            if (ParticleItems.HasHeldBindings && Player != null && Map != null)
            {
                foreach (Mobile m in Mobiles.Values)
                {
                    if (m.IsDestroyed || m.Distance > ClientViewRange || m.IsHidden && m != Player)
                    {
                        continue;
                    }

                    AddHeld(m, m.FindItemByLayer(Layer.OneHanded));
                    AddHeld(m, m.FindItemByLayer(Layer.TwoHanded));
                }
            }

            ParticleItems.UpdateHeld(_particleHeld);
        }

        private void AddHeld(Mobile m, Item item)
        {
            // Only lit ones: an unlit lantern is not a light in tiledata.
            if (item == null || item.IsDestroyed || !item.ItemData.IsLight || ParticleItems.HeldFor(item.Graphic) == null)
            {
                return;
            }

            _particleHeld.Add(new ParticleItems.HeldInfo(item.Serial, item.Graphic, MobileFeet(m), m.Z + m.Offset.Z / 4f, CoverOver(m)));
        }

        private void UpdateParticleBuffs()
        {
            PlayerMobile p = Player;

            if (p.IsDead)
            {
                ParticleBuffs.Detected.Reset(); // a ghost has no stat buffs
            }

            ParticleBuffs.Detected.Update(Time.Ticks / 1000.0);
            ParticleBuffs.Begin();
            ParticleBuffs.Show(p.Serial, MobileFeet(p), p.Z + p.Offset.Z / 4f, true, p.BuffIcons, p.IsPoisoned, p.IsParalyzed);

            // Other characters show only what their flags tell: Poison and Paralyze.
            foreach (Mobile m in Mobiles.Values)
            {
                if (m == p || m.IsDestroyed || m.IsDead || m.IsHidden || !(m.IsPoisoned || m.IsParalyzed) || m.Distance > ClientViewRange)
                {
                    continue;
                }

                ParticleBuffs.Show(m.Serial, MobileFeet(m), m.Z + m.Offset.Z / 4f, false, null, m.IsPoisoned, m.IsParalyzed);
            }

            ParticleBuffs.End();
        }

        /// <summary>A character's feet as drawn: tile position plus the smooth-walk offset (Offset.Z is z * 4).</summary>
        private static Vector2 MobileFeet(Mobile m)
        {
            return new Vector2
            (
                (m.X - m.Y) * 22f + m.Offset.X,
                (m.X + m.Y) * 22f - m.Z * 4f + m.Offset.Y - m.Offset.Z
            );
        }

        private void UpdateParticleItems()
        {
            if (!ParticleItems.Due(Time.Delta))
            {
                return;
            }

            _particleItemScan.Clear();

            if (ParticleItems.HasBindings && Player != null && Map != null)
            {
                // Walk the map tiles in view: ground items, map statics and custom house pieces. On a wide screen that is
                // further than the server's range. What stands up to so many tiles below the screen may reach into it.
                const int BELOW_VIEW = 8;
                int range = System.Math.Max(ClientViewRange, (Client.Game.GetScene<GameScene>()?.ViewReach() ?? 0) + BELOW_VIEW);
                int px = Player.X, py = Player.Y;
                int minX = System.Math.Max(0, px - range), maxX = px + range;
                int minY = System.Math.Max(0, py - range), maxY = py + range;

                for (int cx = minX >> 3; cx <= maxX >> 3; cx++)
                {
                    for (int cy = minY >> 3; cy <= maxY >> 3; cy++)
                    {
                        Chunk chunk = Map.GetChunk2(cx, cy, false);

                        if (chunk == null)
                        {
                            continue;
                        }

                        for (int x = 0; x < 8; x++)
                        {
                            int tx = (cx << 3) + x;

                            if (tx < minX || tx > maxX)
                            {
                                continue;
                            }

                            for (int y = 0; y < 8; y++)
                            {
                                int ty = (cy << 3) + y;

                                if (ty < minY || ty > maxY)
                                {
                                    continue;
                                }

                                for (GameObject o = chunk.GetHeadObject(x, y); o != null; o = o.TNext)
                                {
                                    ulong key;

                                    switch (o)
                                    {
                                        case Item item when !item.IsDestroyed && item.OnGround && !item.IsMulti:
                                            key = item.Serial;

                                            break;

                                        case Static:
                                        case Multi:
                                            key = ParticleItems.PlaceKey(o.X, o.Y, o.Z, o.Graphic);

                                            break;

                                        default:
                                            continue;
                                    }

                                    if (ParticleItems.For(o.Graphic) != null)
                                    {
                                        // A chimney under a storey (cut off by its floor, see GameObject.CeilingCrop)
                                        // never smokes, even while you are inside with that storey hidden. Nor does one
                                        // with more chimney on top of it: the smoke comes out up there.
                                        bool open = !ParticleItems.HasChimney(o.Graphic)
                                            || !HasChimneyOnTop(o) && GameObject.CeilingCrop(o, Client.Game.UO.Arts.GetArt(o.Graphic).UV.Height, true) == 0;

                                        _particleItemScan.Add(new ParticleItems.ItemInfo(key, o.Graphic, new Vector3(o.X, o.Y, o.Z), CoverOver(o), open));
                                    }
                                }
                            }
                        }
                    }
                }
            }

            ParticleItems.Scan(_particleItemScan);
        }

        /// <summary>Whether another piece with a smoking chimney stands higher on the object's tile: a chimney built of several, or one on an oven.</summary>
        private bool HasChimneyOnTop(GameObject obj)
        {
            for (GameObject o = Map.GetTile(obj.X, obj.Y, false); o != null; o = o.TNext)
            {
                if (o.Z > obj.Z && (o is Static or Multi or Item) && ParticleItems.HasChimney(o.Graphic))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Height of the lowest solid thing over an object, as the client tests before it draws the
        /// object's own light (GameScene.AddLight): a static or house piece on the tile in front of it,
        /// diagonally, at least 5 above it. float.MaxValue for nothing. Effects on the object are hidden
        /// while that cover is drawn, so lights and flames below a floor or roof stay under it.
        /// </summary>
        private float CoverOver(GameObject obj)
        {
            float cover = float.MaxValue;
            int z5 = obj.Z + 5;

            for (GameObject o = Map.GetTile(obj.X + 1, obj.Y + 1); o != null; o = o.TNext)
            {
                if ((!(o is Static s) || s.ItemData.IsTransparent) && (!(o is Multi m) || m.ItemData.IsTransparent) || !o.AllowedToDraw)
                {
                    continue;
                }

                if (o.Z >= z5 && o.Z < cover)
                {
                    cover = o.Z;
                }
            }

            return cover;
        }

        /// <summary>
        /// A sound played (packet 0x54): remembered for effect bindings that need it, and fires
        /// sound-only bindings (spells with no graphic, like Recall and Earthquake).
        /// </summary>
        public void OnParticleSound(int id, int x, int y, int z)
        {
            ParticleSounds.Add(id, x, y, Time.Ticks);

            if (ActionPace.AnyoneWorks)
            {
                foreach (Mobile m in Mobiles.Values)
                {
                    if (m.X == x && m.Y == y)
                    {
                        ActionPace.Heard(m.Serial, id, Time.Ticks);
                    }
                }
            }

            IReadOnlyList<BindingDefinition> bindings = Particles.SoundBindings;

            if (bindings.Count == 0 || Player == null)
            {
                return;
            }

            bool? mine = null;

            foreach (BindingDefinition b in bindings)
            {
                if (b.Sound != id)
                {
                    continue;
                }

                if (b.Caster != BindingCaster.Any)
                {
                    mine ??= IsPlayerTheSource(x, y);

                    if (mine.Value != (b.Caster == BindingCaster.Self))
                    {
                        continue;
                    }
                }

                if (!Particles.HasEffect(b.Impact))
                {
                    continue; // missing, or its kind is turned off
                }

                ParticleHandle h = Particles.Play(b.Impact, new Vector3(x, y, z + b.ImpactHeight));

                if (b.Area != null)
                {
                    Particles.SetArea(h, b.Area.Tiles(PlayerSkill("Magery")));
                }
            }
        }

        /// <summary>
        /// True if a sound at (x, y) came from your character: you are within a step of it (the
        /// client walks a step ahead of the server) and no other character is closer.
        /// </summary>
        private bool IsPlayerTheSource(int x, int y)
        {
            int Dist(GameObject o) => System.Math.Max(System.Math.Abs(o.X - x), System.Math.Abs(o.Y - y));

            int mine = Dist(Player);

            if (mine > 1)
            {
                return false;
            }

            foreach (Mobile m in Mobiles.Values)
            {
                if (m != Player && !m.IsDestroyed && Dist(m) < mine)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Your character's skill value by name (e.g. "Magery"), or 0.</summary>
        internal float PlayerSkill(string name)
        {
            Skill[] skills = Player?.Skills;

            if (skills != null)
            {
                foreach (Skill s in skills)
                {
                    if (s != null && string.Equals(s.Name, name, System.StringComparison.OrdinalIgnoreCase))
                    {
                        return s.Value;
                    }
                }
            }

            return 0f;
        }

        /// <summary>
        /// Has the biomes make the weather when they are picked, and else the server. On facets with no
        /// biomes painted it stays the server's.
        /// </summary>
        private void UpdateBiomeWeather(bool biomes, bool underground)
        {
            // The kinds of water painted in it count with the server's weather too.
            BiomeWeather.Update(Time.Delta);

            if (underground)
            {
                // The server's goes on unseen, for when you come out again.
                Weather.ShowOwn(null, 0);

                return;
            }

            if (biomes)
            {
                if (BiomeWeather.TryGet(MapIndex, Player.X, Player.Y, System.DateTime.UtcNow, out BiomeWeatherKind? kind))
                {
                    if (kind == null)
                    {
                        Weather.ShowOwn(null, 0);
                    }
                    else
                    {
                        (WeatherType type, byte count) = BiomeWeather.ToPacket(kind.Value, Particles.WeatherHeavyAt);
                        Weather.ShowOwn(type, count);
                    }

                    return;
                }
            }

            Weather.ShowServers();
        }

        private System.Func<BiomeWeatherKind?, WeatherNow> _looks;

        /// <summary>What a kind of the biomes' weather is like; null is a clear sky.</summary>
        private WeatherNow Looks(BiomeWeatherKind? kind)
        {
            if (kind == null)
            {
                return default;
            }

            int heavyAt = Particles.WeatherHeavyAt;
            (WeatherType type, byte count) = BiomeWeather.ToPacket(kind.Value, heavyAt);
            string effect = ParticleWeather.FromServer(type, count, heavyAt);

            return new WeatherNow
            (
                ParticleWeather.Cover(WeatherPreview.Biomes, type, count, heavyAt, out bool snow),
                snow,
                Audio.RainAmbience.RainAmount(WeatherPreview.Biomes, type, count, heavyAt),
                Particles.HasEffect(effect) ? effect : null,
                ParticleWeather.ServerIntensity(type, count, heavyAt)
            );
        }

        // What the options asked for in the last frame, or none in a dungeon.
        private WeatherPreview _weatherChoice;

        private void UpdateParticleWeather()
        {
            // No weather reaches a dungeon, whatever the options ask for.
            bool underground = BiomeWeather.IsUnderground(MapIndex, Player.X, Player.Y);
            WeatherPreview preview = underground ? WeatherPreview.None : ParticleWeather.Choice(ProfileManager.CurrentProfile);
            bool picked = preview != _weatherChoice;
            _weatherChoice = preview;

            if (picked)
            {
                // Weather that passes lets its last drops fall; other options, or none, count at once.
                Particles.Drop(EffectKind.Weather);
            }

            UpdateBiomeWeather(preview == WeatherPreview.Biomes, underground);
            string effect = ParticleWeather.Resolve
            (
                preview,
                Weather.CurrentWeather,
                Weather.Count,
                Particles.WeatherHeavyAt,
                out bool hideLegacy,
                out float intensity
            );

            Weather.HideEffects = hideLegacy;

            if (preview == WeatherPreview.Biomes && string.IsNullOrEmpty(ParticleWeather.EditorEffect) && BiomeWeather.On(MapIndex) is { } painted)
            {
                WeatherBlend.SetBiomes(painted, Player.X, Player.Y, System.DateTime.UtcNow, _looks ??= Looks);
            }
            else
            {
                WeatherCover cover = ParticleWeather.Cover(preview, Weather.CurrentWeather, Weather.Count, Particles.WeatherHeavyAt, out bool snow);
                float rain = Audio.RainAmbience.RainAmount(preview, Weather.CurrentWeather, Weather.Count, Particles.WeatherHeavyAt);
                WeatherBlend.SetEverywhere(new WeatherNow(cover, snow, rain, effect, intensity));
            }

            if (picked && WeatherBlend.Rain(out _) <= 0f)
            {
                Client.Game.Audio?.StopRain();
            }

            ParticleWeather.ShowAround(WeatherBlend, new Vector3(Player.X, Player.Y, Player.Z));
        }

        public Point RangeSize;

        public PlayerMobile Player { get; private set; }

        public HouseCustomizationManager CustomHouseManager;

        public WorldMapEntityManager WMapManager { get; }

        public ActiveSpellIconsManager ActiveSpellIcons = new ActiveSpellIconsManager();

        public uint LastObject, ObjectToRemove;

        public ObjectPropertiesListManager OPL { get; } = new ObjectPropertiesListManager();

        public CorpseManager CorpseManager { get; }

        public PartyManager Party { get; }

        public HouseManager HouseManager { get; }

        public MessageManager MessageManager { get; }

        public ContainerManager ContainerManager { get; }

        public IgnoreManager IgnoreManager { get; }

        public SkillsGroupManager SkillsGroupManager { get; }

        public ChatManager ChatManager { get; }

        public AuraManager AuraManager { get; }

        public UoAssist UoAssist { get; }

        public TargetManager TargetManager { get; }

        public DelayedObjectClickManager DelayedObjectClickManager { get; }

        public BoatMovingManager BoatMovingManager { get; }

        public NameOverHeadManager NameOverHeadManager { get; }

        public MacroManager Macros { get; }

        public CommandManager CommandManager { get; }

        public Weather Weather { get; }

        public InfoBarManager InfoBars { get; }

        public Dictionary<uint, Item> Items { get; } = new Dictionary<uint, Item>();

        public Dictionary<uint, Mobile> Mobiles { get; } = new Dictionary<uint, Mobile>();

        public Map.Map Map { get; private set; }

        public byte ClientViewRange { get; set; } = Constants.MAX_VIEW_RANGE;

        public bool SkillsRequested { get; set; }

        public Season Season { get; private set; } = Season.Summer;
        public Season OldSeason { get; set; } = Season.Summer;

        public int OldMusicIndex { get; set; }

        public WorldTextManager WorldTextManager { get; }

        public JournalManager Journal { get; } = new JournalManager();


        public int MapIndex
        {
            get => Map?.Index ?? -1;
            set
            {
                if (MapIndex != value)
                {
                    StaticsCache.Leave();
                    InternalMapChangeClear(true);
                    Footsteps.Prints.Clear();
                    Blood.Clear();

                    if (value < 0 && Map != null)
                    {
                        Map.Destroy();
                        Map = null;

                        return;
                    }

                    if (Map != null)
                    {
                        if (MapIndex >= 0)
                        {
                            Map.Destroy();
                        }

                        ushort x = Player.X;
                        ushort y = Player.Y;
                        sbyte z = Player.Z;

                        Map = null;

                        if (value >= MapLoader.MAPS_COUNT)
                        {
                            value = 0;
                        }

                        Client.Game.UO.FileManager.Maps.LoadMap(value, ClientFeatures.Flags.HasFlag(CharacterListFlags.CLF_UNLOCK_FELUCCA_AREAS));
                        Map = new Map.Map(this, value);

                        Player.SetInWorldTile(x, y, z);
                        Player.ClearSteps();
                    }
                    else
                    {
                        Client.Game.UO.FileManager.Maps.LoadMap(value, ClientFeatures.Flags.HasFlag(CharacterListFlags.CLF_UNLOCK_FELUCCA_AREAS));
                        Map = new Map.Map(this, value);
                    }

                    // force cursor update when switching map
                    if (Client.Game.UO.GameCursor != null)
                    {
                        Client.Game.UO.GameCursor.Graphic = 0xFFFF;
                    }

                    UoAssist.SignalMapChanged(value);
                }
            }
        }

        public bool InGame => Player != null && Map != null;

        public IsometricLight Light { get; } = new IsometricLight
        {
            Overall = 0,
            Personal = 0,
            RealOverall = 0,
            RealPersonal = 0
        };

        public LockedFeatures ClientLockedFeatures { get; } = new LockedFeatures();

        public ClientFeatures ClientFeatures { get; } = new ClientFeatures();

        public string ServerName { get; set; } = "_";



        public void CreatePlayer(uint serial)
        {
            if (ProfileManager.CurrentProfile == null)
            {
                string lastChar = LastCharacterManager.GetLastCharacter(LoginScene.Account, ServerName);
                ProfileManager.Load(ServerName, LoginScene.Account, lastChar);
            }

            if (Player != null)
            {
                Clear();
            }

            Player = new PlayerMobile(this, serial);
            Mobiles.Add(Player);

            Log.Trace($"Player [0x{serial:X8}] created");
        }

        public void ChangeSeason(Season season, int music)
        {
            Season = season;

            foreach (Chunk chunk in Map.GetUsedChunks())
            {
                for (int x = 0; x < 8; x++)
                {
                    for (int y = 0; y < 8; y++)
                    {
                        for (GameObject obj = chunk?.GetHeadObject(x, y); obj != null; obj = obj.TNext)
                        {
                            obj.UpdateGraphicBySeason();
                        }
                    }
                }
            }

            //TODO(deccer): refactor this out into _audioPlayer.PlayMusic(...)
            UOMusic currentMusic = Client.Game.Audio.GetCurrentMusic();
            if (currentMusic == null || currentMusic.Index == Client.Game.Audio.LoginMusicIndex)
            {
                Client.Game.Audio.PlayMusic(music, false);
            }
        }


        /*[MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool CheckToRemove(Entity obj, int distance)
        {
            if (Player == null || obj.Serial == Player.Serial)
                return false;

            return Math.Max(Math.Abs(obj.X - RangeSize.X), Math.Abs(obj.Y - RangeSize.Y)) > distance;
        }
        */

        public void Update()
        {
            if (Player != null)
            {
                if (SerialHelper.IsValid(ObjectToRemove))
                {
                    Item rem = Items.Get(ObjectToRemove);
                    ObjectToRemove = 0;

                    if (rem != null)
                    {
                        Entity container = Get(rem.Container);

                        RemoveItem(rem, true);

                        if (rem.Layer == Layer.OneHanded || rem.Layer == Layer.TwoHanded)
                        {
                            Player.UpdateAbilities();
                        }

                        if (container != null)
                        {
                            if (SerialHelper.IsMobile(container.Serial))
                            {
                                UIManager.GetGump<PaperDollGump>(container.Serial)?.RequestUpdateContents();
                            }
                            else if (SerialHelper.IsItem(container.Serial))
                            {
                                UIManager.GetGump<ContainerGump>(container.Serial)?.RequestUpdateContents();

                                if (container.Graphic == 0x2006)
                                {
                                    UIManager.GetGump<GridLootGump>(container)?.RequestUpdateContents();
                                }
                            }
                        }
                    }
                }

                bool do_delete = _timeToDelete < Time.Ticks;

                if (do_delete)
                {
                    _timeToDelete = Time.Ticks + 50;
                }

                foreach (Mobile mob in Mobiles.Values)
                {
                    mob.Update();

                    if (do_delete && mob.Distance > ClientViewRange /*CheckToRemove(mob, ClientViewRange)*/)
                    {
                        RemoveMobile(mob);
                    }

                    if (mob.IsDestroyed)
                    {
                        _toRemove.Add(mob.Serial);
                    }
                    else
                    {
                        if (mob.NotorietyFlag == NotorietyFlag.Ally)
                        {
                            WMapManager.AddOrUpdate
                            (
                                mob.Serial,
                                mob.X,
                                mob.Y,
                                MathHelper.PercetangeOf(mob.Hits, mob.HitsMax),
                                MapIndex,
                                true,
                                mob.Name
                            );
                        }
                        else if (Party.Leader != 0 && Party.Contains(mob))
                        {
                            WMapManager.AddOrUpdate
                            (
                                mob.Serial,
                                mob.X,
                                mob.Y,
                                MathHelper.PercetangeOf(mob.Hits, mob.HitsMax),
                                MapIndex,
                                false,
                                mob.Name
                            );
                        }
                    }
                }

                if (_toRemove.Count != 0)
                {
                    for (int i = 0; i < _toRemove.Count; i++)
                    {
                        Mobiles.Remove(_toRemove[i]);
                    }

                    _toRemove.Clear();
                }

                foreach (Item item in Items.Values)
                {
                    item.Update();

                    if (do_delete && item.OnGround && item.Distance > ClientViewRange /*CheckToRemove(item, ClientViewRange)*/)
                    {
                        if (item.IsMulti)
                        {
                            if (!HouseManager.IsHouseInRange(item, ClientViewRange))
                            {
                                StaticsCache.Left(item);
                            }

                            if (HouseManager.TryToRemove(item, ClientViewRange))
                            {
                                RemoveItem(item);
                            }
                        }
                        else
                        {
                            StaticsCache.Left(item);
                            RemoveItem(item);
                        }
                    }

                    if (item.IsDestroyed)
                    {
                        _toRemove.Add(item.Serial);
                    }
                }

                if (_toRemove.Count != 0)
                {
                    for (int i = 0; i < _toRemove.Count; i++)
                    {
                        Items.Remove(_toRemove[i]);
                    }

                    _toRemove.Clear();
                }

                StaticsCache.Update();
                _effectManager.Update();
                Profile profile = ProfileManager.CurrentProfile;
                Particles.Off = EffectKinds.Off(profile);
                Particles.GivesLight = profile == null || profile.DynamicLighting;
                UpdateParticleWeather();
                UpdateParticleBuffs();
                UpdateParticleItems();
                UpdateParticleHeld();
                Walkers.Update(Time.Delta);
                Rustle.Update(Time.Delta, Walkers.Now, profile == null || profile.PlantsRustleOn);
                Plants.TreeSway.Update(Time.Delta, WeatherBlend);
                Chops.Update();
                LeafFall.Update(Time.Delta);
                Blows.Update();
                Blood.Update(Time.Delta);
                Footsteps.Update(Time.Delta, profile == null || profile.FootstepsOn);

                using (PassTimes.Measure(FramePass.Particles))
                {
                    Particles.Update(Time.Delta);
                }

                WorldTextManager.Update();
                WMapManager.RemoveUnupdatedWEntity();
            }
        }

        public bool Contains(uint serial)
        {
            if (SerialHelper.IsItem(serial))
            {
                return Items.Contains(serial);
            }

            return SerialHelper.IsMobile(serial) && Mobiles.Contains(serial);
        }

        public Entity Get(uint serial)
        {
            Entity ent;

            if (SerialHelper.IsMobile(serial))
            {
                ent = Mobiles.Get(serial);

                if (ent == null)
                {
                    ent = Items.Get(serial);
                }
            }
            else
            {
                ent = Items.Get(serial);

                if (ent == null)
                {
                    ent = Mobiles.Get(serial);
                }
            }

            if (ent != null && ent.IsDestroyed)
            {
                ent = null;
            }

            return ent;
        }

        public Item GetOrCreateItem(uint serial)
        {
            Item item = Items.Get(serial);

            if (item != null && item.IsDestroyed)
            {
                Items.Remove(serial);
                item = null;
            }

            if (item == null /*|| item.IsDestroyed*/)
            {
                StaticsCache.Arrived(serial);
                item = Item.Create(this, serial);
                Items.Add(item);
            }

            return item;
        }

        public Mobile GetOrCreateMobile(uint serial)
        {
            Mobile mob = Mobiles.Get(serial);

            if (mob != null && mob.IsDestroyed)
            {
                Mobiles.Remove(serial);
                mob = null;
            }

            if (mob == null /*|| mob.IsDestroyed*/)
            {
                mob = Mobile.Create(this, serial);
                Mobiles.Add(mob);
            }

            return mob;
        }

        public void RemoveItemFromContainer(uint serial)
        {
            Item it = Items.Get(serial);

            if (it != null)
            {
                RemoveItemFromContainer(it);
            }
        }

        public void RemoveItemFromContainer(Item obj)
        {
            uint containerSerial = obj.Container;

            // if entity is running the "dying" animation we have to reset container too.
            // SerialHelper.IsValid(containerSerial) is not ideal in this case
            if (containerSerial != 0xFFFF_FFFF)
            {
                if (SerialHelper.IsMobile(containerSerial))
                {
                    UIManager.GetGump<PaperDollGump>(containerSerial)?.RequestUpdateContents();
                }
                else if (SerialHelper.IsItem(containerSerial))
                {
                    UIManager.GetGump<ContainerGump>(containerSerial)?.RequestUpdateContents();
                }

                Entity container = Get(containerSerial);

                if (container != null)
                {
                    container.Remove(obj);
                }

                obj.Container = 0xFFFF_FFFF;
            }

            obj.Next = null;
            obj.Previous = null;
            obj.RemoveFromTile();
        }

        public bool RemoveItem(uint serial, bool forceRemove = false)
        {
            Item item = Items.Get(serial);

            if (item == null || item.IsDestroyed)
            {
                return false;
            }

            LinkedObject first = item.Items;
            RemoveItemFromContainer(item);

            while (first != null)
            {
                LinkedObject next = first.Next;

                RemoveItem(first as Item, forceRemove);

                first = next;
            }

            OPL.Remove(serial);
            item.Destroy();

            if (forceRemove)
            {
                Items.Remove(serial);
            }

            return true;
        }

        public bool RemoveMobile(uint serial, bool forceRemove = false)
        {
            Mobile mobile = Mobiles.Get(serial);

            if (mobile == null || mobile.IsDestroyed)
            {
                return false;
            }

            LinkedObject first = mobile.Items;

            while (first != null)
            {
                LinkedObject next = first.Next;

                RemoveItem(first as Item, forceRemove);

                first = next;
            }

            OPL.Remove(serial);
            mobile.Destroy();

            if (forceRemove)
            {
                Mobiles.Remove(serial);
            }

            return true;
        }

        public void SpawnEffect
        (
            GraphicEffectType type,
            uint source,
            uint target,
            ushort graphic,
            ushort hue,
            ushort srcX,
            ushort srcY,
            sbyte srcZ,
            ushort targetX,
            ushort targetY,
            sbyte targetZ,
            byte speed,
            int duration,
            bool fixedDir,
            bool doesExplode,
            bool hasparticles,
            GraphicEffectBlendMode blendmode,
            ushort particleEffect = 0,
            ushort explodeParticleEffect = 0
        )
        {
            // A spell effect on the player tells a Bless or Curse being cast from one wearing off.
            if (Player != null && (type == GraphicEffectType.FixedFrom && source == Player.Serial || type == GraphicEffectType.FixedXYZ && srcX == Player.X && srcY == Player.Y))
            {
                ParticleBuffs.Detected.OnEffect(Time.Ticks / 1000.0);
            }

            _effectManager.CreateEffect
            (
                type,
                source,
                target,
                graphic,
                hue,
                srcX,
                srcY,
                srcZ,
                targetX,
                targetY,
                targetZ,
                speed,
                duration,
                fixedDir,
                doesExplode,
                hasparticles,
                blendmode,
                particleEffect,
                explodeParticleEffect
            );
        }

        public uint FindNearest(ScanTypeObject scanType)
        {
            int distance = int.MaxValue;
            uint serial = 0;

            if (scanType == ScanTypeObject.Objects)
            {
                foreach (Item item in Items.Values)
                {
                    if (item.IsMulti || item.IsDestroyed || !item.OnGround)
                    {
                        continue;
                    }

                    if (item.Distance < distance)
                    {
                        distance = item.Distance;
                        serial = item.Serial;
                    }
                }
            }
            else
            {
                foreach (Mobile mobile in Mobiles.Values)
                {
                    if (mobile.IsDestroyed || mobile == Player)
                    {
                        continue;
                    }

                    switch (scanType)
                    {
                        case ScanTypeObject.Party:
                            if (!Party.Contains(mobile))
                            {
                                continue;
                            }
                            break;
                        case ScanTypeObject.Followers:
                            if (!(mobile.IsRenamable && mobile.NotorietyFlag != NotorietyFlag.Invulnerable && mobile.NotorietyFlag != NotorietyFlag.Enemy))
                            {
                                continue;
                            }
                            break;
                        case ScanTypeObject.Hostile:
                            if (mobile.NotorietyFlag == NotorietyFlag.Ally || mobile.NotorietyFlag == NotorietyFlag.Innocent || mobile.NotorietyFlag == NotorietyFlag.Invulnerable)
                            {
                                continue;
                            }
                            break;
                        case ScanTypeObject.Objects:
                            /* This was handled separately above */
                            continue;
                    }

                    if (mobile.Distance < distance)
                    {
                        distance = mobile.Distance;
                        serial = mobile.Serial;
                    }
                }
            }

            return serial;
        }

        public uint FindNext(ScanTypeObject scanType, uint lastSerial, bool reverse)
        {
            bool found = false;

            if (scanType == ScanTypeObject.Objects)
            {
                var items = reverse ? Items.Values.Reverse() : Items.Values;
                foreach (Item item in items)
                {
                    if (item.IsMulti || item.IsDestroyed || !item.OnGround)
                    {
                        continue;
                    }

                    if (lastSerial == 0)
                    {
                        return item.Serial;
                    }
                    else if (item.Serial == lastSerial)
                    {
                        found = true;
                    }
                    else if (found)
                    {
                        return item.Serial;
                    }
                }
            }
            else
            {
                IEnumerable<Mobile> mobiles = reverse ? Mobiles.Values.Reverse() : Mobiles.Values;
                foreach (Mobile mobile in mobiles)
                {
                    if (mobile.IsDestroyed || mobile == Player)
                    {
                        continue;
                    }

                    switch (scanType)
                    {
                        case ScanTypeObject.Party:
                            if (!Party.Contains(mobile))
                            {
                                continue;
                            }
                            break;
                        case ScanTypeObject.Followers:
                            if (!(mobile.IsRenamable && mobile.NotorietyFlag != NotorietyFlag.Invulnerable && mobile.NotorietyFlag != NotorietyFlag.Enemy))
                            {
                                continue;
                            }
                            break;
                        case ScanTypeObject.Hostile:
                            if (mobile.NotorietyFlag == NotorietyFlag.Ally || mobile.NotorietyFlag == NotorietyFlag.Innocent || mobile.NotorietyFlag == NotorietyFlag.Invulnerable)
                            {
                                continue;
                            }
                            break;
                        case ScanTypeObject.Objects:
                            /* This was handled separately above */
                            continue;
                    }

                    if (lastSerial == 0)
                    {
                        return mobile.Serial;
                    }
                    else if (mobile.Serial == lastSerial)
                    {
                        found = true;
                    }
                    else if (found)
                    {
                        return mobile.Serial;
                    }
                }
            }

            if (lastSerial != 0)
            {
                /* If we get here, it means we didn't find anything but we started with a serial number. That means
                 * if we restart the search from the beginning it may find something again. */
                return FindNext(scanType, 0, reverse);
            }

            return 0;
        }


        public void Clear()
        {
            StaticsCache.Leave();

            foreach (Mobile mobile in Mobiles.Values)
            {
                RemoveMobile(mobile);
            }

            foreach (Item item in Items.Values)
            {
                RemoveItem(item);
            }

            UIManager.GetGump<BaseHealthBarGump>(Player?.Serial)?.Dispose();

            ObjectToRemove = 0;
            LastObject = 0;
            Items.Clear();
            Mobiles.Clear();
            Player?.Destroy();
            Player = null;
            Map?.Destroy();
            Map = null;
            Light.Overall = Light.RealOverall = 0;
            Light.Personal = Light.RealPersonal = 0;
            ClientLockedFeatures.SetFlags(0);
            Party?.Clear();
            TargetManager.LastAttack = 0;
            MessageManager.PromptData = default;
            _effectManager.Clear();
            ParticleBuffs.Stop();
            ParticleItems.Stop();
            ParticleSounds.Clear();
            ParticleBuffs.ClearPreviews();
            ParticleBuffs.ResetDetection();
            Particles.Clear();
            Blows.Clear();
            Blood.Clear();
            Chops.Clear();
            Footsteps.Prints.Clear();
            _toRemove.Clear();
            CorpseManager.Clear();
            OPL.Clear();
            WMapManager.Clear();
            HouseManager?.Clear();

            Season = Season.Summer;
            OldSeason = Season.Summer;

            Journal.Clear();
            WorldTextManager.Clear();
            ActiveSpellIcons.Clear();

            SkillsRequested = false;
        }

        private void InternalMapChangeClear(bool noplayer)
        {
            if (!noplayer)
            {
                Map.Destroy();
                Map = null;
                Player.Destroy();
                Player = null;
            }

            foreach (Item item in Items.Values)
            {
                if (noplayer && Player != null && !Player.IsDestroyed)
                {
                    if (item.RootContainer == Player)
                    {
                        continue;
                    }
                }

                if (item.OnGround && item.IsMulti)
                {
                    HouseManager.Remove(item.Serial);
                }

                _toRemove.Add(item);
            }

            foreach (uint serial in _toRemove)
            {
                RemoveItem(serial, true);
            }

            _toRemove.Clear();

            foreach (Mobile mob in Mobiles.Values)
            {
                if (noplayer && Player != null && !Player.IsDestroyed)
                {
                    if (mob == Player)
                    {
                        continue;
                    }
                }

                _toRemove.Add(mob);
            }

            foreach (uint serial in _toRemove)
            {
                RemoveMobile(serial, true);
            }

            _toRemove.Clear();
        }
    }
}