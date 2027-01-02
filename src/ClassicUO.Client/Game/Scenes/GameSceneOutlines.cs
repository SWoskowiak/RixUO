// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Collections.Generic;
using ClassicUO.Game.GameObjects;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Game.Scenes
{
    internal partial class GameScene
    {
        // How much of their colour outlines have, and how much of its brightness goes by the light around: they can be seen in the dark.
        private const float OUTLINE_OPACITY = 0.85f, OUTLINE_LIT = 0.4f;

        private readonly List<Mobile> _outlined = new List<Mobile>();
        private readonly List<(float Depth, int At)> _outlineOrder = new List<(float Depth, int At)>();

        /// <summary>
        /// Outlines round people in the colour of their notoriety, when the option asks for them (AuraManager): over the finished
        /// world, so they show through walls and trees. Who was attacked last has a wider one.
        /// Like the world it is drawn from the corner of its target, wherever the game window is: only RenderTargets.DrawShown places it.
        /// </summary>
        private void DrawOutlines(UltimaBatcher2D batcher, ref Matrix matrix, RenderTargets renderTargets)
        {
            if (!_world.AuraManager.IsEnabled)
            {
                return;
            }

            _outlined.Clear();
            _renderLists.CollectPeople(_outlined, _maxGroundZ);

            if (_outlined.Count == 0 || !renderTargets.BeginOutlines(batcher.GraphicsDevice))
            {
                return;
            }

            // From the back to the front: each hides the outlines behind them.
            _outlineOrder.Clear();

            for (int i = 0; i < _outlined.Count; i++)
            {
                _outlineOrder.Add((_outlined[i].CalculateDepthZ(), i));
            }

            _outlineOrder.Sort();

            // A whole pixel on screen at least, zoomed out too.
            int pixel = Math.Max(1, (int)MathF.Ceiling(Camera.Zoom - 0.01f));

            batcher.SetSampler(SamplerState.PointClamp);
            batcher.Begin(null, matrix);
            batcher.SetStencil(DepthStencilState.None);
            batcher.SetBlendState(BlendState.Opaque);

            foreach ((_, int at) in _outlineOrder)
            {
                Mobile mobile = _outlined[at];
                bool attacked = mobile != _world.Player && mobile.Serial == _world.TargetManager.LastAttack;
                mobile.DrawOutline(batcher, _world.AuraManager.HueOf(mobile), OUTLINE_OPACITY, pixel, attacked);
            }

            batcher.SetBlendState(null);
            batcher.SetStencil(null);
            batcher.End();
            batcher.SetSampler(null);
            _outlined.Clear();

            // By day without world lighting the map holds only what lamps add, and with alternative lights too.
            if (_lightPass == LightPass.Day || _lightPass == LightPass.Dark && !UseAltLights)
            {
                renderTargets.LightOutlines(batcher.GraphicsDevice, OUTLINE_LIT);
            }

            batcher.GraphicsDevice.SetRenderTarget(null);
        }
    }
}
