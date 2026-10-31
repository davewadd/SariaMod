using System;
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
    private static void CheckPsychicHandSequence(GraphicsDevice device, SpriteBatch batch, Type renderer)
    {
        const string folder = "Performance/Temporary/Reports/PsychicHandReference/Rendered";
        Directory.CreateDirectory(folder);
        Texture2D Load(string path) { using var input = File.OpenRead(path); return Texture2D.FromStream(device, input); }
        using var body = Load("Items/Strange/1SariaAnimations/1SariaBody.png");
        using var face = Load("Items/Strange/GlobalSariaAnimations/SariaNormalFace.png");
        using var horn = Load("Items/Strange/GlobalSariaAnimations/SariaHorn.png");
        using var palette = Load("Effects/Saria/Palettes/ColorsForSaria1-2-4Faces.png");
        using var feet = Load("Items/Strange/GlobalSariaAnimations/SariaFeet.png");
        using var left = Load("Items/Strange/1SariaAnimations/1SariaLeft.png");
        using var right = Load("Items/Strange/1SariaAnimations/1SariaRight.png");
        using var attackLeft = Load("Items/Strange/1SariaAnimations/1SariaAttackArmLeft.png");
        using var attackRight = Load("Items/Strange/1SariaAnimations/1SariaAttackArmRight.png");
        var palettePixels = new Color[palette.Width * palette.Height]; palette.GetData(palettePixels);
        foreach (Texture2D texture in new[] { face, horn })
        {
            var pixels = new Color[texture.Width * texture.Height]; texture.GetData(pixels);
            for (int i = 0; i < pixels.Length; i++)
                for (int y = 0; y < palette.Height; y++)
                    if (pixels[i] == palettePixels[y * palette.Width] && pixels[i].A > 0)
                    { pixels[i] = palettePixels[y * palette.Width + palette.Width / 2]; break; }
            texture.SetData(pixels);
        }
        var getFrame = (ArmFrame)typeof(SariaAttackArmVisuals).GetMethod("GetFrame", All).CreateDelegate(typeof(ArmFrame));
        var actors = new Saria[3];
        var updates = new Action[3,4];
        var draws = new Action<bool>[3,3];
        for (int n = 0; n < actors.Length; n++)
        {
            var actor = actors[n] = new Saria { AttackSequenceId = 12, ChannelAttack = n == 1 ? 1 : 0 };
            var projectile = new Projectile { active = true, identity = 140+n, width = 48, height = 78,
                spriteDirection = n == 1 ? -1 : 1, scale = 1f };
            typeof(ModProjectile).GetProperty("Entity", All).SetValue(actor, projectile);
            typeof(Projectile).GetProperty("ModProjectile", All).SetValue(projectile, actor);
            projectile.Center = new Vector2(800, 1600); projectile.ai[0] = 2;
            string[] parts = { "Hand", "Arm", "Head", "Leg" };
            for (int part = 0; part < 4; part++) updates[n,part] = (Action)typeof(Saria)
                .GetMethod("UpdatePsychic"+parts[part]+"Visual", All).CreateDelegate(typeof(Action), actor);
            for (int part = 0; part < 3; part++) draws[n,part] = (Action<bool>)typeof(Saria)
                .GetMethod("DrawPsychic"+parts[part+1]+"Visual", All).CreateDelegate(typeof(Action<bool>), actor);
        }
        using var target = new RenderTarget2D(device, 960, 160);
        using var enlarged = new RenderTarget2D(device, 1440, 240);
        using var diagnostic = new StreamWriter(folder + "/Motion.csv");
        diagnostic.WriteLine("tick,case,frame,loop,active,bind,finish,progress,opacity,x,y,radius,dustSlot,drawOpacity,exitCycle");
        // Saria.AI adds two to the frame counter up to thirty. SariaAttacks
        // resets it to 8 on frame45, 18 on51..53, 15 on54..56, and20 otherwise.
        (int Frame,int Ticks)[] timing = { (44,5),(45,11),(46,5),(47,5),(48,5),(49,5),(50,5),
            (51,6),(52,6),(53,6),(54,8),(55,8),(56,8),(0,20) };
        int tick = 0, maximumSlots = 0, maximumSprites = 0, maximumBatches = 0;
        foreach (var pose in timing)
        for (int elapsed = 0; elapsed < pose.Ticks; elapsed++, tick++)
        {
            device.SetRenderTarget(target); device.Clear(new Color(30,35,44));
            for (int n = 0; n < actors.Length; n++)
            {
                Saria actor = actors[n]; Projectile p = actor.Projectile;
                p.frame = pose.Frame;
                Vector2 anchor = new(n == 1 ? 210 : 95, 80);
                GameMain.screenPosition = p.Center-anchor;
                for (int part = 0; part < 4; part++) updates[n,part]();
                if (n == 2) p.Center += new Vector2(0,-12);
                GameMain.screenPosition = p.Center-anchor;
                batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                    DepthStencilState.None, RasterizerState.CullNone, null, Matrix.CreateTranslation(n*320,0,0));
                draws[n,1](false); draws[n,0](false); draws[n,2](false);
                SpriteEffects flip = n == 1 ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
                void Sprite(Texture2D texture, SpriteEffects effects)
                    => batch.Draw(texture, anchor + Vector2.UnitY, new Rectangle(0,p.frame*80,128,80),
                        Color.White,0f,new Vector2(64,40),1f,effects,0f);
                Sprite(feet,flip); Sprite(body,flip); draws[n,2](true);
                Sprite(horn,flip); Sprite(face,flip); Sprite(n==1?left:right,SpriteEffects.None);
                Texture2D softened = getFrame(n==1?attackLeft:attackRight,p.frame,99,out Rectangle region);
                if (softened != null) batch.Draw(softened,anchor+Vector2.UnitY,region,Color.White,0f,
                    region.Size()*.5f,1f,SpriteEffects.None,0f);
                draws[n,0](true);
                Array loops = (Array)typeof(Saria).GetField("psychicArmLoops",All).GetValue(actor);
                if (loops.Cast<object>().Any(loop => (bool)loop.GetType().GetField("Active",All).GetValue(loop)))
                {
                    maximumSprites = Math.Max(maximumSprites,(int)renderer.GetProperty("SubmittedSprites",All).GetValue(null));
                    maximumBatches = Math.Max(maximumBatches,(int)renderer.GetProperty("SubmittedBatches",All).GetValue(null));
                }
                draws[n,1](true); batch.End();
                for (int index=0;index<3;index++)
                {
                    object loop=loops.GetValue(index); object F(string name)=>loop.GetType().GetField(name,All).GetValue(loop);
                    var center=(Vector2)F("Center"); var radius=(Vector2)F("EmissionRadius");
                    object handle=F("Dust"); Dust dust=(Dust)handle.GetType().GetField("Dust",All).GetValue(handle);
                    diagnostic.WriteLine($"{tick},{n},{p.frame},{index},{F("Active")},{F("BindAge")},{F("FinishAge")},{F("EmissionProgress")},{F("EmissionOpacity")},{center.X},{center.Y},{radius.Y},{dust?.dustIndex ?? -1},{F("EmissionDrawOpacity")},{F("ExitCycle")}");
                }
            }
            maximumSlots=Math.Max(maximumSlots,GameMain.dust.Count(d=>d.active));
            device.SetRenderTarget(enlarged); device.Clear(new Color(30,35,44));
            batch.Begin(SpriteSortMode.Deferred,BlendState.AlphaBlend,SamplerState.PointClamp,
                DepthStencilState.None,RasterizerState.CullNone);
            batch.Draw(target,Vector2.Zero,null,Color.White,0f,Vector2.Zero,1.5f,SpriteEffects.None,0f);
            batch.End(); device.SetRenderTarget(null);
            using var frame = File.Create(folder+$"/{tick:D3}.png"); enlarged.SaveAsPng(frame,1440,240);
        }
        Check(maximumSlots<=15,"three casts use at most three arm and two leg carriers each");
        Check(GameMain.dust.All(d=>!d.active),"full cast and finish release every carrier");
        Console.WriteLine($"Captured {tick} native-render ticks; peak {maximumSlots} dust slots; {maximumSprites} stamps per arm pass.");
        Check(maximumBatches==1 && maximumSprites<=768,"source curls and outgoing rings share each existing arm depth batch");
    }
}
