// SPDX-License-Identifier: BSD-2-Clause

using System;
using ClassicUO.Configuration;
using ClassicUO.Game.Scenes;
using ClassicUO.Game.UI.Controls;
using ClassicUO.Input;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;

namespace ClassicUO.Game.UI.Gumps
{
    /// <summary>The window of -fps, in the top right corner until it is moved. Times are only taken while it is open.</summary>
    internal sealed class FrameTimesGump : Gump
    {
        private const int MARGIN = 5;

        private readonly FrameTimesPanel _panel = new FrameTimesPanel();
        private readonly Canvas _canvas = new Canvas();
        private bool _moved;

        public FrameTimesGump(World world) : base(world, 0, 0)
        {
            CanMove = true;
            CanCloseWithEsc = false;
            CanCloseWithRightClick = true;
            AcceptMouseInput = true;
            AcceptKeyboardInput = false;
            LayerOrder = UILayer.Over;
            _panel.Foot = Foot;
            Place();

            bool openGl = Settings.GlobalSettings.ForceDriver == 1 || Environment.GetEnvironmentVariable("FNA3D_FORCE_DRIVER") == "OpenGL";
            PassTimes.Start(Client.Game.GraphicsDevice, !openGl);
        }

        private static string Foot()
        {
            var names = GraphicsCards.Names;
            string chosen = Settings.GlobalSettings.GraphicsCard;
            string card = !string.IsNullOrEmpty(chosen) ? chosen : names.Count > 0 ? names[0] : string.Empty;
            Rectangle view = Client.Game.Scene.Camera.Bounds;

            return $"{(card.Length > 0 ? card + ", " : "")}{view.Width} x {view.Height}, zoom {1f / Client.Game.Scene.Camera.Zoom:0.0#}";
        }

        private void Place()
        {
            Width = _panel.Width;
            Height = _panel.Height;

            if (!_moved)
            {
                X = Math.Max(0, Client.Game.ClientBounds.Width - Width - MARGIN);
                Y = MARGIN;
            }
        }

        public override void Update()
        {
            base.Update();

            if (!IsDisposed)
            {
                Place();
            }
        }

        protected override void OnDragEnd(int x, int y)
        {
            base.OnDragEnd(x, y);
            _moved = true;
        }

        protected override void OnMove(int x, int y)
        {
            base.OnMove(x, y);
            _moved = true;
        }

        protected override bool OnMouseDoubleClick(int x, int y, MouseButtonType button)
        {
            if (button != MouseButtonType.Left)
            {
                return false;
            }

            _panel.Small = !_panel.Small;

            return true;
        }

        public override void Dispose()
        {
            if (!IsDisposed)
            {
                PassTimes.Stop();
            }

            base.Dispose();
        }

        public override bool AddToRenderLists(RenderLists renderLists, int x, int y, ref float layerDepthRef)
        {
            if (!base.AddToRenderLists(renderLists, x, y, ref layerDepthRef))
            {
                return false;
            }

            float depth = layerDepthRef;

            renderLists.AddGumpNoAtlas
            (
                batcher =>
                {
                    using PassTimes.Scope times = PassTimes.Measure(FramePass.Panel);
                    _canvas.Batcher = batcher;
                    _canvas.Depth = depth;
                    _panel.Draw(_canvas, x, y);

                    return true;
                }
            );

            return true;
        }

        private sealed class Canvas : IPanelCanvas
        {
            public UltimaBatcher2D Batcher;
            public float Depth;

            public int LineHeight { get; } = (int)Fonts.Regular.MeasureString("M").Y;

            public int Measure(string text) => (int)Fonts.Regular.MeasureString(text).X;

            public void Box(int x, int y, int width, int height, Color colour, float alpha) =>
                Batcher.Draw(SolidColorTextureCache.GetTexture(colour), new Rectangle(x, y, width, height), ShaderHueTranslator.GetHueVector(0, false, alpha), Depth);

            public void Text(string text, int x, int y, ushort hue, float alpha) =>
                Batcher.DrawString(Fonts.Regular, text, x, y, ShaderHueTranslator.GetHueVector(hue, false, alpha), Depth);
        }
    }
}
