// SPDX-License-Identifier: BSD-2-Clause

using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Renderer.Lighting
{
    /// <summary>Which part of the last picture fades out over the new one, and how far it has.</summary>
    public struct CutFadeView
    {
        /// <summary>The height from which things were hidden or shown again, and whether roofs were at any height.</summary>
        public float HiddenFrom;
        public bool HidesRoofs;

        /// <summary>How much of the picture kept is left, 0..1.</summary>
        public float Strength;

        /// <summary>From a place on this picture (0..1) to the same place in the world on the one kept: times this, and then moved.</summary>
        public Vector2 Scale, Move;
    }

    /// <summary>Draws the passes of shaders/CutFade.fx, into the bound target. Knows nothing about the game.</summary>
    public sealed class CutFadeRenderer : IDisposable
    {
        private static readonly BlendState _add = new BlendState
        {
            ColorSourceBlend = Blend.One,
            ColorDestinationBlend = Blend.One,
            AlphaSourceBlend = Blend.Zero,
            AlphaDestinationBlend = Blend.One,
            Name = "CutFade.Add"
        };

        // Samplers of the shader. 1 and 2 are not to be touched: they hold the client's hues, bound once for good.
        private const int SHOWN = 0, INFO = 3, GLOW = 4, KEPT = 5, NORMALS = 7;

        /// <summary>As many people are left out of a picture kept (CutFade.fx PEOPLE).</summary>
        public const int PEOPLE = 8;

        private static readonly Vector4[] _nobody = new Vector4[PEOPLE];
        private readonly GraphicsDevice _device;
        private readonly Effect _effect;
        private readonly EffectTechnique _keep, _fade, _glow;
        private readonly VertexPositionTexture[] _quad =
        {
            new VertexPositionTexture(new Vector3(-1f, 1f, 0f), new Vector2(0f, 0f)),
            new VertexPositionTexture(new Vector3(1f, 1f, 0f), new Vector2(1f, 0f)),
            new VertexPositionTexture(new Vector3(-1f, -1f, 0f), new Vector2(0f, 1f)),
            new VertexPositionTexture(new Vector3(1f, -1f, 0f), new Vector2(1f, 1f))
        };

        public CutFadeRenderer(GraphicsDevice device)
        {
            _device = device;
            _effect = new Effect(device, Resources.GetCutFadeShader().ToArray());
            _keep = _effect.Techniques["KeepTechnique"];
            _fade = _effect.Techniques["FadeTechnique"];
            _glow = _effect.Techniques["GlowTechnique"];
        }

        /// <summary>
        /// The picture as last shown, <paramref name="glow"/> (or null) over it, with where it fades by <paramref name="view"/> in its alpha:
        /// there, and where the picture <paramref name="kept"/> before (or null) still did.
        /// </summary>
        /// <param name="people">Who is in it: where their feet are as <paramref name="info"/> has it (x, y, z), and 1; or 0. They are left out.</param>
        internal void Keep(Texture2D shown, Texture2D info, Texture2D normals, Texture2D glow, Texture2D kept, in CutFadeView view, Vector4[] people = null)
        {
            Set(view);
            _effect.Parameters["People"].SetValue(people ?? _nobody);
            _effect.Parameters["Aside"].SetValue(new Vector2(3f / shown.Width, 0f));
            _effect.Parameters["UseGlow"].SetValue(glow != null ? 1f : 0f);
            _effect.Parameters["UseKept"].SetValue(kept != null ? 1f : 0f);
            Bind(SHOWN, shown);
            Bind(INFO, info);
            Bind(NORMALS, normals);
            Bind(GLOW, glow);
            Bind(KEPT, kept);
            Draw(_keep, BlendState.Opaque);
        }

        /// <summary>What is left of the picture kept, over the bound one, whose positions and surfaces are given.</summary>
        internal void Fade(Texture2D kept, Texture2D info, Texture2D normals, in CutFadeView view)
        {
            Set(view);
            _effect.Parameters["Strength"].SetValue(view.Strength);
            Bind(SHOWN, kept);

            // Zoomed out, the view moves by parts of a pixel.
            _device.SamplerStates[SHOWN] = SamplerState.LinearClamp;
            Bind(INFO, info);
            Bind(NORMALS, normals);
            Draw(_fade, BlendState.AlphaBlend);
        }

        internal void Glow(Texture2D glow)
        {
            Bind(GLOW, glow);
            Draw(_glow, _add);
        }

        private void Set(in CutFadeView view)
        {
            _effect.Parameters["HiddenFrom"].SetValue(view.HiddenFrom);
            _effect.Parameters["HidesRoofs"].SetValue(view.HidesRoofs ? 1f : 0f);
            _effect.Parameters["Move"].SetValue(view.Move);
            _effect.Parameters["Scale"].SetValue(view.Scale);
        }

        private void Bind(int slot, Texture2D texture)
        {
            _device.Textures[slot] = texture;
            _device.SamplerStates[slot] = SamplerState.PointClamp;
        }

        private void Draw(EffectTechnique technique, BlendState blend)
        {
            _device.BlendState = blend;
            _device.DepthStencilState = DepthStencilState.None;
            _device.RasterizerState = RasterizerState.CullNone;
            _effect.CurrentTechnique = technique;
            technique.Passes[0].Apply();
            _device.DrawUserPrimitives(PrimitiveType.TriangleStrip, _quad, 0, 2);

            _device.Textures[SHOWN] = null;
            _device.Textures[INFO] = null;
            _device.Textures[GLOW] = null;
            _device.Textures[KEPT] = null;
            _device.Textures[NORMALS] = null;
        }

        public void Dispose()
        {
            _effect.Dispose();
        }
    }
}

namespace ClassicUO.Renderer
{
    public partial class Resources
    {
        [FileEmbed.FileEmbed("shaders/CutFade.fxc")]
        public static partial ReadOnlySpan<byte> GetCutFadeShader();
    }
}