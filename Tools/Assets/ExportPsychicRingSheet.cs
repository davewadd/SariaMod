// Offline editing references only. Retains the original procedural ring template.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static class ExportPsychicRingSheet
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private const string Output = "Performance/Temporary/Reports/PsychicRingSheet";
    private const int Width = 96, CellHeight = 48, Rows = 5;

    public static int Main()
    {
        const string install = "C:/Program Files (x86)/Steam/steamapps/common/tModLoader";
        string native = Path.Combine(install, "Libraries/Native/Windows");
        Environment.SetEnvironmentVariable("PATH", native + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"));
        Environment.SetEnvironmentVariable("FNA3D_FORCE_DRIVER", "D3D11");
        Environment.SetEnvironmentVariable("SDL_AUDIODRIVER", "dummy");
        string[] libraries = Directory.GetFiles(Path.Combine(install, "Libraries"), "*.dll", SearchOption.AllDirectories)
            .Where(p => !p.Contains("runtimes") && !p.Contains("Native")).ToArray();
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string path = name.Name == "tModLoader" ? Path.Combine(install, "tModLoader.dll")
                : libraries.FirstOrDefault(p => Path.GetFileNameWithoutExtension(p) == name.Name);
            return path == null ? null : context.LoadFromAssemblyPath(path);
        };
        try { Render(native); return 0; }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Render(string native)
    {
        Directory.CreateDirectory(Output);
        NativeLibrary.SetDllImportResolver(typeof(Game).Assembly, (name, assembly, search) =>
        {
            string path = Path.Combine(native, Path.GetFileNameWithoutExtension(name) + ".dll");
            return File.Exists(path) ? NativeLibrary.Load(path) : IntPtr.Zero;
        });
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, Path.GetFullPath(Output));
        typeof(Terraria.Program).GetProperty("SavePathShared").SetValue(null, Path.GetFullPath(Output));
        using var game = new Game();
        using var manager = new GraphicsDeviceManager(game) { PreferredBackBufferWidth = Width, PreferredBackBufferHeight = CellHeight * Rows };
        ((IGraphicsDeviceManager)manager).CreateDevice();
        GraphicsDevice device = manager.GraphicsDevice;
        using var batch = new SpriteBatch(device);
        using var target = new RenderTarget2D(device, Width, CellHeight * Rows);
        using var content = new ContentManager(game.Services, Directory.GetCurrentDirectory());
        Effect shader = content.Load<Effect>("Effects/PsychicSprites");
        GameMain.spriteBatch = batch; GameMain.screenWidth = Width; GameMain.screenHeight = CellHeight * Rows;
        GameMain.screenPosition = Vector2.Zero; GameMain.dedServ = false; GameMain.netMode = 0;
        GameMain.GameViewMatrix = new Terraria.Graphics.SpriteViewMatrix(device) { Zoom = Vector2.One };
        var textures = new Texture2D[14];
        for (int i = 1; i <= 13; i++)
        {
            using var stream = File.OpenRead(i <= 11 ? $"Items/Strange/Psychic{i}.png"
                : i == 12 ? "Dusts/StaticDustNormalBlue.png" : "Dusts/PsychicShimmerDust.png");
            textures[i] = Texture2D.FromStream(device, stream);
        }
        Type renderer = typeof(Psychic).Assembly.GetType("SariaMod.Items.Strange.PsychicSpriteBatch", true);
        renderer.GetMethod("Initialize", All).Invoke(null, new object[] { device, textures, shader });
        var begin = (Action<Vector2, float, float>)renderer.GetMethod("Begin", All).CreateDelegate(typeof(Action<Vector2, float, float>));
        var transform = (Action<Matrix>)renderer.GetMethod("SetTransform", All).CreateDelegate(typeof(Action<Matrix>));
        var ring = (Action<Vector2, Vector2, float, float, float, int, float, float, float, bool>)renderer.GetMethod("DrawCastRingArc", All)
            .CreateDelegate(typeof(Action<Vector2, Vector2, float, float, float, int, float, float, float, bool>));
        var flush = (Action)renderer.GetMethod("Flush", All).CreateDelegate(typeof(Action));
        device.SetRenderTarget(target); device.Clear(Color.Black);
        // The full-size rim shapes, with their normal ring strength. Animation,
        // trailing echoes and the faint cylinder light stay separate in game.
        begin(new Vector2(Width / 2, CellHeight / 2), 1f, 1f); transform(Matrix.Identity);
        foreach (float start in new[] { MathHelper.PiOver2, -MathHelper.PiOver2 })
            ring(Vector2.Zero, new Vector2(5.5f, 18f), 0f, .9f, .72f, 24, start, MathHelper.Pi, 0f, false);
        flush();
        begin(new Vector2(Width / 2, CellHeight * 1.5f), 1f, 1f); transform(Matrix.Identity);
        foreach (float start in new[] { MathHelper.Pi, 0f })
            ring(Vector2.Zero, new Vector2(44f, 10f), 0f, 1.3f, .66f, 32, start, MathHelper.Pi, 0f, true);
        flush();

        using var pixel = new Texture2D(device, 1, 1); pixel.SetData(new[] { Color.White });
        var jump = new PsychicJumpPlatformProjectile();
        var owner = new Projectile();
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(jump, owner);
        var half = (Action<Texture2D, Vector2, float, float, Color, float>)typeof(PsychicJumpPlatformProjectile)
            .GetMethod("DrawEllipseHalf", All).CreateDelegate(typeof(Action<Texture2D, Vector2, float, float, Color, float>), jump);
        batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
            DepthStencilState.None, RasterizerState.CullNone, null, Matrix.Identity);
        for (int row = 2; row < Rows; row++)
            foreach (bool front in new[] { false, true })
            {
                owner.ai[0] = front ? 1f : 0f;
                Vector2 center = new(Width / 2, CellHeight * (row + .5f));
                if (row == 4)
                {
                    half(pixel, center, 42f, 42f * .09f, Color.HotPink * .14f, 5f);
                    half(pixel, center, 42f, 42f * .09f, Color.DeepPink * .38f, 2.4f);
                    half(pixel, center, 42f, 42f * .09f, Color.LightPink * .45f, .9f);
                }
                else
                {
                    half(pixel, center, 42f, 8f, (row == 2 ? Color.DeepPink * .72f : Color.DarkMagenta * .58f), 6f);
                    half(pixel, center, 42f, 8f, row == 2 ? Color.HotPink : Color.DeepPink * .88f, 3.2f);
                    half(pixel, center, 42f, 8f, row == 2 ? Color.Lerp(Color.HotPink, Color.White, .35f) : Color.HotPink, 1.2f);
                }
            }
        batch.End(); device.SetRenderTarget(null);
        var captured = new Color[Width * CellHeight * Rows]; target.GetData(captured);
        Color[] Convert(bool blocks)
        {
            var result = new Color[captured.Length];
            int step = blocks ? 2 : 1;
            for (int y = 0; y < CellHeight * Rows; y += step)
                for (int x = 0; x < Width; x += step)
                {
                    int r = 0, g = 0, b = 0, visible = 0;
                    for (int dy = 0; dy < step; dy++) for (int dx = 0; dx < step; dx++)
                    {
                        Color c = captured[(y + dy) * Width + x + dx]; r += c.R; g += c.G; b += c.B;
                        if (c.R != 0 || c.G != 0 || c.B != 0) visible++;
                    }
                    r /= step * step; g /= step * step; b /= step * step;
                    int a = Math.Max(r, Math.Max(g, b));
                    // Preserve the empty interior when the very flat support
                    // ellipse's two-pixel opening straddles the block grid.
                    if (blocks && visible <= 2) a = 0;
                    Color color = a == 0 ? Color.Transparent : new Color(r * 255 / a, g * 255 / a, b * 255 / a, a);
                    for (int dy = 0; dy < step; dy++) for (int dx = 0; dx < step; dx++) result[(y + dy) * Width + x + dx] = color;
                }
            return result;
        }
        foreach (bool blocks in new[] { false, true })
        {
            Color[] colors = Convert(blocks);
            for (int row = 0; row < Rows; row++)
            {
                int visible = 0;
                for (int y = row * CellHeight; y < (row + 1) * CellHeight; y++)
                    for (int x = 0; x < Width; x++)
                    {
                        Color c = colors[y * Width + x];
                        if (c.A != 0)
                        {
                            visible++;
                            if (x < 2 || x >= Width - 2 || y % CellHeight < 2 || y % CellHeight >= CellHeight - 2)
                                throw new Exception("Ring touches the cell boundary: " + row);
                        }
                        if (blocks && c != colors[(y - y % 2) * Width + x - x % 2]) throw new Exception("Broken 2x2 block");
                    }
                if (visible == 0) throw new Exception("Empty ring row: " + row);
                if (colors[(row * CellHeight + CellHeight / 2) * Width + Width / 2].A != 0) throw new Exception("Ring center is not transparent");
                Console.WriteLine($"Verified row {row + 1}, 2x2={blocks}: {visible} visible pixels, clear center and margin.");
            }
            using var png = new Texture2D(device, Width, CellHeight * Rows); png.SetData(colors);
            using var output = File.Create(Output + (blocks ? "/PsychicRings2x2.png" : "/PsychicRingsReference.png"));
            png.SaveAsPng(output, Width, CellHeight * Rows);
        }
        renderer.GetMethod("Dispose", All).Invoke(null, null);
        foreach (Texture2D texture in textures) texture?.Dispose();
        Console.WriteLine("Exported five whole-ring references in 96x48 cells, sheet size 96x240.");
    }
}
