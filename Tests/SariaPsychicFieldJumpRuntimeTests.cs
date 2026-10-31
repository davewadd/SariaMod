using System;
using Microsoft.Xna.Framework;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static void CheckPsychicFieldJumps()
    {
        ResetTiles(); GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0;
        var template = new PsychicFieldProjectile();
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(template, new Projectile { type = 991 });
        Register(template);
        int slot = GameMain.maxProjectiles - 2;
        Projectile saved = GameMain.projectile[slot];
        var field = new Projectile { active = true, type = 991, owner = 0, width = 80, height = 80 };
        field.Center = new Vector2(1600, 1600);
        GameMain.projectile[slot] = field;
        uint tick = 3300;
        try
        {
            var owner = NewOwner(); var saria = NewSaria();
            owner.Player.Center = new Vector2(3000, 3000);
            for (int jump = 1; jump <= 20; jump++)
            {
                saria.Projectile.Center = field.Center;
                StepManual(saria, owner, ref tick);
                saria.Projectile.netUpdate = false;
                Set(saria, "_linkCableJumpEffectPending", false);
                StepManual(saria, owner, ref tick, jump: true);
                Check(saria.Projectile.velocity.Y < -1f && Get<bool>(saria, "_linkCableJumpEffectPending"),
                    "every fresh field jump uses the normal impulse and ring/sound path");
                Check(Get<int>(saria, "_linkCableJumpsUsed") == Math.Min(jump, 3) && saria.Projectile.netUpdate,
                    "extra field jumps remain bounded and use the existing movement sync");
            }
            Set(saria, "_linkCableJumpEffectPending", false);
            for (int frame = 0; frame < 60; frame++) StepManual(saria, owner, ref tick, jump: true);
            Check(saria.Projectile.velocity.Y > 0 && !Get<bool>(saria, "_linkCableJumpEffectPending"),
                "holding Space still ends its finite jump rather than automatically jumping forever");

            bool PressAt(Vector2 center)
            {
                saria.Projectile.Center = center;
                StepManual(saria, owner, ref tick);
                saria.Projectile.Center = center; saria.Projectile.velocity = Vector2.Zero;
                Set(saria, "_linkCableJumpsUsed", 3);
                Set(saria, "_linkCableJumpEffectPending", false);
                StepManual(saria, owner, ref tick, jump: true);
                return Get<bool>(saria, "_linkCableJumpEffectPending");
            }
            owner.Player.Center = field.Center;
            Check(!PressAt(field.Center + new Vector2(PsychicFieldSystem.FieldRadius + 1, 0)),
                "owner inside cannot grant a fourth jump to Saria outside");
            Check(PressAt(field.Center + new Vector2(PsychicFieldSystem.FieldRadius, 0)),
                "jump allowance uses the same inclusive circular boundary as the player's field effect");
            field.active = false;
            Check(!PressAt(field.Center), "expired field immediately restores the normal jump limit");
            field.active = true;
            Check(PressAt(field.Center), "reentering an active field permits another jump even after exhausting three");

            saria.Sleep = true;
            Check(!PressAt(field.Center), "field does not bypass the normal sleep wake-up sequence");
            saria.Sleep = false; saria.Eating = 10;
            Check(!PressAt(field.Center), "field does not bypass eating's movement lock");
            saria.Eating = 0;
            owner.LinkCable = false;
            Check(!PressAt(field.Center), "field jump allowance does not enable controls without Link Cable");
            owner.LinkCable = true; owner.Player.inventory[0].type = ItemID.DirtBlock;
            Check(!PressAt(field.Center), "field does not enable manual jumps with a different held item");
        }
        finally { GameMain.projectile[slot] = saved; ResetTiles(); }
        Console.WriteLine("PASS: repeated Link Cable field jumps, finite hold, Saria-local radius, exit/expiry, protected states and normal control gates.");
    }
}
