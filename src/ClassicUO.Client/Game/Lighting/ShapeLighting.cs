// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using ClassicUO.Assets;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Materials;
using ClassicUO.Game.Particles;
using ClassicUO.Renderer.Lighting;
using ClassicUO.Utility.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Game.Lighting
{
    /// <summary>
    /// Shades round things (kegs, barrels) by the lights around them at night, so they look round
    /// rather than flat. Graphics listed in Data/Lighting/shape-lighting.json get a normal map
    /// built from their outline (see <see cref="ShapeNormals"/>). Each frame the scene hands over
    /// its lights before the world is drawn and every listed sprite as it is drawn; after the
    /// world, each sprite is shaded where it is visible (see <see cref="ShapeLightRenderer"/>).
    /// </summary>
    internal sealed class ShapeLighting
    {
        public const string DIRECTORY_ENV = "RIXUO_LIGHTING_DIR";
        public const string FILE_NAME = "shape-lighting.json";

        /// <summary>Screen pixels per tile along x and along the ground towards the viewer.</summary>
        private const float TILE_HALF = 22f;

        /// <summary>Screen pixels per z.</summary>
        private const float Z_PIXELS = 4f;

        private const float SETTINGS_CHECK_SECONDS = 1f;

        public static ShapeLighting Instance { get; } = new ShapeLighting();

        private readonly string _directory;
        private ShapeLightingSettings _settings = new ShapeLightingSettings { Enabled = false };
        private readonly Dictionary<ushort, ShapeEntry> _shapes = new Dictionary<ushort, ShapeEntry>();
        private readonly bool[] _isShaped = new bool[0x10000];
        private readonly bool[] _isBox = new bool[0x10000];
        private readonly ITileArtData _data;
        private readonly Dictionary<ushort, Normals> _normals = new Dictionary<ushort, Normals>();
        private readonly List<SpriteDraw> _draws = new List<SpriteDraw>();
        private readonly List<SceneLight> _lights = new List<SceneLight>();
        private readonly Vector4[] _picked = new Vector4[ShapeLightRenderer.MAX_LIGHTS];
        private readonly float[] _pickedPower = new float[ShapeLightRenderer.MAX_LIGHTS];
        private DateTime _settingsTime;
        private float _sinceCheck = SETTINGS_CHECK_SECONDS;
        private float _ambient;
        private bool _active;

        public ShapeLighting(string directory = null, ITileArtData data = null)
        {
            _directory = directory ?? ResolveDirectory();
            _data = data ?? new MaterialLibrary.ClientTileArtData();
        }

        public ShapeLightingSettings Settings => _settings;

        /// <summary>Sprites shaded last frame, for diagnostics.</summary>
        public int LastShaded { get; private set; }

        public static string ResolveDirectory()
        {
            string fromEnv = Environment.GetEnvironmentVariable(DIRECTORY_ENV);

            if (!string.IsNullOrWhiteSpace(fromEnv))
            {
                return Path.GetFullPath(fromEnv);
            }

            // In development the particles' folder points into the repo; its sibling holds lighting.
            string particles = Environment.GetEnvironmentVariable(ParticleLibrary.DIRECTORY_ENV);

            if (!string.IsNullOrWhiteSpace(particles))
            {
                string sibling = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(particles).TrimEnd('\\', '/')) ?? "", "Lighting");

                if (Directory.Exists(sibling))
                {
                    return sibling;
                }
            }

            return Path.Combine(AppContext.BaseDirectory, "Data", "Lighting");
        }

        /// <summary>True if <paramref name="graphic"/> is shaded, so it is kept out of the static mesh and drawn on its own.</summary>
        public bool IsShaped(ushort graphic)
        {
            return _settings.Enabled && _isShaped[graphic];
        }

        /// <summary>
        /// True if <paramref name="graphic"/> is a box (a chest) or a flat top (a counter, a table; see
        /// <see cref="IsTop"/>), whether or not shapes are shaded.
        /// </summary>
        public bool IsBox(ushort graphic) => _isBox[graphic];

        /// <summary>
        /// True if <paramref name="graphic"/> is a flat top (a counter, a table) with no faces of its own
        /// shaded: a piece of something longer. A box (a chest, drawers) stands alone and has faces.
        /// </summary>
        public bool IsTop(ushort graphic) => _isBox[graphic] && !_isShaped[graphic];

        /// <summary>Loads the settings the first time and reloads them when the file changes.</summary>
        public void Update(float dt)
        {
            _sinceCheck += dt;

            if (_sinceCheck < SETTINGS_CHECK_SECONDS)
            {
                return;
            }

            _sinceCheck = 0f;
            string path = Path.Combine(_directory, FILE_NAME);
            DateTime time = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default;

            if (time == _settingsTime)
            {
                return;
            }

            _settingsTime = time;

            if (time == default)
            {
                Apply(new ShapeLightingSettings { Enabled = false });

                return;
            }

            try
            {
                ShapeLightingSettings settings = JsonSerializer.Deserialize(File.ReadAllText(path), LightingJsonContext.Default.ShapeLightingSettings);

                if (settings != null)
                {
                    Apply(settings);
                }
            }
            catch (Exception ex) when (ex is IOException || ex is JsonException || ex is UnauthorizedAccessException)
            {
                Log.Warn($"shape lighting: could not read {path}: {ex.Message}");
            }
        }

        /// <summary>Uses <paramref name="settings"/> from now on; normal maps are rebuilt as needed.</summary>
        public void Apply(ShapeLightingSettings settings)
        {
            _settings = settings ?? new ShapeLightingSettings { Enabled = false };
            Array.Clear(_isShaped);
            Array.Clear(_isBox);
            _shapes.Clear();

            foreach (Normals n in _normals.Values)
            {
                n.Texture?.Dispose();
            }

            _normals.Clear();

            foreach (ShapeEntry entry in _settings.Shapes ?? new List<ShapeEntry>())
            {
                bool box = string.Equals(entry?.Shape, "box", StringComparison.OrdinalIgnoreCase);

                // A piece of longer furniture (a counter, a table): lit as the plane of its top like a
                // box, but its faces are not shaded. A segment has no one front corner to shade from.
                bool top = string.Equals(entry?.Shape, "top", StringComparison.OrdinalIgnoreCase);

                if (top)
                {
                    foreach (ushort g in entry.EnumerateGraphics())
                    {
                        _isBox[g] = true;
                    }

                    if (entry.Words != null && entry.Words.Count != 0)
                    {
                        AddByName(entry, true, shaded: false);
                    }

                    continue;
                }

                if (!box && !string.Equals(entry?.Shape, "cylinder", StringComparison.OrdinalIgnoreCase))
                {
                    if (entry != null)
                    {
                        Log.Warn($"shape lighting: unknown shape '{entry.Shape}' for {entry.Name}");
                    }

                    continue;
                }

                foreach (ushort g in entry.EnumerateGraphics())
                {
                    _shapes[g] = entry;
                    _isShaped[g] = true;
                    _isBox[g] = box;
                }

                if (entry.Words != null && entry.Words.Count != 0)
                {
                    AddByName(entry, box);
                }
            }
        }

        private const TileFlag NOT_A_SHAPE = TileFlag.Wall | TileFlag.Door | TileFlag.Window | TileFlag.Roof | TileFlag.Foliage | TileFlag.LightSource | TileFlag.Wet;

        /// <summary>Adds every solid static of <paramref name="entry"/>'s heights whose name has one of its words; listed graphics win.</summary>
        private void AddByName(ShapeEntry entry, bool box, bool shaded = true)
        {
            var exact = new HashSet<string>(StringComparer.Ordinal);
            var prefixes = new List<string>();

            foreach (string w in entry.Words)
            {
                string word = w?.Trim().ToLowerInvariant();

                if (string.IsNullOrEmpty(word))
                {
                    continue;
                }

                if (word.EndsWith('*'))
                {
                    prefixes.Add(word.TrimEnd('*'));
                }
                else
                {
                    exact.Add(word);
                }
            }

            for (int g = 0; g < 0x10000; g++)
            {
                if (_isShaped[g] || _isBox[g] || !_data.TryGetStatic((ushort)g, out string name, out TileFlag flags, out byte height))
                {
                    continue;
                }

                if ((flags & (TileFlag.Impassable | TileFlag.Surface)) == 0 || (flags & NOT_A_SHAPE) != 0
                    || height < entry.MinHeight || height > entry.MaxHeight || !NameHas(name, exact, prefixes))
                {
                    continue;
                }

                _isBox[g] = box;

                if (shaded)
                {
                    _shapes[(ushort)g] = entry;
                    _isShaped[g] = true;
                }
            }
        }

        private static bool NameHas(string name, HashSet<string> exact, List<string> prefixes)
        {
            foreach (string word in MaterialRules.Words(name))
            {
                if (exact.Contains(word))
                {
                    return true;
                }

                foreach (string p in prefixes)
                {
                    if (word.StartsWith(p, StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// Starts a frame: <paramref name="dark"/> is whether lights are drawn at all (night,
        /// caves); <paramref name="ambient"/> the light level where no light falls.
        /// </summary>
        public void BeginFrame(bool dark, float ambient)
        {
            _draws.Clear();
            _lights.Clear();
            _active = dark && _settings.Enabled;
            _ambient = Math.Clamp(ambient, 0f, 1f);
        }

        public bool Active => _active;

        /// <summary>
        /// Share of light getting from a light (first) to a sprite's tile (second), 0..1, both in
        /// world tiles and z; walls between them stop it. Null lets every light through.
        /// </summary>
        public Func<Vector3, Vector3, float> Transmission { get; set; }

        /// <summary>A light this frame at world tile (x, y) and height z, reaching <paramref name="radiusPixels"/>.</summary>
        public void AddLight(float x, float y, float z, float radiusPixels, float intensity, float ceiling = float.MaxValue)
        {
            if (_active && intensity > 0f && radiusPixels > 0f)
            {
                _lights.Add(new SceneLight(new Vector3(x, y, z), radiusPixels, intensity, ceiling));
            }
        }

        /// <summary>
        /// A listed sprite drawn this frame: <paramref name="obj"/> stands at its tile,
        /// <paramref name="artTopLeft"/> is where its art went, <paramref name="tileCenter"/> where
        /// the centre of its tile is drawn, <paramref name="depth"/> the depth it was drawn at.
        /// </summary>
        public void AddSprite(ushort graphic, GameObject obj, Vector2 artTopLeft, Vector2 tileCenter, float depth)
        {
            if (_active && _lights.Count != 0 && _isShaped[graphic])
            {
                _draws.Add(new SpriteDraw(graphic, new Vector3(obj.X, obj.Y, obj.Z), artTopLeft, tileCenter, depth));
            }
        }

        /// <summary>Shades this frame's sprites into the bound world target. Call between batches, after the world.</summary>
        public void Draw(ShapeLightRenderer renderer, Matrix camera)
        {
            LastShaded = 0;

            if (!_active || _draws.Count == 0 || _lights.Count == 0 || renderer == null || !renderer.IsAvailable)
            {
                return;
            }

            ShapeLightingSettings s = _settings;
            renderer.Begin(renderer.BuildTransform(camera), new Vector4(_ambient, s.Shadow, s.Highlight, Math.Max(0, s.Bands)));

            foreach (SpriteDraw draw in _draws)
            {
                Normals normals = GetNormals(draw.Graphic);

                if (normals.Texture == null)
                {
                    continue;
                }

                // The base, relative to the tile's centre on the ground (x right, y towards the viewer).
                float baseX = draw.ArtTopLeft.X + normals.BaseX + 0.5f - draw.TileCenter.X;
                float baseY = draw.ArtTopLeft.Y + normals.BaseY + 0.5f - draw.TileCenter.Y;

                int count = PickLights(draw.World, baseX, baseY, _lights, _picked, _pickedPower, Transmission);

                if (count == 0)
                {
                    continue;
                }

                renderer.Draw(
                    normals.Texture,
                    draw.ArtTopLeft,
                    draw.Depth,
                    normals.BaseX + 0.5f,
                    _picked.AsSpan(0, count),
                    _pickedPower.AsSpan(0, count)
                );

                LastShaded++;
            }
        }

        /// <summary>
        /// The lights reaching a sprite standing at <paramref name="world"/> whose base is
        /// (<paramref name="baseX"/>, <paramref name="baseY"/>) pixels from its tile's centre, the
        /// strongest first: position relative to the base in pixels (x right, y towards the viewer,
        /// z up) and radius in w, intensity in <paramref name="powers"/>. Returns how many.
        /// </summary>
        internal static int PickLights(
            Vector3 world,
            float baseX,
            float baseY,
            IReadOnlyList<SceneLight> lights,
            Span<Vector4> picked,
            Span<float> powers,
            Func<Vector3, Vector3, float> transmission = null
        )
        {
            Span<float> strength = stackalloc float[picked.Length];
            int count = 0;

            for (int i = 0; i < lights.Count; i++)
            {
                SceneLight light = lights[i];

                if (light.Above(world.Z))
                {
                    continue;
                }

                float dx = light.World.X - world.X;
                float dy = light.World.Y - world.Y;

                var rel = new Vector4(
                    (dx - dy) * TILE_HALF - baseX,
                    (dx + dy) * TILE_HALF - baseY,
                    (light.World.Z - world.Z) * Z_PIXELS,
                    light.Radius
                );

                float d = MathF.Sqrt(rel.X * rel.X + rel.Y * rel.Y) / light.Radius;

                if (d >= 1f)
                {
                    continue;
                }

                // Lights behind a wall do not reach it; through a window, partly.
                float through = transmission == null ? 1f : transmission(light.World, world);

                if (through <= 0f)
                {
                    continue;
                }

                float intensity = light.Intensity * through;
                float s = intensity * (1f - d);

                // Keep the strongest, in order.
                int at = count;

                while (at > 0 && strength[at - 1] < s)
                {
                    at--;
                }

                if (at >= picked.Length)
                {
                    continue;
                }

                int last = Math.Min(count, picked.Length - 1);

                for (int k = last; k > at; k--)
                {
                    strength[k] = strength[k - 1];
                    picked[k] = picked[k - 1];
                    powers[k] = powers[k - 1];
                }

                strength[at] = s;
                picked[at] = rel;
                powers[at] = intensity;
                count = Math.Min(count + 1, picked.Length);
            }

            return count;
        }

        private Normals GetNormals(ushort graphic)
        {
            if (_normals.TryGetValue(graphic, out Normals normals))
            {
                return normals;
            }

            normals = default;

            if (_shapes.TryGetValue(graphic, out ShapeEntry entry))
            {
                try
                {
                    byte height = _data.TryGetStatic(graphic, out _, out _, out byte h) ? h : (byte)0;
                    normals = Build(graphic, entry, _isBox[graphic], height);
                }
                catch (Exception ex)
                {
                    Log.Warn($"shape lighting: could not build normals for 0x{graphic:X4}: {ex.Message}");
                }
            }

            _normals[graphic] = normals;

            return normals;
        }

        private static Normals Build(ushort graphic, ShapeEntry entry, bool box, byte height)
        {
            var art = Client.Game.UO.FileManager.Arts.GetArt((uint)graphic + 0x4000);

            if (art.Pixels.IsEmpty || art.Width <= 0 || art.Height <= 0)
            {
                return default;
            }

            ShapeNormals.Result? result = NormalsFrom(entry, box, art.Pixels, art.Width, art.Height, height);

            if (result == null)
            {
                return default;
            }

            ShapeNormals.Result r = result.Value;
            var texture = new Texture2D(Client.Game.GraphicsDevice, r.Width, r.Height, false, SurfaceFormat.Color);
            texture.SetData(r.Pixels);

            return new Normals(texture, r.BaseX, r.BaseY);
        }

        private static ShapeNormals.Result? NormalsFrom(ShapeEntry entry, bool box, ReadOnlySpan<uint> pixels, int width, int height, int tall)
        {
            var opaque = new bool[width * height];

            for (int i = 0; i < opaque.Length; i++)
            {
                opaque[i] = pixels[i] != 0;
            }

            return box
                ? ShapeNormals.Box(opaque, width, height, tall * (int)Z_PIXELS)
                : ShapeNormals.Cylinder(opaque, width, height, entry.Cap, entry.Bulge);
        }

        /// <summary>
        /// The normals of a shaped graphic's art (<paramref name="tall"/> z tall), and whether it is a
        /// box rather than round; false for a graphic that is not shaped.
        /// </summary>
        public bool NormalsOf(ushort graphic, ReadOnlySpan<uint> pixels, int width, int height, int tall, out ShapeNormals.Result normals, out bool box)
        {
            normals = default;
            box = _isBox[graphic];

            if (!IsShaped(graphic) || !_shapes.TryGetValue(graphic, out ShapeEntry entry) || NormalsFrom(entry, box, pixels, width, height, tall) is not { } found)
            {
                return false;
            }

            normals = found;

            return true;
        }

        internal readonly struct SceneLight
        {
            public readonly Vector3 World;
            public readonly float Radius;
            public readonly float Intensity;

            /// <summary>The height of a floor or roof over the light that is drawn: it reaches only what stands lower.</summary>
            public readonly float Ceiling;

            public SceneLight(Vector3 world, float radius, float intensity, float ceiling = float.MaxValue)
            {
                World = world;
                Radius = radius;
                Intensity = intensity;
                Ceiling = ceiling;
            }

            /// <summary>Whether something standing at height z is on or over the floor above the light.</summary>
            public bool Above(float z) => z > Ceiling - Materials.TileGrid.TOP_TOLERANCE;
        }

        private readonly struct SpriteDraw
        {
            public readonly ushort Graphic;
            public readonly Vector3 World;
            public readonly Vector2 ArtTopLeft;
            public readonly Vector2 TileCenter;
            public readonly float Depth;

            public SpriteDraw(ushort graphic, Vector3 world, Vector2 artTopLeft, Vector2 tileCenter, float depth)
            {
                Graphic = graphic;
                World = world;
                ArtTopLeft = artTopLeft;
                TileCenter = tileCenter;
                Depth = depth;
            }
        }

        private readonly struct Normals
        {
            public readonly Texture2D Texture;
            public readonly int BaseX, BaseY;

            public Normals(Texture2D texture, int baseX, int baseY)
            {
                Texture = texture;
                BaseX = baseX;
                BaseY = baseY;
            }
        }
    }
}
