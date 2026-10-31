using System;
using System.Diagnostics;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using ReLogic.Graphics;
using SariaMod.NPCs;
using Terraria;
using Terraria.GameContent;
using Terraria.UI.Chat;
using GameMain = Terraria.Main;

internal static partial class PsychicFieldRuntimeTests
{
    private static void EnemyVisualRules(GraphicsDevice device, SpriteBatch batch, ContentManager content)
    {
        var oldFont = FontAssets.MouseText;
        var font = content.Load<DynamicSpriteFont>("Fonts/Mouse_Text");
        var asset = (Asset<DynamicSpriteFont>)Activator.CreateInstance(typeof(Asset<DynamicSpriteFont>), All,
            null, new object[] { "enemy-label-fixture" }, null);
        foreach (var field in asset.GetType().GetFields(All).Where(f => !f.IsStatic))
        {
            if (field.FieldType == typeof(DynamicSpriteFont)) field.SetValue(asset, font);
            if (field.FieldType.IsEnum && Enum.GetNames(field.FieldType).Contains("Loaded"))
                field.SetValue(asset, Enum.Parse(field.FieldType, "Loaded"));
        }
        FontAssets.MouseText = asset;
        var draw = (Action<SpriteBatch, int, Vector2>)typeof(PsychicFieldGlobalNPC).GetMethod("DrawPower", All)
            .CreateDelegate(typeof(Action<SpriteBatch, int, Vector2>));
        var labels = new[] { "0", "1", "2", "3", "4", "5", "6" };
        using var target = new RenderTarget2D(device, 512, 256, false, SurfaceFormat.Color, DepthFormat.None);
        var expected = new Color[target.Width * target.Height]; var actual = new Color[expected.Length];
        Vector2 oldShadow = ChatManager.ShadowDirections[0]; byte oldTextColor = GameMain.mouseTextColor;
        try
        {
            int images = 0;
            foreach (float zoom in new[] { .3f, .65f, 1f, 1.5f })
            foreach (Color background in new[] { Color.Transparent, new Color(28, 36, 62) })
            for (int variant = 0; variant < 3; variant++)
            {
                ChatManager.ShadowDirections[0] = variant == 2 ? new Vector2(-.75f, .25f) : oldShadow;
                GameMain.mouseTextColor = (byte)(variant == 0 ? 255 : 113);
                Matrix transform = Matrix.CreateScale(zoom) * Matrix.CreateTranslation(5.37f, 3.13f, 0);
                foreach (bool optimized in new[] { false, true })
                {
                    device.SetRenderTarget(target); device.Clear(background);
                    batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp,
                        DepthStencilState.None, RasterizerState.CullNone, null, transform);
                    for (int power = 1; power <= 6; power++)
                    {
                        Vector2 position = new(20 + power * 40 + (variant == 0 ? 0 : .25f), 40.75f);
                        if (optimized) draw(batch, power, position);
                        else Utils.DrawBorderString(batch, labels[power], position, Color.White, .7f);
                    }
                    batch.End(); device.SetRenderTarget(null);
                    target.GetData(optimized ? actual : expected);
                }
                Check(expected.Any(pixel => pixel != background), "native enemy digits actually draw at zoom" + zoom);
                Check(expected.SequenceEqual(actual), "enemy digits match native shadows and text at zoom" + zoom + ", variant" + variant);
                images++;
            }
            ChatManager.ShadowDirections[0] = oldShadow;
            var fence = new Color[1];
            foreach (bool optimized in new[] { false, true })
            {
                void Render()
                {
                    device.SetRenderTarget(target); device.Clear(Color.Transparent); batch.Begin();
                    for (int n = 0; n < 200; n++)
                    {
                        Vector2 position = new(n % 25 * 20.25f, n / 25 * 24.75f);
                        if (optimized) draw(batch, n % 6 + 1, position);
                        else Utils.DrawBorderString(batch, labels[n % 6 + 1], position, Color.White, .7f);
                    }
                    batch.End(); device.SetRenderTarget(null);
                }
                for (int frame = 0; frame < 30; frame++) Render();
                var times = new double[120]; long bytes = 0;
                for (int frame = 0; frame < times.Length; frame++)
                {
                    long before = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
                    Render(); times[frame] = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
                    bytes += GC.GetAllocatedBytesForCurrentThread() - before;
                    target.GetData(0, new Rectangle(0, 0, 1, 1), fence, 0, 1);
                }
                Array.Sort(times);
                Console.WriteLine($"200 enemy labels {(optimized ? "direct font" : "native chat")}: CPU={times[60]:F4}/{times[114]:F4}ms median/p95, bytes/frame={bytes / times.Length}");
                if (optimized) Check(bytes == 0, "direct enemy digit drawing has no warm per-frame allocations");
            }
            Console.WriteLine($"Enemy label parity: {images} images covering all six digits.");
        }
        finally
        {
            FontAssets.MouseText = oldFont; ChatManager.ShadowDirections[0] = oldShadow;
            GameMain.mouseTextColor = oldTextColor; device.SetRenderTarget(null);
        }
    }
}
