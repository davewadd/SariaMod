using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class PsychicSpriteGpuTests
{
    private static void CaptureBasePsychicArm(GraphicsDevice device, SpriteBatch batch)
    {
        const string output = "Performance/Temporary/Reports/ChargingArmAppearance/BasePsychicArm";
        Directory.CreateDirectory(output);
        Texture2D Load(string path) { using var file = File.OpenRead(path); return Texture2D.FromStream(device, file); }
        using var body = Load("Items/Strange/1SariaAnimations/1SariaBody.png");
        using var face = Load("Items/Strange/GlobalSariaAnimations/SariaNormalFace.png");
        using var horn = LoadSariaHorn(device);
        using var feet = Load("Items/Strange/GlobalSariaAnimations/SariaFeet.png");
        using var palette = Load("Effects/Saria/Palettes/ColorsForSaria1-2-4Faces.png");
        var palettePixels = new Color[palette.Width * palette.Height]; palette.GetData(palettePixels);
        foreach (Texture2D texture in new[] { face, horn })
        {
            var pixels = new Color[texture.Width * texture.Height]; texture.GetData(pixels);
            for (int i = 0; i < pixels.Length; i++)
                for (int y = 0; y < palette.Height; y++)
                    if (pixels[i].A > 0 && pixels[i] == palettePixels[y * palette.Width])
                    { pixels[i] = palettePixels[y * palette.Width + palette.Width / 2]; break; }
            texture.SetData(pixels);
        }
        var draw = (Action<Projectile, Texture2D, int, Color>)typeof(SariaAttackArmVisuals).GetMethod("Draw", All)
            .CreateDelegate(typeof(Action<Projectile, Texture2D, int, Color>));
        var p = new Projectile { active = true, type = 600, whoAmI = 990, width = 48, height = 78,
            scale = 1f, Center = new Vector2(64, 45), oldPos = new Vector2[3] };
        GameMain.projFrames[600] = 99;
        using var target = new RenderTarget2D(device, 128, 96);
        foreach (string side in new[] { "Right", "Left" })
        {
            p.spriteDirection = side == "Right" ? 1 : -1;
            using var arm = Load($"Items/Strange/1SariaAnimations/1Saria{side}.png");
            using var energy = Load($"Items/Strange/1SariaAnimations/1SariaCharging{side}Mask1.png");
            for (int frame = 43; frame <= 56; frame++)
            {
                p.frame = frame;
                device.SetRenderTarget(target); device.Clear(new Color(30, 35, 44));
                batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp,
                    DepthStencilState.None, RasterizerState.CullNone, null, Matrix.Identity);
                SariaMod.SariaDrawingExtensions.SariaMaindraw(p, feet, true, true, false, 4, 1, Color.White);
                draw(p, energy, 0, Color.White);
                SariaMod.SariaDrawingExtensions.SariaMaindraw(p, body, false, true, false, 1, 1, Color.White);
                SariaMod.SariaDrawingExtensions.SariaMaindraw(p, horn, true, true, false, 1, 1, Color.White, pointSample: true);
                SariaMod.SariaDrawingExtensions.SariaMaindraw(p, face, true, true, false, 1, 1, Color.White, pointSample: true);
                SariaMod.SariaDrawingExtensions.SariaMaindraw(p, arm, false, false, false, 1, 1, Color.White,
                    startPosX: side == "Left" ? -2 : 0);
                draw(p, energy, 0, Color.White);
                batch.End(); device.SetRenderTarget(null);
                using var file = File.Create($"{output}/{side}{frame}.png");
                target.SaveAsPng(file, target.Width, target.Height);
            }
        }
        Console.WriteLine("Captured the unchanged base Psychic arm, body, direction arm, face, horn and feet in their runtime draw order.");
    }

    private static void CheckChargingArmConsistency(GraphicsDevice device, SpriteBatch batch, RenderTarget2D target)
    {
        const string output = "Performance/Temporary/Reports/ChargingArmConsistency";
        Directory.CreateDirectory(output);
        Type type = typeof(SariaAttackArmVisuals);
        var prepareBody = type.GetMethod("PrepareChargingBody", All);
        var prepareArm = type.GetMethod("GetChargingPrepared", All);
        var drawBody = (Action<Projectile, Texture2D, int, bool, Color, bool, float>)type.GetMethod("DrawBody", All)
            .CreateDelegate(typeof(Action<Projectile, Texture2D, int, bool, Color, bool, float>));
        var drawArm = (Action<Projectile, Texture2D, int, Color>)type.GetMethod("DrawCharging", All)
            .CreateDelegate(typeof(Action<Projectile, Texture2D, int, Color>));
        var drawElectricity = (Action<Projectile, Texture2D, Color, int, int>)type.GetMethod("DrawChargingElectricity", All)
            .CreateDelegate(typeof(Action<Projectile, Texture2D, Color, int, int>));
        var baseFrame = (ArmFrame)type.GetMethod("GetFrame", All).CreateDelegate(typeof(ArmFrame));
        var chargeFrame = (StyledArmFrame)type.GetMethod("GetChargingFrame", All).CreateDelegate(typeof(StyledArmFrame));
        var p = new Projectile { type = 600, whoAmI = 995, width = 48, height = 78, scale = 2f,
            oldPos = new Vector2[3], active = true, Center = new Vector2(256) };
        GameMain.projFrames[600] = 99;
        Color background = new(45, 48, 59);
        var bodies = new Texture2D[7];
        var masks = new Texture2D[14];
        var electricity = new Texture2D[7];
        Texture2D Load(string path) { using var file = File.OpenRead(path); return Texture2D.FromStream(device, file); }
        Color[] Read(Texture2D texture) { var data = new Color[texture.Width * texture.Height]; texture.GetData(data); return data; }
        T Field<T>(object value, string name) => (T)value.GetType().GetField(name, All).GetValue(value);
        uint Key(Color color) => color.PackedValue & 0x00ffffff;
        void Begin() => batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp,
            DepthStencilState.None, RasterizerState.CullNone, null, Matrix.Identity);
        for (int form = 0; form < 7; form++)
        {
            string prefix = $"Items/Strange/{form + 1}SariaAnimations/{form + 1}Saria";
            string partPrefix = $"Items/Strange/{form + 1}SariaAnimations/{form + 1}";
            Texture2D bodySheet = Load(prefix + "Body.png");
            Color[] sheetPixels = Read(bodySheet);
            for (int frame = 4; frame <= 11; frame++)
                Check(sheetPixels.Skip(frame * 128 * 80).Take(128 * 80).All(c => c.A == 0),
                    $"form {form + 1}: body sheet charging frame {frame} is blank (built from parts)");
            // Build the charging frames from the parts exactly as SariaBodyComposite does in game.
            Type bodyComposite = typeof(SariaAttackArmVisuals).Assembly.GetType("SariaMod.Items.Strange.SariaBodyComposite", true);
            var buildCharging = bodyComposite.GetMethod("BuildChargingFrame", All);
            int[] chargingLegs = (int[])bodyComposite.GetField("ChargingLegs", All).GetValue(null);
            int[] chestRows = (int[])bodyComposite.GetField("ChargingChestRows", All).GetValue(null);
            Color[] Part(string name) => File.Exists(partPrefix + name + ".png") ? Read(Load(partPrefix + name + ".png")) : null;
            Color[] head = Part("ESariaHead"), legs = Part("SariaLegs"), bodyParts = Part("ESariaBody"),
                wings = Part("ESariaWings"), fin = form == 1 ? Part("ESariaHeadFin") : null, back = Part("ESariaBody2");
            for (int k = 0; k < chargingLegs.Length; k++)
                buildCharging.Invoke(null, new object[] { sheetPixels, 4 + k, head, legs, chargingLegs[k] - 1, bodyParts, wings, fin, (chestRows[k] + 1) * 2, back });
            bodySheet.Dispose();
            Texture2D body = bodies[form] = new Texture2D(device, 128, 99 * 80);
            body.SetData(sheetPixels);
            electricity[form] = Load($"Items/Strange/{form + 1}SariaAnimations/{form + 1}ChargingSpark.png");
            Texture2D left = masks[form * 2] = Load(prefix + "ChargingLeftMask1.png");
            Texture2D right = masks[form * 2 + 1] = Load(prefix + "ChargingRightMask1.png");
            Color[] original = Read(body);
            for (int frame = 4; frame <= 11; frame++)
                Check(original.Skip(frame * 128 * 80).Take(128 * 80).Count(c => c.A > 0) > 500,
                    $"form {form + 1}: charging frame {frame} has a body built from the parts");
            object bodyFrames = prepareBody.Invoke(null, new object[] { body, right, left, 99 });
            Check(Field<Texture2D>(bodyFrames, "Texture") == null && Field<Rectangle[]>(bodyFrames, "Frames").All(r => r.Width == 0),
                $"form {form + 1}: the built charging body has no glow left to hide; the glow comes only from the masks");
            Check(Read(body).SequenceEqual(original), "authored body texture is never modified");
            for (int side = 0; side < 2; side++)
            {
                Texture2D mask = masks[form * 2 + side];
                Color[] raw = Read(mask);
                var energy = new HashSet<uint>(raw.Skip(9 * 128 * 80).Take(128 * 80).Where(c => c.A > 0).Select(Key));
                object arms = prepareArm.Invoke(null, new object[] { mask, 99, form });
                Rectangle[] armRects = Field<Rectangle[]>(arms, "Frames");
                Texture2D solid = Field<Texture2D>(arms, "Solid");
                Color[] normal = solid == null ? null : Read(solid);
                int preserved = 0;
                for (int frame = 0; frame < 99; frame++)
                {
                    Rectangle rect = armRects[frame];
                    if (rect.Width == 0) continue;
                    for (int y = 0; y < 80; y++) for (int x = 0; x < 128; x++)
                    {
                        Color color = raw[(frame * 80 + y) * 128 + x];
                        if (color.A == 0 || energy.Contains(Key(color))) continue;
                        if (normal == null || normal[(rect.Y + y + 4) * solid.Width + x + 4] != color)
                            throw new InvalidOperationException("An ordinary charging-arm pixel was blurred or recolored.");
                        preserved++;
                    }
                }
                Check(side != 0 || preserved > 0, $"form {form + 1}, side {side}: original normal-arm pixels stay sharp");
                // Held frame 9 contains only the colored arm. Compare against
                // the actual normal-arm layering recipe, not the old faded mask.
                Texture2D soft = baseFrame(mask, 9, 99, out Rectangle softRect);
                Texture2D composite = chargeFrame(mask, 9, 99, form, out Rectangle compositeRect);
                Color[] Recipe(bool baked)
                {
                    device.SetRenderTarget(target); device.Clear(background); Begin();
                    Vector2 center = new(256);
                    if (baked) batch.Draw(composite, center, compositeRect, Color.White, 0, compositeRect.Size() * .5f, 1f, SpriteEffects.None, 0);
                    else
                    {
                        batch.Draw(soft, center, softRect, Color.White, 0, softRect.Size() * .5f, 1f, SpriteEffects.None, 0);
                        batch.Draw(mask, center, new Rectangle(0, 9 * 80, 128, 80), Color.White, 0, new Vector2(64,40), 1f, SpriteEffects.None, 0);
                        batch.Draw(soft, center, softRect, Color.White, 0, softRect.Size() * .5f, 1f, SpriteEffects.None, 0);
                    }
                    batch.End(); device.SetRenderTarget(null); return Read(target);
                }
                Color[] expected = Recipe(false), combined = Recipe(true);
                int maxDifference = expected.Zip(combined, (a,b) => Math.Max(Math.Abs(a.R-b.R), Math.Max(Math.Abs(a.G-b.G), Math.Abs(a.B-b.B)))).Max();
                Console.WriteLine($"Form {form+1} side {side}, baseline-composite difference: {maxDifference}");
                Check(maxDifference <= 3, "charge uses the normal first-form arm's solid-core and two-glow composition, in its own colors");
                p.spriteDirection = side == 0 ? -1 : 1;
                Color[] Render(bool charging, bool legacyBody = false)
                {
                    device.SetRenderTarget(target); device.Clear(background); Begin();
                    if (legacyBody) SariaMod.SariaDrawingExtensions.SariaMaindraw(p, body, false, true, false, 1, 1, Color.White);
                    else drawBody(p, body, form, charging, Color.White, false, 1f);
                    if (charging) drawArm(p, mask, form, Color.White);
                    batch.End(); device.SetRenderTarget(null); return Read(target);
                }
                foreach (int frame in new[] { 4, 5, 6, 7, 8, 9, 10, 11, 36, 37, 38, 39, 40, 41, 42, 97, 98 })
                {
                    p.frame = frame; p.velocity = Vector2.Zero;
                    Color[] standing = Render(true);
                    p.velocity = new Vector2(6, 0); p.oldPos[1] = p.position - new Vector2(40, 0);
                    Check(Render(true).SequenceEqual(standing), $"form {form + 1}, side {side}, frame {frame}: motion does not change charge intensity or add trails");
                    if (frame >= 36) Check(Render(true, true).SequenceEqual(standing), "moving charge body retains its original pixels");
                    Check(Render(false).SequenceEqual(Render(false, true)), "non-charging body remains pixel-identical");
                }
                p.frame = 8; p.alpha = 255;
                Check(Render(true).All(c => c == background), "fully faded body leaves no charging effect behind");
                p.alpha = 0;
                var saria = new Saria();
                typeof(ModProjectile).GetProperty("Entity", All).SetValue(saria, p);
                typeof(Projectile).GetProperty("ModProjectile", All).SetValue(p, saria);
                foreach (int heldFrame in new[] { 8, 36, 40, 97 })
                {
                    p.frame = heldFrame; p.ai[0] = 0; saria.ChannelState = 100; saria.ChannelAttack = 0;
                    typeof(Saria).GetMethod("UpdateChargingArmVisual", All).Invoke(saria, null);
                    Color[] ArmOnly()
                    {
                        device.SetRenderTarget(target); device.Clear(background); Begin(); drawArm(p, mask, form, Color.White);
                        drawElectricity(p, electricity[form], Color.White, side == 0 ? -50 : 12, 10);
                        batch.End(); device.SetRenderTarget(null); return Read(target);
                    }
                    Color[] held = ArmOnly();
                    saria.ChannelState = 0; saria.IsCharging = 0; saria.ChannelAttack = 1;
                    p.ai[0] = 1;
                    Check(ArmOnly().SequenceEqual(held), "release keeps the same charging arm and electricity while the attack is queued");
                    p.ai[0] = 2; p.frame = 43;
                    Check(ArmOnly().SequenceEqual(held), "attack setup keeps the held charge pose with no blank frame or position jump");
                    p.frame = 44;
                    Check(!(bool)typeof(Saria).GetProperty("HasReleasedChargingArm", All).GetValue(saria), "normal attack arm takes over exactly on frame 44");
                    saria.ChannelAttack = 0; p.frame = 43;
                    Check(!(bool)typeof(Saria).GetProperty("HasReleasedChargingArm", All).GetValue(saria), "ordinary attacks and cancelled charges do not acquire a held charging arm");
                }
                typeof(Projectile).GetProperty("ModProjectile", All).SetValue(p, null);
                p.frame = 8; p.ai[0] = 0;
                device.SetRenderTarget(target); Begin();
                for (int i = 0; i < 4; i++) { drawBody(p, body, form, true, Color.White, false, 1f); drawArm(p, mask, form, Color.White); drawElectricity(p, electricity[form], Color.White, side == 0 ? -50 : 12, 10); }
                batch.End();
                long allocated = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 30; i++)
                {
                    Begin(); drawBody(p, body, form, true, Color.White, false, 1f); drawArm(p, mask, form, Color.White); drawElectricity(p, electricity[form], Color.White, side == 0 ? -50 : 12, 10); batch.End();
                }
                Check(GC.GetAllocatedBytesForCurrentThread() == allocated, "corrected charging body and arm allocate no steady managed memory");
                device.SetRenderTarget(null);
            }
        }
        using var sheet = new RenderTarget2D(device, 1280, 896);
        device.SetRenderTarget(sheet); device.Clear(background); Begin();
        int[] poses = { 8, 36, 40, 97 };
        for (int form = 0; form < 7; form++) for (int side = 0; side < 2; side++) for (int i = 0; i < poses.Length; i++)
        {
            p.frame = poses[i]; p.spriteDirection = side == 0 ? -1 : 1; p.scale = 1.5f;
            p.Center = new Vector2(80 + (side * 4 + i) * 160, 64 + form * 128);
            drawBody(p, bodies[form], form, true, Color.White, false, 1f);
            drawArm(p, masks[form * 2 + side], form, Color.White);
            drawElectricity(p, electricity[form], Color.White, side == 0 ? -50 : 12, 10);
        }
        batch.End(); device.SetRenderTarget(null);
        using (var file = File.Create(output + "/StandingWalkingFlyingFalling.png")) sheet.SaveAsPng(file, sheet.Width, sheet.Height);
        foreach (Texture2D texture in bodies.Concat(masks).Concat(electricity)) texture.Dispose();
    }
}
