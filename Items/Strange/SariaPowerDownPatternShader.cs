using System;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    /// <summary>
    /// Loader for the retained GPU power-down pattern renderer. Loading
    /// failures fail closed and leave the effect undrawn.
    /// </summary>
    public static class SariaPowerDownPatternShader
    {
        private const string EffectPath = "SariaMod/Effects/SariaPowerDownPattern.fxb";
        private static Effect _effect;
        private static bool _loadAttempted;
        private static bool _loadSucceeded;

        public static bool TryLoad(out Effect effect)
        {
            effect = null;
            if (_loadAttempted)
            {
                effect = _loadSucceeded ? _effect : null;
                return effect != null;
            }

            _loadAttempted = true;
            if (!ModContent.FileExists(EffectPath))
                return false;

            try
            {
                byte[] effectBytes = ModContent.GetFileBytes(EffectPath);
                _effect = new Effect(Main.graphics.GraphicsDevice, effectBytes);
                effect = _effect;
                _loadSucceeded = effect != null;
            }
            catch (Exception)
            {
                _effect = null;
                _loadSucceeded = false;
                effect = null;
            }

            return _loadSucceeded;
        }

        public static void Unload()
        {
            Effect old = _effect;
            _effect = null;
            if (old != null) Main.QueueMainThreadAction(old.Dispose);
            _loadAttempted = false;
            _loadSucceeded = false;
        }
    }
}
