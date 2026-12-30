// SPDX-License-Identifier: BSD-2-Clause

using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Renderer.Lighting
{
    /// <summary>
    /// What lights are drawn against (shaders/Occlusion.fxh): where each world pixel is and which
    /// way it faces, as the world pass wrote them, and the walls of the tiles around.
    /// </summary>
    public sealed class LightOcclusion
    {
        private const int FIRST_SLOT = 3, SLOTS = 5;

        // After the art's relief (slot 8).
        private const int OPENING_SLOT = 9, WET_SLOT = 10;

        /// <summary>See RenderTargets.WorldInfoRenderTarget and WorldNormalRenderTarget.</summary>
        public Texture2D WorldInfo, WorldNormals;

        /// <summary>The wall grid: light through each tile's edges and middle, and the z they span.</summary>
        public Texture2D EdgeLights, EdgeHeights, CentreHeights;

        /// <summary>The windows in the wall grid's edges: where light gets through them (TileGrid.FillTextures).</summary>
        public Texture2D Openings;

        /// <summary>
        /// How wet each world pixel is (<see cref="WorldLightRenderer.DrawWet"/>), for shaped lights to leave
        /// their gleam there in the light map's alpha. Null when nothing is.
        /// </summary>
        public Texture2D Wet;

        /// <summary>Share of a light still arriving where trees, furniture or windows dim it, 0..1.</summary>
        public float ShadowFill;

        /// <summary>How wide a light is in tiles: how soft its shadows' edges are.</summary>
        public float ShadowSoftness;

        /// <summary>
        /// Lights fall by their true distance and by how each surface faces them, rather than as a
        /// flat picture over the screen.
        /// </summary>
        public bool Shaped;

        /// <summary>How far light wraps round a surface, and the darkest and brightest one gets (WorldShading.fxh Facing).</summary>
        public Vector3 Shape;

        public bool IsComplete => WorldInfo != null && WorldNormals != null && EdgeLights != null && EdgeHeights != null && CentreHeights != null && Openings != null;

        internal void Bind(GraphicsDevice device)
        {
            device.Textures[3] = WorldInfo;
            device.Textures[4] = EdgeLights;
            device.Textures[5] = EdgeHeights;
            device.Textures[6] = CentreHeights;
            device.Textures[7] = WorldNormals;
            device.Textures[OPENING_SLOT] = Openings;
            device.SamplerStates[OPENING_SLOT] = SamplerState.PointClamp;
            device.Textures[WET_SLOT] = Wet;
            device.SamplerStates[WET_SLOT] = SamplerState.PointClamp;

            for (int i = 0; i < SLOTS; i++)
            {
                device.SamplerStates[FIRST_SLOT + i] = SamplerState.PointClamp;
            }
        }

        internal static void Unbind(GraphicsDevice device)
        {
            device.Textures[OPENING_SLOT] = null;
            device.Textures[WET_SLOT] = null;

            for (int i = 0; i < SLOTS; i++)
            {
                device.Textures[FIRST_SLOT + i] = null;
            }
        }
    }
}
