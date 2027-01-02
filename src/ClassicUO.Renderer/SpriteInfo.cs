using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Renderer
{
    public struct SpriteInfo
    {
        public Texture2D Texture;
        public Rectangle UV;
        public Point Center;

        /// <summary>Of a character: the middle and the top of its head in this picture.</summary>
        public Point Head;

        public static readonly SpriteInfo Empty = new SpriteInfo { Texture = null };
    }
}
