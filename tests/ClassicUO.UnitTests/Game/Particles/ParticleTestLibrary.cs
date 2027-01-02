// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using System.IO;
using ClassicUO.Game.Particles;

namespace ClassicUO.UnitTests.Game.Particles
{
    /// <summary>In-memory library: compiles JSON strings the same way the real one does, without a GPU.</summary>
    internal sealed class ParticleTestLibrary : IParticleLibrary
    {
        private readonly Dictionary<string, EffectDefinition> _effects = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _slotByKey = new();
        private readonly List<EmitterDefinition> _slots = new();
        private List<BindingDefinition> _bindings = new();
        private EmitterDefinition[] _slotArray = Array.Empty<EmitterDefinition>();

        public int Version { get; private set; }
        public ParticleConfig Config { get; set; } = new ParticleConfig { MaxParticles = 4096, MaxLights = 256 };
        public EmitterDefinition[] Slots => _slotArray;
        public AtlasRegion LightRegion { get; } = new AtlasRegion { X = 0, Y = 0, Width = 128, Height = 128 };
        public List<string> Errors { get; } = new();
        public HitTable Hits { get; set; } = HitTable.None;

        public IReadOnlyList<BindingDefinition> BuffBindings => _bindings.FindAll(b => b.IsBuff);

        public EffectDefinition GetEffect(string id) => _effects.TryGetValue(id, out var d) ? d : null;

        public IReadOnlyList<BindingDefinition> Bindings => _bindings;
        public IReadOnlyList<BindingDefinition> SoundBindings => _bindings.FindAll(b => b.IsSoundOnly);
        public IReadOnlyList<BindingDefinition> ItemBindings => _bindings.FindAll(b => b.IsItem);

        /// <summary>Adds or replaces an effect; emitters keep their slot by name like the real library.</summary>
        public EffectDefinition Add(string id, string json)
        {
            EffectDefinition def = ParticleCompiler.CompileEffect(id, json, Errors);

            if (def == null)
            {
                throw new InvalidOperationException(string.Join("\n", Errors));
            }

            foreach (EmitterDefinition e in def.Emitters)
            {
                string key = $"{def.Id}/{e.Name}";

                if (!_slotByKey.TryGetValue(key, out int slot))
                {
                    slot = _slots.Count;
                    _slots.Add(e);
                    _slotByKey[key] = slot;
                }

                _slots[slot] = e;
                e.Slot = slot;
                e.Regions = new[] { new AtlasRegion { X = 0, Y = 0, Width = 2, Height = 2 } };
            }

            _effects[def.Id] = def;
            _slotArray = _slots.ToArray();
            Version++;

            return def;
        }

        public void SetBindings(string json)
        {
            _bindings = ParticleCompiler.CompileBindings(json, Errors);
            Version++;
        }

        /// <summary>The Data/Particles folder shipped in the repository.</summary>
        public static string ShippedDataDirectory()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);

            while (dir != null)
            {
                string candidate = Path.Combine(dir.FullName, "src", "ClassicUO.Client", "Data", "Particles");

                if (Directory.Exists(candidate))
                {
                    return candidate;
                }

                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not find src/ClassicUO.Client/Data/Particles above the test output folder.");
        }
    }
}
