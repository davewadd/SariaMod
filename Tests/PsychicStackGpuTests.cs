using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

// Psychic stacks (Effects/Saria/PsychicVisuals.cs, DrawStacked): 100 Psychics on
// one spot used to draw 100 full sets of ring artwork. Now the first 3 draw, each
// standing for a third of the rest through PsychicSpriteBatch.StackWeight. This
// renders both ways at several moments of the animation, saves the pictures and
// reports how far apart they are and how long each takes on the graphics card.
// Run with SARIA_GPU_FILTER=psychic-stack.
internal static partial class PsychicSpriteGpuTests
{
    private static void CheckPsychicStack(GraphicsDevice device, SpriteBatch batch, RenderTarget2D target, Type animation, Type renderer)
    {
        const string output = "Performance/Temporary/LiveCapture/PsychicStack";
        Directory.CreateDirectory(output);
        var draw = (Action<Vector2, float, float, float, bool, bool, bool>)animation.GetMethod("DrawAt", All)
            .CreateDelegate(typeof(Action<Vector2, float, float, float, bool, bool, bool>));
        FieldInfo weight = renderer.GetField("StackWeight", All);
        var background = new Color(28, 34, 43);
        var full = new Color[target.Width * target.Height];
        var thinned = new Color[full.Length];
        var onePixel = new Color[1];

        double Render(int copies, float stackWeight, float time, Color[] pixels)
        {
            var timer = Stopwatch.StartNew();
            device.SetRenderTarget(target); device.Clear(background);
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp,
                DepthStencilState.None, RasterizerState.CullNone, null, Matrix.Identity);
            weight.SetValue(null, stackWeight);
            try { for (int i = 0; i < copies; i++) draw(new Vector2(256, 269), time, 2.24f, 1f, true, true, true); }
            finally { weight.SetValue(null, 1f); }
            batch.End(); device.SetRenderTarget(null);
            target.GetData(0, new Rectangle(0, 0, 1, 1), onePixel, 0, 1);
            double milliseconds = timer.Elapsed.TotalMilliseconds;
            target.GetData(pixels);
            return milliseconds;
        }

        void Save(string name)
        {
            using var file = File.Create(Path.Combine(output, name + ".png"));
            target.SaveAsPng(file, target.Width, target.Height);
        }

        foreach (float time in new[] { 1.5f, 2.5f, 4f, 5.4f, 7f })
        {
            Render(100, 1f, time, full);
            double fullMs = Render(100, 1f, time, full); Save($"Full100_{time:F1}s");
            Render(3, 1f + 97f / 3f, time, thinned);
            double thinMs = Render(3, 1f + 97f / 3f, time, thinned); Save($"Thinned3_{time:F1}s");
            int maxError = 0, over8 = 0, colored = 0; long sum = 0;
            for (int i = 0; i < full.Length; i++)
            {
                Color a = full[i], b = thinned[i];
                if (a != background || b != background) colored++;
                int error = Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));
                maxError = Math.Max(maxError, error); sum += error;
                if (error > 8) over8++;
            }
            Console.WriteLine($"Psychic stack t={time:F1}s: full 100 draws {fullMs:F2} ms, 3 weighted draws {thinMs:F2} ms; "
                + $"colored pixels={colored}, mean channel error={sum / (double)Math.Max(1, colored):F2}, max={maxError}, pixels off by more than 8={over8}");
            // The look is reported, not checked: 100 real copies saturate more (the
            // ribbons' shader strength and the screen-blended lights compound in a
            // way one weighted copy cannot repeat); the user judges the pictures.
            Check(thinMs * 5 < fullMs, $"a 3-draw stack is at least 5x cheaper than 100 draws at {time:F1}s");
        }
        Console.WriteLine($"Psychic stack images saved to {Path.GetFullPath(output)}");
    }
}
