// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.Runtime.CompilerServices;
using ClassicUO.Assets;
using ClassicUO.Configuration;
using ClassicUO.Game.Data;
using ClassicUO.Game.GameObjects;
using ClassicUO.Game.Managers;
using ClassicUO.Game.Scenes;
using ClassicUO.IO;
using ClassicUO.Renderer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using static ClassicUO.Renderer.UltimaBatcher2D;

namespace ClassicUO.Game.Map
{
    /// <summary>
    /// Tracks per-texture sprite counts and write cursors for bucket-insert building.
    /// Avoids dictionary overhead by using linear search (typically &lt; 20 unique textures per chunk).
    /// </summary>
    internal struct TextureBucketTracker
    {
        private Texture2D[] _textures;
        private int[] _counts;
        private int[] _cursors;
        private int _bucketCount;

        public TextureBucketTracker(int initialCapacity)
        {
            _textures = new Texture2D[initialCapacity];
            _counts = new int[initialCapacity];
            _cursors = new int[initialCapacity];
            _bucketCount = 0;
        }

        public void Clear()
        {
            if (_bucketCount > 0)
                Array.Clear(_textures, 0, _bucketCount);
            _bucketCount = 0;
        }

        /// <summary>
        /// Registers a texture during pass 1 (counting phase).
        /// </summary>
        public void Count(Texture2D texture)
        {
            for (int i = 0; i < _bucketCount; i++)
            {
                if (_textures[i] == texture)
                {
                    _counts[i]++;
                    return;
                }
            }

            if (_bucketCount >= _textures.Length)
            {
                int newSize = _textures.Length * 2;
                Array.Resize(ref _textures, newSize);
                Array.Resize(ref _counts, newSize);
                Array.Resize(ref _cursors, newSize);
            }

            _textures[_bucketCount] = texture;
            _counts[_bucketCount] = 1;
            _bucketCount++;
        }

        /// <summary>
        /// Computes prefix-sum offsets from the counts. Returns total sprite count.
        /// After this, GetNextIndex() can be called during pass 2.
        /// </summary>
        public int ComputeOffsets()
        {
            int offset = 0;
            for (int i = 0; i < _bucketCount; i++)
            {
                _cursors[i] = offset;
                offset += _counts[i];
            }
            return offset;
        }

        /// <summary>
        /// Returns the next write index for this texture and advances its cursor.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int GetNextIndex(Texture2D texture)
        {
            for (int i = 0; i < _bucketCount; i++)
            {
                if (_textures[i] == texture)
                    return _cursors[i]++;
            }

            // Should never happen if pass 1 counted correctly
            return -1;
        }
    }

    internal sealed class ChunkMesh
    {
        public readonly MeshLayer Land = new();
        public readonly MeshLayer Statics = new();

        public bool IsDirty = true;

        private bool _animatedWaterEffect;
        private int _materials = -1;

        /// <summary>Whether it was built from what the materials' file said before it changed.</summary>
        public bool IsOutdated => _materials != Materials.MaterialLibrary.Instance.Version;

        // One at a time is built.
        private static readonly Materials.SnowRounding _rounding = new Materials.SnowRounding();
        private static readonly float[] _rounds = new float[Materials.SnowRounding.CORNERS * Materials.SnowRounding.CORNERS];
        private static bool _anyRounds;

        private TextureBucketTracker _landBuckets = new(16);
        private TextureBucketTracker _staticsBuckets = new(32);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void MarkDirtyIfNeeded(GameObject obj)
        {
            if (!IsDirty && obj is GameObjects.Land or Static or Multi)
                IsDirty = true;
        }

        public void Build(Chunk chunk, World world, GraphicsDevice graphicsDevice)
        {
            Land.Reset();
            Statics.Reset();
            IsDirty = false;

            var profile = ProfileManager.CurrentProfile;
            if (profile == null)
                return;

            _animatedWaterEffect = profile.StretchesWater;
            _materials = Materials.MaterialLibrary.Instance.Version;

            _anyRounds = world.Map != null && _rounding.Fill(
                chunk.X, chunk.Y, world.Map.LandAt, world.Map.AddStatics, Materials.MaterialLibrary.Instance,
                static graphic => Client.Game.UO.FileManager.Texmaps.File.GetValidRefEntry(Client.Game.UO.FileManager.TileData.LandData[graphic].TexID).Length > 0,
                _rounds
            );

            // Pass 1: count sprites per texture
            _landBuckets.Clear();
            _staticsBuckets.Clear();

            for (int x = 0; x < 8; x++)
            {
                for (int y = 0; y < 8; y++)
                {
                    for (var obj = chunk.GetHeadObject(x, y); obj != null; obj = obj.TNext)
                    {
                        obj.InChunkMesh = false;
                        obj.MeshSpriteIndex = -1;

                        switch (obj)
                        {
                            case GameObjects.Land land:
                                CountLand(land);
                                break;

                            case Static staticObj:
                                CountStatic(staticObj);
                                break;

                            case Multi multi:
                                CountMulti(multi);
                                break;
                        }
                    }
                }
            }

            int landTotal = _landBuckets.ComputeOffsets();
            int staticsTotal = _staticsBuckets.ComputeOffsets();

            Land.EnsureCapacity(landTotal);
            Land.Count = landTotal;
            Statics.EnsureCapacity(staticsTotal);
            Statics.Count = staticsTotal;

            // Pass 2: write sprites at their final sorted positions
            for (int x = 0; x < 8; x++)
            {
                for (int y = 0; y < 8; y++)
                {
                    for (var obj = chunk.GetHeadObject(x, y); obj != null; obj = obj.TNext)
                    {
                        switch (obj)
                        {
                            case GameObjects.Land land:
                                TryAddLand(land);
                                break;

                            case Static staticObj:
                                TryAddStatic(staticObj);
                                break;

                            case Multi multi:
                                TryAddMulti(multi);
                                break;
                        }
                    }
                }
            }

            Land.UploadVertexBuffer(graphicsDevice);
            Statics.UploadVertexBuffer(graphicsDevice);
        }

        public void Clear()
        {
            Land.Reset();
            Land.Dispose();
            Statics.Reset();
            Statics.Dispose();
            IsDirty = true;
        }

        /// <summary>
        /// Resets mesh state for pool reuse. Keeps GPU buffers and arrays allocated.
        /// </summary>
        public void SoftClear()
        {
            Land.SoftReset();
            Statics.SoftReset();
            _landBuckets.Clear();
            _staticsBuckets.Clear();
            IsDirty = true;
        }

        #region Pass 1: Texture counting

        private void CountLand(GameObjects.Land land)
        {
            if (!land.AllowedToDraw || land.IsDestroyed)
                return;

            if (_animatedWaterEffect && land.TileData.IsWet)
                return;

            Texture2D texture;
            if (land.IsStretched)
            {
                ref readonly var texmapInfo = ref Client.Game.UO.Texmaps.GetTexmap(
                    Client.Game.UO.FileManager.TileData.LandData[land.Graphic].TexID
                );

                if (texmapInfo.Texture != null)
                    texture = texmapInfo.Texture;
                else
                {
                    ref readonly var artInfo = ref Client.Game.UO.Arts.GetLand(land.Graphic);
                    if (artInfo.Texture == null)
                        return;
                    texture = artInfo.Texture;
                }
            }
            else
            {
                ref readonly var artInfo = ref Client.Game.UO.Arts.GetLand(land.Graphic);
                if (artInfo.Texture == null)
                    return;
                texture = artInfo.Texture;
            }

            _landBuckets.Count(texture);
        }

        private void CountStatic(Static staticObj)
        {
            if (!staticObj.AllowedToDraw || staticObj.IsDestroyed)
                return;

            CountStaticLike(staticObj, ref staticObj.ItemData, staticObj.Graphic);
        }

        private void CountMulti(Multi multi)
        {
            if (!multi.AllowedToDraw || multi.IsDestroyed)
                return;

            if (multi.State != 0)
                return;

            CountStaticLike(multi, ref multi.ItemData, multi.Graphic);
        }

        private void CountStaticLike(GameObject obj, ref StaticTiles itemData, ushort graphic)
        {
            if (IsStaticExcludedFromMesh(graphic, ref itemData))
                return;

            ref readonly var artInfo = ref Client.Game.UO.Arts.GetArt(graphic);
            if (artInfo.Texture == null || CutUnderStorey(obj, graphic, artInfo.UV.Height))
                return;

            _staticsBuckets.Count(artInfo.Texture);
        }

        #endregion

        #region Pass 2: Vertex building

        private void TryAddLand(GameObjects.Land land)
        {
            if (!land.AllowedToDraw || land.IsDestroyed)
                return;

            if (_animatedWaterEffect && land.TileData.IsWet)
                return;

            ushort hue = land.Hue;
            Vector3 hueVec;
            if (hue != 0)
            {
                hueVec.X = hue - 1;
                hueVec.Y = land.IsStretched
                    ? ShaderHueTranslator.SHADER_LAND_HUED
                    : ShaderHueTranslator.SHADER_HUED;
            }
            else
            {
                hueVec.X = 0;
                hueVec.Y = land.IsStretched
                    ? ShaderHueTranslator.SHADER_LAND
                    : ShaderHueTranslator.SHADER_NONE;
            }
            hueVec.Z = 1f;

            float depth = land.CalculateDepthZ() + 0.5f;
            int baseX = (land.X - land.Y) * 22 - 22;
            int baseY = (land.X + land.Y) * 22 - (land.Z << 2) - 22;

            if (land.IsStretched)
            {
                ref readonly var texmapInfo = ref Client.Game.UO.Texmaps.GetTexmap(
                    Client.Game.UO.FileManager.TileData.LandData[land.Graphic].TexID
                );

                if (texmapInfo.Texture != null)
                {
                    int idx = _landBuckets.GetNextIndex(texmapInfo.Texture);
                    land.MeshSpriteIndex = idx;
                    land.Rounding = RoundingOf(land.X & 7, land.Y & 7);
                    WriteStretchedLand(
                        idx,
                        texmapInfo.Texture,
                        texmapInfo.UV,
                        baseX,
                        baseY + (land.Z << 2),
                        ref land.YOffsets,
                        ref land.NormalTop,
                        ref land.NormalRight,
                        ref land.NormalLeft,
                        ref land.NormalBottom,
                        hueVec,
                        depth,
                        land.X,
                        land.Y,
                        Materials.MaterialLibrary.Instance.LandSurface(land.Graphic),
                        land.Snow,
                        land.Rounding
                    );
                    land.InChunkMesh = true;
                }
                else
                {
                    ref readonly var artInfo = ref Client.Game.UO.Arts.GetLand(land.Graphic);
                    if (artInfo.Texture != null)
                    {
                        int idx = _landBuckets.GetNextIndex(artInfo.Texture);
                        land.MeshSpriteIndex = idx;
                        Land.WriteQuadAt(idx, artInfo.Texture, artInfo.UV,
                            baseX, baseY + (land.Z << 2), hueVec, depth,
                            anchor: WorldAnchors.For(land, baseX + 22, baseY + 22));
                        land.InChunkMesh = true;
                    }
                }
            }
            else
            {
                ref readonly var artInfo = ref Client.Game.UO.Arts.GetLand(land.Graphic);
                if (artInfo.Texture != null)
                {
                    int idx = _landBuckets.GetNextIndex(artInfo.Texture);
                    land.MeshSpriteIndex = idx;
                    Land.WriteQuadAt(idx, artInfo.Texture, artInfo.UV, baseX, baseY, hueVec, depth,
                        anchor: WorldAnchors.For(land, baseX + 22, baseY + 22));
                    land.InChunkMesh = true;
                }
            }
        }

        /// <summary>
        /// Checks if a static/multi should be excluded from the chunk mesh.
        /// </summary>
        /// <summary>
        /// Art taller than a storey, under a floor above, is cut while that floor is drawn and whole
        /// while it is hidden (see GameObject.CeilingCrop), so it is drawn each frame, not meshed.
        /// </summary>
        // Cut by a storey above, or a map static buried under a house (see WorldTilePieces.IsBuried): not meshed.
        // Nor is a door that reaches the storey above, drawn in two parts (see DoorDepth.UnderStorey).
        private static bool CutUnderStorey(GameObject obj, ushort graphic, int artHeight) =>
            obj is Static s && Materials.WorldTilePieces.IsBuried(s)
            || GameObject.CeilingCrop(obj, artHeight, true) > 0
            || DoorDepth.EdgeOf(graphic, artHeight) >= DoorDepth.Edge.Front && DoorDepth.UnderStorey(obj, artHeight, true, out _, out _) > 0;

        internal static bool IsStaticExcludedFromMesh(ushort graphic, ref StaticTiles itemData)
        {
            if (itemData.IsInternal)
                return true;

            if (itemData.IsAnimated)
                return true;

            // Bobs or sways on water.
            if (Water.SwampLife.Floats(graphic))
                return true;

            if (itemData.IsFoliage)
                return true;

            // The trees of the list, and all that sway.
            if (StaticFilters.IsTree(graphic, out _) || Plants.TreeSway.Sways(graphic))
                return true;

            if (StaticFilters.IsRock(graphic))
                return true;

            // Flat things drawn in pieces at several depths, see GroundDecal.
            if (GroundDecal.IsFlat(graphic, in itemData))
                return true;

            // Round things shaded on their own after the world, see ShapeLighting.
            if (Lighting.ShapeLighting.Instance.IsShaped(graphic))
                return true;

            return false;
        }

        private void TryAddStatic(Static staticObj)
        {
            if (!staticObj.AllowedToDraw || staticObj.IsDestroyed)
                return;

            TryAddStaticLike(staticObj, ref staticObj.ItemData, staticObj.Graphic, staticObj.Hue);
        }

        private void TryAddMulti(Multi multi)
        {
            if (!multi.AllowedToDraw || multi.IsDestroyed)
                return;

            if (multi.State != 0)
                return;

            TryAddStaticLike(multi, ref multi.ItemData, multi.Graphic, multi.Hue);
        }

        private void TryAddStaticLike(GameObject obj, ref StaticTiles itemData, ushort graphic, ushort hue)
        {
            if (IsStaticExcludedFromMesh(graphic, ref itemData))
                return;

            Vector3 hueVec = ShaderHueTranslator.GetHueVector(hue, itemData.IsPartialHue, 1f);

            float depth = obj.CalculateDepthZ() + 0.5f;
            int baseX = (obj.X - obj.Y) * 22 - 22;
            int baseY = (obj.X + obj.Y) * 22 - (obj.Z << 2) - 22;

            ref readonly var artInfo = ref Client.Game.UO.Arts.GetArt(graphic);
            if (artInfo.Texture == null || CutUnderStorey(obj, graphic, artInfo.UV.Height))
                return;

            // Doors on a front edge of their tile sort in front of what is on it, see DoorDepth.
            depth += DoorDepth.Bias(graphic, artInfo.UV.Height);

            ref var artIndex = ref Client.Game.UO.FileManager.Arts.File.GetValidRefEntry(graphic + 0x4000);
            artIndex.Width = (short)((artInfo.UV.Width >> 1) - 22);
            artIndex.Height = (short)(artInfo.UV.Height - 44);

            int posX = baseX - artIndex.Width;
            int posY = baseY - artIndex.Height;

            Rectangle uv = artInfo.UV;

            int idx = _staticsBuckets.GetNextIndex(artInfo.Texture);
            obj.MeshSpriteIndex = idx;
            Statics.WriteQuadAt(idx, artInfo.Texture, uv, posX, posY, hueVec, depth,
                anchor: WorldAnchors.For(obj, baseX + 22, baseY + 22));
            obj.InChunkMesh = true;
        }

        private static Vector4 RoundingOf(int x, int y)
        {
            if (!_anyRounds)
            {
                return Vector4.Zero;
            }

            const int ROW = Materials.SnowRounding.CORNERS;
            int at = y * ROW + x;

            return new Vector4(_rounds[at], _rounds[at + 1], _rounds[at + ROW], _rounds[at + ROW + 1]);
        }

        private void WriteStretchedLand(
            int index,
            Texture2D texture, Rectangle sourceRect,
            int posX, int posY,
            ref YOffsets yOffsets,
            ref Vector3 normalTop, ref Vector3 normalRight,
            ref Vector3 normalLeft, ref Vector3 normalBottom,
            Vector3 hue, float depth, int tileX, int tileY, byte material, SnowHold snow, Vector4 rounding)
        {
            ref var vertex = ref Land.Vertices[index];

            // Half-pixel inset to prevent texture bleeding at tile seams
            float sourceX = (sourceRect.X + 0.5f) / (float)texture.Width;
            float sourceY = (sourceRect.Y + 0.5f) / (float)texture.Height;
            float sourceW = (sourceRect.Width - 1f) / (float)texture.Width;
            float sourceH = (sourceRect.Height - 1f) / (float)texture.Height;

            vertex.TextureCoordinate0.X = sourceX;
            vertex.TextureCoordinate0.Y = sourceY;
            vertex.TextureCoordinate0.Z = rounding.X;
            vertex.TextureCoordinate1.X = sourceW + sourceX;
            vertex.TextureCoordinate1.Y = sourceY;
            vertex.TextureCoordinate1.Z = rounding.Y;
            vertex.TextureCoordinate2.X = sourceX;
            vertex.TextureCoordinate2.Y = sourceH + sourceY;
            vertex.TextureCoordinate2.Z = rounding.Z;
            vertex.TextureCoordinate3.X = sourceW + sourceX;
            vertex.TextureCoordinate3.Y = sourceH + sourceY;
            vertex.TextureCoordinate3.Z = rounding.W;

            vertex.Normal0 = normalTop;
            vertex.Normal1 = normalRight;
            vertex.Normal2 = normalLeft;
            vertex.Normal3 = normalBottom;

            vertex.Position0.X = posX + 22;
            vertex.Position0.Y = posY - yOffsets.Top;
            vertex.Position1.X = posX + 44;
            vertex.Position1.Y = posY + (22 - yOffsets.Right);
            vertex.Position2.X = posX;
            vertex.Position2.Y = posY + (22 - yOffsets.Left);
            vertex.Position3.X = posX + 22;
            vertex.Position3.Y = posY + (44 - yOffsets.Bottom);

            vertex.Position0.Z = vertex.Position1.Z = vertex.Position2.Z = vertex.Position3.Z = depth;

            vertex.Hue0 = vertex.Hue1 = vertex.Hue2 = vertex.Hue3 = hue;

            float w = WorldAnchor.GroundW(material, snow);

            // Each corner's own place and height, so every pixel of the slope knows where it is.
            vertex.World0 = new Vector4(tileX - 0.5f, tileY - 0.5f, yOffsets.Top / 4f, w);
            vertex.World1 = new Vector4(tileX + 0.5f, tileY - 0.5f, yOffsets.Right / 4f, w);
            vertex.World2 = new Vector4(tileX - 0.5f, tileY + 0.5f, yOffsets.Left / 4f, w);
            vertex.World3 = new Vector4(tileX + 0.5f, tileY + 0.5f, yOffsets.Bottom / 4f, w);

            Land.Textures[index] = texture;
        }

        #endregion
    }
}
