// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Materials;
using ClassicUO.Game.Scenes;
using ClassicUO.Game.UI.Gumps;
using ClassicUO.Input;
using ClassicUO.Resources;
using ClassicUO.Utility.Logging;

namespace ClassicUO.Game.Managers
{
    internal sealed class CommandManager
    {
        private readonly Dictionary<string, Action<string[]>> _commands = new Dictionary<string, Action<string[]>>();
        private readonly World _world;

        public CommandManager(World world)
        {
            _world = world;
        }

        public void Initialize()
        {
            Register
            (
                "info",
                s =>
                {
                    if (_world.TargetManager.IsTargeting)
                    {
                        _world.TargetManager.CancelTarget();
                    }

                    _world.TargetManager.SetTargeting(CursorTarget.SetTargetClientSide, CursorType.Target, TargetType.Neutral);
                }
            );

            Register
            (
                "datetime",
                s =>
                {
                    if (_world.Player != null)
                    {
                        GameActions.Print(_world, string.Format(ResGeneral.CurrentDateTimeNowIs0, DateTime.Now));
                    }
                }
            );

            Register
            (
                "hue",
                s =>
                {
                    if (_world.TargetManager.IsTargeting)
                    {
                        _world.TargetManager.CancelTarget();
                    }

                    _world.TargetManager.SetTargeting(CursorTarget.HueCommandTarget, CursorType.Target, TargetType.Neutral);
                }
            );


            Register
            (
                "debug",
                s =>
                {
                    CUOEnviroment.Debug = !CUOEnviroment.Debug;

                }
            );

            // -fps: a window with how long frames take, and each pass and shader in them.
            Register
            (
                "fps",
                s =>
                {
                    if (UIManager.GetGump<FrameTimesGump>() is { } open)
                    {
                        open.Dispose();
                    }
                    else
                    {
                        UIManager.Add(new FrameTimesGump(_world));
                    }
                }
            );

            RegisterParticleCommands();

            // -layers: target someone and print their equipment in the order it is drawn
            // (first = furthest back), to look into clothing drawn over other clothing.
            Register
            (
                "layers",
                s =>
                {
                    if (_world.TargetManager.IsTargeting)
                    {
                        _world.TargetManager.CancelTarget();
                    }

                    _world.TargetManager.SetTargeting(PrintLayers, CursorType.Target, TargetType.Neutral);
                }
            );

            // -pixel: click a spot and print every world object whose art covers that pixel, in
            // the order they are drawn (first = furthest back), to look into sorting mistakes; then
            // where the frontmost puts that pixel in the world and what each light meets on the way.
            Register
            (
                "pixel",
                s =>
                {
                    if (_world.TargetManager.IsTargeting)
                    {
                        _world.TargetManager.CancelTarget();
                    }

                    _world.TargetManager.SetTargeting(PrintPixel, CursorType.Target, TargetType.Neutral);
                }
            );

            // -tile: click a tile and print what its pieces are made of, how they stop light, and
            // what the light grid makes of it (Data/Materials/materials.json).
            Register
            (
                "tile",
                s =>
                {
                    if (_world.TargetManager.IsTargeting)
                    {
                        _world.TargetManager.CancelTarget();
                    }

                    _world.TargetManager.SetTargeting(PrintTile, CursorType.Target, TargetType.Neutral);
                }
            );
        }

        private void PrintTile(GameObject target)
        {
            if (target == null || _world.Map == null)
            {
                return;
            }

            int x = target.X, y = target.Y, z = target.Z;
            MaterialLibrary library = MaterialLibrary.Instance;
            TileGrid grid = _world.Tiles;

            grid.Invalidate();
            TileMaterial underfoot = grid.SurfaceMaterial(x, y, z);
            GameActions.Print(_world, $"-tile {x},{y},{z}: underfoot {MaterialNames.Name(underfoot)} ({(library.Rules.IsSoft(underfoot) ? "soft" : "hard")}){(grid.HasCover(x, y, z) ? ", under cover" : "")}");

            for (GameObject o = _world.Map.GetTile(x, y, false); o != null; o = o.TNext)
            {
                if (o.IsDestroyed)
                {
                    continue;
                }

                if (o is Land land)
                {
                    TileMaterial m = library.Land(land.Graphic, out MaterialSource source);
                    string name = Client.Game.UO.FileManager.TileData.LandData[land.Graphic].Name;
                    GameActions.Print(_world, $"  land 0x{land.Graphic:X4} {name} z {land.Z}: {MaterialNames.Name(m)} ({source})");

                    continue;
                }

                if (o is Mobile || o is Item item && (!item.OnGround || item.IsMulti) || o is Multi multi && !multi.IsPlaced || o is not (Static or Multi or Item))
                {
                    continue;
                }

                ref ClassicUO.Assets.StaticTiles data = ref Client.Game.UO.FileManager.TileData.StaticData[o.Graphic];
                ref readonly StaticMaterial sm = ref library.Static(o.Graphic);
                LightBlock shown = o is Item ? WorldTilePieces.ItemBlock(sm.Block) : sm.Block;
                string block = shown switch
                {
                    LightBlock.Edge => $", {sm.Edge} edge passing {sm.Light:0.##} of light",
                    LightBlock.Centre => $", blocks its tile passing {sm.Light:0.##} of light",
                    _ => ""
                };
                string wallLight = data.IsLight && (data.IsTransparent || data.IsWall) ? ", wall light" : "";

                string buried = o is Static st && WorldTilePieces.IsBuried(st) ? " (under the house: hidden, stops no light)" : "";
                GameActions.Print(_world, $"  {o.GetType().Name.ToLowerInvariant()} 0x{o.Graphic:X4} {data.Name} z {o.Z} h {data.Height}: {MaterialNames.Name(sm.Material)} ({sm.Source}){block}{wallLight}{buried}");
            }

            grid.EastEdge(x, y, out byte east, out int eastMin, out int eastMax);
            grid.SouthEdge(x, y, out byte south, out int southMin, out int southMax);
            grid.Centre(x, y, out byte centre, out int centreMin, out int centreMax);

            string Share(byte b) => b == TileGrid.OPEN ? "open" : (b / 255f).ToString("0.##");

            string Window(bool onEast) => grid.Window(x, y, onEast, out int sill, out int head, out byte glass) ? $"; window z {sill}..{head} passing {Share(glass)}, wall round it" : "";

            GameActions.Print
            (
                _world,
                $"  grid: east {Share(east)}" + (eastMin <= eastMax ? $" (z {eastMin}..{eastMax}{Window(true)})" : "")
                + $", south {Share(south)}" + (southMin <= southMax ? $" (z {southMin}..{southMax}{Window(false)})" : "")
                + $", tile {Share(centre)}" + (centreMin <= centreMax ? $" (z {centreMin}..{centreMax})" : "")
            );

            if (!library.Settings.WallsStopLight)
            {
                GameActions.Print(_world, "  wallsStopLight is off: nothing stops light");
            }

            // Every light reaching here last frame, where it shines from, and what stops it at
            // the ground and 12 z up (the middle of a person or a barrel).
            var crossings = new List<TileGrid.Crossing>();

            void Explain(string what, float ox, float oy, float oz, float radiusPixels, float ceiling)
            {
                float reach = radiusPixels / 22f + 1f;

                if (MathF.Abs(ox - x) > reach || MathF.Abs(oy - y) > reach)
                {
                    return;
                }

                string under = ceiling == ClassicUO.Renderer.WorldAnchor.NO_CEILING ? "" : z > ceiling - TileGrid.TOP_TOLERANCE ? $", under a floor at z {ceiling:0}: none reaches here" : $", under a floor at z {ceiling:0}";
                GameActions.Print(_world, $"  {what}, shining from {ox:0.##},{oy:0.##} z {oz:0.#}{under}:");

                foreach (int up in stackalloc int[] { 0, 12 })
                {
                    crossings.Clear();
                    float through = grid.Transmission(ox, oy, oz, x, y, z + up, crossings);
                    GameActions.Print(_world, $"    at z+{up}: {through:0.##}{By(crossings)}");
                }
            }

            if (Client.Game.GetScene<GameScene>() is GameScene scene)
            {
                foreach (GameScene.DrawnLight l in scene.DrawnLights)
                {
                    Explain($"light on {l.TileX},{l.TileY},{l.TileZ}{(l.OnWall ? " (on a wall)" : "")}{(l.IsWindow ? $" (window, {l.Strength:0.##})" : "")}", l.OriginX, l.OriginY, l.Z, l.RadiusPixels, l.Ceiling);
                }
            }

            foreach (Particles.LightPoint p in _world.Particles.LightPoints)
            {
                float ox = p.X, oy = p.Y;
                grid.LightOrigin(Particles.ParticleSystem.Tile(p.X), Particles.ParticleSystem.Tile(p.Y), p.Z, ref ox, ref oy);
                Explain($"effect light at {p.X:0.##},{p.Y:0.##},{p.Z:0.#}{(p.IsInterior ? $" (interior illumination, {p.RadiusPixels / 31.1f:0.#} tiles, {p.Intensity:0.##})" : "")}", ox, oy, p.Z, p.RadiusPixels, p.Ceiling);
            }
        }

        /// <summary>What dimmed a light on its way, for -tile and -pixel.</summary>
        private static string By(List<TileGrid.Crossing> crossings) =>
            crossings.Count == 0 ? "" : " by " + string.Join(", ", crossings.ConvertAll(c => $"{c.Part} of {c.X},{c.Y} (z {c.ZMin}..{c.ZMax}, lets {c.Light / 255f:0.##}) at z {c.Height:0.#}"));

        private void PrintPixel(GameObject target)
        {
            if (target == null || _world.Map == null)
            {
                return;
            }

            Microsoft.Xna.Framework.Point mouse = SelectedObject.TranslatedMousePositionByViewport;
            var hits = new List<(float Depth, string Text)>();
            GameObject front = null;
            float frontDepth = float.MinValue;
            Microsoft.Xna.Framework.Vector2 frontCentre = default;

            for (int dx = -6; dx <= 6; dx++)
            {
                for (int dy = -6; dy <= 6; dy++)
                {
                    for (GameObject o = _world.Map.GetTile(target.X + dx, target.Y + dy); o != null; o = o.TNext)
                    {
                        if (o is Land || o is Mobile || o.IsDestroyed)
                        {
                            continue;
                        }

                        ushort graphic = o is Item it ? it.DisplayedGraphic : o.Graphic;
                        ref var index = ref Client.Game.UO.FileManager.Arts.File.GetValidRefEntry(graphic + 0x4000);
                        Microsoft.Xna.Framework.Point pos = o.RealScreenPosition;

                        if (o is Item)
                        {
                            pos.X += (int)o.Offset.X;
                            pos.Y += (int)(o.Offset.Y + o.Offset.Z);
                        }

                        pos.X -= index.Width;
                        pos.Y -= index.Height;

                        if (!Client.Game.UO.Arts.PixelCheck(graphic, mouse.X - pos.X, mouse.Y - pos.Y))
                        {
                            continue;
                        }

                        ref ClassicUO.Assets.StaticTiles data = ref Client.Game.UO.FileManager.TileData.StaticData[graphic];
                        float depth = o.CalculateDepthZ() + 0.5f + DoorDepth.Bias(graphic, Client.Game.UO.Arts.GetArt(graphic).UV.Height);
                        bool mesh = (o is Static || o is Multi m && m.State == 0) && !Map.ChunkMesh.IsStaticExcludedFromMesh(graphic, ref data);

                        string flags = (data.IsWall ? " wall" : "") + (data.IsWindow ? " window" : "") + (data.IsDoor ? " door" : "")
                            + (data.IsBackground ? " background" : "") + (data.IsSurface ? " surface" : "") + (data.IsRoof ? " roof" : "")
                            + (data.IsLight ? " light" : "") + (data.Height != 0 ? $" h{data.Height}" : "");

                        ref readonly StaticMaterial sm = ref MaterialLibrary.Instance.Static(graphic);
                        // Above the cut (a roof or storey over you while inside): not drawn.
                        bool cut = o.Z >= GameObject.DrawnBelowZ;
                        string shape = ClassicUO.Game.Lighting.ShapeLighting.Instance.IsBox(graphic) ? " shape box" : "";
                        string block = sm.Block switch
                        {
                            LightBlock.Edge => $" blocks {sm.Edge} edge",
                            LightBlock.Centre => " blocks tile",
                            _ => sm.Edge != WallEdge.None ? $" on {sm.Edge} edge" : ""
                        };

                        hits.Add((depth, $"  {o.GetType().Name} 0x{graphic:X4} {data.Name} at {o.X},{o.Y},{o.Z} prio {o.PriorityZ} depth {depth:F2}{(mesh ? " mesh" : "")}{(o.AllowedToDraw ? "" : " hidden")}{(cut ? " cut away" : "")}{flags}{block}{shape}"));

                        if (o.AllowedToDraw && !cut && depth > frontDepth)
                        {
                            frontDepth = depth;
                            front = o;
                            // The tile's centre at the object's z, where View draws from (RealScreenPosition + 22).
                            frontCentre = new Microsoft.Xna.Framework.Vector2(pos.X + index.Width + 22, pos.Y + index.Height + 22);
                        }
                    }
                }
            }

            hits.Sort((a, b) => a.Depth.CompareTo(b.Depth));
            GameActions.Print(_world, $"-pixel: {hits.Count} objects under the pointer, back to front:");

            foreach ((float _, string text) in hits)
            {
                GameActions.Print(_world, text);
            }

            // Nothing standing there: the ground itself (land is targeted when no object is).
            if (front == null && target is Land land)
            {
                front = land;
                frontCentre = new Microsoft.Xna.Framework.Vector2(land.RealScreenPosition.X + 22, land.RealScreenPosition.Y + 22);
                GameActions.Print(_world, $"  Land 0x{land.Graphic:X4} at {land.X},{land.Y},{land.Z}{(land.IsStretched ? $" stretched (average z {land.AverageZ})" : "")}");
            }

            if (front == null)
            {
                return;
            }

            // What the lights see of this pixel: where in the world the frontmost object puts it
            // (its anchor, as the world pass writes it) and what lies between each light and there.
            ClassicUO.Renderer.WorldAnchor anchor = WorldAnchors.For(front, frontCentre.X, frontCentre.Y);
            Microsoft.Xna.Framework.Vector4 at = ClassicUO.Renderer.WorldAnchor.Surface(anchor.At(mouse.X, mouse.Y), out bool covered, GameObject.DrawnBelowZ);
            string top = anchor.Height > 0f && (int)at.W == (int)ClassicUO.Renderer.WorldAnchorMode.Ground ? covered ? " (its top, under a roof or floor)" : " (its top)" : "";
            GameActions.Print(_world, $"  front 0x{front.Graphic:X4}: anchor {anchor.Mode}, pixel at {at.X:0.##},{at.Y:0.##} z {at.Z:0.#}{top}");

            if (anchor.Mode == ClassicUO.Renderer.WorldAnchorMode.Unoccluded || anchor.Mode == ClassicUO.Renderer.WorldAnchorMode.None)
            {
                return;
            }

            ExplainLights(at.X, at.Y, at.Z);
        }

        /// <summary>Each light drawn last frame within reach of world (x, y, z), and what it meets on the way there.</summary>
        private void ExplainLights(float x, float y, float z)
        {
            TileGrid grid = _world.Tiles;
            grid.Invalidate();
            var crossings = new List<TileGrid.Crossing>();

            void Explain(string what, float ox, float oy, float oz, float radiusPixels, float ceiling)
            {
                float reach = radiusPixels / 22f + 1f;

                if (MathF.Abs(ox - x) > reach || MathF.Abs(oy - y) > reach)
                {
                    return;
                }

                if (ceiling != ClassicUO.Renderer.WorldAnchor.NO_CEILING && z > ceiling - TileGrid.TOP_TOLERANCE)
                {
                    GameActions.Print(_world, $"    {what}: none, above the floor over it at z {ceiling:0}");

                    return;
                }

                crossings.Clear();
                float through = grid.Transmission(ox, oy, oz, x, y, z, crossings);
                GameActions.Print(_world, $"    {what} from {ox:0.##},{oy:0.##} z {oz:0.#}: {through:0.##}{By(crossings)}");
            }

            if (Client.Game.GetScene<GameScene>() is GameScene scene)
            {
                foreach (GameScene.DrawnLight l in scene.DrawnLights)
                {
                    Explain($"light on {l.TileX},{l.TileY},{l.TileZ}", l.OriginX, l.OriginY, l.Z, l.RadiusPixels, l.Ceiling);
                }
            }

            foreach (Particles.LightPoint p in _world.Particles.LightPoints)
            {
                if (p.IsInterior)
                {
                    continue;
                }

                float ox = p.X, oy = p.Y;
                grid.LightOrigin(Particles.ParticleSystem.Tile(p.X), Particles.ParticleSystem.Tile(p.Y), p.Z, ref ox, ref oy);
                Explain($"effect light at {p.X:0.##},{p.Y:0.##},{p.Z:0.#}", ox, oy, p.Z, p.RadiusPixels, p.Ceiling);
            }
        }

        private void PrintLayers(GameObject obj)
        {
            if (obj is not Mobile mobile)
            {
                GameActions.Print(_world, "-layers: target a person");

                return;
            }

            byte dir = (byte)((byte)mobile.Direction & 7);
            Span<Layer> layers = stackalloc Layer[PaperdollOrder.N];
            int count = PaperdollOrder.BuildInWorld(mobile, mobile.IsFemale, dir, layers);

            GameActions.Print(_world, $"-layers: body 0x{mobile.Graphic:X4} facing {dir}{(mobile.IsFemale ? " female" : "")}, back to front:");

            for (int i = 0; i < count; i++)
            {
                Item item = mobile.FindItemByLayer(layers[i]);

                if (item == null)
                {
                    continue;
                }

                string hidden = mobile.IsHuman && Mobile.IsCovered(mobile, layers[i]) ? " (hidden)" : "";

                GameActions.Print(
                    _world,
                    $"  {layers[i]}: 0x{item.Graphic:X4} anim 0x{item.ItemData.AnimID:X3} {item.ItemData.Name}{hidden}"
                );
            }
        }

        /// <summary>
        /// Client-only commands for authoring particle effects without a server spell:
        ///   -particle &lt;effect&gt; [height]   play an effect on your character
        ///   -fireball [tiles]               fire a local fireball where you are facing
        ///   -particlereload                 reload Data/Particles now
        ///   -particlestats                  print counts and the data folder
        /// </summary>
        private void RegisterParticleCommands()
        {
            Register
            (
                "particle",
                s =>
                {
                    if (_world.Player == null || s.Length < 2)
                    {
                        GameActions.Print(_world, "usage: -particle <effect> [height]");

                        return;
                    }

                    float height = s.Length > 2 && float.TryParse(s[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float h) ? h : 6f;

                    Particles.EffectDefinition effect = Particles.ParticleLibrary.Instance.GetEffect(s[1]);

                    if (effect == null)
                    {
                        GameActions.Print(_world, $"no particle effect named '{s[1]}'");

                        return;
                    }

                    if (effect.IsWeather)
                    {
                        // Weather runs until stopped: the same command again turns it off.
                        bool off = string.Equals(_world.ParticleWeather.EditorEffect, s[1], StringComparison.OrdinalIgnoreCase);
                        _world.ParticleWeather.EditorEffect = off ? null : s[1];
                        GameActions.Print(_world, off ? "weather preview off" : $"weather is now {s[1]} (repeat the command to turn it off)");

                        return;
                    }

                    Particles.ParticleEditorLink.PlayAtPlayer(_world, s[1], height);
                }
            );

            Register
            (
                "fireball",
                s =>
                {
                    if (_world.Player == null)
                    {
                        return;
                    }

                    int tiles = s.Length > 1 && int.TryParse(s[1], out int t) ? t : 6;
                    Particles.ParticleEditorLink.Fire(_world, Data.GraphicEffectType.Moving, 0x36D4, 0, tiles);
                }
            );

            // -lighting: what of the world lighting is on; -lighting NAME turns one on or off, to
            // compare, until shape-lighting.json is saved again.
            Register("lighting", s => GameActions.Print(_world, Lighting.WorldLightSettings.Command(Lighting.ShapeLighting.Instance.Settings.World, s.Length > 1 ? s[1] : null)));

            Register("particlereload", s => Particles.ParticleLibrary.Instance.RequestReload());

            Register
            (
                "particlestats",
                s =>
                {
                    var lib = Particles.ParticleLibrary.Instance;
                    GameActions.Print(_world, $"particles: {_world.Particles.ParticleCount} alive, {_world.Particles.EffectCount} effects, {_world.Particles.Dropped} dropped");
                    GameActions.Print(_world, $"library v{lib.Version}: {lib.EffectCount} effects, {lib.LastErrors.Count} warnings, folder {lib.DirectoryPath}");

                    GameActions.Print(_world, $"blows: {_world.Blows.Swings} seen, {_world.Blows.Hits} hit, {_world.Blows.Shown} shown; leaves: {_world.LeafFall}; plants moving: {_world.Rustle.Count}");

                    foreach (string e in lib.LastErrors)
                    {
                        GameActions.Print(_world, e);
                    }
                }
            );
        }


        public void Register(string name, Action<string[]> callback)
        {
            name = name.ToLower();

            if (!_commands.ContainsKey(name))
            {
                _commands.Add(name, callback);
            }
            else
            {
                Log.Error($"Attempted to register command: '{name}' twice.");
            }
        }

        public void UnRegister(string name)
        {
            name = name.ToLower();

            if (_commands.ContainsKey(name))
            {
                _commands.Remove(name);
            }
        }

        public void UnRegisterAll()
        {
            _commands.Clear();
        }

        public void Execute(string name, params string[] args)
        {
            name = name.ToLower();

            if (_commands.TryGetValue(name, out Action<string[]> action))
            {
                action.Invoke(args);
            }
            else
            {
                Log.Warn($"Command: '{name}' not exists");
            }
        }

        public void OnHueTarget(Entity entity)
        {
            if (entity != null)
            {
                _world.TargetManager.Target(entity);
                Mouse.LastLeftButtonClickTime = 0;
                GameActions.Print(_world, string.Format(ResGeneral.ItemID0Hue1, entity.Graphic, entity.Hue));
            }
            else
            {
                Mouse.LastLeftButtonClickTime = 0;
            }
        }
    }
}