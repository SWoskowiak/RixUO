// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Managers;
using ClassicUO.Game.Scenes;
using ClassicUO.Game.Materials;
using ClassicUO.Game.UI.Controls;
using ClassicUO.Input;
using ClassicUO.Renderer;
using ClassicUO.Utility;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;

namespace ClassicUO.Game.UI.Gumps
{
    /// <summary>
    /// A name floating over a mobile or item, drawn the way the name a single click brings up is, with the
    /// dragged out health bar's bar under it. Nothing is drawn behind either. What can be sheared, skinned or cut
    /// into leather also gets a button for it, see <see cref="NameplateTools"/>.
    /// </summary>
    internal class NameOverheadGump : Gump
    {
        // The bar of the dragged out health bar. Each picture carries the gold outline: the empty one goes
        // down whole and the filled one over it, as far as the health goes.
        private const ushort BAR_EMPTY = 0x0805;
        private const ushort BAR_BLUE = 0x0806;
        private const ushort BAR_POISONED = 0x0808;
        private const ushort BAR_YELLOW = 0x0809;

        // What a single click's name is written in, and the grey an item's is.
        private const byte NAME_FONT = 3;
        private const ushort ITEM_HUE = 0x03B2;
        private const ushort HOVER_HUE = 0x0035;
        private const int NAME_MAX_WIDTH = 200;

        // The trade window's checkbox, a blue diamond in a gold frame, and the brighter one it turns into.
        private const ushort BUTTON = 0x0867;
        private const ushort BUTTON_HOVER = 0x0868;
        private const float BUTTON_SCALE = 1.5f;

        // The knife and the scissors are ten to fifteen pixels across, too little to make out on the diamond, so
        // they are drawn at twice the wool's scale.
        private const float WOOL_SCALE = 0.75f;
        private const float TOOL_SCALE = 1.5f;
        private const ushort WOOL = 0x0DF8;
        private const ushort SKINNING_KNIFE = 0x0EC4;
        private const ushort SCISSORS = 0x0F9F;
        private const ushort OUT_OF_REACH_HUE = 0x03B2;
        private const float OUT_OF_REACH_ALPHA = 0.65f;

        private Point _lockedPosition,
            _lastLeftMousePositionDown;
        private bool _positionLocked,
            _leftMouseIsDown;
        private RenderedText _renderedText;
        private bool _showHpBar;

        // Where the button is within the gump, empty while there is none.
        private Rectangle _button;
        private ushort _buttonArt;
        private float _buttonArtScale;
        private string _buttonText;
        private bool _buttonPressed;

        public NameOverheadGump(World world, uint serial) : base(world, serial, 0)
        {
            CanMove = false;
            AcceptMouseInput = true;
            CanCloseWithRightClick = true;

            Entity entity = World.Get(serial);

            if (entity == null)
            {
                Dispose();

                return;
            }

            SetTooltip(entity);
        }

        public bool SetName()
        {
            Entity entity = World.Get(LocalSerial);

            if (entity == null)
            {
                return false;
            }

            string name = entity is Item item ? ItemName(item) : entity.Name;

            if (string.IsNullOrEmpty(name))
            {
                return false;
            }

            SetText(name, entity is Item, HueOf(entity));

            _showHpBar = entity is Mobile && ProfileManager.CurrentProfile.NameOverheadShowHpBar;

            Width = _renderedText.Width;
            Height = _renderedText.Height;

            if (_showHpBar)
            {
                ref readonly var bar = ref Client.Game.UO.Gumps.GetGump(BAR_EMPTY);

                Width = Math.Max(Width, bar.UV.Width);
                Height += bar.UV.Height;
            }

            (_buttonArt, _buttonArtScale, _buttonText) = NameplateTools.For(entity) switch
            {
                NameplateTool.Shear => (WOOL, WOOL_SCALE, "Shear the wool"),
                NameplateTool.Skin => (SKINNING_KNIFE, TOOL_SCALE, "Skin the corpse"),
                NameplateTool.CutHides => (SCISSORS, TOOL_SCALE, "Cut the hides into leather"),
                _ => ((ushort)0, 0f, null)
            };
            _button = Rectangle.Empty;

            if (_buttonArt != 0)
            {
                ref readonly var back = ref Client.Game.UO.Gumps.GetGump(BUTTON);
                int width = (int)MathF.Round(back.UV.Width * BUTTON_SCALE);
                int height = (int)MathF.Round(back.UV.Height * BUTTON_SCALE);

                Width = Math.Max(Width, width);
                _button = new Rectangle((Width - width) >> 1, Height, width, height);
                Height += height;
            }

            WantUpdateSize = false;

            return true;
        }

        private string ItemName(Item item)
        {
            if (World.OPL.TryGetNameAndData(item, out string name, out _))
            {
                return name;
            }

            if (!item.IsCorpse && item.Amount > 1)
            {
                name = item.Amount.ToString() + ' ';
            }

            string known = MaterialLibrary.Instance.NameOf(item.Graphic) ?? item.ItemData.Name;

            if (string.IsNullOrEmpty(known))
            {
                return name + Client.Game.UO.FileManager.Clilocs.GetString(1020000 + item.Graphic, true, name);
            }

            return name + StringHelper.CapitalizeAllWords(
                StringHelper.GetPluralAdjustedString(known, item.Amount > 1)
            );
        }

        private static ushort HueOf(Entity entity)
        {
            return entity is Mobile m ? Notoriety.GetHue(m.NotorietyFlag) : ITEM_HUE;
        }

        /// <summary>
        /// Lays the name out in the font a click's name comes in: the plain one for mobiles and the unicode one
        /// for items, or the player's own when they have chosen one for everything.
        /// </summary>
        private void SetText(string name, bool isItem, ushort hue)
        {
            Profile profile = ProfileManager.CurrentProfile;
            byte font = profile.OverrideAllFonts ? profile.ChatFont : NAME_FONT;
            bool unicode = profile.OverrideAllFonts ? profile.OverrideAllFontsIsUnicode : isItem;

            if (
                _renderedText != null
                && _renderedText.Font == font
                && _renderedText.IsUnicode == unicode
                && _renderedText.Text == name
            )
            {
                _renderedText.Hue = hue;

                return;
            }

            _renderedText?.Destroy();

            var fonts = Client.Game.UO.FileManager.Fonts;

            if (isItem)
            {
                // an item's name can come from the server with colour tags in it
                fonts.SetUseHTML(true);
                fonts.RecalculateWidthByInfo = true;
            }

            int width = unicode ? fonts.GetWidthUnicode(font, name) : fonts.GetWidthASCII(font, name);

            _renderedText = RenderedText.Create(
                name,
                hue,
                font,
                unicode,
                FontStyle.BlackBorder,
                TEXT_ALIGN_TYPE.TS_CENTER,
                width > NAME_MAX_WIDTH ? NAME_MAX_WIDTH : 0
            );

            if (isItem)
            {
                fonts.RecalculateWidthByInfo = false;
                fonts.SetUseHTML(false);
            }
        }

        protected override void CloseWithRightClick()
        {
            Entity entity = World.Get(LocalSerial);

            if (entity != null)
            {
                entity.ObjectHandlesStatus = ObjectHandlesStatus.CLOSED;
                entity.UpdateTextCoordsV();
            }

            base.CloseWithRightClick();
        }

        // Either side of the button there is nothing to click on but the world behind.
        public override bool Contains(int x, int y)
        {
            return base.Contains(x, y) && (_button.IsEmpty || y < _button.Y || _button.Contains(x, y));
        }

        private void DoDrag()
        {
            var delta = Mouse.Position - _lastLeftMousePositionDown;

            if (
                Math.Abs(delta.X) <= Constants.MIN_GUMP_DRAG_DISTANCE
                && Math.Abs(delta.Y) <= Constants.MIN_GUMP_DRAG_DISTANCE
            )
            {
                return;
            }

            _leftMouseIsDown = false;
            _positionLocked = false;

            Entity entity = World.Get(LocalSerial);

            if (entity is Mobile || entity is Item it && it.IsDamageable)
            {
                if (UIManager.IsDragging)
                {
                    return;
                }

                BaseHealthBarGump gump = UIManager.GetGump<BaseHealthBarGump>(LocalSerial);
                gump?.Dispose();

                if (entity == World.Player && ProfileManager.CurrentProfile.StatusGumpBarMutuallyExclusive)
                {
                    StatusGumpBase.GetStatusGump()?.Dispose();
                }

                if (ProfileManager.CurrentProfile.CustomBarsToggled)
                {
                    Rectangle rect = new Rectangle(
                        0,
                        0,
                        HealthBarGumpCustom.HPB_WIDTH,
                        HealthBarGumpCustom.HPB_HEIGHT_SINGLELINE
                    );

                    UIManager.Add(
                        gump = new HealthBarGumpCustom(World, entity)
                        {
                            X = Mouse.Position.X - (rect.Width >> 1),
                            Y = Mouse.Position.Y - (rect.Height >> 1)
                        }
                    );
                }
                else
                {
                    ref readonly var gumpInfo = ref Client.Game.UO.Gumps.GetGump(0x0804);

                    UIManager.Add(
                        gump = new HealthBarGump(World, entity)
                        {
                            X = Mouse.LClickPosition.X - (gumpInfo.UV.Width >> 1),
                            Y = Mouse.LClickPosition.Y - (gumpInfo.UV.Height >> 1)
                        }
                    );
                }

                UIManager.AttemptDragControl(gump, true);
            }
            else if (entity != null)
            {
                GameActions.PickUp(World, LocalSerial, 0, 0);

                //if (entity.Texture != null)
                //    GameActions.PickUp(LocalSerial, entity.Texture.Width >> 1, entity.Texture.Height >> 1);
                //else
                //    GameActions.PickUp(LocalSerial, 0, 0);
            }
        }

        protected override bool OnMouseDoubleClick(int x, int y, MouseButtonType button)
        {
            if (button == MouseButtonType.Left)
            {
                if (_button.Contains(x, y))
                {
                    return true;
                }

                if (SerialHelper.IsMobile(LocalSerial))
                {
                    if (World.Player.InWarMode)
                    {
                        GameActions.Attack(World, LocalSerial);
                    }
                    else
                    {
                        GameActions.DoubleClick(World, LocalSerial);
                    }
                }
                else
                {
                    if (!GameActions.OpenCorpse(World, LocalSerial))
                    {
                        GameActions.DoubleClick(World, LocalSerial);
                    }
                }

                return true;
            }

            return false;
        }

        protected override void OnMouseDown(int x, int y, MouseButtonType button)
        {
            if (button == MouseButtonType.Left)
            {
                _lastLeftMousePositionDown = Mouse.Position;
                _buttonPressed = _button.Contains(x, y);
                _leftMouseIsDown = !_buttonPressed;
            }

            base.OnMouseDown(x, y, button);
        }

        protected override void OnMouseUp(int x, int y, MouseButtonType button)
        {
            if (button == MouseButtonType.Left)
            {
                _leftMouseIsDown = false;

                bool buttonPressed = _buttonPressed;
                _buttonPressed = false;

                if (buttonPressed && !World.TargetManager.IsTargeting && !Client.Game.UO.GameCursor.ItemHold.Enabled)
                {
                    if (_button.Contains(x, y))
                    {
                        NameplateTools.Use(World, LocalSerial);
                    }

                    return;
                }

                if (!Client.Game.UO.GameCursor.ItemHold.Enabled)
                {
                    if (
                        UIManager.IsDragging
                        || Math.Max(Math.Abs(Mouse.LDragOffset.X), Math.Abs(Mouse.LDragOffset.Y))
                            >= 1
                    )
                    {
                        _positionLocked = false;

                        return;
                    }
                }

                if (World.TargetManager.IsTargeting)
                {
                    switch (World.TargetManager.TargetingState)
                    {
                        case CursorTarget.Position:
                        case CursorTarget.Object:
                        case CursorTarget.Grab:
                        case CursorTarget.SetGrabBag:
                        case CursorTarget.CallbackTarget:
                            World.TargetManager.Target(LocalSerial);
                            Mouse.LastLeftButtonClickTime = 0;

                            break;

                        case CursorTarget.SetTargetClientSide:
                            World.TargetManager.Target(LocalSerial);
                            Mouse.LastLeftButtonClickTime = 0;
                            UIManager.Add(new InspectorGump(World, World.Get(LocalSerial)));

                            break;

                        case CursorTarget.HueCommandTarget:
                            World.CommandManager.OnHueTarget(World.Get(LocalSerial));

                            break;
                    }
                }
                else
                {
                    if (
                        Client.Game.UO.GameCursor.ItemHold.Enabled
                        && !Client.Game.UO.GameCursor.ItemHold.IsFixedPosition
                    )
                    {
                        uint drop_container = 0xFFFF_FFFF;
                        bool can_drop = false;
                        ushort dropX = 0;
                        ushort dropY = 0;
                        sbyte dropZ = 0;

                        Entity obj = World.Get(LocalSerial);

                        if (obj != null)
                        {
                            can_drop = obj.Distance <= Constants.DRAG_ITEMS_DISTANCE;

                            if (can_drop)
                            {
                                if (obj is Item it && it.ItemData.IsContainer || obj is Mobile)
                                {
                                    dropX = 0xFFFF;
                                    dropY = 0xFFFF;
                                    dropZ = 0;
                                    drop_container = obj.Serial;
                                }
                                else if (
                                    obj is Item it2
                                    && (
                                        it2.ItemData.IsSurface
                                        || it2.ItemData.IsStackable
                                            && it2.DisplayedGraphic
                                                == Client.Game.UO.GameCursor.ItemHold.DisplayedGraphic
                                    )
                                )
                                {
                                    dropX = obj.X;
                                    dropY = obj.Y;
                                    dropZ = obj.Z;

                                    if (it2.ItemData.IsSurface)
                                    {
                                        dropZ += (sbyte)(
                                            it2.ItemData.Height == 0xFF ? 0 : it2.ItemData.Height
                                        );
                                    }
                                    else
                                    {
                                        drop_container = obj.Serial;
                                    }
                                }
                            }
                            else
                            {
                                Client.Game.Audio.PlaySound(0x0051);
                            }

                            if (can_drop)
                            {
                                if (drop_container == 0xFFFF_FFFF && dropX == 0 && dropY == 0)
                                {
                                    can_drop = false;
                                }

                                if (can_drop)
                                {
                                    GameActions.DropItem(
                                        Client.Game.UO.GameCursor.ItemHold.Serial,
                                        dropX,
                                        dropY,
                                        dropZ,
                                        drop_container
                                    );
                                }
                            }
                        }
                    }
                    else if (!World.DelayedObjectClickManager.IsEnabled)
                    {
                        World.DelayedObjectClickManager.Set(
                            LocalSerial,
                            Mouse.Position.X,
                            Mouse.Position.Y,
                            Time.Ticks + Mouse.MOUSE_DELAY_DOUBLE_CLICK
                        );
                    }
                }
            }

            base.OnMouseUp(x, y, button);
        }

        protected override void OnMouseOver(int x, int y)
        {
            if (_leftMouseIsDown)
            {
                DoDrag();
            }

            if (!_positionLocked && SerialHelper.IsMobile(LocalSerial))
            {
                Mobile m = World.Mobiles.Get(LocalSerial);

                if (m == null)
                {
                    Dispose();

                    return;
                }

                _positionLocked = true;

                Client.Game.UO.Animations.GetAnimationDimensions(
                    m.AnimIndex,
                    m.GetGraphicForAnimation(),
                    /*(byte) m.GetDirectionForAnimation()*/
                    0,
                    /*Mobile.GetGroupForAnimation(m, isParent:true)*/
                    0,
                    m.IsMounted,
                    /*(byte) m.AnimIndex*/
                    0,
                    out int centerX,
                    out int centerY,
                    out int width,
                    out int height
                );

                _lockedPosition.X = (int)(m.RealScreenPosition.X + m.Offset.X + 22);

                _lockedPosition.Y = (int)(
                    m.RealScreenPosition.Y
                    + (m.Offset.Y - m.Offset.Z)
                    - (height + centerY + 8)
                    + (
                        m.IsGargoyle && m.IsFlying
                            ? -22
                            : !m.IsMounted
                                ? 22
                                : 0
                    )
                );
            }

            base.OnMouseOver(x, y);
        }

        protected override void OnMouseExit(int x, int y)
        {
            _positionLocked = false;
            base.OnMouseExit(x, y);
        }

        public override void Update()
        {
            base.Update();

            Entity entity = World.Get(LocalSerial);

            if (
                entity == null
                || entity.IsDestroyed
                || entity.ObjectHandlesStatus == ObjectHandlesStatus.NONE
                || entity.ObjectHandlesStatus == ObjectHandlesStatus.CLOSED
            )
            {
                Dispose();
            }
        }

        public override bool AddToRenderLists(RenderLists renderLists, int x, int y, ref float layerDepthRef)
        {
            Entity entity = World.Get(LocalSerial);

            if (entity != null)
            {
                entity.NameplateHeight = 0;
                entity.NameplateText = null;
            }

            if (IsDisposed || !SetName())
            {
                return false;
            }

            if (SerialHelper.IsMobile(LocalSerial))
            {
                Mobile m = World.Mobiles.Get(LocalSerial);

                if (m == null)
                {
                    Dispose();

                    return false;
                }

                if (_positionLocked)
                {
                    x = _lockedPosition.X;
                    y = _lockedPosition.Y;
                }
                else
                {
                    Client.Game.UO.Animations.GetAnimationDimensions(
                        m.AnimIndex,
                        m.GetGraphicForAnimation(),
                        /*(byte) m.GetDirectionForAnimation()*/
                        0,
                        /*Mobile.GetGroupForAnimation(m, isParent:true)*/
                        0,
                        m.IsMounted,
                        /*(byte) m.AnimIndex*/
                        0,
                        out int centerX,
                        out int centerY,
                        out int width,
                        out int height
                    );

                    x = (int)(m.RealScreenPosition.X + m.Offset.X + 22);
                    y = (int)(
                        m.RealScreenPosition.Y
                        + (m.Offset.Y - m.Offset.Z)
                        - (height + centerY + 8)
                        + (
                            m.IsGargoyle && m.IsFlying
                                ? -22
                                : !m.IsMounted
                                    ? 22
                                    : 0
                        )
                    );
                }
            }
            else if (SerialHelper.IsItem(LocalSerial))
            {
                Item item = World.Items.Get(LocalSerial);

                if (item == null)
                {
                    Dispose();

                    return false;
                }

                var bounds = Client.Game.UO.Arts.GetRealArtBounds(item.Graphic);

                x = item.RealScreenPosition.X + (int)item.Offset.X + 22;
                y =
                    item.RealScreenPosition.Y
                    + (int)(item.Offset.Y - item.Offset.Z)
                    + 22
                    - (bounds.Height >> 1);
            }

            // It stands on the spot a click's name does, whose text ends where the head begins.
            Point p = Client.Game.Scene.Camera.WorldToScreen(new Point(x, y));
            x = p.X - (Width >> 1);
            y = p.Y - Height;

            var camera = Client.Game.Scene.Camera;
            x += camera.Bounds.X;
            y += camera.Bounds.Y;

            if (
                x < camera.Bounds.X
                || x + Width > camera.Bounds.Right
                || y < camera.Bounds.Y
                || y + Height > camera.Bounds.Bottom
            )
            {
                return false;
            }

            X = x;
            Y = y;
            entity.NameplateHeight = Height;
            entity.NameplateText = _renderedText.Text;

            float layerDepth = layerDepthRef;

            base.AddToRenderLists(renderLists, x, y, ref layerDepthRef);

            RenderedText text = _renderedText;
            int textX = x + ((Width - text.Width) >> 1);
            bool overButton = MouseIsOver && _button.Contains(Mouse.Position.X - x, Mouse.Position.Y - y);
            ushort hover = MouseIsOver && !overButton ? HOVER_HUE : (ushort)0;
            bool inReach = !_button.IsEmpty && NameplateTools.InReach(entity);

            SetHoverText(entity, overButton, inReach);

            renderLists.AddGumpNoAtlas(
                batcher => text.Draw(batcher, textX, y, layerDepth + CHILD_LAYER_INCREMENT, 1f, hover)
            );

            // Until the server has said how much health there is, an empty bar would only look like none.
            if (_showHpBar && entity is Mobile mobile && mobile.HitsMax > 0)
            {
                AddBar(renderLists, mobile, y + text.Height, layerDepth + CHILD_LAYER_INCREMENT);
            }

            if (!_button.IsEmpty)
            {
                AddButton(renderLists, inReach, overButton, layerDepth + CHILD_LAYER_INCREMENT);
            }

            return true;
        }

        /// <summary>
        /// Says what the button does while the mouse is on it, and what the thing itself is anywhere else.
        /// </summary>
        private void SetHoverText(Entity entity, bool overButton, bool inReach)
        {
            if (!overButton)
            {
                if (Tooltip is string)
                {
                    SetTooltip(entity);
                }

                return;
            }

            string text = inReach ? _buttonText : _buttonText + " (too far away)";

            if (Tooltip as string != text)
            {
                SetTooltip(text);
            }
        }

        private void AddButton(RenderLists renderLists, bool inReach, bool hovered, float layerDepth)
        {
            ref readonly var back = ref Client.Game.UO.Gumps.GetGump(hovered && inReach ? BUTTON_HOVER : BUTTON);
            ref readonly var art = ref Client.Game.UO.Arts.GetArt(_buttonArt);

            if (back.Texture == null || art.Texture == null)
            {
                return;
            }

            Texture2D backTexture = back.Texture, texture = art.Texture;
            Rectangle backUV = back.UV;
            Rectangle backPlace = new Rectangle(X + _button.X, Y + _button.Y, _button.Width, _button.Height);
            Rectangle bounds = Client.Game.UO.Arts.GetRealArtBounds(_buttonArt);
            Rectangle uv = new Rectangle(art.UV.X + bounds.X, art.UV.Y + bounds.Y, bounds.Width, bounds.Height);
            int width = (int)MathF.Round(bounds.Width * _buttonArtScale);
            int height = (int)MathF.Round(bounds.Height * _buttonArtScale);
            Rectangle place = new Rectangle(
                backPlace.X + ((backPlace.Width - width) >> 1),
                backPlace.Y + ((backPlace.Height - height) >> 1),
                width,
                height
            );
            ushort hue = inReach ? (ushort)0 : OUT_OF_REACH_HUE;
            Vector3 backHue = ShaderHueTranslator.GetHueVector(hue, false, inReach ? 1f : OUT_OF_REACH_ALPHA);
            Vector3 artHue = ShaderHueTranslator.GetHueVector(hue);

            renderLists.AddGumpWithAtlas(
                batcher =>
                {
                    batcher.Draw(backTexture, backPlace, backUV, backHue, layerDepth);
                    batcher.Draw(texture, place, uv, artHue, layerDepth + CHILD_LAYER_INCREMENT);

                    return true;
                }
            );
        }

        private void AddBar(RenderLists renderLists, Mobile mobile, int y, float layerDepth)
        {
            ref readonly var empty = ref Client.Game.UO.Gumps.GetGump(BAR_EMPTY);
            ref readonly var filled = ref Client.Game.UO.Gumps.GetGump(
                mobile.IsPoisoned ? BAR_POISONED : mobile.IsYellowHits ? BAR_YELLOW : BAR_BLUE
            );

            if (empty.Texture == null || filled.Texture == null)
            {
                return;
            }

            Texture2D emptyTexture = empty.Texture, filledTexture = filled.Texture;
            Rectangle emptyUV = empty.UV, filledUV = filled.UV;
            int x = X + ((Width - emptyUV.Width) >> 1);
            Vector3 hueVector = ShaderHueTranslator.GetHueVector(0);

            filledUV.Width = filledUV.Width * mobile.HitsPercentage / 100;

            renderLists.AddGumpWithAtlas(
                batcher =>
                {
                    batcher.Draw(emptyTexture, new Vector2(x, y), emptyUV, hueVector, layerDepth);

                    if (filledUV.Width > 0)
                    {
                        batcher.Draw(filledTexture, new Vector2(x, y), filledUV, hueVector, layerDepth + CHILD_LAYER_INCREMENT);
                    }

                    return true;
                }
            );
        }

        public override void Dispose()
        {
            _renderedText?.Destroy();

            Entity entity = World.Get(LocalSerial);

            if (entity != null)
            {
                entity.NameplateHeight = 0;
                entity.NameplateText = null;
            }

            base.Dispose();
        }
    }
}
