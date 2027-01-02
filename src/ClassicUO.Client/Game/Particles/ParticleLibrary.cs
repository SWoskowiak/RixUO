// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ClassicUO.Utility.Logging;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StbRectPackSharp;

namespace ClassicUO.Game.Particles
{
    /// <summary>
    /// Loads particle definitions, textures and bindings from Data/Particles and reloads them
    /// whenever a file changes. Parsing and PNG decoding run on a background thread; the atlas
    /// upload and the swap happen on the game thread in <see cref="Update"/>.
    /// </summary>
    internal sealed class ParticleLibrary : IParticleLibrary, IDisposable
    {
        public const string DIRECTORY_ENV = "RIXUO_PARTICLES_DIR";
        private const double DEBOUNCE_SECONDS = 0.2;

        public static ParticleLibrary Instance { get; } = new ParticleLibrary();

        private readonly Dictionary<string, EffectDefinition> _effects = new Dictionary<string, EffectDefinition>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _slotByKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private List<BindingDefinition> _bindings = new List<BindingDefinition>();
        private BindingDefinition[] _buffBindings = Array.Empty<BindingDefinition>();
        private BindingDefinition[] _soundBindings = Array.Empty<BindingDefinition>();
        private BindingDefinition[] _itemBindings = Array.Empty<BindingDefinition>();
        private EmitterDefinition[] _slots = Array.Empty<EmitterDefinition>();
        private int _slotCount;
        private GraphicsDevice _device;
        private FileSystemWatcher _watcher;
        private volatile bool _dirty;
        private long _dirtyAt;
        private int _retries;
        private Task<LoadResult> _loading;

        public string DirectoryPath { get; private set; }
        public int Version { get; private set; }
        public ParticleConfig Config { get; private set; } = new ParticleConfig();
        public EmitterDefinition[] Slots => _slots;
        public AtlasRegion LightRegion { get; private set; }
        public Texture2D Atlas { get; private set; }
        public int EffectCount => _effects.Count;

        /// <summary>Errors from the last load, for tooling.</summary>
        public IReadOnlyList<string> LastErrors { get; private set; } = Array.Empty<string>();

        public static string ResolveDirectory()
        {
            string fromEnv = Environment.GetEnvironmentVariable(DIRECTORY_ENV);

            if (!string.IsNullOrWhiteSpace(fromEnv))
            {
                return Path.GetFullPath(fromEnv);
            }

            return Path.Combine(AppContext.BaseDirectory, "Data", "Particles");
        }

        /// <summary>Loads everything synchronously the first time, then starts watching for changes.</summary>
        public void Start(GraphicsDevice device)
        {
            if (_device != null)
            {
                return;
            }

            _device = device;
            DirectoryPath = ResolveDirectory();

            Apply(LoadFromDisk(DirectoryPath));
            StartWatcher();
        }

        public void RequestReload()
        {
            _dirtyAt = Stopwatch.GetTimestamp();
            _dirty = true;
        }

        /// <summary>Call once per frame on the game thread.</summary>
        public void Update()
        {
            if (_device == null)
            {
                return;
            }

            if (_loading != null)
            {
                if (!_loading.IsCompleted)
                {
                    return;
                }

                LoadResult result = _loading.IsFaulted ? null : _loading.Result;

                if (_loading.IsFaulted)
                {
                    Log.Error($"Particles: reload failed: {_loading.Exception?.GetBaseException().Message}");
                }

                _loading = null;

                if (result != null)
                {
                    if (result.Retry && _retries++ < 10)
                    {
                        // A file was still being written; try again after the next debounce.
                        RequestReload();
                    }
                    else
                    {
                        _retries = 0;
                        Apply(result);
                    }
                }
            }

            if (_dirty && Stopwatch.GetElapsedTime(_dirtyAt).TotalSeconds >= DEBOUNCE_SECONDS)
            {
                _dirty = false;
                string dir = DirectoryPath;
                _loading = Task.Run(() => LoadFromDisk(dir));
            }
        }

        /// <summary>True while saved changes are waiting to be loaded or are loading.</summary>
        public bool IsReloadPending => _dirty || _loading != null;

        /// <summary>Bindings that show an effect on the player while a buff is up.</summary>
        public IReadOnlyList<BindingDefinition> BuffBindings => _buffBindings;

        public BindingDefinition FindBindingByName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            foreach (BindingDefinition b in _bindings)
            {
                if (string.Equals(b.Name, name.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return b;
                }
            }

            return null;
        }

        public EffectDefinition GetEffect(string id)
        {
            return id != null && _effects.TryGetValue(id, out EffectDefinition def) ? def : null;
        }

        public IReadOnlyList<BindingDefinition> Bindings => _bindings;

        /// <summary>Bindings fired by a sound alone (Recall, Earthquake).</summary>
        public IReadOnlyList<BindingDefinition> SoundBindings => _soundBindings;

        /// <summary>Bindings that keep an effect on ground items (fields, moongates).</summary>
        public IReadOnlyList<BindingDefinition> ItemBindings => _itemBindings;

        /// <summary>What each body gives off when it is struck (hits.json).</summary>
        public HitTable Hits { get; private set; } = HitTable.None;

        public BindingDefinition FindBinding(int particle, ushort graphic, BindingEffectType type, Func<int, bool> heard = null)
        {
            return BindingMatcher.Find(_bindings, particle, graphic, type, heard);
        }

        // --------------------------------------------------------------------------------
        // Loading (background thread)
        // --------------------------------------------------------------------------------

        internal sealed class LoadResult
        {
            public ParticleConfig Config;
            public readonly List<EffectDefinition> Effects = new List<EffectDefinition>();
            public List<BindingDefinition> Bindings = new List<BindingDefinition>();
            public HitTable Hits = HitTable.None;
            public readonly Dictionary<string, ParticleImage> Images = new Dictionary<string, ParticleImage>(StringComparer.OrdinalIgnoreCase);
            public readonly List<string> Errors = new List<string>();
            public bool Retry;
        }

        internal static LoadResult LoadFromDisk(string dir)
        {
            var result = new LoadResult();

            try
            {
                bool exists = Directory.Exists(dir);

                result.Config = ParticleCompiler.CompileConfig(exists ? ReadText(Path.Combine(dir, "config.json"), result) : null, result.Errors);

                foreach (KeyValuePair<string, ParticleImage> kv in ParticleImage.CreateBuiltins(result.Config.LightBands))
                {
                    result.Images[kv.Key] = kv.Value;
                }

                if (!exists)
                {
                    result.Errors.Add($"directory not found: {dir} (set {DIRECTORY_ENV} to use another folder)");

                    return result;
                }

                string textures = Path.Combine(dir, "textures");

                if (Directory.Exists(textures))
                {
                    foreach (string file in Directory.EnumerateFiles(textures, "*.png", SearchOption.AllDirectories))
                    {
                        string name = Path.GetFileNameWithoutExtension(file);

                        try
                        {
                            using FileStream fs = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                            Texture2D.TextureDataFromStreamEXT(fs, out int w, out int h, out byte[] pixels);

                            if (w <= 0 || h <= 0 || pixels == null)
                            {
                                result.Errors.Add($"textures/{name}.png: could not decode");

                                continue;
                            }

                            if (w > 1024 || h > 1024)
                            {
                                result.Errors.Add($"textures/{name}.png: {w}x{h} is larger than 1024x1024");

                                continue;
                            }

                            result.Images[name] = new ParticleImage(w, h, pixels);
                        }
                        catch (IOException)
                        {
                            result.Retry = true;
                        }
                        catch (Exception ex)
                        {
                            result.Errors.Add($"textures/{name}.png: {ex.Message}");
                        }
                    }
                }

                string effects = Path.Combine(dir, "effects");

                if (Directory.Exists(effects))
                {
                    foreach (string file in Directory.EnumerateFiles(effects, "*.json", SearchOption.AllDirectories))
                    {
                        string id = Path.GetFileNameWithoutExtension(file);
                        string json = ReadText(file, result);

                        if (json == null)
                        {
                            continue;
                        }

                        EffectDefinition def = ParticleCompiler.CompileEffect(id, json, result.Errors);

                        if (def != null)
                        {
                            result.Effects.Add(def);
                        }
                    }
                }

                result.Bindings = ParticleCompiler.CompileBindings(ReadText(Path.Combine(dir, "bindings.json"), result), result.Errors);
                result.Hits = ParticleCompiler.CompileHits(ReadText(Path.Combine(dir, "hits.json"), result), result.Errors);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                result.Retry = true;
                result.Errors.Add(ex.Message);
            }

            return result;
        }

        private static string ReadText(string path, LoadResult result)
        {
            if (!File.Exists(path))
            {
                return null;
            }

            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(fs);

                return reader.ReadToEnd();
            }
            catch (IOException)
            {
                result.Retry = true;

                return null;
            }
        }

        // --------------------------------------------------------------------------------
        // Applying (game thread)
        // --------------------------------------------------------------------------------

        private void Apply(LoadResult result)
        {
            var errors = result.Errors;
            Dictionary<string, Rectangle> rects = BuildAtlas(result.Images, errors, out Texture2D atlas);

            if (atlas == null)
            {
                foreach (string e in errors)
                {
                    Log.Warn($"Particles: {e}");
                }

                return;
            }

            _effects.Clear();

            foreach (EffectDefinition def in result.Effects)
            {
                if (_effects.ContainsKey(def.Id))
                {
                    errors.Add($"effect id '{def.Id}' is defined more than once; the last file wins");
                }

                _effects[def.Id] = def;
                AssignEmitters(def, rects, errors);

                if (def.Light != null)
                {
                    if (def.Light.Texture != null && rects.TryGetValue(def.Light.Texture, out Rectangle lr))
                    {
                        def.Light.Region = ToRegion(lr);
                    }
                    else if (def.Light.Texture != null)
                    {
                        errors.Add($"{def.Id}.light: texture '{def.Light.Texture}' not found, using 'light'");
                    }
                }
            }

            foreach (BindingDefinition b in result.Bindings)
            {
                if (b.Attach != null && !_effects.ContainsKey(b.Attach))
                {
                    errors.Add($"binding '{b.Name ?? b.Attach}': attach effect '{b.Attach}' not found");
                }

                if (b.Impact != null && !_effects.ContainsKey(b.Impact))
                {
                    errors.Add($"binding '{b.Name ?? b.Impact}': impact effect '{b.Impact}' not found");
                }
            }

            foreach (HitDefinition hit in result.Hits.ByBody.Values.Append(result.Hits.Default).Distinct())
            {
                if (hit != null && !_effects.ContainsKey(hit.Effect))
                {
                    errors.Add($"hits.json: effect '{hit.Effect}' not found");
                }
            }

            Hits = result.Hits;
            _bindings = result.Bindings;
            _buffBindings = result.Bindings.FindAll(b => b.IsBuff).ToArray();
            _soundBindings = result.Bindings.FindAll(b => b.IsSoundOnly).ToArray();
            _itemBindings = result.Bindings.FindAll(b => b.IsItem).ToArray();
            Config = result.Config;
            LightRegion = rects.TryGetValue("light", out Rectangle light) ? ToRegion(light) : default;

            Atlas?.Dispose();
            Atlas = atlas;
            Version++;

            foreach (string e in errors)
            {
                Log.Warn($"Particles: {e}");
            }

            LastErrors = errors;
            Log.Info($"Particles: loaded {_effects.Count} effects, {result.Images.Count} textures, {_bindings.Count} bindings from {DirectoryPath} (v{Version}, {errors.Count} warnings)");
        }

        private void AssignEmitters(EffectDefinition def, Dictionary<string, Rectangle> rects, List<string> errors)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < def.Emitters.Length; i++)
            {
                EmitterDefinition e = def.Emitters[i];
                string name = seen.Add(e.Name) ? e.Name : $"{e.Name}#{i}";
                string key = $"{def.Id}/{name}";

                if (!_slotByKey.TryGetValue(key, out int slot))
                {
                    slot = _slotCount++;

                    if (slot >= _slots.Length)
                    {
                        // Grow into a new array: the simulation may be holding the old one this frame.
                        var grown = new EmitterDefinition[Math.Max(64, _slots.Length * 2)];
                        Array.Copy(_slots, grown, _slots.Length);
                        _slots = grown;
                    }

                    _slotByKey[key] = slot;
                }

                e.Slot = slot;
                _slots[slot] = e;

                if (!rects.TryGetValue(e.Texture, out Rectangle rect))
                {
                    errors.Add($"{def.Id}.{name}: texture '{e.Texture}' not found, using 'px2'");
                    rect = rects["px2"];
                }

                int frames = Math.Max(1, e.Frames);
                int frameWidth = rect.Width / frames;

                if (frameWidth <= 0)
                {
                    errors.Add($"{def.Id}.{name}: texture '{e.Texture}' is narrower than {frames} frames");
                    frames = 1;
                    frameWidth = rect.Width;
                }

                var regions = new AtlasRegion[frames];

                for (int f = 0; f < frames; f++)
                {
                    regions[f] = new AtlasRegion
                    {
                        X = (short)(rect.X + f * frameWidth),
                        Y = (short)rect.Y,
                        Width = (short)frameWidth,
                        Height = (short)rect.Height
                    };
                }

                e.Regions = regions;
            }
        }

        private static AtlasRegion ToRegion(Rectangle r) => new AtlasRegion
        {
            X = (short)r.X,
            Y = (short)r.Y,
            Width = (short)r.Width,
            Height = (short)r.Height
        };

        /// <summary>Packs every image into one texture so all particles draw in a single call per blend mode.</summary>
        private Dictionary<string, Rectangle> BuildAtlas(Dictionary<string, ParticleImage> images, List<string> errors, out Texture2D atlas)
        {
            var rects = new Dictionary<string, Rectangle>(StringComparer.OrdinalIgnoreCase);
            var order = new List<KeyValuePair<string, ParticleImage>>(images);

            // Largest first packs tighter.
            order.Sort((a, b) => (b.Value.Width * b.Value.Height).CompareTo(a.Value.Width * a.Value.Height));

            for (int size = 256; size <= 4096; size *= 2)
            {
                rects.Clear();
                bool fits = true;

                using (var packer = new Packer(size, size))
                {
                    foreach (KeyValuePair<string, ParticleImage> kv in order)
                    {
                        if (!packer.PackRect(kv.Value.Width, kv.Value.Height, out Rectangle r))
                        {
                            fits = false;

                            break;
                        }

                        rects[kv.Key] = r;
                    }
                }

                if (!fits)
                {
                    continue;
                }

                atlas = new Texture2D(_device, size, size, false, SurfaceFormat.Color);

                foreach (KeyValuePair<string, ParticleImage> kv in order)
                {
                    ParticleImage img = kv.Value;
                    atlas.SetData(0, rects[kv.Key], img.Rgba, 0, img.Rgba.Length);
                }

                return rects;
            }

            errors.Add("textures do not fit in a 4096x4096 atlas; reload skipped");
            atlas = null;

            return rects;
        }

        // --------------------------------------------------------------------------------
        // Watching
        // --------------------------------------------------------------------------------

        private void StartWatcher()
        {
            if (!Directory.Exists(DirectoryPath))
            {
                return;
            }

            try
            {
                _watcher = new FileSystemWatcher(DirectoryPath)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size
                };

                _watcher.Changed += OnFileEvent;
                _watcher.Created += OnFileEvent;
                _watcher.Deleted += OnFileEvent;
                _watcher.Renamed += OnFileEvent;
                _watcher.Error += (_, _) => RequestReload();
                _watcher.EnableRaisingEvents = true;
            }
            catch (Exception ex)
            {
                Log.Warn($"Particles: live reload unavailable: {ex.Message}");
            }
        }

        private void OnFileEvent(object sender, FileSystemEventArgs e)
        {
            // The editor link's command and status files change all the time; they are not data.
            string relative = Path.GetRelativePath(DirectoryPath, e.FullPath);

            if (relative.StartsWith(ParticleEditorLink.FOLDER, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            string ext = Path.GetExtension(e.FullPath);

            if (ext.Length == 0 || ext.Equals(".json", StringComparison.OrdinalIgnoreCase) || ext.Equals(".png", StringComparison.OrdinalIgnoreCase))
            {
                RequestReload();
            }
        }

        public void Dispose()
        {
            _watcher?.Dispose();
            _watcher = null;
            Atlas?.Dispose();
            Atlas = null;
            _device = null;
        }
    }

    /// <summary>Decoded RGBA pixels (straight alpha).</summary>
    internal sealed class ParticleImage
    {
        public readonly int Width, Height;
        public readonly byte[] Rgba;

        public ParticleImage(int width, int height, byte[] rgba)
        {
            Width = width;
            Height = height;
            Rgba = rgba;
        }

        /// <summary>Textures that always exist so effects work without any PNGs.</summary>
        public static IEnumerable<KeyValuePair<string, ParticleImage>> CreateBuiltins(int lightBands)
        {
            yield return new("px1", Square(1));
            yield return new("px2", Square(2));
            yield return new("px3", Square(3));
            yield return new("px4", Square(4));
            yield return new("plus3", FromMask(3, "010" + "111" + "010"));
            yield return new("plus5", FromMask(5, "00100" + "00100" + "11111" + "00100" + "00100"));
            yield return new("diamond5", FromMask(5, "00100" + "01110" + "11111" + "01110" + "00100"));
            // Rain: streaks slanting down-left (about 1 pixel across per 5 down), faint at the tail.
            yield return new("streak6", FromAlpha(2, "02" + "04" + "06" + "70" + "80" + "90"));
            yield return new("streak10", FromAlpha(2, "01" + "02" + "03" + "04" + "06" + "70" + "70" + "80" + "90" + "90"));
            // Ripple: 3 frames of 7x3, a drop mark that widens into a fading ring.
            yield return new("ripple", FromAlpha(21,
                "0000000" + "0066600" + "0333330" +
                "0099900" + "0600060" + "3000003" +
                "0000000" + "0066600" + "0333330"));
            // Leaf: 6 frames of 5x4, how it lies and turns in the air; the digits are how light it is.
            yield return new("leaf", FromShade(30,
                "00099" + "99000" + "00000" + "00000" + "00900" + "00900" +
                "08790" + "09780" + "09990" + "00000" + "09700" + "00790" +
                "87800" + "00878" + "67779" + "99886" + "08800" + "00880" +
                "60000" + "00006" + "08880" + "00000" + "06000" + "00060"));
            // Chunk: 4 frames of 5x5, broken bits of something hard; the digits are how light it is.
            yield return new("chunk", FromShade(20,
                "00980" + "00000" + "09900" + "00000" +
                "09875" + "09980" + "98800" + "00980" +
                "98765" + "98776" + "08750" + "09865" +
                "08654" + "07654" + "00754" + "00754" +
                "00540" + "00000" + "00040" + "00000"));
            // Gust: 4 frames of 14x6, a line of wind that runs to the right, curls up and is gone.
            yield return new("gust", FromAlpha(56,
                "00000000000000" + "00000000000000" + "00000000066000" + "00000000003000" +
                "00000000000000" + "00000000077000" + "00000000600600" + "00000000000300" +
                "00000000000000" + "00000000000700" + "00000000060060" + "00000000000030" +
                "36799900000000" + "03679999999900" + "00003677999600" + "00000000036300" +
                "00000000000000" + "00000000000000" + "00000000000000" + "00000000000000" +
                "00036790000000" + "00000036799000" + "00000000036760" + "00000000000000"));
            yield return new("soft8", Radial(8, 0, 1.5f));
            yield return new("soft16", Radial(16, 0, 1.5f));
            yield return new("light", Radial(128, lightBands, 2f));
        }

        private static ParticleImage Square(int n)
        {
            byte[] px = new byte[n * n * 4];
            Array.Fill(px, (byte)255);

            return new ParticleImage(n, n, px);
        }

        private static ParticleImage FromMask(int n, string mask)
        {
            byte[] px = new byte[n * n * 4];

            for (int i = 0; i < n * n; i++)
            {
                byte v = mask[i] == '1' ? (byte)255 : (byte)0;
                px[i * 4 + 0] = 255;
                px[i * 4 + 1] = 255;
                px[i * 4 + 2] = 255;
                px[i * 4 + 3] = v;
            }

            return new ParticleImage(n, n, px);
        }

        /// <summary>Grey image from rows of digits, 0 (clear) and 1 (dark) to 9 (white), <paramref name="width"/> per row.</summary>
        private static ParticleImage FromShade(int width, string digits)
        {
            byte[] px = new byte[digits.Length * 4];

            for (int i = 0; i < digits.Length; i++)
            {
                px[i * 4 + 0] = px[i * 4 + 1] = px[i * 4 + 2] = (byte)((digits[i] - '0') * 255 / 9);
                px[i * 4 + 3] = digits[i] == '0' ? (byte)0 : (byte)255;
            }

            return new ParticleImage(width, digits.Length / width, px);
        }

        /// <summary>White image from rows of alpha digits, 0 (clear) to 9 (opaque), <paramref name="width"/> per row.</summary>
        private static ParticleImage FromAlpha(int width, string digits)
        {
            int height = digits.Length / width;
            byte[] px = new byte[width * height * 4];

            for (int i = 0; i < width * height; i++)
            {
                px[i * 4 + 0] = 255;
                px[i * 4 + 1] = 255;
                px[i * 4 + 2] = 255;
                px[i * 4 + 3] = (byte)((digits[i] - '0') * 255 / 9);
            }

            return new ParticleImage(width, height, px);
        }

        /// <summary>White disc whose alpha falls off to the edge; optionally quantised into bands.</summary>
        private static ParticleImage Radial(int n, int bands, float power)
        {
            byte[] px = new byte[n * n * 4];
            float c = (n - 1) * 0.5f;

            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    float dx = (x - c) / (c + 0.5f);
                    float dy = (y - c) / (c + 0.5f);
                    float d = MathF.Sqrt(dx * dx + dy * dy);
                    float f = MathF.Max(0f, 1f - d);
                    f = MathF.Pow(f, power);

                    if (bands > 0)
                    {
                        f = MathF.Ceiling(f * bands) / bands;
                    }

                    int i = (y * n + x) * 4;
                    px[i + 0] = 255;
                    px[i + 1] = 255;
                    px[i + 2] = 255;
                    px[i + 3] = (byte)(Math.Clamp(f, 0f, 1f) * 255f);
                }
            }

            return new ParticleImage(n, n, px);
        }
    }
}
