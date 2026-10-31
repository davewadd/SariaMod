using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using MonoMod.RuntimeDetour;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.GameContent.Shaders;

internal static partial class WaterSummonFieldGpuTests
{
    private static void CheckPulseRippleGpu(GraphicsDevice device, ContentManager content, WaterShaderData water,
        Func<Color[]> step, Func<Texture2D, Asset<Texture2D>> asset)
    {
        Type type = typeof(WaterSummonPulseRipples);
        var system = new WaterSummonPulseRipples();
        system.Load(); system.OnWorldUnload();
        type.GetMethod("PrepareGraphics", All).Invoke(null, null);
        void Set(string name, object value) => typeof(WaterShaderData).GetField(name, All).SetValue(water, value);
        void Quality(int quality)
        {
            Main.WaveQuality = quality;
            water.Update(new GameTime(TimeSpan.Zero, TimeSpan.FromSeconds(1d / 60d)));
            // Isolate the pulse from unrelated actors and the fixture's absent native tile cache.
            Set("_useViscosityFilter", false); Set("_usePlayerWaves", false); Set("_useProjectileWaves", false);
        }
        Quality(2);
        var projectile = new Projectile { active = true, Center = new Vector2(400, 310), timeLeft = 24 };
        type.GetMethod("Start", All).Invoke(null, new object[] { projectile });
        var masks = new List<Vector4>();
        void ReadMasks()
        {
            masks.Clear(); type.GetMethod("AppendMasks", All).Invoke(null, new object[] { masks });
        }
        Vector2 Radii(int age) => (Vector2)type.GetMethod("RadiiAtAge", All).Invoke(null, new object[] { age });
        Color[] Capture()
        {
            Set("_clearNextFrame", true);
            return step();
        }
        long Energy(Color[] pixels)
        {
            Color neutral = pixels[0];
            return pixels.Sum(p => (long)Math.Abs(p.R - neutral.R) + Math.Abs(p.G - neutral.G) + Math.Abs(p.B - neutral.B));
        }
        string output = "Performance/Temporary/Reports/WaterSummonPulseRipples";
        Directory.CreateDirectory(output);
        long fullEnergy = 0;
        for (int age = 1; age <= 73; age++)
        {
            system.PostUpdateEverything();
            if (age == 24) projectile.active = false;
            if (!new[] { 2, 8, 24, 40, 60, 70, 73 }.Contains(age)) continue;
            Color[] pixels = Capture();
            long energy = Energy(pixels);
            ReadMasks();
            if (age < 70)
            {
                Vector2 radii = Radii(age);
                Color neutral = pixels[0];
                var changed = Enumerable.Range(0, pixels.Length).Where(i => pixels[i] != neutral).ToArray();
                double radialError = changed.Select(i =>
                {
                    Vector2 offset = new Vector2((i % 200 + .5f) * 4f, (i / 200 + .5f) * 4f) - projectile.Center;
                    float radius = 1f / (Vector2.Normalize(offset) / radii).Length();
                    return Math.Abs(offset.Length() - radius);
                }).DefaultIfEmpty(999).Average();
                int quadrants = changed.Select(i => ((i % 200) >= 100 ? 1 : 0) + ((i / 200) >= 78 ? 2 : 0)).Distinct().Count();
                Console.WriteLine($"Pulse GPU age={age}, radii={radii}, energy={energy}, radialError={radialError}, quadrants={quadrants}");
                Check(energy > 100 && radialError < 12 && quadrants == 4,
                    "native pulse wave follows the full bubble circumference at age " + age);
                Check(masks.Count == 1 && masks[0].Z >= radii.Y && masks[0].Z <= 304f,
                    "first pulse refraction remains visible at its front without enlarging the final field, age=" + age);
                Check(pixels[77 * 200 + 100] == neutral, "pulse leaves the center calm instead of disturbing a filled disk, age=" + age);
                if (age == 40)
                {
                    fullEnergy = energy;
                    double[] angularEnergy = Enumerable.Range(0, 256).Select(index =>
                    {
                        double angle = MathHelper.TwoPi * index / 256d;
                        double sum = 0;
                        for (int offset = -3; offset <= 3; offset++)
                        {
                            int x = (int)Math.Floor(100 + Math.Cos(angle) * (radii.X / 4 + offset));
                            int y = (int)Math.Floor(77.5 + Math.Sin(angle) * (radii.Y / 4 + offset));
                            sum += Math.Abs(pixels[y * 200 + x].G - neutral.G);
                        }
                        return sum;
                    }).ToArray();
                    double mean = angularEnergy.Average();
                    double variation = Math.Sqrt(angularEnergy.Average(value => Math.Pow(value - mean, 2))) / mean;
                    Console.WriteLine($"Continuous front diagnostic: angular variation={variation:F4}, min={angularEnergy.Min():F1}, mean={mean:F1}");
                    Check(variation < .195 && angularEnergy.Min() > 20,
                        "pulse front has continuous coverage without the repeated strength peaks of circular stamps");
                }
                if (age == 8 || age == 40)
                {
                    using var texture = new Texture2D(device, 200, 160); texture.SetData(pixels);
                    using var png = File.Create(Path.Combine(output, "PulseWaveAge" + age + ".png")); texture.SaveAsPng(png, 200, 160);
                }
            }
            if (age == 70) Check(energy < fullEnergy / 4, "pulse wave fades with the shrinking bubble sprites near the end");
            if (age == 73) Check(masks.Count == 0 && energy == 0, "pulse visual finishes completely after the damage projectile has expired");
        }
        type.GetMethod("Start", All).Invoke(null, new object[] { projectile });
        for (int i = 0; i < 12; i++) system.PostUpdateEverything();
        foreach (int quality in new[] { 0, 1, 2, 3 })
        {
            Quality(quality);
            long energy = Energy(Capture());
            Check(quality < 2 ? energy == 0 : energy > 100,
                "pulse uses vanilla's custom-wave setting at quality " + quality);
        }
        Set("_lastDistortionDrawOffset", new Vector2(-20, -12));
        Main.screenPosition = new Vector2(80, 48);
        Color[] scrolled = Capture();
        Set("_lastDistortionDrawOffset", Vector2.Zero); Main.screenPosition = Vector2.Zero;
        Color[] original = Capture();
        Check(Enumerable.Range(20, 165).All(x => Enumerable.Range(12, 135).All(y =>
            original[y * 200 + x] == scrolled[(y - 12) * 200 + x - 20])),
            "pulse remains aligned with its world position when the camera moves");
        foreach (float zoom in new[] { 1.5f, 2f })
        {
            Main.GameViewMatrix.Zoom = new Vector2(zoom);
            Check(Capture().SequenceEqual(original),
                "pulse stays in native world coordinates without applying camera zoom twice at " + zoom);
        }
        Main.GameViewMatrix.Zoom = Vector2.One;
        system.OnWorldUnload(); ReadMasks();
        Check(masks.Count == 0 && Energy(Capture()) == 0, "world exit clears pulse emitters and their temporary masks");
        Quality(2);
        type.GetMethod("Start", All).Invoke(null, new object[] { projectile });
        type.GetMethod("Start", All).Invoke(null, new object[] { projectile });
        for (int i = 0; i < 12; i++) system.PostUpdateEverything();
        int renderedAfterExit = 0;
        using (var exitDuringDraw = new Hook(type.GetMethod("DrawRing", All),
            (Action<Action<GraphicsDevice, Vector2, Vector2, float>, GraphicsDevice, Vector2, Vector2, float>)
            ((orig, graphics, center, radii, opacity) =>
            {
                if (renderedAfterExit++ == 0)
                    Task.Run(() => system.OnWorldUnload()).GetAwaiter().GetResult();
                orig(graphics, center, radii, opacity);
            })))
        {
            Check(Energy(Capture()) > 0 && renderedAfterExit == 2,
                "save worker clears emitters during the first GPU ring while both value snapshots finish safely");
        }
        ReadMasks();
        Check(masks.Count == 0 && Energy(Capture()) == 0,
            "the frame after concurrent world exit has no stale emitters or masks");
        Main.dedServ = true;
        type.GetMethod("Start", All).Invoke(null, new object[] { projectile });
        ReadMasks();
        Check(masks.Count == 0, "dedicated server does not create cosmetic pulse emitters");
        Main.dedServ = false;
        system.Unload();
    }
}
