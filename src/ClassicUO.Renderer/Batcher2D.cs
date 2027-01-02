// SPDX-License-Identifier: BSD-2-Clause

using ClassicUO.Renderer.Effects;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ClassicUO.Renderer
{
    public sealed unsafe class UltimaBatcher2D : IDisposable
    {
        private static readonly float[] _cornerOffsetX = new float[] { 0.0f, 1.0f, 0.0f, 1.0f };
        private static readonly float[] _cornerOffsetY = new float[] { 0.0f, 0.0f, 1.0f, 1.0f };

        private const int MAX_SPRITES = 0x800;
        private const int MAX_VERTICES = MAX_SPRITES * 4;
        private const int MAX_INDICES = MAX_SPRITES * 6;
        private BlendState _blendState;
        private int _currentBufferPosition;

        private Effect _customEffect;

        private readonly IndexBuffer _indexBuffer;
        private int _numSprites;
        private Matrix _projectionMatrix = new Matrix
        (
            0f, //(float)( 2.0 / (double)viewport.Width ) is the actual value we will use
            0.0f,
            0.0f,
            0.0f,
            0.0f,
            0f, //(float)( -2.0 / (double)viewport.Height ) is the actual value we will use
            0.0f,
            0.0f,
            0.0f,
            0.0f,
            1.0f,
            0.0f,
            -1.0f,
            1.0f,
            0.0f,
            1.0f
        );
        private readonly RasterizerState _rasterizerState;
        private SamplerState _sampler;
        private bool _started;
        private DepthStencilState _stencil;
        private Matrix _transformMatrix;
        private readonly DynamicVertexBuffer _vertexBuffer;
        private DynamicIndexBuffer _dynamicIndexBuffer;
        private readonly BasicUOEffect _basicUOEffect;
        private Texture2D[] _textureInfo;
        private PositionNormalTextureColor4[] _vertexInfo;


        public UltimaBatcher2D(GraphicsDevice device)
        {
            GraphicsDevice = device;

            _textureInfo = new Texture2D[MAX_SPRITES];
            _vertexInfo = new PositionNormalTextureColor4[MAX_SPRITES];
            _vertexBuffer = new DynamicVertexBuffer(GraphicsDevice, typeof(PositionNormalTextureColor4), MAX_VERTICES, BufferUsage.WriteOnly);
            _indexBuffer = new IndexBuffer(GraphicsDevice, IndexElementSize.SixteenBits, MAX_INDICES, BufferUsage.WriteOnly);
            _indexBuffer.SetData(GenerateIndexArray());

            _blendState = BlendState.AlphaBlend;
            _sampler = SamplerState.PointClamp;
            _rasterizerState = new RasterizerState
            {
                CullMode = CullMode.CullCounterClockwiseFace,
                FillMode = FillMode.Solid,
                DepthBias = 0,
                MultiSampleAntiAlias = true,
                ScissorTestEnable = true,
                SlopeScaleDepthBias = 0,
            };

            _stencil = Stencil;

            _basicUOEffect = new BasicUOEffect(device);
        }


        private Matrix TransformMatrix => _transformMatrix;


        private DepthStencilState Stencil { get; } = new DepthStencilState
        {
            StencilEnable = false,
            DepthBufferEnable = false,
            StencilFunction = CompareFunction.NotEqual,
            ReferenceStencil = -1,
            StencilMask = -1,
            StencilFail = StencilOperation.Keep,
            StencilDepthBufferFail = StencilOperation.Keep,
            StencilPass = StencilOperation.Keep
        };

        public GraphicsDevice GraphicsDevice { get; }

        public int TextureSwitches, FlushesDone;
        private bool _worldOffsetActive;



        public void Dispose()
        {
            _vertexInfo = null;
            _flat?.Dispose();
            _basicUOEffect?.Dispose();
            _vertexBuffer.Dispose();
            _indexBuffer.Dispose();
        }


        public void SetBrightlight(float f)
        {
            _basicUOEffect.Brighlight.SetValue(f);
        }

        /// <param name="under">How many pixels under the middle of the target it is.</param>
        public void SetCircleOfTransparencyRadius(float radius, float under = 0f)
        {
            _basicUOEffect.CircleOfTransparencyRadius.SetValue(radius);
            _basicUOEffect.CircleOfTransparencyUnder?.SetValue(under);
        }

        private WorldAnchor _anchor;
        private bool _relief;
        private Texture2D _flat;

        /// <summary>
        /// From now on surfaces lean as the relief of their art says, <paramref name="strength"/> times as
        /// steep (see <see cref="TextureAtlas"/>), in the directions the world pass writes. 0 for flat.
        /// </summary>
        public void SetRelief(float strength)
        {
            Flush();
            _relief = strength > 0f;
            _basicUOEffect.ReliefStrength?.SetValue(strength);
            GraphicsDevice.Textures[RELIEF_SLOT] = null;

            if (_relief && _flat == null)
            {
                _flat = new Texture2D(GraphicsDevice, 1, 1, false, SurfaceFormat.NormalizedByte2);
                _flat.SetData(new Microsoft.Xna.Framework.Graphics.PackedVector.NormalizedByte2[1]);
            }
        }

        /// <summary>
        /// The height floors and roofs are cut away from, for the chimneys going up through them (see
        /// <see cref="WorldAnchor.Chimney"/>), or <see cref="float.MaxValue"/> when nothing is.
        /// </summary>
        public void SetCutZ(float z, float land = float.MaxValue)
        {
            Flush();
            _basicUOEffect.CutZ?.SetValue(Math.Min(z, 10000f));
            _basicUOEffect.CutLand?.SetValue(Math.Min(land, 10000f));
        }

        /// <summary>
        /// Whether snow lies on the world (<see cref="Lighting.WorldLightRenderer.DrawSnow"/>): then what turns
        /// see-through loses it bit by bit, and what is behind shows.
        /// </summary>
        public void SetSnowFades(bool on)
        {
            Flush();
            _basicUOEffect.SnowFades?.SetValue(on ? 1f : 0f);
        }

        /// <summary>How far snow has rounded off the land that says how it is to be (<see cref="DrawStretchedLand"/>), 0..1.</summary>
        public void SetSnowRounds(float amount)
        {
            Flush();
            _basicUOEffect.SnowRounds?.SetValue(amount);
        }

        /// <summary>The wind trees sway in (<see cref="DrawSwaying"/>).</summary>
        /// <param name="turn">Where in its round all movement is, as an angle.</param>
        /// <param name="strength">How strong it blows; 0 keeps them still.</param>
        /// <param name="leaves">How far leaves move in it by themselves, in pixels.</param>
        public void SetWind(float turn, float strength, float leaves)
        {
            Flush();
            _basicUOEffect.Wind?.SetValue(new Vector3(turn, strength, leaves));
        }

        /// <summary>
        /// Draws a tree, or a part of one, that sways in the wind (<see cref="SetWind"/>). The pixel shader moves it: here
        /// its sprite only gets wider by as much as it may lean, and each corner gets how it sways.
        /// </summary>
        /// <param name="tilt">How far its top is aside besides, as it is shaken, in pixels.</param>
        public void DrawSwaying(Texture2D texture, Vector2 position, Rectangle source, Vector3 color, float layerDepth, in Sway sway, float tilt = 0f)
        {
            // The shader knows how large the pages of the art are.
            if (texture.Width != SWAY_PAGE || texture.Height != SWAY_PAGE || source.Width > Sway.MOST_WIDTH || source.Height > Sway.MOST_HEIGHT)
            {
                Draw(texture, position, source, color, 0f, Vector2.Zero, Vector2.One, SpriteEffects.None, layerDepth);
                Tilt(tilt);

                return;
            }

            Rectangle around = Sway.Around(source, sway.Aside);
            Draw(texture, position + new Vector2(around.X - source.X, around.Y - source.Y), around, color, 0f, Vector2.Zero, Vector2.One, SpriteEffects.None, layerDepth);

            ref PositionNormalTextureColor4 v = ref _vertexInfo[_numSprites - 1];
            Span<Vector3> normals = stackalloc Vector3[4];
            sway.Pack(source.Width, source.Height, normals, out float z);
            (v.Normal0, v.Normal1, v.Normal2, v.Normal3) = (normals[0], normals[1], normals[2], normals[3]);
            v.TextureCoordinate0.Z = v.TextureCoordinate1.Z = v.TextureCoordinate2.Z = v.TextureCoordinate3.Z = z;
            Tilt(tilt);
        }

        // The last sprite's top goes aside, and its foot stays.
        private void Tilt(float by)
        {
            if (by != 0f && _numSprites > 0)
            {
                ref PositionNormalTextureColor4 v = ref _vertexInfo[_numSprites - 1];
                v.Position0.X += by;
                v.Position1.X += by;
            }
        }

        private const int SWAY_PAGE = 4096; // as in IsometricWorld.fx

        private const int RELIEF_SLOT = 8, SUN_SLOT = 9;

        /// <summary>
        /// What the sun is kept off by from now on (<see cref="Lighting.WorldLightRenderer.SunMap"/> and its
        /// view), for the shadows of characters: they end where another shadow lies. Null for nothing.
        /// Set after <see cref="SetWorldGrid"/>, whose <paramref name="centre"/> it needs.
        /// </summary>
        public void SetSunShade(Texture2D sunMap, in Lighting.SunView view, Vector2 centre, float softness)
        {
            Flush();
            _basicUOEffect.UseSunMap?.SetValue(sunMap != null ? 1f : 0f);
            GraphicsDevice.Textures[SUN_SLOT] = sunMap;

            if (sunMap == null)
            {
                return;
            }

            GraphicsDevice.SamplerStates[SUN_SLOT] = SamplerState.PointClamp;
            _basicUOEffect.SunRight?.SetValue(view.Right);
            _basicUOEffect.SunUp?.SetValue(view.Up);
            _basicUOEffect.SunToward?.SetValue(view.Toward);
            _basicUOEffect.SunCentre?.SetValue(view.Centre + new Vector3(view.Origin - centre, 0f));
            _basicUOEffect.SunExtent?.SetValue(view.Extent);
            _basicUOEffect.SunRange?.SetValue(view.Range);
            _basicUOEffect.SunTexel?.SetValue(1f / sunMap.Width);
            _basicUOEffect.SunSoftness?.SetValue(softness);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void BindRelief(Texture texture)
        {
            if (_relief)
            {
                GraphicsDevice.Textures[RELIEF_SLOT] = texture?.Tag as Texture2D ?? _flat;
            }
        }

        /// <summary>
        /// The world tile that world positions written by the world pass, and the light pass's wall
        /// grid of <paramref name="gridSize"/> tiles a side, are centred on. Set before drawing the world.
        /// </summary>
        public void SetWorldGrid(Vector2 centre, float gridSize)
        {
            Flush();
            _basicUOEffect.GridCentre.SetValue(centre);
            _basicUOEffect.GridSize.SetValue(gridSize);
        }

        /// <summary>
        /// Draws lights (sprites anchored with <see cref="WorldAnchorMode.Light"/>) dimmed by the walls
        /// between each light and the world under each pixel, see <see cref="Lighting.LightOcclusion"/>.
        /// Pass null to draw normally again.
        /// </summary>
        public void SetLightOcclusion(Lighting.LightOcclusion occlusion)
        {
            Flush();
            bool on = occlusion != null && occlusion.IsComplete;

            if (on)
            {
                _basicUOEffect.ShadowFill?.SetValue(occlusion.ShadowFill);
                _basicUOEffect.ShadowSoftness?.SetValue(occlusion.ShadowSoftness);
                _basicUOEffect.LightShape?.SetValue(occlusion.Shape);
                _basicUOEffect.UseWet?.SetValue(occlusion.Wet != null ? 1f : 0f);
                occlusion.Bind(GraphicsDevice);
            }
            else
            {
                Lighting.LightOcclusion.Unbind(GraphicsDevice);
            }

            _basicUOEffect.UseLightTechnique(on, on && occlusion.Shaped);
        }

        // What stands behind a light rises further on screen than it is away: up to the square root
        // of two times as far. A little more, for a light moved to the front of its wall.
        private const float WORLD_LIGHT_TALL = 1.5f;

        /// <summary>
        /// Draws the light sprite at <paramref name="uv"/> over the world around the light anchored with
        /// <see cref="SetWorldAnchor"/>, whose ground point is drawn at <paramref name="centre"/>: each
        /// pixel reads the sprite as far out as the world there is from the light. For
        /// <see cref="SetLightOcclusion"/> with a shaped occlusion. <paramref name="scale"/> widens the light.
        /// </summary>
        public void DrawWorldLight(Texture2D texture, Vector2 centre, Rectangle uv, Vector3 hue, float scale = 1f)
        {
            EnsureSize();

            ref PositionNormalTextureColor4 vertex = ref _vertexInfo[_numSprites];
            float halfWidth = uv.Width * 0.5f * scale;
            float halfHeight = uv.Height * 0.5f * scale;
            float tall = halfHeight * WORLD_LIGHT_TALL;

            vertex.Position0 = new Vector3(centre.X - halfWidth, centre.Y - tall, 0f);
            vertex.Position1 = new Vector3(centre.X + halfWidth, centre.Y - tall, 0f);
            vertex.Position2 = new Vector3(centre.X - halfWidth, centre.Y + tall, 0f);
            vertex.Position3 = new Vector3(centre.X + halfWidth, centre.Y + tall, 0f);

            // See PixelShader_WorldLight: the sprite's middle and size, the same at every corner.
            vertex.Normal0 = vertex.Normal1 = vertex.Normal2 = vertex.Normal3 = new Vector3
            (
                (uv.X + uv.Width * 0.5f) / texture.Width,
                (uv.Y + uv.Height * 0.5f) / texture.Height,
                1f / (texture.Width * scale)
            );
            vertex.TextureCoordinate0 = vertex.TextureCoordinate1 = vertex.TextureCoordinate2 = vertex.TextureCoordinate3 =
                new Vector3(0f, 0f, MathF.Floor(halfWidth) + 4096f * MathF.Floor(halfHeight));
            vertex.Hue0 = vertex.Hue1 = vertex.Hue2 = vertex.Hue3 = hue;

            ApplyAnchor(ref vertex);
            PushSprite(texture);
        }

        /// <summary>
        /// Where the sprites drawn from now on stand in the world (see <see cref="WorldAnchor"/>);
        /// each vertex gets its world position from it. Does not flush: it only changes vertex data.
        /// </summary>
        public void SetWorldAnchor(in WorldAnchor anchor)
        {
            _anchor = anchor;
        }

        /// <summary>Where the sprites drawn now stand in the world.</summary>
        public WorldAnchor Anchor => _anchor;

        /// <summary>Sprites drawn from now on have no world position.</summary>
        public void ClearWorldAnchor()
        {
            _anchor = default;
        }

        private BodyLook _body;

        /// <summary>The sprites drawn from now on are a character with this much snow and wet on it, until <see cref="ClearBody"/>.</summary>
        public void SetBody(in BodyLook body) => _body = body;

        public void ClearBody() => _body = default;

        // Each corner gets where it is from the feet, and how the character looks.
        private void ApplyBody(ref PositionNormalTextureColor4 v)
        {
            Vector2 feet = _body.Feet;
            v.Normal0 = new Vector3(v.Position0.X - feet.X, feet.Y - v.Position0.Y, _body.Code);
            v.Normal1 = new Vector3(v.Position1.X - feet.X, feet.Y - v.Position1.Y, _body.Code);
            v.Normal2 = new Vector3(v.Position2.X - feet.X, feet.Y - v.Position2.Y, _body.Code);
            v.Normal3 = new Vector3(v.Position3.X - feet.X, feet.Y - v.Position3.Y, _body.Code);
            v.TextureCoordinate0.Z = v.TextureCoordinate1.Z = v.TextureCoordinate2.Z = v.TextureCoordinate3.Z = _body.Look;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void ApplyAnchor(ref PositionNormalTextureColor4 v)
        {
            if (_body.Shown)
            {
                ApplyBody(ref v);
            }

            if (_anchor.Mode == WorldAnchorMode.None)
            {
                v.World0 = v.World1 = v.World2 = v.World3 = Vector4.Zero;

                return;
            }

            v.World0 = _anchor.At(v.Position0.X, v.Position0.Y);
            v.World1 = _anchor.At(v.Position1.X, v.Position1.Y);
            v.World2 = _anchor.At(v.Position2.X, v.Position2.Y);
            v.World3 = _anchor.At(v.Position3.X, v.Position3.Y);
        }

        public void DrawString(SpriteFont spriteFont, ReadOnlySpan<char> text, int x, int y, Vector3 color, float layerDepth)
            => DrawString(spriteFont, text, new Vector2(x, y), color, layerDepth);

        public void DrawString(SpriteFont spriteFont, ReadOnlySpan<char> text, Vector2 position, Vector3 color, float layerDepth)
        {
            if (text.IsEmpty)
            {
                return;
            }

            EnsureSize();

            Texture2D textureValue = spriteFont.Texture;
            List<Rectangle> glyphData = spriteFont.GlyphData;
            List<Rectangle> croppingData = spriteFont.CroppingData;
            List<Vector3> kerning = spriteFont.Kerning;
            List<char> characterMap = spriteFont.CharacterMap;

            Vector2 curOffset = Vector2.Zero;
            bool firstInLine = true;

            Vector2 baseOffset = Vector2.Zero;
            float axisDirX = 1;
            float axisDirY = 1;

            foreach (char c in text)
            {
                // Special characters
                if (c == '\r')
                {
                    continue;
                }

                if (c == '\n')
                {
                    curOffset.X = 0.0f;
                    curOffset.Y += spriteFont.LineSpacing;
                    firstInLine = true;

                    continue;
                }

                /* Get the List index from the character map, defaulting to the
				 * DefaultCharacter if it's set.
				 */
                int index = characterMap.IndexOf(c);

                if (index == -1)
                {
                    if (!spriteFont.DefaultCharacter.HasValue)
                    {
                        index = characterMap.IndexOf('?');
                        //throw new ArgumentException(
                        //                            "Text contains characters that cannot be" +
                        //                            " resolved by this SpriteFont.",
                        //                            "text"
                        //                           );
                    }
                    else
                    {
                        index = characterMap.IndexOf(spriteFont.DefaultCharacter.Value);
                    }
                }

                /* For the first character in a line, always push the width
				 * rightward, even if the kerning pushes the character to the
				 * left.
				 */
                Vector3 cKern = kerning[index];

                if (firstInLine)
                {
                    curOffset.X += Math.Abs(cKern.X);
                    firstInLine = false;
                }
                else
                {
                    curOffset.X += spriteFont.Spacing + cKern.X;
                }

                // Calculate the character origin
                Rectangle cCrop = croppingData[index];
                Rectangle cGlyph = glyphData[index];

                float offsetX = baseOffset.X + (curOffset.X + cCrop.X) * axisDirX;
                float offsetY = baseOffset.Y + (curOffset.Y + cCrop.Y) * axisDirY;

                var pos = new Vector2(offsetX, offsetY);
                Draw
                (
                    textureValue,
                    position + pos,
                    cGlyph,
                    color,
                    layerDepth
                );

                curOffset.X += cKern.Y + cKern.Z;
            }
        }

        // ==========================
        // === UO drawing methods ===
        // ==========================
        public struct YOffsets
        {
            public int Top;
            public int Right;
            public int Left;
            public int Bottom;
        }

        public void DrawStretchedLand
        (
            Texture2D texture,
            Vector2 position,
            Rectangle sourceRect,
            ref YOffsets yOffsets,
            ref Vector3 normalTop,
            ref Vector3 normalRight,
            ref Vector3 normalLeft,
            ref Vector3 normalBottom,
            Vector3 hue,
            float depth,
            Vector4 rounding = default
        )
        {
            EnsureSize();

            ref PositionNormalTextureColor4 vertex = ref _vertexInfo[_numSprites];

            // we need to apply an offset to the texture
            CalculateHalfPixelUVs(sourceRect, texture.Width, texture.Height,
                out float sourceX, out float sourceY, out float sourceW, out float sourceH);

            vertex.TextureCoordinate0.X = (_cornerOffsetX[0] * sourceW) + sourceX;
            vertex.TextureCoordinate0.Y = (_cornerOffsetY[0] * sourceH) + sourceY;
            vertex.TextureCoordinate1.X = (_cornerOffsetX[1] * sourceW) + sourceX;
            vertex.TextureCoordinate1.Y = (_cornerOffsetY[1] * sourceH) + sourceY;
            vertex.TextureCoordinate2.X = (_cornerOffsetX[2] * sourceW) + sourceX;
            vertex.TextureCoordinate2.Y = (_cornerOffsetY[2] * sourceH) + sourceY;
            vertex.TextureCoordinate3.X = (_cornerOffsetX[3] * sourceW) + sourceX;
            vertex.TextureCoordinate3.Y = (_cornerOffsetY[3] * sourceH) + sourceY;
            vertex.TextureCoordinate0.Z = rounding.X;
            vertex.TextureCoordinate1.Z = rounding.Y;
            vertex.TextureCoordinate2.Z = rounding.Z;
            vertex.TextureCoordinate3.Z = rounding.W;

            vertex.Normal0 = normalTop;
            vertex.Normal1 = normalRight;
            vertex.Normal2 = normalLeft;
            vertex.Normal3 = normalBottom;

            // Top
            vertex.Position0.X = position.X + 22;
            vertex.Position0.Y = position.Y - yOffsets.Top;

            // Right
            vertex.Position1.X = position.X + 44;
            vertex.Position1.Y = position.Y + (22 - yOffsets.Right);

            // Left
            vertex.Position2.X = position.X;
            vertex.Position2.Y = position.Y + (22 - yOffsets.Left);

            // Bottom
            vertex.Position3.X = position.X + 22;
            vertex.Position3.Y = position.Y + (44 - yOffsets.Bottom);


            vertex.Position0.Z = depth;
            vertex.Position1.Z = depth;
            vertex.Position2.Z = depth;
            vertex.Position3.Z = depth;

            vertex.Hue0 = vertex.Hue1 = vertex.Hue2 = vertex.Hue3 = hue;

            ApplyAnchor(ref vertex);
            PushSprite(texture);
        }

        /// <summary>
        /// Draws one textured triangle: positions in pixels, texture coordinates normalized (0..1),
        /// one depth. Either winding is accepted.
        /// </summary>
        public void DrawTriangle
        (
            Texture2D texture,
            Vector2 p0,
            Vector2 p1,
            Vector2 p2,
            Vector2 t0,
            Vector2 t1,
            Vector2 t2,
            Vector3 hue,
            float depth
        )
        {
            // Sprites wind top-left, top-right, bottom-left; the other winding is culled.
            if ((p1.X - p0.X) * (p2.Y - p0.Y) - (p1.Y - p0.Y) * (p2.X - p0.X) < 0f)
            {
                (p1, p2) = (p2, p1);
                (t1, t2) = (t2, t1);
            }

            EnsureSize();

            ref PositionNormalTextureColor4 vertex = ref _vertexInfo[_numSprites];

            // A quad whose second triangle (1, 3, 2) is empty.
            vertex.Position0 = new Vector3(p0, depth);
            vertex.Position1 = new Vector3(p1, depth);
            vertex.Position2 = new Vector3(p2, depth);
            vertex.Position3 = new Vector3(p2, depth);

            vertex.TextureCoordinate0 = new Vector3(t0, 0f);
            vertex.TextureCoordinate1 = new Vector3(t1, 0f);
            vertex.TextureCoordinate2 = new Vector3(t2, 0f);
            vertex.TextureCoordinate3 = new Vector3(t2, 0f);

            SetDefaultNormals(ref vertex);

            vertex.Hue0 = vertex.Hue1 = vertex.Hue2 = vertex.Hue3 = hue;

            ApplyAnchor(ref vertex);
            PushSprite(texture);
        }

        public void DrawShadow(Texture2D texture, Vector2 position, Rectangle sourceRect, bool flip, float depth)
            => DrawShadow(texture, position, sourceRect, flip, depth, new Vector2(0.5f, -0.5f), 1f);

        public void DrawShadow(Texture2D texture, Vector2 position, Rectangle sourceRect, bool flip, float depth, Vector2 shear, float opacity)
            => DrawShadow(texture, position, sourceRect, flip, depth, shear, opacity, opacity, Vector2.Zero, 0f, Vector2.UnitX, position.X, depth);

        /// <summary>
        /// The sprite's shadow on the ground: its foot line stays, and its top falls
        /// <paramref name="shear"/> times the sprite's height away (screen pixels; up and right is the
        /// classic (0.5, -0.5)). <paramref name="opacity"/> scales the shadow's darkness at the feet,
        /// 0..1, and <paramref name="tipOpacity"/> at its top, which also moves by <paramref name="tipOffset"/>.
        /// <paramref name="sun"/> is the share of it (0..1) left out where the sun is already kept off the
        /// ground, see <see cref="SetSunShade"/>. <paramref name="across"/> is the way it is wide (unit
        /// length, (1, 0) for the sprite's own foot line), turned about <paramref name="pivotX"/>, and
        /// <paramref name="tipDepth"/> the depth of its top.
        /// </summary>
        public void DrawShadow(Texture2D texture, Vector2 position, Rectangle sourceRect, bool flip, float depth, Vector2 shear, float opacity, float tipOpacity, Vector2 tipOffset, float sun, Vector2 across, float pivotX, float tipDepth)
        {
            float width = sourceRect.Width;
            float height = sourceRect.Height;
            float footY = position.Y + height - 10;

            EnsureSize();

            ref PositionNormalTextureColor4 vertex = ref _vertexInfo[_numSprites];

            var pivot = new Vector2(pivotX, footY);
            Vector2 left = pivot + across * (position.X - pivotX);
            Vector2 right = pivot + across * (position.X + width - pivotX);
            Vector2 tip = shear * height + tipOffset;

            // Falling the other way its corners would go round backwards, and back faces are not drawn.
            if (across.X * shear.Y - across.Y * shear.X > 0f)
            {
                (left, right) = (right, left);
                flip = !flip;
            }

            vertex.Position0.X = left.X + tip.X;
            vertex.Position0.Y = left.Y + tip.Y;

            vertex.Position1.X = right.X + tip.X;
            vertex.Position1.Y = right.Y + tip.Y;

            vertex.Position2.X = left.X;
            vertex.Position2.Y = left.Y;

            vertex.Position3.X = right.X;
            vertex.Position3.Y = right.Y;

            vertex.Position0.Z = tipDepth;
            vertex.Position1.Z = tipDepth;
            vertex.Position2.Z = depth;
            vertex.Position3.Z = depth;


            CalculateHalfPixelUVs(sourceRect, texture.Width, texture.Height,
                out float sourceX, out float sourceY, out float sourceW, out float sourceH);

            byte effects = (byte)((flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None) & (SpriteEffects)0x03);

            vertex.TextureCoordinate0.X = (_cornerOffsetX[0 ^ effects] * sourceW) + sourceX;
            vertex.TextureCoordinate0.Y = (_cornerOffsetY[0 ^ effects] * sourceH) + sourceY;
            vertex.TextureCoordinate1.X = (_cornerOffsetX[1 ^ effects] * sourceW) + sourceX;
            vertex.TextureCoordinate1.Y = (_cornerOffsetY[1 ^ effects] * sourceH) + sourceY;
            vertex.TextureCoordinate2.X = (_cornerOffsetX[2 ^ effects] * sourceW) + sourceX;
            vertex.TextureCoordinate2.Y = (_cornerOffsetY[2 ^ effects] * sourceH) + sourceY;
            vertex.TextureCoordinate3.X = (_cornerOffsetX[3 ^ effects] * sourceW) + sourceX;
            vertex.TextureCoordinate3.Y = (_cornerOffsetY[3 ^ effects] * sourceH) + sourceY;
            vertex.TextureCoordinate0.Z = 0;
            vertex.TextureCoordinate1.Z = 0;
            vertex.TextureCoordinate2.Z = 0;
            vertex.TextureCoordinate3.Z = 0;

            SetDefaultNormals(ref vertex);

            vertex.Hue0.X = vertex.Hue1.X = vertex.Hue2.X = vertex.Hue3.X = 0;
            vertex.Hue0.Y = vertex.Hue1.Y = vertex.Hue2.Y = vertex.Hue3.Y = ShaderHueTranslator.SHADER_SHADOW;
            vertex.Hue0.Z = vertex.Hue1.Z = Math.Clamp(tipOpacity, 0f, 1f);
            vertex.Hue2.Z = vertex.Hue3.Z = Math.Clamp(opacity, 0f, 1f);

            // A shadow lies on the ground: the light pass keeps the ground's world positions, and its
            // own are only for finding what shades the ground already.
            WorldAnchor standing = _anchor;

            if (sun > 0f && _anchor.Mode != WorldAnchorMode.None)
            {
                _anchor = new WorldAnchor(WorldAnchorMode.Ground, _anchor.X, _anchor.Y, _anchor.Z, _anchor.ScreenX, _anchor.ScreenY);
                vertex.Hue0.X = vertex.Hue1.X = vertex.Hue2.X = vertex.Hue3.X = Math.Min(sun, 1f);
            }
            else
            {
                _anchor = default;
            }

            ApplyAnchor(ref vertex);
            _anchor = standing;
            PushSprite(texture);
        }

        /// <summary>
        /// A soft shadow on the ground: the whole of <paramref name="texture"/> (its alpha is the
        /// shadow) stretched to <paramref name="size"/> around <paramref name="centre"/>, as dark as
        /// <paramref name="opacity"/> (0..1, 1 the classic shadow's darkness).
        /// </summary>
        public void DrawShadowBlob(Texture2D texture, Vector2 centre, Vector2 size, float opacity, float depth)
        {
            EnsureSize();

            ref PositionNormalTextureColor4 vertex = ref _vertexInfo[_numSprites];

            float left = centre.X - size.X * 0.5f, right = centre.X + size.X * 0.5f;
            float top = centre.Y - size.Y * 0.5f, bottom = centre.Y + size.Y * 0.5f;

            vertex.Position0.X = left;
            vertex.Position0.Y = top;
            vertex.Position1.X = right;
            vertex.Position1.Y = top;
            vertex.Position2.X = left;
            vertex.Position2.Y = bottom;
            vertex.Position3.X = right;
            vertex.Position3.Y = bottom;
            vertex.Position0.Z = vertex.Position1.Z = vertex.Position2.Z = vertex.Position3.Z = depth;

            vertex.TextureCoordinate0 = new Vector3(0f, 0f, 0f);
            vertex.TextureCoordinate1 = new Vector3(1f, 0f, 0f);
            vertex.TextureCoordinate2 = new Vector3(0f, 1f, 0f);
            vertex.TextureCoordinate3 = new Vector3(1f, 1f, 0f);

            SetDefaultNormals(ref vertex);

            vertex.Hue0.X = vertex.Hue1.X = vertex.Hue2.X = vertex.Hue3.X = 0;
            vertex.Hue0.Y = vertex.Hue1.Y = vertex.Hue2.Y = vertex.Hue3.Y = ShaderHueTranslator.SHADER_SHADOW;
            vertex.Hue0.Z = vertex.Hue1.Z = vertex.Hue2.Z = vertex.Hue3.Z = Math.Clamp(opacity, 0f, 1f);

            vertex.World0 = vertex.World1 = vertex.World2 = vertex.World3 = Vector4.Zero;
            PushSprite(texture);
        }

        public void DrawCharacterSitted
        (
            Texture2D texture,
            Vector2 position,
            Rectangle sourceRect,
            Vector3 mod,
            Vector3 hue,
            bool flip,
            float depth
        )
        {
            EnsureSize();

            float h03 = sourceRect.Height * mod.X;
            float h06 = sourceRect.Height * mod.Y;
            float h09 = sourceRect.Height * mod.Z;

            float sittingOffset = flip ? -8.0f : 8.0f;

            float width = sourceRect.Width;
            float widthOffset = sourceRect.Width + sittingOffset;

            if (mod.X != 0.0f)
            {
                DrawSittedSection(
                    texture, ref sourceRect, ref hue, flip, depth, mod.X,
                    position.X + sittingOffset, position.Y,
                    position.X + widthOffset, position.Y,
                    position.X + sittingOffset, position.Y + h03,
                    position.X + widthOffset, position.Y + h03,
                    0f);
            }

            if (mod.Y != 0.0f)
            {
                DrawSittedSection(
                    texture, ref sourceRect, ref hue, flip, depth, mod.Y,
                    position.X + sittingOffset, position.Y + h03,
                    position.X + widthOffset, position.Y + h03,
                    position.X, position.Y + h06,
                    position.X + width, position.Y + h06,
                    h03);
            }

            if (mod.Z != 0.0f)
            {
                DrawSittedSection(
                    texture, ref sourceRect, ref hue, flip, depth, mod.Z,
                    position.X, position.Y + h06,
                    position.X + width, position.Y + h06,
                    position.X, position.Y + h09,
                    position.X + width, position.Y + h09,
                    h06);
            }
        }

        private void DrawSittedSection(
            Texture2D texture,
            ref Rectangle sourceRect,
            ref Vector3 hue,
            bool flip,
            float depth,
            float modValue,
            float x0, float y0,
            float x1, float y1,
            float x2, float y2,
            float x3, float y3,
            float uvYOffset)
        {
            EnsureSize();

            ref PositionNormalTextureColor4 vertex = ref _vertexInfo[_numSprites];

            vertex.Position0.X = x0;
            vertex.Position0.Y = y0;
            vertex.Position1.X = x1;
            vertex.Position1.Y = y1;
            vertex.Position2.X = x2;
            vertex.Position2.Y = y2;
            vertex.Position3.X = x3;
            vertex.Position3.Y = y3;

            vertex.Position0.Z = depth;
            vertex.Position1.Z = depth;
            vertex.Position2.Z = depth;
            vertex.Position3.Z = depth;

            CalculateHalfPixelUVs(sourceRect, texture.Width, texture.Height,
                out float sourceX, out float sourceY, out float sourceW, out float sourceH);
            float invH = 1f / texture.Height;
            sourceY += uvYOffset * invH;
            sourceH -= uvYOffset * invH;

            byte effects = (byte)((flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None) & (SpriteEffects)0x03);

            vertex.TextureCoordinate0.X = (_cornerOffsetX[0 ^ effects] * sourceW) + sourceX;
            vertex.TextureCoordinate0.Y = (_cornerOffsetY[0 ^ effects] * sourceH) + sourceY;
            vertex.TextureCoordinate1.X = (_cornerOffsetX[1 ^ effects] * sourceW) + sourceX;
            vertex.TextureCoordinate1.Y = (_cornerOffsetY[1 ^ effects] * sourceH) + sourceY;
            vertex.TextureCoordinate2.X = (_cornerOffsetX[2 ^ effects] * sourceW) + sourceX;
            vertex.TextureCoordinate2.Y = (_cornerOffsetY[2 ^ effects] * sourceH * modValue) + sourceY;
            vertex.TextureCoordinate3.X = (_cornerOffsetX[3 ^ effects] * sourceW) + sourceX;
            vertex.TextureCoordinate3.Y = (_cornerOffsetY[3 ^ effects] * sourceH * modValue) + sourceY;
            vertex.TextureCoordinate0.Z = 0;
            vertex.TextureCoordinate1.Z = 0;
            vertex.TextureCoordinate2.Z = 0;
            vertex.TextureCoordinate3.Z = 0;

            SetDefaultNormals(ref vertex);

            vertex.Hue0 = vertex.Hue1 = vertex.Hue2 = vertex.Hue3 = hue;

            ApplyAnchor(ref vertex);
            PushSprite(texture);
        }

        public void DrawTiled
        (
            Texture2D texture,
            Rectangle destinationRectangle,
            Rectangle sourceRectangle,
            Vector3 hue,
            float layerDepth
        )
        {
            int h = destinationRectangle.Height;

            Rectangle rect = sourceRectangle;
            Vector2 pos = new Vector2(destinationRectangle.X, destinationRectangle.Y);

            while (h > 0)
            {
                pos.X = destinationRectangle.X;
                int w = destinationRectangle.Width;

                rect.Height = Math.Min(h, sourceRectangle.Height);

                while (w > 0)
                {
                    rect.Width = Math.Min(w, sourceRectangle.Width);

                    Draw
                    (
                        texture,
                        pos,
                        rect,
                        hue,
                        layerDepth
                    );

                    w -= sourceRectangle.Width;
                    pos.X += sourceRectangle.Width;
                }

                h -= sourceRectangle.Height;
                pos.Y += sourceRectangle.Height;
            }
        }

        public bool DrawRectangle
        (
            Texture2D texture,
            int x,
            int y,
            int width,
            int height,
            Vector3 hue,
            float depth
        )
        {
            Rectangle rect = new Rectangle(x, y, width, 1);
            Draw(texture, rect, null, hue, 0f, Vector2.Zero, SpriteEffects.None, depth);

            rect.X += width;
            rect.Width = 1;
            rect.Height += height;
            Draw(texture, rect, null, hue, 0f, Vector2.Zero, SpriteEffects.None, depth);

            rect.X = x;
            rect.Y = y + height;
            rect.Width = width;
            rect.Height = 1;
            Draw(texture, rect, null, hue, 0f, Vector2.Zero, SpriteEffects.None, depth);

            rect.X = x;
            rect.Y = y;
            rect.Width = 1;
            rect.Height = height;
            Draw(texture, rect, null, hue, 0f, Vector2.Zero, SpriteEffects.None, depth);

            return true;
        }

        /// <summary>
        /// Draws a filled convex quad whose corners are given in perimeter order (either winding).
        /// Pass the same point for p2 and p3 to draw a triangle.
        /// </summary>
        public void DrawPolygonQuad
        (
            Texture2D texture,
            Vector2 p0,
            Vector2 p1,
            Vector2 p2,
            Vector2 p3,
            Vector3 hue,
            float depth
        )
        {
            if (texture == null || texture.IsDisposed)
            {
                return;
            }

            // The index buffer draws (v0, v1, v2) and (v1, v3, v2), so perimeter order p0, p1, p2, p3
            // maps to v0 = p0, v1 = p1, v3 = p2, v2 = p3. The rasterizer culls one winding,
            // so match the winding regular sprites use.
            float cross = (p1.X - p0.X) * (p3.Y - p0.Y) - (p1.Y - p0.Y) * (p3.X - p0.X);

            if (cross < 0)
            {
                (p1, p3) = (p3, p1);
            }

            EnsureSize();

            ref PositionNormalTextureColor4 vertex = ref _vertexInfo[_numSprites];

            vertex.Position0.X = p0.X;
            vertex.Position0.Y = p0.Y;
            vertex.Position1.X = p1.X;
            vertex.Position1.Y = p1.Y;
            vertex.Position2.X = p3.X;
            vertex.Position2.Y = p3.Y;
            vertex.Position3.X = p2.X;
            vertex.Position3.Y = p2.Y;

            vertex.Position0.Z = depth;
            vertex.Position1.Z = depth;
            vertex.Position2.Z = depth;
            vertex.Position3.Z = depth;

            vertex.TextureCoordinate0 = new Vector3(0, 0, 0);
            vertex.TextureCoordinate1 = new Vector3(1, 0, 0);
            vertex.TextureCoordinate2 = new Vector3(0, 1, 0);
            vertex.TextureCoordinate3 = new Vector3(1, 1, 0);

            vertex.Hue0 = vertex.Hue1 = vertex.Hue2 = vertex.Hue3 = hue;

            SetDefaultNormals(ref vertex);

            PushSprite(texture);
        }

        public void DrawLine
        (
            Texture2D texture,
            Vector2 start,
            Vector2 end,
            Vector3 color,
            float stroke,
            float depth
        )
        {
            var radians = ClassicUO.Utility.MathHelper.AngleBetweenVectors(start, end);
            Vector2.Distance(ref start, ref end, out var length);

            Draw
            (
                texture,
                start,
                texture.Bounds,
                color,
                radians,
                Vector2.Zero,
                new Vector2(length, stroke),
                SpriteEffects.None,
                depth
            );
        }




        public void Draw
        (
            Texture2D texture,
            Vector2 position,
            Vector3 color,
            float depth
        )
        {
            AddSprite(texture, 0f, 0f, 1f, 1f, position.X, position.Y, texture.Width, texture.Height, color, 0f, 0f, 0f, 1f, depth, 0);
        }

        public void Draw
        (
            Texture2D texture,
            Vector2 position,
            Rectangle? sourceRectangle,
            Vector3 color,
            float depth
        )
        {
            float sourceX, sourceY, sourceW, sourceH;
            float destW, destH;

            if (sourceRectangle.HasValue)
            {
                CalculateUVs(sourceRectangle.Value, texture.Width, texture.Height,
                    out sourceX, out sourceY, out sourceW, out sourceH);
                destW = sourceRectangle.Value.Width;
                destH = sourceRectangle.Value.Height;
            }
            else
            {
                sourceX = 0.0f;
                sourceY = 0.0f;
                sourceW = 1.0f;
                sourceH = 1.0f;
                destW = texture.Width;
                destH = texture.Height;
            }

            AddSprite(texture, sourceX, sourceY, sourceW, sourceH, position.X, position.Y, destW, destH, color, 0.0f, 0.0f, 0.0f, 1.0f, depth, 0);
        }

        public void Draw
        (
            Texture2D texture,
            Vector2 position,
            Rectangle? sourceRectangle,
            Vector3 color,
            float rotation,
            Vector2 origin,
            float scale,
            SpriteEffects effects,
            float layerDepth
        )
        {
            float sourceX, sourceY, sourceW, sourceH;
            float destW = scale;
            float destH = scale;

            if (sourceRectangle.HasValue)
            {
                CalculateUVsSafe(sourceRectangle.Value, texture.Width, texture.Height,
                    out sourceX, out sourceY, out sourceW, out sourceH);
                destW *= sourceRectangle.Value.Width;
                destH *= sourceRectangle.Value.Height;
            }
            else
            {
                sourceX = 0.0f;
                sourceY = 0.0f;
                sourceW = 1.0f;
                sourceH = 1.0f;
                destW *= texture.Width;
                destH *= texture.Height;
            }

            AddSprite
            (
                texture,
                sourceX,
                sourceY,
                sourceW,
                sourceH,
                position.X,
                position.Y,
                destW,
                destH,
                color,
                origin.X / sourceW / (float)texture.Width,
                origin.Y / sourceH / (float)texture.Height,
                (float)Math.Sin(rotation),
                (float)Math.Cos(rotation),
                layerDepth,
                (byte)(effects & (SpriteEffects)0x03)
            );
        }

        public void Draw
        (
            Texture2D texture,
            Vector2 position,
            Rectangle? sourceRectangle,
            Vector3 color,
            float rotation,
            Vector2 origin,
            Vector2 scale,
            SpriteEffects effects,
            float layerDepth
        )
        {
            float sourceX, sourceY, sourceW, sourceH;
            if (sourceRectangle.HasValue)
            {
                CalculateUVsSafe(sourceRectangle.Value, texture.Width, texture.Height,
                    out sourceX, out sourceY, out sourceW, out sourceH);
                scale.X *= sourceRectangle.Value.Width;
                scale.Y *= sourceRectangle.Value.Height;
            }
            else
            {
                sourceX = 0.0f;
                sourceY = 0.0f;
                sourceW = 1.0f;
                sourceH = 1.0f;
                scale.X *= texture.Width;
                scale.Y *= texture.Height;
            }

            AddSprite
            (
                texture,
                sourceX,
                sourceY,
                sourceW,
                sourceH,
                position.X,
                position.Y,
                scale.X,
                scale.Y,
                color,
                origin.X / sourceW / (float)texture.Width,
                origin.Y / sourceH / (float)texture.Height,
                (float)Math.Sin(rotation),
                (float)Math.Cos(rotation),
                layerDepth,
                (byte)(effects & (SpriteEffects)0x03)
            );
        }

        public void Draw
        (
            Texture2D texture,
            Rectangle destinationRectangle,
            Vector3 color,
            float layerDepth
        )
        {
            AddSprite(
                texture,
                0.0f,
                0.0f,
                1.0f,
                1.0f,
                destinationRectangle.X,
                destinationRectangle.Y,
                destinationRectangle.Width,
                destinationRectangle.Height,
                color,
                0.0f,
                0.0f,
                0.0f,
                1.0f,
                layerDepth,
                0
            );
        }

        public void Draw
        (
            Texture2D texture,
            Rectangle destinationRectangle,
            Rectangle? sourceRectangle,
            Vector3 color,
            float layerDepth
        )
        {
            float sourceX, sourceY, sourceW, sourceH;
            if (sourceRectangle.HasValue)
            {
                CalculateUVs(sourceRectangle.Value, texture.Width, texture.Height,
                    out sourceX, out sourceY, out sourceW, out sourceH);
            }
            else
            {
                sourceX = 0.0f;
                sourceY = 0.0f;
                sourceW = 1.0f;
                sourceH = 1.0f;
            }

            AddSprite
            (
                texture,
                sourceX,
                sourceY,
                sourceW,
                sourceH,
                destinationRectangle.X,
                destinationRectangle.Y,
                destinationRectangle.Width,
                destinationRectangle.Height,
                color,
                0.0f,
                0.0f,
                0.0f,
                1.0f,
                layerDepth,
                0
            );
        }

        public void Draw
        (
            Texture2D texture,
            Rectangle destinationRectangle,
            Rectangle? sourceRectangle,
            Vector3 color,
            float rotation,
            Vector2 origin,
            SpriteEffects effects,
            float layerDepth
        )
        {
            float sourceX, sourceY, sourceW, sourceH;
            if (sourceRectangle.HasValue)
            {
                CalculateUVsSafe(sourceRectangle.Value, texture.Width, texture.Height,
                    out sourceX, out sourceY, out sourceW, out sourceH);
            }
            else
            {
                sourceX = 0.0f;
                sourceY = 0.0f;
                sourceW = 1.0f;
                sourceH = 1.0f;
            }

            AddSprite
            (
                texture,
                sourceX,
                sourceY,
                sourceW,
                sourceH,
                destinationRectangle.X,
                destinationRectangle.Y,
                destinationRectangle.Width,
                destinationRectangle.Height,
                color,
                origin.X / sourceW / (float)texture.Width,
                origin.Y / sourceH / (float)texture.Height,
                (float)Math.Sin(rotation),
                (float)Math.Cos(rotation),
                layerDepth,
                (byte)(effects & (SpriteEffects)0x03)
            );
        }

        private void AddSprite
        (
            Texture2D texture,
            float sourceX,
            float sourceY,
            float sourceW,
            float sourceH,
            float destinationX,
            float destinationY,
            float destinationW,
            float destinationH,
            Vector3 color,
            float originX,
            float originY,
            float rotationSin,
            float rotationCos,
            float depth,
            byte effects
        )
        {
            EnsureSize();

            SetVertex
            (
                ref _vertexInfo[_numSprites],
                sourceX, sourceY, sourceW, sourceH,
                destinationX, destinationY, destinationW, destinationH,
                color,
                originX, originY,
                rotationSin, rotationCos,
                depth, effects
            );

            ApplyAnchor(ref _vertexInfo[_numSprites]);
            _textureInfo[_numSprites] = texture;
            ++_numSprites;
        }


        public void Begin()
        {
            Begin(null, Matrix.Identity);
        }

        public void Begin(Effect effect)
        {
            Begin(effect, Matrix.Identity);
        }

        public void Begin(Effect customEffect, Matrix transform_matrix)
        {
            EnsureNotStarted();
            _started = true;
            _worldOffsetActive = false;
            TextureSwitches = 0;
            FlushesDone = 0;

            _customEffect = customEffect;
            _transformMatrix = transform_matrix;
        }

        public void End()
        {
            EnsureStarted();
            Flush();
            _started = false;
            _customEffect = null;
        }

        private void SetVertex
        (
            ref PositionNormalTextureColor4 sprite,
            float sourceX,
            float sourceY,
            float sourceW,
            float sourceH,
            float destinationX,
            float destinationY,
            float destinationW,
            float destinationH,
            Vector3 color,
            float originX,
            float originY,
            float rotationSin,
            float rotationCos,
            float depth,
            byte effects
        )
        {
            float cornerX = -originX * destinationW;
            float cornerY = -originY * destinationH;
            sprite.Position0.X = ((-rotationSin * cornerY) + (rotationCos * cornerX) + destinationX);
            sprite.Position0.Y = ((rotationCos * cornerY) + (rotationSin * cornerX) + destinationY);

            cornerX = (1.0f - originX) * destinationW;
            cornerY = -originY * destinationH;
            sprite.Position1.X = ((-rotationSin * cornerY) + (rotationCos * cornerX) + destinationX);
            sprite.Position1.Y = ((rotationCos * cornerY) + (rotationSin * cornerX) + destinationY);

            cornerX = -originX * destinationW;
            cornerY = (1.0f - originY) * destinationH;
            sprite.Position2.X = ((-rotationSin * cornerY) + (rotationCos * cornerX) + destinationX);
            sprite.Position2.Y = ((rotationCos * cornerY) + (rotationSin * cornerX) + destinationY);

            cornerX = (1.0f - originX) * destinationW;
            cornerY = (1.0f - originY) * destinationH;
            sprite.Position3.X = ((-rotationSin * cornerY) + (rotationCos * cornerX) + destinationX);
            sprite.Position3.Y = ((rotationCos * cornerY) + (rotationSin * cornerX) + destinationY);


            sprite.TextureCoordinate0.X = (_cornerOffsetX[0 ^ effects] * sourceW) + sourceX;
            sprite.TextureCoordinate0.Y = (_cornerOffsetY[0 ^ effects] * sourceH) + sourceY;
            sprite.TextureCoordinate1.X = (_cornerOffsetX[1 ^ effects] * sourceW) + sourceX;
            sprite.TextureCoordinate1.Y = (_cornerOffsetY[1 ^ effects] * sourceH) + sourceY;
            sprite.TextureCoordinate2.X = (_cornerOffsetX[2 ^ effects] * sourceW) + sourceX;
            sprite.TextureCoordinate2.Y = (_cornerOffsetY[2 ^ effects] * sourceH) + sourceY;
            sprite.TextureCoordinate3.X = (_cornerOffsetX[3 ^ effects] * sourceW) + sourceX;
            sprite.TextureCoordinate3.Y = (_cornerOffsetY[3 ^ effects] * sourceH) + sourceY;

            sprite.TextureCoordinate0.Z = 0;
            sprite.TextureCoordinate1.Z = 0;
            sprite.TextureCoordinate2.Z = 0;
            sprite.TextureCoordinate3.Z = 0;


            sprite.Position0.Z = depth;
            sprite.Position1.Z = depth;
            sprite.Position2.Z = depth;
            sprite.Position3.Z = depth;


            sprite.Hue0 = color;
            sprite.Hue1 = color;
            sprite.Hue2 = color;
            sprite.Hue3 = color;

            SetDefaultNormals(ref sprite);
        }


        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void SetDefaultNormals(ref PositionNormalTextureColor4 vertex)
        {
            vertex.Normal0.X = 0;
            vertex.Normal0.Y = 0;
            vertex.Normal0.Z = 1;

            vertex.Normal1.X = 0;
            vertex.Normal1.Y = 0;
            vertex.Normal1.Z = 1;

            vertex.Normal2.X = 0;
            vertex.Normal2.Y = 0;
            vertex.Normal2.Z = 1;

            vertex.Normal3.X = 0;
            vertex.Normal3.Y = 0;
            vertex.Normal3.Z = 1;
        }

        /// <summary>
        /// Calculates UVs with epsilon-safe width/height to avoid division artifacts when dimensions can be negative or zero.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void CalculateUVsSafe(
            Rectangle source,
            int textureWidth, int textureHeight,
            out float sourceX, out float sourceY,
            out float sourceW, out float sourceH)
        {
            float invW = 1f / textureWidth;
            float invH = 1f / textureHeight;
            sourceX = source.X * invW;
            sourceY = source.Y * invH;
            sourceW = Math.Sign(source.Width) * Math.Max(Math.Abs(source.Width), Utility.MathHelper.MachineEpsilonFloat) * invW;
            sourceH = Math.Sign(source.Height) * Math.Max(Math.Abs(source.Height), Utility.MathHelper.MachineEpsilonFloat) * invH;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void CalculateUVs(
            Rectangle source,
            int textureWidth, int textureHeight,
            out float sourceX, out float sourceY,
            out float sourceW, out float sourceH)
        {
            float invW = 1f / textureWidth;
            float invH = 1f / textureHeight;
            sourceX = source.X * invW;
            sourceY = source.Y * invH;
            sourceW = source.Width * invW;
            sourceH = source.Height * invH;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void CalculateHalfPixelUVs(
            Rectangle sourceRect,
            int textureWidth, int textureHeight,
            out float sourceX, out float sourceY,
            out float sourceW, out float sourceH)
        {
            float invW = 1f / textureWidth;
            float invH = 1f / textureHeight;
            sourceX = (sourceRect.X + 0.5f) * invW;
            sourceY = (sourceRect.Y + 0.5f) * invH;
            sourceW = (sourceRect.Width - 1f) * invW;
            sourceH = (sourceRect.Height - 1f) * invH;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void EnsureSize()
        {
            EnsureStarted();

            //if (_numSprites >= MAX_SPRITES)
            //{
            //    Flush();
            //}

            if (_numSprites >= _vertexInfo.Length)
            {
                //Flush();

                int newMax = _vertexInfo.Length + MAX_SPRITES;
                Array.Resize(ref _vertexInfo, newMax);
                Array.Resize(ref _textureInfo, newMax);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool PushSprite(Texture2D texture)
        {
            if (texture == null || texture.IsDisposed)
            {
                return false;
            }

            EnsureSize();
            _textureInfo[_numSprites++] = texture;

            return true;
        }

        public void DrawBatch(PositionNormalTextureColor4[] vertices, Texture2D[] textures, sbyte[] zValues, int count, int offsetX, int offsetY, sbyte maxGroundZ)
        {
            if (count == 0)
                return;

            EnsureBatchCapacity(count);

            for (int i = 0; i < count; i++)
            {
                if (zValues[i] > maxGroundZ)
                    continue;

                CopyBatchSprite(vertices, textures, i, offsetX, offsetY);
            }
        }

        public void DrawBatch(PositionNormalTextureColor4[] vertices, Texture2D[] textures, bool[] visible, int count, int offsetX, int offsetY)
        {
            if (count == 0)
                return;

            EnsureBatchCapacity(count);

            for (int i = 0; i < count; i++)
            {
                if (!visible[i])
                    continue;

                CopyBatchSprite(vertices, textures, i, offsetX, offsetY);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void EnsureBatchCapacity(int count)
        {
            while (_numSprites + count >= _vertexInfo.Length)
            {
                int newMax = _vertexInfo.Length + MAX_SPRITES;
                Array.Resize(ref _vertexInfo, newMax);
                Array.Resize(ref _textureInfo, newMax);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void CopyBatchSprite(PositionNormalTextureColor4[] vertices, Texture2D[] textures, int i, int offsetX, int offsetY)
        {
            var tex = textures[i];
            if (tex == null || tex.IsDisposed)
                return;

            ref var dst = ref _vertexInfo[_numSprites];
            dst = vertices[i];

            if (!_worldOffsetActive)
            {
                dst.Position0.X -= offsetX;
                dst.Position0.Y -= offsetY;
                dst.Position1.X -= offsetX;
                dst.Position1.Y -= offsetY;
                dst.Position2.X -= offsetX;
                dst.Position2.Y -= offsetY;
                dst.Position3.X -= offsetX;
                dst.Position3.Y -= offsetY;
            }

            _textureInfo[_numSprites] = tex;
            _numSprites++;
        }

        public void DirectDraw(Texture2D texture, int spriteStart, int spriteCount)
        {
            InternalDraw(texture, spriteStart, spriteCount);
        }

        public DynamicIndexBuffer GetDynamicIndexBuffer(int requiredIndices)
        {
            if (_dynamicIndexBuffer == null || _dynamicIndexBuffer.IndexCount < requiredIndices)
            {
                _dynamicIndexBuffer?.Dispose();
                _dynamicIndexBuffer = new DynamicIndexBuffer(
                    GraphicsDevice,
                    IndexElementSize.SixteenBits,
                    Math.Max(requiredIndices, 1024),
                    BufferUsage.WriteOnly
                );
            }
            return _dynamicIndexBuffer;
        }

        public void DrawDirectIndexed(Texture2D texture, int startIndex, int primitiveCount, int numVertices)
        {
            GraphicsDevice.Textures[0] = texture;
            BindRelief(texture);
            _basicUOEffect.Pass.Apply();

            if (_customEffect != null)
            {
                foreach (EffectPass pass in _customEffect.CurrentTechnique.Passes)
                {
                    pass.Apply();
                    GraphicsDevice.DrawIndexedPrimitives(
                        PrimitiveType.TriangleList,
                        0,
                        0,
                        numVertices,
                        startIndex,
                        primitiveCount
                    );
                }
            }
            else
            {
                GraphicsDevice.DrawIndexedPrimitives(
                    PrimitiveType.TriangleList,
                    0,
                    0,
                    numVertices,
                    startIndex,
                    primitiveCount
                );
            }
        }

        public void SetWorldOffset(int offsetX, int offsetY)
        {
            Flush();
            ApplyStates();
            _worldOffsetActive = true;
            _basicUOEffect.WorldMatrix.SetValue(Matrix.CreateTranslation(-offsetX, -offsetY, 0));
            _basicUOEffect.Pass.Apply();
        }

        public void ResetWorldOffset()
        {
            Flush();
            _worldOffsetActive = false;
            _basicUOEffect.WorldMatrix.SetValue(Matrix.Identity);
            _basicUOEffect.Pass.Apply();
            GraphicsDevice.SetVertexBuffer(_vertexBuffer);
            GraphicsDevice.Indices = _indexBuffer;
        }

        private void ApplyStates()
        {
            GraphicsDevice.BlendState = _blendState;
            GraphicsDevice.DepthStencilState = _stencil;
            GraphicsDevice.RasterizerState = _rasterizerState;
            GraphicsDevice.SamplerStates[0] = _sampler;
            GraphicsDevice.SamplerStates[1] = SamplerState.PointClamp;
            GraphicsDevice.SamplerStates[2] = SamplerState.PointClamp;
            GraphicsDevice.SamplerStates[3] = SamplerState.PointClamp;
            GraphicsDevice.SamplerStates[4] = SamplerState.PointClamp;
            GraphicsDevice.SamplerStates[5] = SamplerState.PointClamp;
            GraphicsDevice.SamplerStates[6] = SamplerState.PointClamp;
            GraphicsDevice.SamplerStates[7] = SamplerState.PointClamp;
            GraphicsDevice.SamplerStates[8] = SamplerState.PointClamp;
            GraphicsDevice.SamplerStates[9] = SamplerState.PointClamp;

            GraphicsDevice.Indices = _indexBuffer;
            GraphicsDevice.SetVertexBuffer(_vertexBuffer);



            _projectionMatrix.M11 = (float)(2.0 / GraphicsDevice.Viewport.Width);
            _projectionMatrix.M22 = (float)(-2.0 / GraphicsDevice.Viewport.Height);

            Matrix matrix = _projectionMatrix;
            Matrix.CreateOrthographicOffCenter
            (
                0f,
                GraphicsDevice.Viewport.Width,
                GraphicsDevice.Viewport.Height,
                0,
                short.MinValue,
                short.MaxValue,
                out matrix
            );
            Matrix.Multiply(ref _transformMatrix, ref matrix, out matrix);


            //Matrix halfPixelOffset = Matrix.CreateTranslation(-0.5f, -0.5f, 0);
            //Matrix.Multiply(ref halfPixelOffset, ref matrix, out matrix);

            if (!_worldOffsetActive)
                _basicUOEffect.WorldMatrix.SetValue(Matrix.Identity);
            _basicUOEffect.Viewport.SetValue(new Vector2(GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height));
            _basicUOEffect.MatrixTransform.SetValue(matrix);
            _basicUOEffect.Pass.Apply();
        }

        private void Flush()
        {
            if (_numSprites == 0)
            {
                return;
            }

            ApplyStates();

            int arrayOffset = 0;
        nextbatch:
            ++FlushesDone;

            int batchSize = Math.Min(_numSprites, MAX_SPRITES);
            int baseOff = UpdateVertexBuffer(arrayOffset, batchSize);
            int offset = 0;

            Texture2D curTexture = _textureInfo[arrayOffset];

            for (int i = 1; i < batchSize; ++i)
            {
                Texture2D tex = _textureInfo[arrayOffset + i];

                if (tex != curTexture)
                {
                    ++TextureSwitches;
                    InternalDraw(curTexture, baseOff + offset, i - offset);
                    curTexture = tex;
                    offset = i;
                }
            }

            InternalDraw(curTexture, baseOff + offset, batchSize - offset);

            if (_numSprites > MAX_SPRITES)
            {
                _numSprites -= MAX_SPRITES;
                arrayOffset += MAX_SPRITES;
                goto nextbatch;
            }

            _numSprites = 0;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void InternalDraw(Texture texture, int baseSprite, int batchSize)
        {
            GraphicsDevice.Textures[0] = texture;
            BindRelief(texture);

            if (_customEffect != null)
            {
                foreach (EffectPass pass in _customEffect.CurrentTechnique.Passes)
                {
                    pass.Apply();
                    GraphicsDevice.DrawIndexedPrimitives
                    (
                        PrimitiveType.TriangleList,
                        baseSprite << 2,
                        0,
                        batchSize << 2,
                        0,
                        batchSize << 1
                    );
                }
            }
            else
            {
                GraphicsDevice.DrawIndexedPrimitives
                (
                    PrimitiveType.TriangleList,
                    baseSprite << 2,
                    0,
                    batchSize << 2,
                    0,
                    batchSize << 1
                );
            }
        }

        public bool ClipBegin(int x, int y, int width, int height)
        {
            if (width <= 0 || height <= 0)
            {
                return false;
            }

            Rectangle scissor = ScissorStack.CalculateScissors
            (
                TransformMatrix,
                x,
                y,
                width,
                height
            );

            Flush();

            if (ScissorStack.PushScissors(GraphicsDevice, scissor))
            {
                EnableScissorTest(true);

                return true;
            }

            return false;
        }

        public void ClipEnd()
        {
            EnableScissorTest(false);
            ScissorStack.PopScissors(GraphicsDevice);

            Flush();
        }

        public void EnableScissorTest(bool enable)
        {
            bool rasterize = GraphicsDevice.RasterizerState.ScissorTestEnable;

            if (ScissorStack.HasScissors)
            {
                enable = true;
            }

            if (enable == rasterize)
            {
                return;
            }

            Flush();

            GraphicsDevice.RasterizerState.ScissorTestEnable = enable;
        }

        public void SetBlendState(BlendState blend)
        {
            Flush();

            _blendState = blend ?? BlendState.AlphaBlend;
        }

        public void SetStencil(DepthStencilState stencil)
        {
            Flush();

            _stencil = stencil ?? Stencil;
        }

        public void SetSampler(SamplerState sampler)
        {
            Flush();

            _sampler = sampler ?? SamplerState.PointClamp;
        }

        private unsafe int UpdateVertexBuffer(int start, int count)
        {
            int offset;
            SetDataOptions hint;

            if (_currentBufferPosition + count > MAX_SPRITES)
            {
                offset = 0;
                hint = SetDataOptions.Discard;
            }
            else
            {
                offset = _currentBufferPosition;
                hint = SetDataOptions.NoOverwrite;
            }

            fixed (PositionNormalTextureColor4* p = &_vertexInfo[start])
            {
                _vertexBuffer.SetDataPointerEXT
                (
                    offset * PositionNormalTextureColor4.SIZE_IN_BYTES,
                    (IntPtr)p,
                    count * PositionNormalTextureColor4.SIZE_IN_BYTES,
                    hint
                );
            }

            _currentBufferPosition = offset + count;

            return offset;
        }

        private static short[] GenerateIndexArray()
        {
            short[] result = new short[MAX_INDICES];

            for (int i = 0, j = 0; i < MAX_INDICES; i += 6, j += 4)
            {
                result[i] = (short)j;
                result[i + 1] = (short)(j + 1);
                result[i + 2] = (short)(j + 2);
                result[i + 3] = (short)(j + 1);
                result[i + 4] = (short)(j + 3);
                result[i + 5] = (short)(j + 2);
            }

            return result;
        }

        [Conditional("DEBUG")]
        private void EnsureStarted()
        {
            if (!_started)
            {
                throw new InvalidOperationException();
            }
        }

        [Conditional("DEBUG")]
        private void EnsureNotStarted()
        {
            if (_started)
            {
                throw new InvalidOperationException();
            }
        }


        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct PositionNormalTextureColor4 : IVertexType
        {
            public Vector3 Position0;
            public Vector3 Normal0;
            public Vector3 TextureCoordinate0;
            public Vector3 Hue0;
            public Vector4 World0;

            public Vector3 Position1;
            public Vector3 Normal1;
            public Vector3 TextureCoordinate1;
            public Vector3 Hue1;
            public Vector4 World1;

            public Vector3 Position2;
            public Vector3 Normal2;
            public Vector3 TextureCoordinate2;
            public Vector3 Hue2;
            public Vector4 World2;

            public Vector3 Position3;
            public Vector3 Normal3;
            public Vector3 TextureCoordinate3;
            public Vector3 Hue3;
            public Vector4 World3;

            VertexDeclaration IVertexType.VertexDeclaration => VertexDeclaration;

            private static readonly VertexDeclaration VertexDeclaration = new VertexDeclaration
            (
                new VertexElement(0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0),                          // position
                new VertexElement(sizeof(float) * 3, VertexElementFormat.Vector3, VertexElementUsage.Normal, 0),            // normal
                new VertexElement(sizeof(float) * 6, VertexElementFormat.Vector3, VertexElementUsage.TextureCoordinate, 0), // tex coord
                new VertexElement(sizeof(float) * 9, VertexElementFormat.Vector3, VertexElementUsage.TextureCoordinate, 1), // hue
                new VertexElement(sizeof(float) * 12, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 2) // world position, see WorldAnchor
            );

            public const int SIZE_IN_BYTES = sizeof(float) * 16 * 4;
        }
    }


    public partial class Resources
    {
        [FileEmbed.FileEmbed("shaders/IsometricWorld.fxc")]
        public static partial ReadOnlySpan<byte> GetUOShader();

        [FileEmbed.FileEmbed("shaders/xBR.fxc")]
        public static partial ReadOnlySpan<byte> GetXBRShader();
    }
}
