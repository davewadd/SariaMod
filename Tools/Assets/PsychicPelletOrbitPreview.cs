// Standalone proposal renderer. Never included in or installed with the mod.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.RuntimeDetour.HookGen;
using ReLogic.Content;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static class PsychicPelletOrbitPreview
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private const string Output = "Performance/Temporary/Reports/PsychicPelletOrbitPreview";
    private const int Size = 640, Frames = 144;
    private const float Zoom = 3.2f, Period = 4.8f;
    private static Vector2 Center => new(100, 100);
    private static readonly float[] Angles = { 0f, -1.0472f, 1.0472f };
    private static readonly float[] PhaseOffsets = { 0f, 0.8f, 1.7f };
    private static readonly float[] Radii = { 58f, 61f, 56f };
    private static float time;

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
        Console.WriteLine("Preview assembly resolver registered before FNA initialization.");
        try { Render(native); return 0; }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }

    private static Vector3 Orbit(int pellet, float at)
    {
        int plane = pellet % 3;
        float phase = at * MathHelper.TwoPi / Period + PhaseOffsets[plane] + pellet / 3 * MathHelper.Pi;
        Vector2 offset = new Vector2(MathF.Cos(phase) * Radii[plane], MathF.Sin(phase) * 18f).RotatedBy(Angles[plane]);
        return new Vector3(Center + offset, MathF.Sin(phase));
    }

    private static Asset<Texture2D> Asset(Texture2D texture)
    {
        var asset = (Asset<Texture2D>)Activator.CreateInstance(typeof(Asset<Texture2D>), All, null, new object[] { "orbit-preview" }, null);
        foreach (FieldInfo field in asset.GetType().GetFields(All).Where(f => !f.IsStatic))
        {
            if (field.FieldType == typeof(Texture2D)) field.SetValue(asset, texture);
            if (field.FieldType.IsEnum && Enum.GetNames(field.FieldType).Contains("Loaded"))
                field.SetValue(asset, Enum.Parse(field.FieldType, "Loaded"));
        }
        return asset;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Render(string native)
    {
        Directory.CreateDirectory(Output);
        NativeLibrary.SetDllImportResolver(typeof(Game).Assembly, (name, assembly, search) =>
        {
            string p = Path.Combine(native, Path.GetFileNameWithoutExtension(name) + ".dll");
            return File.Exists(p) ? NativeLibrary.Load(p) : IntPtr.Zero;
        });
        typeof(Terraria.Program).GetProperty("SavePath").SetValue(null, Path.GetFullPath(Output));
        typeof(Terraria.Program).GetProperty("SavePathShared").SetValue(null, Path.GetFullPath(Output));
        using var game = new Game();
        using var manager = new GraphicsDeviceManager(game) { PreferredBackBufferWidth = Size, PreferredBackBufferHeight = Size };
        ((IGraphicsDeviceManager)manager).CreateDevice();
        GraphicsDevice device = manager.GraphicsDevice;
        using var batch = new SpriteBatch(device);
        using var target = new RenderTarget2D(device, Size, Size);
        using var content = new Microsoft.Xna.Framework.Content.ContentManager(game.Services,
            "C:/Program Files (x86)/Steam/steamapps/common/Terraria/Content");
        TextureAssets.MagicPixel = Asset(content.Load<Texture2D>("Images/MagicPixel"));
        Texture2D dustTexture = content.Load<Texture2D>("Images/Dust");
        GameMain.spriteBatch = batch; GameMain.screenWidth = Size; GameMain.screenHeight = Size;
        GameMain.screenPosition = Vector2.Zero; GameMain.dedServ = false; GameMain.netMode = 0; GameMain.gameMenu = false;
        GameMain.GameViewMatrix = new Terraria.Graphics.SpriteViewMatrix(device) { Zoom = Vector2.One };
        GameMain.rand = new Terraria.Utilities.UnifiedRandom(712);
        GameMain.dust = Enumerable.Range(0, GameMain.maxDust).Select(i => new Dust { dustIndex = i }).ToArray();
        MethodInfo light = typeof(Lighting).GetMethod("AddLight", All, null, new[] { typeof(Vector2), typeof(Vector3) }, null);
        Action<Vector2, Vector3> ignoreLight = (position, color) => { };
        HookEndpointManager.Add(light, ignoreLight);
        FieldInfo timeField = typeof(GameMain).GetField("GlobalTimeWrappedHourly", All);
        if (timeField == null)
            HookEndpointManager.Add(typeof(GameMain).GetProperty("GlobalTimeWrappedHourly", All).GetGetMethod(true), (Func<float>)(() => time));
        Dust nativeDust = Dust.NewDustPerfect(Center, 267, Vector2.Zero, 0, Color.Cyan, .8f);
        Console.WriteLine($"Native triangle dust: frame={nativeDust.frame}, scale={nativeDust.scale}");
        Rectangle dustFrame = nativeDust.frame;
        if (dustFrame.Width <= 0) throw new InvalidOperationException("Native dust failed to initialize.");
        nativeDust.active = false;

        Texture2D Load(string path)
        {
            using var file = File.OpenRead(path); return Texture2D.FromStream(device, file);
        }
        using var palette = Load("Effects/Saria/Palettes/ColorsForSaria1-2-4Faces.png");
        var palettePixels = new Color[palette.Width * palette.Height]; palette.GetData(palettePixels);
        using var body = Load("Items/Strange/1SariaAnimations/1SariaBody.png");
        using var face = Load("Items/Strange/GlobalSariaAnimations/SariaNormalFace.png");
        // SariaHorn.png holds the 26 horn slots; the game builds the 99 frames from them (SariaHornComposite).
        Texture2D LoadHorn()
        {
            using var slots = Load("Items/Strange/GlobalSariaAnimations/SariaHorn.png");
            return (Texture2D)typeof(SariaHornComposite).GetMethod("Build", All).Invoke(null, new object[] { slots });
        }
        using var horn = LoadHorn();
        using var eyes = Load("Items/Strange/GlobalSariaAnimations/IdleFaces/SariaNormalFaceIdle.png");
        using var arm = Load("Items/Strange/1SariaAnimations/1SariaArmRight.png");
        using var legs = Load("Items/Strange/1SariaAnimations/1SariaLegs.png");
        using var feet = Load("Items/Strange/GlobalSariaAnimations/SariaFeetIdle.png");
        foreach (Texture2D texture in new[] { face, horn, eyes })
        {
            var colors = new Color[texture.Width * texture.Height]; texture.GetData(colors);
            for (int i = 0; i < colors.Length; i++)
                for (int y = 0; y < palette.Height; y++)
                    if (colors[i].A > 0 && colors[i] == palettePixels[y * palette.Width])
                    { colors[i] = palettePixels[y * palette.Width + palette.Width / 2]; break; }
            texture.SetData(colors);
        }
        var pellets = new LocatorPellet[6];
        var drawHeads = new Action[6];
        for (int i = 0; i < pellets.Length; i++)
        {
            pellets[i] = new LocatorPellet();
            var p = new Projectile { width = 20, height = 20, scale = .5f, active = true, timeLeft = 600, oldPos = new Vector2[30] };
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(pellets[i], p);
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(p, pellets[i]);
            drawHeads[i] = (Action)typeof(LocatorPellet).GetMethod("DrawHexagonHeadWithSparks", All).CreateDelegate(typeof(Action), pellets[i]);
        }
        Type trailType = typeof(LocatorTrailRenderer);
        var buildTrail = (Func<Projectile, int>)trailType.GetMethod("BuildTrail", All).CreateDelegate(typeof(Func<Projectile, int>));
        var vertices = (VertexPositionColor[])trailType.GetField("vertices", All).GetValue(null);
        var indices = (short[])trailType.GetField("indices", All).GetValue(null);
        var samples = (Vector2[])trailType.GetField("samples", All).GetValue(null);
        var selected = new short[indices.Length];
        using var effect = new BasicEffect(device) { VertexColorEnabled = true };
        Matrix zoom = Matrix.CreateScale(Zoom);
        effect.World = zoom;
        effect.Projection = Matrix.CreateOrthographicOffCenter(0, Size, Size, 0, 0, 1);
        void Begin() => batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
            DepthStencilState.None, RasterizerState.CullNone, null, zoom);
        void BodyLayer(Texture2D texture, int totalFrames, int frame, float offset = 1f)
        {
            int height = texture.Height / totalFrames;
            batch.Draw(texture, Center + new Vector2(0, offset), new Rectangle(0, frame * height, texture.Width, height),
                Color.White, 0f, new Vector2(texture.Width / 2f, height / 2f), 1f, SpriteEffects.None, 0f);
        }
        void DrawTrailHalf(int pellet, bool front)
        {
            int count = buildTrail(pellets[pellet].Projectile), used = 0;
            int plane = pellet % 3;
            for (int segment = 1; segment < count; segment++)
            {
                Vector2 middle = ((samples[segment - 1] + samples[segment]) * .5f - Center).RotatedBy(-Angles[plane]);
                if ((middle.Y >= 0) != front) continue;
                Array.Copy(indices, (segment - 1) * 48, selected, used, 48); used += 48;
            }
            if (used == 0) return;
            device.BlendState = BlendState.AlphaBlend; device.DepthStencilState = DepthStencilState.None;
            device.RasterizerState = RasterizerState.CullNone;
            foreach (EffectPass pass in effect.CurrentTechnique.Passes)
            {
                pass.Apply();
                device.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, vertices, 0, count * 9, selected, 0, used / 3);
            }
        }
        Color[] dustColors = { Color.LimeGreen, Color.Cyan, new Color(200, 100, 255) };
        void DrawDust(bool front)
        {
            // Twelve emission slots per orbit, at most two short-lived triangles per pellet.
            for (int pellet = 0; pellet < 6; pellet++) for (int slot = 0; slot < 12; slot++)
            {
                float birth = slot * .4f + pellet * .061f;
                float age = (time - birth + Period * 2f) % Period;
                if (age > .68f) continue;
                Vector3 position = Orbit(pellet, time - age * .35f - .09f);
                if ((position.Z >= 0) != front) continue;
                Vector2 pos = new(position.X, position.Y);
                Vector2 outward = (pos - Center).SafeNormalize(Vector2.UnitX);
                pos += outward * (3f + age * 6f);
                float opacity = Math.Clamp(age / .06f, 0f, 1f) * MathF.Pow(1f - age / .68f, 1.3f);
                Color tint = dustColors[(pellet + slot) % 3] * opacity;
                float size = 2.4f + .65f * MathF.Sin(slot * 7.1f + pellet);
                float rotation = slot * 2.39996f + age * .7f;
                for (int edge = 0; edge < 3; edge++)
                {
                    Vector2 a = pos + (rotation + edge * MathHelper.TwoPi / 3f).ToRotationVector2() * size;
                    Vector2 b = pos + (rotation + (edge + 1) * MathHelper.TwoPi / 3f).ToRotationVector2() * size;
                    for (int dot = 0; dot < 3; dot++)
                        batch.Draw(dustTexture, Vector2.Lerp(a, b, dot / 3f), dustFrame, new Color(tint.R, tint.G, tint.B, 0),
                            0f, dustFrame.Size() * .5f, .8f, SpriteEffects.None, 0f);
                }
            }
        }
        // The legs sheet holds 5 poses: idle B1 to B4 are pose 1, moved down 0, 2, 2, 2 (SariaLegPoses).
        float[] legsY = { 1f, 3f, 3f, 3f };
        for (int frame = 0; frame < Frames; frame++)
        {
            time = frame / 30f; timeField?.SetValue(null, time);
            for (int pellet = 0; pellet < 6; pellet++)
            {
                Projectile p = pellets[pellet].Projectile;
                Vector3 pos = Orbit(pellet, time); p.Center = new Vector2(pos.X, pos.Y);
                for (int i = 0; i < p.oldPos.Length; i++)
                {
                    Vector3 old = Orbit(pellet, time - (i + 1) / 120f);
                    p.oldPos[i] = new Vector2(old.X, old.Y) - p.Size * .5f;
                }
            }
            device.SetRenderTarget(target); device.Clear(new Color(20, 25, 39));
            for (int pass = 0; pass < 2; pass++)
            {
                bool front = pass == 1;
                for (int pellet = 0; pellet < 6; pellet++) DrawTrailHalf(pellet, front);
                Begin();
                DrawDust(front);
                for (int pellet = 0; pellet < 6; pellet++) if ((Orbit(pellet, time).Z >= 0) == front) drawHeads[pellet]();
                if (!front)
                {
                    int bodyFrame = frame / 9 % 4;
                    BodyLayer(feet, feet.Height / 80, bodyFrame, 4f); BodyLayer(body, 99, bodyFrame);
                    BodyLayer(legs, legs.Height / 80, 0, legsY[bodyFrame]); BodyLayer(arm, 16, bodyFrame);
                    BodyLayer(face, 99, bodyFrame); BodyLayer(horn, 99, bodyFrame);
                    BodyLayer(eyes, 12, bodyFrame);
                }
                batch.End();
            }
            device.SetRenderTarget(null);
            using var output = File.Create(Output + $"/Frame{frame:000}.png"); target.SaveAsPng(output, Size, Size);
            if (frame % 36 == 0) Console.WriteLine($"Rendered {frame}/{Frames}: native pellet heads/tails, per-segment depth.");
        }
        Console.WriteLine("Rendered 144 frames of the orbit proposal. No gameplay files or source assets changed.");
    }
}
