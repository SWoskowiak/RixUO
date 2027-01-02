using Microsoft.Xna.Framework.Graphics;

namespace ClassicUO.Renderer.Effects
{
    internal class BasicUOEffect : Effect
    {
        public BasicUOEffect(GraphicsDevice graphicsDevice) : base(graphicsDevice, Resources.GetUOShader().ToArray())
        {
            MatrixTransform = Parameters["MatrixTransform"];
            WorldMatrix = Parameters["WorldMatrix"];
            Viewport = Parameters["Viewport"];
            Brighlight = Parameters["Brightlight"];
            CircleOfTransparencyRadius = Parameters["CircleOfTransparencyRadius"];
            CircleOfTransparencyUnder = Parameters["CircleOfTransparencyUnder"];
            GridCentre = Parameters["GridCentre"];
            GridSize = Parameters["GridSize"];
            ShadowFill = Parameters["ShadowFill"];
            ShadowSoftness = Parameters["ShadowSoftness"];
            LightShape = Parameters["LightShape"];
            UseWet = Parameters["UseWet"];
            ReliefStrength = Parameters["ReliefStrength"];
            CutZ = Parameters["CutZ"];
            CutLand = Parameters["CutLand"];
            SnowFades = Parameters["SnowFades"];
            SnowRounds = Parameters["SnowRounds"];
            Wind = Parameters["Wind"];
            UseSunMap = Parameters["UseSunMap"];
            SunRight = Parameters["SunRight"];
            SunUp = Parameters["SunUp"];
            SunToward = Parameters["SunToward"];
            SunCentre = Parameters["SunCentre"];
            SunExtent = Parameters["SunExtent"];
            SunRange = Parameters["SunRange"];
            SunTexel = Parameters["SunTexel"];
            SunSoftness = Parameters["SunSoftness"];

            _huePass = Techniques["HueTechnique"].Passes[0];
            _lightPass = Techniques["LightTechnique"].Passes[0];
            _worldLightPass = Techniques["WorldLightTechnique"].Passes[0];
            CurrentTechnique = Techniques["HueTechnique"];
            Pass = _huePass;
        }

        private readonly EffectPass _huePass;
        private readonly EffectPass _lightPass;
        private readonly EffectPass _worldLightPass;

        /// <summary>
        /// Draws lights dimmed by the walls between them and each pixel (with <paramref name="shaped"/>
        /// also by true distance and by how each surface faces them), or everything as usual.
        /// </summary>
        public void UseLightTechnique(bool on, bool shaped)
        {
            CurrentTechnique = Techniques[!on ? "HueTechnique" : shaped ? "WorldLightTechnique" : "LightTechnique"];
            Pass = !on ? _huePass : shaped ? _worldLightPass : _lightPass;
        }

        public EffectParameter MatrixTransform { get; }
        public EffectParameter WorldMatrix { get; }
        public EffectParameter Viewport { get; }
        public EffectParameter Brighlight { get; }
        public EffectParameter CircleOfTransparencyRadius { get; }
        public EffectParameter CircleOfTransparencyUnder { get; }
        public EffectParameter GridCentre { get; }
        public EffectParameter GridSize { get; }
        public EffectParameter ShadowFill { get; }
        public EffectParameter ShadowSoftness { get; }
        public EffectParameter LightShape { get; }
        public EffectParameter UseWet { get; }
        public EffectParameter ReliefStrength { get; }
        public EffectParameter CutZ { get; }
        public EffectParameter CutLand { get; }
        public EffectParameter SnowFades { get; }
        public EffectParameter SnowRounds { get; }
        public EffectParameter Wind { get; }
        public EffectParameter UseSunMap { get; }
        public EffectParameter SunRight { get; }
        public EffectParameter SunUp { get; }
        public EffectParameter SunToward { get; }
        public EffectParameter SunCentre { get; }
        public EffectParameter SunExtent { get; }
        public EffectParameter SunRange { get; }
        public EffectParameter SunTexel { get; }
        public EffectParameter SunSoftness { get; }
        public EffectPass Pass { get; private set; }
    }
}
