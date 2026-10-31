using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.GameContent;
using GameMain = Terraria.Main;

internal static partial class PsychicFieldRuntimeTests
{
    private delegate void FieldEdgeDraw(ReadOnlySpan<Vector2> points, ReadOnlySpan<float> exposure, float width, float opacity, float angle, float sweep);
    private delegate void FieldTailDraw(ReadOnlySpan<Vector2> points, ReadOnlySpan<float> exposure, float width, float opacity);

    private static void FieldTrimParity(GraphicsDevice device, RenderTarget2D target, Type atlas)
    {
        const string path = "Performance/Temporary/Reports/PsychicFieldFlow/UntrimmedFieldHashes.csv";
        var edge = (FieldEdgeDraw)atlas.GetMethod("FieldEdge", All).CreateDelegate(typeof(FieldEdgeDraw));
        var tail = (FieldTailDraw)atlas.GetMethod("FieldTail", All).CreateDelegate(typeof(FieldTailDraw));
        var closed = (FieldTailDraw)atlas.GetMethod("ClosedRibbon", All).CreateDelegate(typeof(FieldTailDraw));
        var points = new Vector2[80]; var exposure = new float[80]; var pixels = new Color[target.Width * target.Height];
        var hashes = new System.Collections.Generic.List<string>();
        for (int pattern = 0; pattern < 7; pattern++)
        {
            for (int i = 0; i < points.Length; i++)
            {
                float angle = i * MathHelper.TwoPi / points.Length;
                points[i] = new Vector2(960, 540) + angle.ToRotationVector2() * (360 + MathF.Sin(angle * 5) * 30);
                exposure[i] = pattern switch { 0 => 0, 1 => 1, 2 => i >= 20 && i <= 45 ? 1 : 0,
                    3 => i == 0 || i == 79 ? 1 : 0, 4 => i % 2, 5 => Math.Max(0, MathF.Sin(angle) - .5f),
                    _ => i < 2 || i > 4 ? 1 : 0 };
            }
            for (int kind = 0; kind < 3; kind++)
            {
                device.SetRenderTarget(target); device.Clear(new Color(95, 150, 238));
                Call(atlas, null, "Begin", Vector2.Zero, 1f, 1f); Call(atlas, null, "SetTransform", Matrix.Identity);
                if (kind == 0) edge(points, exposure, .85f, 1f, .8f, .82f);
                else if (kind == 1) tail(points, exposure, .85f, 1f); else closed(points, exposure, .85f, 1f);
                Call(atlas, null, "Flush"); device.SetRenderTarget(null); target.GetData(pixels);
                hashes.Add(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                    System.Runtime.InteropServices.MemoryMarshal.AsBytes(pixels.AsSpan()))));
            }
        }
        if (Environment.GetEnvironmentVariable("SARIA_FIELD_TRIM_BASELINE") == "1") File.WriteAllLines(path, hashes);
        else Check(File.ReadAllLines(path).SequenceEqual(hashes), "all21 open/closed/colored field exposure images exactly match untrimmed pixels");
        Console.WriteLine("Field hidden-point parity:21 deterministic exposure images.");
        var reference = new Color[pixels.Length];
        int soft = (int)atlas.GetField("Soft6", All).GetRawConstantValue();
        Vector4 bounds = ((Vector4[])atlas.GetField("artworkBounds", All).GetValue(null))[soft];
        Console.WriteLine($"Native distortion would retain{(bounds.Z - bounds.X) * (bounds.W - bounds.Y):P1}quad area; mask4 cropping stays disabled after parity failure.");
        for (int configuration = 0; configuration < 3; configuration++)
        for (int phase = 0; phase <= 8; phase++)
        {
            foreach (bool crop in new[] { false, true })
            {
                device.SetRenderTarget(target); device.Clear(new Color(95, 150, 238));
                float scale = configuration == 0 ? 1f : configuration == 1 ? .54f : .06f;
                float zoom = configuration == 0 ? 1f : configuration == 1 ? .65f : .3f;
                Call(atlas, null, "Begin", new Vector2(40.25f, 20.75f), scale, 1f);
                Call(atlas, null, "SetTransform", Matrix.CreateScale(zoom) * Matrix.CreateTranslation(20.37f, 10.13f, 0f));
                for (int i = 0; i < 4; i++)
                    Call(atlas, null, "Sprite", soft, new Vector2(480 + i % 2 * 900, 270 + i / 2 * 520),
                        6f + i * 4f, Color.White, .7f, phase * .4f + i * .37f, i % 2 == 0 ? 1f : .87f, 0f, 0f, 4,
                        phase == 1 ? .13f : phase == 8 ? .999f : phase / 8f, false, crop);
                Call(atlas, null, "Flush"); device.SetRenderTarget(null); target.GetData(crop ? pixels : reference);
            }
            int max = 0, over1 = 0;
            for (int i = 0; i < pixels.Length; i++)
            {
                int error = Math.Max(Math.Abs(pixels[i].R - reference[i].R), Math.Max(Math.Abs(pixels[i].G - reference[i].G), Math.Abs(pixels[i].B - reference[i].B)));
                max = Math.Max(max, error); if (error > 1) over1++;
            }
            Console.WriteLine($"Distortion crop configuration{configuration},phase{phase}:max={max},over1={over1}");
            Check(max == 0, "mask4 keeps its original quad at fractional positions, phases and collapse scales");
        }
    }

    private static void FieldVisualRules(GraphicsDevice device, SpriteBatch batch, RenderTarget2D target, IServiceProvider services)
    {
        const string output = "Performance/Temporary/Reports/PsychicFieldFlow";
        Directory.CreateDirectory(output);
        using var content = new Microsoft.Xna.Framework.Content.ContentManager(services, Directory.GetCurrentDirectory());
        Effect shader = content.Load<Effect>(Environment.GetEnvironmentVariable("SARIA_FIELD_SHADER_REFERENCE") ?? "Effects/PsychicSprites");
        Type atlas = typeof(PsychicFieldProjectile).Assembly.GetType("SariaMod.Items.Strange.PsychicSpriteBatch", true);
        var textures = new Texture2D[14];
        for (int i = 1; i < textures.Length; i++)
        {
            string path = i <= 11 ? $"Items/Strange/Psychic{i}.png" : i == 12 ? "Dusts/StaticDustNormalBlue.png" : "Dusts/PsychicShimmerDust.png";
            using var file = File.OpenRead(path); textures[i] = Texture2D.FromStream(device, file);
        }
        Call(atlas, null, "Initialize", device, textures, shader);
        var submittedBatches = (Func<int>)atlas.GetProperty("SubmittedBatches", All).GetMethod.CreateDelegate(typeof(Func<int>));
        var system = new PsychicFieldDrawSystem();
        var world = (Action<bool, bool>)typeof(PsychicFieldDrawSystem).GetMethod("DrawWorldLayer", All).CreateDelegate(typeof(Action<bool, bool>));
        var foreground = (Action<bool>)typeof(PsychicFieldDrawSystem).GetMethod("DrawForegroundWorldLayer", All).CreateDelegate(typeof(Action<bool>));
        var body = (Action<PsychicFieldProjectile, float>)typeof(PsychicFieldProjectile).GetMethod("DrawFieldBody", All)
            .CreateDelegate(typeof(Action<PsychicFieldProjectile, float>));
        system.Load();
        system.OnWorldLoad();
        try
        {
            if (Environment.GetEnvironmentVariable("SARIA_FIELD_STREAM_ONLY") == "1")
            {
                FieldStreamRules(device, target, atlas);
                return;
            }
            if (Environment.GetEnvironmentVariable("SARIA_FIELD_SHADER_ONLY") == "1")
            {
                FieldShaderParity(device, target, atlas);
                return;
            }
            if (Environment.GetEnvironmentVariable("SARIA_FIELD_MOTION_ONLY") == "1")
            {
                FieldMotionRules(device, batch, target, system);
                return;
            }
            FieldShaderParity(device, target, atlas);
            FieldTrimParity(device, target, atlas);
            if (atlas.GetMethod("UseIndexedGeometry", All) != null) IndexedGeometryParity(device, target, atlas);
            if (Environment.GetEnvironmentVariable("SARIA_FIELD_TRIM_ONLY") == "1") return;
            Check((bool)typeof(PsychicFieldDrawSystem).GetProperty("RearLayerAvailable", All).GetValue(null),
                "native rear-layer hook installs before walls and terrain in the actual game assembly");
            Check((bool)typeof(PsychicFieldDrawSystem).GetProperty("ForegroundLayerAvailable", All).GetValue(null),
                "native thin-edge hook installs after actors and projectiles in actual assembly");
            using (var module = Mono.Cecil.ModuleDefinition.ReadModule(Path.Combine(PsychicFieldRuntimeLoader.Install, "tModLoader.dll")))
            {
                var calls = module.GetType("Terraria.Main").Methods.First(m => m.Name == "DoDraw").Body.Instructions
                    .Where(i => i.Operand is Mono.Cecil.MethodReference).Select(i => ((Mono.Cecil.MethodReference)i.Operand).Name).ToArray();
                int edgeStage = Array.IndexOf(calls, "DrawInfernoRings");
                Check(edgeStage > Array.LastIndexOf(calls, "DrawCachedProjs") && edgeStage > Array.LastIndexOf(calls, "DrawCachedNPCs")
                    && edgeStage > Array.LastIndexOf(calls, "DrawPlayers_AfterProjectiles"), "late edge stage follows all native player/NPC/projectile passes");
            }
            var referencePixels = new Color[target.Width * target.Height];
            var croppedPixels = new Color[referencePixels.Length];
            foreach (int id in new[] { 3, 4, 6, 7, 8, 9, 10, 11 })
            {
                foreach (bool crop in new[] { false, true })
                {
                    device.SetRenderTarget(target); device.Clear(Color.Black);
                    Call(atlas, null, "Begin", Vector2.Zero, 1f, 1f);
                    Call(atlas, null, "SetTransform", Matrix.Identity);
                    for (int i = 0; i < 4; i++)
                        Call(atlas, null, "Sprite", id, new Vector2(480 + i % 2 * 900, 270 + i / 2 * 520),
                            10f + i * 3f, new Color(123, 35, 201), .7f, i * .37f, .14f + i * .1f, 0f, 0f, 0, 0f, false, crop);
                    Call(atlas, null, "Flush"); device.SetRenderTarget(null);
                    target.GetData(crop ? croppedPixels : referencePixels);
                }
                int maxError = 0, changedPixels = 0;
                for (int i = 0; i < referencePixels.Length; i++)
                {
                    Color a = referencePixels[i], b = croppedPixels[i];
                    int error = Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));
                    maxError = Math.Max(maxError, error); if (error > 1) changedPixels++;
                }
                Console.WriteLine($"Artwork {id} crop parity: maximum channel error={maxError}, pixels over1={changedPixels}");
                Check(maxError <= 3 && changedPixels < 20, "cropping transparent margins preserves the authored sprite at different scales and rotations");
            }
            PelletReset(); clearReserves(); GameMain.dedServ = false;
            var fields = new PsychicFieldProjectile[9];
            for (int owner = 0; owner < 3; owner++)
            {
                GameMain.player[owner].Fairy().StoredPower = 70;
                for (int i = 0; i < 3; i++) fields[owner * 3 + i] = NewField(owner, new Vector2(2500 + i * 900, 2500 + owner * 900));
            }
            Step(); for (int i = 0; i < 180; i++) AdvanceReserves();
            GameMain.screenPosition = new Vector2(3400 - 960, 3400 - 540);
            GameMain.GameViewMatrix.Zoom = new Vector2(.3f);
            GameMain.GlobalTimeWrappedHourly = 12.5f;
            Color background = new Color(28, 34, 43), wall = new Color(104, 111, 117);
            var onePixel = new Color[1];
            void Complete() => target.GetData(0, new Rectangle(0, 0, 1, 1), onePixel, 0, 1);
            void Terrain()
            {
                batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                    DepthStencilState.None, RasterizerState.CullNone);
                for (int y = 500; y < 620; y += 20)
                    for (int x = 700; x < 1220; x += 20)
                        batch.Draw(TextureAssets.MagicPixel.Value, new Rectangle(x, y, 19, 19), new Rectangle(0, 0, 1, 1), wall);
                batch.End();
            }
            int fieldBatches = 0;
            void Render(bool reserves = false, bool terrain = false, bool front = true)
            {
                fieldBatches = 0;
                device.SetRenderTarget(target); device.Clear(background);
                batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                    DepthStencilState.None, RasterizerState.CullNone, null, GameMain.GameViewMatrix.TransformationMatrix);
                world(true, true); fieldBatches += submittedBatches(); batch.End();
                if (terrain) Terrain();
                if (front) { world(false, false); fieldBatches += submittedBatches(); }
                if (reserves) drawReserves();
                if (front) { foreground(false); fieldBatches += submittedBatches(); }
                device.SetRenderTarget(null);
            }
            void Save(string name) { using var file = File.Create(Path.Combine(output, name + ".png")); target.SaveAsPng(file, target.Width, target.Height); }
            if (Environment.GetEnvironmentVariable("SARIA_FIELD_CROWD_ONLY") == "1")
            {
                FieldCrowdVisualRules(target, Render, system);
                return;
            }
            if (Environment.GetEnvironmentVariable("SARIA_FIELD_STRESS_ONLY") == "1")
            {
                FieldStressVisualRules(target, Render, Complete, system);
                return;
            }
            int active = GameMain.projectile.Count(p => p.active), dust = GameMain.dust.Count(d => d.active);
            Render(true); Save("NineFields210Reserves");
            Check(ReserveCount("ActiveCount") == 210 && ReserveCount("VisibleCount") == 210,
                "nine fields retain all210 reserve spirits after the liquid layers");
            foreach (bool reserves in new[] { false, true })
            {
                for (int i = 0; i < 90; i++) { Render(reserves); Complete(); }
                double[] cpu = new double[180], completed = new double[180]; long bytes = 0;
                for (int i = 0; i < cpu.Length; i++)
                {
                    long before = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
                    Render(reserves); long drawn = Stopwatch.GetTimestamp(); Complete(); long done = Stopwatch.GetTimestamp();
                    bytes += GC.GetAllocatedBytesForCurrentThread() - before;
                    cpu[i] = (drawn - start) * 1000d / Stopwatch.Frequency; completed[i] = (done - start) * 1000d / Stopwatch.Frequency;
                }
                Array.Sort(cpu); Array.Sort(completed);
                Console.WriteLine($"Nine liquid fields,210reserves={reserves}:CPU median={cpu[90]:F3}ms,p95={cpu[171]:F3}ms;completedGPU/readback median={completed[90]:F3}ms,p95={completed[171]:F3}ms;allocation={bytes};fieldBatches={fieldBatches}");
                Check(bytes == 0, "both liquid field layers render with zero warm allocations");
            }
            Check(active == GameMain.projectile.Count(p => p.active) && dust == GameMain.dust.Count(d => d.active)
                && Enumerable.Range(0, 3).All(owner => GameMain.player[owner].Fairy().StoredPower == 70),
                "liquid drawing creates no projectiles or dust and does not spend stored power");
            for (int i = 1; i < fields.Length; i++) fields[i].Projectile.active = false;
            Step(); AdvanceReserves();
            GameMain.screenPosition = fields[0].Projectile.Center - new Vector2(960, 540);
            GameMain.GameViewMatrix.Zoom = new Vector2(.65f);
            Render(); target.GetData(referencePixels);
            Color voidPixel = referencePixels[640 * target.Width + 1060];
            int warmPixels = 0;
            for (int sample = 0; sample < 8; sample++)
            {
                GameMain.GlobalTimeWrappedHourly = 12.5f + sample * .8f; Render(); target.GetData(croppedPixels);
                warmPixels = Math.Max(warmPixels, croppedPixels.Count(p => p.R > p.G * 1.2f && p.G > p.B * 1.1f && p.R > 55));
            }
            GameMain.GlobalTimeWrappedHourly = 12.5f;
            Console.WriteLine($"Void center sample={voidPixel}; warm ring pixels={warmPixels}");
            Check(voidPixel.R + voidPixel.G + voidPixel.B < background.R + background.G + background.B - 20,
                "the interior reads as a darker void rather than horizontal bands");
            Check(warmPixels > 100, "native warm Psychic rings appear during their incoming animation cycle");
            Render(true, true); Save("SingleLiquidField");
            device.SetRenderTarget(target); device.Clear(background);
            Rectangle actor = new Rectangle(1335, 400, 80, 280);
            batch.Begin(); batch.Draw(TextureAssets.MagicPixel.Value, actor, wall); batch.End();
            foreground(false); device.SetRenderTarget(null); target.GetData(croppedPixels); Save("ThinEdgeOverActor");
            int edgePixels = 0, widestEdge = 0;
            for (int y = actor.Top; y < actor.Bottom; y++)
            {
                int row = 0;
                for (int x = actor.Left; x < actor.Right; x++) if (croppedPixels[y * target.Width + x] != wall) row++;
                edgePixels += row; widestEdge = Math.Max(widestEdge, row);
            }
            Console.WriteLine($"Thin edge over opaque actor: {edgePixels} pixels, widest row={widestEdge}px.");
            Check(edgePixels > 100 && widestEdge < 20, "only a skinny edge passes over an opaque actor");
            Color savedBackground = background;
            background = new Color(95, 150, 238); Render(true, true); Save("DaylightField");
            background = new Color(10, 12, 23); Render(true, true); Save("NightField");
            background = savedBackground;
            if (Environment.GetEnvironmentVariable("SARIA_FIELD_PREVIEW_CAPTURE") == "1")
            {
                Directory.CreateDirectory(output + "/Frames");
                Directory.CreateDirectory(output + "/DayFrames");
                Directory.CreateDirectory(output + "/NightFrames");
                for (int frame = 0; frame < 100; frame++)
                {
                    for (int step = 0; step < 6; step++) AdvanceReserves();
                    GameMain.GlobalTimeWrappedHourly = 12.5f + frame * .1f;
                    if (frame == 25) Call(typeof(PsychicFieldCrossingVisuals), null, "AddRipple", fields[0].Projectile.Center + new Vector2(640, 0));
                    Render(true, true); Save("Frames/Frame" + frame.ToString("D3"));
                    background = new Color(95, 150, 238); Render(true, true); Save("DayFrames/Frame" + frame.ToString("D3"));
                    background = new Color(10, 12, 23); Render(true, true); Save("NightFrames/Frame" + frame.ToString("D3"));
                    background = savedBackground;
                }
                Call(typeof(PsychicFieldCrossingVisuals), null, "Clear");
                GameMain.GlobalTimeWrappedHourly = 12.5f;
            }
            Render(false, true, false);
            var rear = new Color[target.Width * target.Height]; target.GetData(rear);
            Check(rear[510 * target.Width + 710] == wall, "rear liquid is fully occluded by an opaque wall tile");
            Render(false, true, true); var frontPixels = new Color[rear.Length]; target.GetData(frontPixels);
            int changed = 0, maximumDifference = 0;
            for (int y = 500; y < 620; y++) for (int x = 700; x < 1220; x++)
            {
                if (rear[y * target.Width + x] != wall) continue;
                Color p = frontPixels[y * target.Width + x];
                int difference = Math.Abs(p.R - wall.R) + Math.Abs(p.G - wall.G) + Math.Abs(p.B - wall.B);
                if (difference > 0) changed++; maximumDifference = Math.Max(maximumDifference, difference);
            }
            Console.WriteLine($"Foreground over opaque terrain: changed={changed}, maximum RGB difference={maximumDifference}/765");
            Check(changed > 500 && maximumDifference < 180, "foreground ripples cross terrain while leaving its surface clearly visible");
            for (int frame = 0; frame < 8; frame++)
            {
                for (int step = 0; step < 150; step++) AdvanceReserves();
                GameMain.GlobalTimeWrappedHourly = 12.5f + frame * 2.5f;
                Render(true, true); Save("LiquidFlow" + frame);
            }
            // Preview uses the caller's transform and scissor even with the real field offscreen.
            GameMain.screenPosition = new Vector2(1000000f);
            Vector2 center = fields[0].Projectile.Center - GameMain.screenPosition;
            Matrix preview = Matrix.CreateTranslation(-center.X, -center.Y, 0f) * Matrix.CreateScale(.1f) * Matrix.CreateTranslation(960f, 540f, 0f);
            using var clip = new RasterizerState { CullMode = CullMode.None, ScissorTestEnable = true };
            Rectangle oldClip = device.ScissorRectangle, smallClip = new Rectangle(910, 490, 100, 100);
            device.SetRenderTarget(target); device.Clear(background); device.ScissorRectangle = smallClip;
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, clip, null, preview);
            body(fields[0], 10f);
            batch.Draw(TextureAssets.MagicPixel.Value, center, null, Color.White, 0, Vector2.Zero, 1, SpriteEffects.None, 0);
            batch.End(); device.SetRenderTarget(null); Save("LiquidThumbnail");
            target.GetData(frontPixels); device.ScissorRectangle = oldClip;
            int inside = 0, outside = 0;
            for (int i = 0; i < frontPixels.Length; i++) if (frontPixels[i] != background)
            { if (smallClip.Contains(i % target.Width, i / target.Width)) inside++; else outside++; }
            Console.WriteLine($"Thumbnail clipped pixels: inside={inside}, outside={outside}");
            Check(inside > 400 && outside == 0, "thumbnail preserves offscreen composition, caller batch and clipping for geometry and orbs");
            Render(); target.GetData(frontPixels);
            Check(frontPixels.All(p => p == background), "offscreen layers draw nothing");
            // Coincident fields must not multiply their liquid into an opaque screen cover.
            GameMain.screenPosition = fields[0].Projectile.Center - new Vector2(960, 540);
            Render(); target.GetData(rear);
            for (int i = 1; i < fields.Length; i++) { fields[i].Projectile.active = true; fields[i].Projectile.Center = fields[0].Projectile.Center; }
            Step(); Render(); target.GetData(frontPixels); Save("DenseNineLiquidFields");
            long differenceSum = 0; int occupied = 0;
            for (int i = 0; i < rear.Length; i++) if (rear[i] != background)
            { occupied++; differenceSum += Math.Abs(rear[i].R - frontPixels[i].R) + Math.Abs(rear[i].G - frontPixels[i].G) + Math.Abs(rear[i].B - frontPixels[i].B); }
            double average = differenceSum / (double)Math.Max(1, occupied * 3);
            Console.WriteLine($"One versus nine coincident fields mean color difference={average:F3}/255");
            Check(average < 18, "overlap normalization keeps nine coincident liquid fields translucent");
            for (int i = 0; i < 60; i++) { Render(); Complete(); }
            double[] dense = new double[90];
            for (int i = 0; i < dense.Length; i++) { long start = Stopwatch.GetTimestamp(); Render(); Complete(); dense[i] = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency; }
            Array.Sort(dense); Console.WriteLine($"Dense nine liquid fields completed median={dense[45]:F3}ms,p95={dense[85]:F3}ms");
            for (int i = 0; i < 180; i++) AdvanceReserves();
            GameMain.GameViewMatrix.Zoom = new Vector2(.3f);
            for (int i = 0; i < 45; i++) { Render(true); Complete(); }
            long denseBytes = 0;
            for (int i = 0; i < dense.Length; i++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
                Render(true); Complete(); dense[i] = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
                denseBytes += GC.GetAllocatedBytesForCurrentThread() - before;
            }
            Array.Sort(dense);
            Console.WriteLine($"Dense nine fields plus210 reserves completed median={dense[45]:F3}ms,p95={dense[85]:F3}ms;allocation={denseBytes};heads={ReserveCount("DrawnHeads")}");
            Check(ReserveCount("ActiveCount") == 210 && ReserveCount("VisibleCount") == 210
                && ReserveCount("DrawnHeads") > 0 && ReserveCount("DrawnHeads") < 210 && denseBytes == 0,
                "dense overlap retains all210 spirits with exposed heads and no warm allocations");
            GameMain.GameViewMatrix.Zoom = new Vector2(.65f);
            Render(); target.GetData(referencePixels);
            for (int i = 0; i < 700; i++) NewField(i % 3, new Vector2(30000 + i % 30 * 2000, 30000 + i / 30 * 2000));
            // Compare the same visual tick. Another Step also glides the rejected
            // coincident three away from the accepted six, independently of distant fields.
            Render(); target.GetData(croppedPixels);
            Console.WriteLine("Distant-field parity compares identical visible centers and animation tick after cache invalidation.");
            Check(referencePixels.SequenceEqual(croppedPixels), "700 distant fields add no pixels or overlap changes to the nine visible fields");
            Type renderer = typeof(PsychicFieldDrawSystem);
            Call(renderer, null, "PrepareNeighbors", fields[0], true);
            Check((int)renderer.GetField("neighborCount", All).GetValue(null) == 8,
                "coverage scratch excludes all700 distant fields before per-sprite overlap work");
            for (int i = 0; i < 30; i++) { Render(); Complete(); }
            var remoteCpu = new double[60];
            for (int i = 0; i < remoteCpu.Length; i++)
            {
                long start = Stopwatch.GetTimestamp(); Render();
                remoteCpu[i] = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency; Complete();
            }
            Array.Sort(remoteCpu);
            Console.WriteLine($"Nine visible plus700 distant fields CPU median={remoteCpu[30]:F3}ms,p95={remoteCpu[57]:F3}ms");
            Check((int)renderer.GetField("neighborCount", All).GetValue(null) == 0, "neighbor scratch is inactive after drawing");
            device.SetRenderTarget(target);
            device.BlendState = BlendState.Additive; device.DepthStencilState = DepthStencilState.Default;
            device.RasterizerState = clip; device.SamplerStates[0] = SamplerState.PointWrap; device.Textures[0] = TextureAssets.MagicPixel.Value;
            world(false, false);
            Check(device.BlendState == BlendState.Additive && device.DepthStencilState == DepthStencilState.Default
                && device.RasterizerState == clip && device.SamplerStates[0] == SamplerState.PointWrap
                && device.Textures[0] == TextureAssets.MagicPixel.Value, "sprite layers restore all borrowed graphics state");
            device.SetRenderTarget(null);
            PelletReset(); clearReserves(); GameMain.dedServ = false;
            foreach (float x in new[] { 3000f, 9000f, 4200f, 5400f, 6600f, 7800f }) NewField(0, new Vector2(x, 3000f));
            Step();
            GameMain.screenPosition = new Vector2(6000 - 960, 3000 - 540);
            GameMain.GameViewMatrix.Zoom = new Vector2(2f);
            Render();
            Check(!(bool)Call(renderer, null, "Visible", new Vector2(3000, 3000), 1100f)
                && !(bool)Call(renderer, null, "Visible", new Vector2(9000, 3000), 1100f)
                && (bool)Call(renderer, null, "CenterLinkVisible", new Vector2(3000, 3000), new Vector2(9000, 3000)),
                "link bounds retain a visible middle with both source fields offscreen");
            GameMain.GameViewMatrix.Zoom = new Vector2(.1f); Render();
            Check((int)Call(renderer, null, "DrawCenterLinks", false) == 5,
                "spatial tree connects all six arbitrary-ID members using exactly five links");
            NewField(0, new Vector2(6000, 3000)); Step(); Render();
            Check((int)Call(renderer, null, "DrawCenterLinks", false) == 5,
                "the rejected seventh does not acquire a center link");
            FieldLifecycleVisualRules(device, batch, target, Render, Save, Complete, system);
            system.OnWorldUnload();
            Check(((System.Collections.ICollection)renderer.GetField("fields", All).GetValue(null)).Count == 0,
                "world unload releases field references");
            clearReserves();
        }
        finally
        {
            system.Unload(); Call(typeof(PsychicFieldDrawSystem), null, "DisposeRenderer");
            Call(atlas, null, "Dispose"); foreach (var texture in textures) texture?.Dispose();
        }
    }
}
