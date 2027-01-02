using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ClassicUO.Renderer.Lighting;
using Microsoft.Xna.Framework.Graphics.PackedVector;
using StbRectPackSharp;
using System;
using System.Buffers;
using System.Collections.Generic;

namespace ClassicUO.Renderer
{
    public class TextureAtlas : IDisposable
    {
        private readonly int _width,
            _height;
        private readonly SurfaceFormat _format;
        private readonly GraphicsDevice _device;
        private readonly List<Texture2D> _textureList;
        private readonly bool _relief;
        private Packer _packer;

        /// <summary>
        /// With <paramref name="relief"/>, every page has another beside it (its <see cref="GraphicsResource.Tag"/>)
        /// with the relief of its sprites (see <see cref="SpriteRelief"/>), for lighting the world.
        /// </summary>
        public TextureAtlas(GraphicsDevice device, int width, int height, SurfaceFormat format, bool relief = false)
        {
            _relief = relief;
            _device = device;
            _width = width;
            _height = height;
            _format = format;

            _textureList = new List<Texture2D>();
        }

        public int TexturesCount => _textureList.Count;

        public unsafe Texture2D AddSprite(
            ReadOnlySpan<uint> pixels,
            int width,
            int height,
            out Rectangle pr,
            uint graphic = 0,
            SpriteRelief.Source shape = null,
            ReliefKind kind = ReliefKind.Surface,
            ReadOnlySpan<uint> reliefOf = default // the art its relief is that of; its own if empty
        )
        {
            var index = _textureList.Count - 1;

            if (index < 0)
            {
                index = 0;
                CreateNewTexture2D();
            }

            while (!_packer.PackRect(width, height, out pr))
            {
                CreateNewTexture2D();
                index = _textureList.Count - 1;
            }

            Texture2D texture = _textureList[index];

            fixed (uint* src = pixels)
            {
                texture.SetDataPointerEXT(0, pr, (IntPtr)src, sizeof(uint) * width * height);
            }

            if (texture.Tag is Texture2D relief)
            {
                WriteRelief(relief, pr, reliefOf.IsEmpty ? pixels : reliefOf, width, height, graphic, shape, kind);
            }

            return texture;
        }

        private static unsafe void WriteRelief(Texture2D page, Rectangle at, ReadOnlySpan<uint> pixels, int width, int height, uint graphic, SpriteRelief.Source shape, ReliefKind kind)
        {
            int n = width * height;
            Vector2[] slopes = ArrayPool<Vector2>.Shared.Rent(n);
            NormalizedByte2[] packed = ArrayPool<NormalizedByte2>.Shared.Rent(n);

            if (shape == null || !shape(graphic, pixels, width, height, slopes, out kind))
            {
                SpriteRelief.Compute(pixels, width, height, kind, slopes);
            }

            for (int i = 0; i < n; i++)
            {
                packed[i] = SpriteRelief.Pack(slopes[i]);
            }

            fixed (NormalizedByte2* src = packed)
            {
                page.SetDataPointerEXT(0, at, (IntPtr)src, sizeof(NormalizedByte2) * n);
            }

            ArrayPool<Vector2>.Shared.Return(slopes);
            ArrayPool<NormalizedByte2>.Shared.Return(packed);
        }

        private void CreateNewTexture2D()
        {
            Utility.Logging.Log.Trace($"creating texture: {_width}x{_height} {_format}");
            Texture2D texture = new Texture2D(_device, _width, _height, false, _format);
            _textureList.Add(texture);

            if (_relief)
            {
                try
                {
                    texture.Tag = new Texture2D(_device, _width, _height, false, SurfaceFormat.NormalizedByte2);
                }
                catch (Exception ex)
                {
                    // Surfaces are lit flat without it.
                    Utility.Logging.Log.Warn($"no relief for a texture page: {ex.Message}");
                }
            }

            _packer?.Dispose();
            _packer = new Packer(_width, _height);
        }

        public void SaveImages(string name)
        {
            for (int i = 0, count = TexturesCount; i < count; ++i)
            {
                var texture = _textureList[i];

                using (var stream = System.IO.File.Create($"atlas/{name}_atlas_{i}.png"))
                {
                    texture.SaveAsPng(stream, texture.Width, texture.Height);
                }
            }
        }

        public void Dispose()
        {
            foreach (Texture2D texture in _textureList)
            {
                (texture.Tag as Texture2D)?.Dispose();

                if (!texture.IsDisposed)
                {
                    texture.Dispose();
                }
            }

            _packer.Dispose();
            _textureList.Clear();
        }
    }
}
