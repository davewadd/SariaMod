using System;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class LocatorPelletScalingTests
{
    private static void CheckHeadCallbackBatch(GraphicsDevice device, SpriteBatch batch, RenderTarget2D target)
    {
        using var otherBatch = new SpriteBatch(device);
        var pellets = Enumerable.Range(0, 999).Select(i => NewPellet(i,
            new Vector2(150 + i % 40 * 12, 80 + i / 40 * 12))).ToArray();
        var heads = pellets.Select(p => (Action)(() => LocatorPelletHeadReference.Draw(p.Projectile))).ToArray();
        foreach (var pellet in pellets)
        {
            pellet.Projectile.alpha = 127;
            object visuals = typeof(LocatorPellet).GetField("tailVisuals", All).GetValue(pellet);
            visuals.GetType().GetField("DrawTail", All).SetValue(visuals, false);
        }
        void Begin(SpriteBatch current, BlendState blend) => current.Begin(SpriteSortMode.Deferred, blend,
            SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone, null,
            GameMain.GameViewMatrix.TransformationMatrix);
        int callbacks = 0, scene = 0;
        float savedTime = GameMain.GlobalTimeWrappedHourly;
        ulong sequence = 0;
        Func<Projectile, Color, Color?> hook = (projectile, color) =>
        {
            callbacks++;
            sequence = unchecked((sequence ^ color.PackedValue ^ (uint)projectile.whoAmI) * 1099511628211UL);
            if (callbacks == 15)
            {
                if (scene == 1)
                    GameMain.spriteBatch.Draw(TextureAssets.MagicPixel.Value, new Rectangle(146, 74, 18, 18), Color.Gold);
                if (scene == 2) { GameMain.spriteBatch.End(); Begin(GameMain.spriteBatch, BlendState.AlphaBlend); }
                if (scene == 3) GameMain.GameViewMatrix.Zoom = new Vector2(1.3f);
                if (scene == 4) { GameMain.spriteBatch.End(); Begin(GameMain.spriteBatch, BlendState.Additive); }
                if (scene == 5)
                {
                    GameMain.spriteBatch.End();
                    GameMain.spriteBatch = otherBatch;
                    Begin(otherBatch, BlendState.AlphaBlend);
                }
                if (scene == 6) GameMain.GlobalTimeWrappedHourly += .375f;
            }
            return new Color(color.B, color.R, color.G, color.A);
        };
        MethodInfo alpha = typeof(ProjectileLoader).GetMethod("GetAlpha", All);
        HookEndpointManager.Add(alpha, hook);
        try
        {
            (Color[] Pixels, int Calls, ulong Sequence) Render(bool combined)
            {
                GameMain.spriteBatch = batch;
                GameMain.GameViewMatrix.Zoom = Vector2.One;
                GameMain.screenPosition = Vector2.Zero;
                GameMain.GlobalTimeWrappedHourly = .8125f;
                device.SetRenderTarget(target); device.Clear(new Color(18, 23, 34));
                callbacks = 0; sequence = 14695981039346656037UL;
                Begin(batch, BlendState.AlphaBlend);
                for (int i = 0; i < pellets.Length; i++)
                    if (!combined || !drawFlight(pellets[i])) heads[i]();
                GameMain.spriteBatch.End();
                device.SetRenderTarget(null);
                var pixels = new Color[target.Width * target.Height]; target.GetData(pixels);
                return (pixels, callbacks, sequence);
            }
            for (scene = 0; scene < 7; scene++)
            {
                var expected = Render(false);
                var actual = Render(true);
                Check(expected.Pixels.SequenceEqual(actual.Pixels)
                    && expected.Calls == actual.Calls && expected.Sequence == actual.Sequence,
                    "999 heads retain pixels and alpha callback order through in-callback sprite/batch/camera changes: " + scene);
            }
            Check(((short[])typeof(LocatorTrailRenderer).GetField("flightIndices", All).GetValue(null)).Any(i => i < 0),
                "real GPU parity exercises the unsigned half of the 16-bit index range");
            Console.WriteLine("PASS: 999-head buffer boundaries, unsigned GPU indices, exact callbacks and live SpriteBatch/view changes.");
        }
        finally
        {
            HookEndpointManager.Remove(alpha, hook);
            GameMain.spriteBatch = batch;
            GameMain.GameViewMatrix.Zoom = Vector2.One;
            GameMain.GlobalTimeWrappedHourly = savedTime;
        }
    }
}
