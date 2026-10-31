using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using ReLogic.Utilities;
using SariaMod;
using SariaMod.Buffs;
using SariaMod.Dusts;
using SariaMod.Items.Ruby;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using GameMain = Terraria.Main;

internal static partial class SariaLinkCableRuntimeTests
{
    private static void CheckFireSneeze()
    {
        var flameDust = new FlameDustSaria();
        typeof(ModDust).GetProperty("Type", All).SetValue(flameDust, 504); Register(flameDust);
        var flame = new SariaFireSneeze();
        typeof(ModProjectile).GetProperty("Entity", All).SetValue(flame, new Projectile { type = 603 });
        Register(flame);
        var burning = new Burning2();
        typeof(ModBuff).GetProperty("Type", All).SetValue(burning, BuffID.OnFire); Register(burning);
        var dusts = new List<Dust>();
        var sounds = new List<(SoundStyle Style, Vector2? Position)>();
        var shots = new List<Projectile>();
        int dry = 0;
        var dustMethod = typeof(Dust).GetMethod("NewDustPerfect", All);
        Func<Vector2, int, Vector2?, int, Color, float, Dust> emitDust = (position, type, velocity, alpha, color, scale) =>
        {
            Check(type == 504, "dry fire sneeze uses her existing flame dust");
            var dust = new Dust { active = true, type = type, position = position, velocity = velocity ?? Vector2.Zero };
            flameDust.OnSpawn(dust); dusts.Add(dust); return dust;
        };
        var soundMethod = typeof(SoundEngine).GetMethod("PlaySound", All, null,
            new[] { typeof(SoundStyle).MakeByRefType(), typeof(Vector2?) }, null);
        VisualSound emitSound = (in SoundStyle style, Vector2? position) =>
        { sounds.Add((style, position)); return SlotId.Invalid; };
        var spawnMethod = typeof(Projectile).GetMethod("NewProjectile", All, null,
            new[] { typeof(IEntitySource), typeof(Vector2), typeof(Vector2), typeof(int), typeof(int), typeof(float), typeof(int), typeof(float), typeof(float) }, null);
        Func<IEntitySource, Vector2, Vector2, int, int, float, int, float, float, int> emitShot =
            (source, position, velocity, type, damage, knockback, owner, ai0, ai1) =>
            {
                Check(type == 603 && source is EntitySource_Parent, "fire sneeze uses its own projectile and Saria parent source");
                var shot = new Projectile { active = true, type = type, owner = owner, damage = damage, velocity = velocity,
                    knockBack = knockback, width = 18, height = 18 };
                shot.Center = position; GameMain.projectile[900] = shot; shots.Add(shot); return 900;
            };
        var dryMethod = typeof(SariaCombatExtensions).GetMethod("SneezeDust", All);
        Action<Projectile, int, int, int, int, int, int, bool> emitDry = (_, _, _, _, _, _, _, _) => dry++;
        HookEndpointManager.Add(dustMethod, emitDust);
        HookEndpointManager.Add(soundMethod, emitSound);
        HookEndpointManager.Add(spawnMethod, emitShot);
        HookEndpointManager.Add(dryMethod, emitDry);
        void Update(Saria saria, bool frame)
        { Tick((uint)GameMain.GameUpdateCount + 1); Call(saria, "UpdateNormalSneezeVisuals", frame); }
        NPC Target(int type, Vector2 position)
        {
            var npc = new NPC { active = true, type = type, position = position, width = 20, height = 40,
                life = 1000, lifeMax = 1000, whoAmI = 0 };
            GameMain.npc[0] = npc; return npc;
        }
        try
        {
            ResetTiles(); foreach (Dust d in GameMain.dust) d.active = false;
            foreach (NPC n in GameMain.npc) n.active = false;
            foreach (int mode in new[] { NetmodeID.SinglePlayer, NetmodeID.MultiplayerClient, NetmodeID.Server })
            foreach (bool observer in new[] { false, true })
            foreach (int facing in new[] { -1, 1 })
            {
                GameMain.netMode = mode; GameMain.myPlayer = mode == NetmodeID.Server ? 255 : observer ? 1 : 0;
                GameMain.dedServ = mode == NetmodeID.Server;
                NewOwner(); var saria = NewSaria(); saria.Transform = 2; saria.Projectile.frame = 22;
                saria.Projectile.spriteDirection = facing; saria.Projectile.damage = 900;
                Set(saria, "CurrentDamageScale", 1801);
                Vector2 spot = saria.Projectile.Center + new Vector2(facing > 0 ? 3 : -12, -10);
                Target(NPCID.TargetDummy, spot + new Vector2(facing * 25, -20)).chaseable = false;
                dusts.Clear(); sounds.Clear(); shots.Clear(); dry = 0;
                Vector2 originalPosition = saria.Projectile.position;
                for (int i = 0; i < 30; i++) Update(saria, true);
                bool visible = mode != NetmodeID.Server;
                Check(dusts.Count == (visible ? 12 : 0) && sounds.Count == (visible ? 1 : 0) && dry == 0,
                    "repeated sneeze snapshots give one flame puff and one quiet sound per viewer, none on server");
                Check(shots.Count == (visible && !observer ? 1 : 0), "only the owner spawns the friendly damage projectile");
                foreach (Projectile shot in shots)
                    Check(shot.damage == 1801 && shot.originalDamage == 1801 && shot.owner == 0 && shot.Center == spot
                        && shot.velocity == new Vector2(facing * 5f, 0), "sneeze uses full base damage instead of half contact damage, facing and original nose position");
                foreach (Dust d in dusts)
                    Check(Vector2.Distance(d.position, spot) < 1.501f && d.velocity.X * facing > 0 && d.noGravity,
                        "flames spread forward from the mirrored sneeze point");
                foreach (var sound in sounds)
                    Check(sound.Position == spot && sound.Style.SoundPath == "SariaMod/Sounds/Ignite" && sound.Style.Volume == 0.22f,
                        "one quiet existing fire sound is anchored to the sneeze");
                Check(saria.Projectile.frame == 22 && saria.Projectile.frameCounter == 0 && saria.Projectile.position == originalPosition
                    && !saria.Projectile.netUpdate, "fire sneeze leaves animation, movement and parent synchronization untouched");
                Update(saria, false); Update(saria, true);
                Check(sounds.Count == (visible ? 2 : 0), "the next sneeze gets a fresh fire cue");
            }
            GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0; GameMain.dedServ = false;
            var player = NewOwner(); var drySaria = NewSaria(); drySaria.Transform = 2;
            Vector2 origin = drySaria.Projectile.Center + new Vector2(3, -10);
            foreach (NPC npc in GameMain.npc) npc.active = false;
            shots.Clear(); sounds.Clear(); dusts.Clear();
            Update(drySaria, true);
            Check(shots.Count == 0 && sounds.Count == 1 && dusts.Count == 12, "without nearby NPCs the sneeze is purely cosmetic");
            var town = Target(NPCID.Guide, origin); town.townNPC = true;
            Check(flame.CanHitNPC(town) == false, "town NPCs cannot be hit");
            var bunny = Target(NPCID.Bunny, origin);
            Check(flame.CanHitNPC(bunny) == false, "native critter classification excludes bunnies even without a catch item");
            var capturable = Target(NPCID.BlueSlime, origin); capturable.catchItem = ItemID.Bunny;
            Check(flame.CanHitNPC(capturable) == false, "catchable NPCs are protected too");
            Update(drySaria, false); shots.Clear(); Update(drySaria, true);
            Check(shots.Count == 0, "protected nearby NPCs never request a damage projectile");
            var dummy = Target(NPCID.TargetDummy, origin); dummy.friendly = true; dummy.chaseable = false;
            Check(flame.CanHitNPC(dummy) == true, "target dummies are eligible without enemy-chaseability or hostile allegiance");
            Update(drySaria, false); Update(drySaria, true);
            Check(shots.Count == 1, "an otherwise unchaseable friendly dummy triggers the fire hitbox");
            dummy.type = NPCID.BlueSlime;
            Check(flame.CanHitNPC(dummy) == true, "non-town non-critter NPCs are eligible even when friendly");
            dummy.dontTakeDamage = true; Check(flame.CanHitNPC(dummy) == false, "invulnerable ordinary NPCs remain protected");
            dummy.dontTakeDamage = false; dummy.position += new Vector2(2000, 0);
            shots.Clear(); Update(drySaria, false); Update(drySaria, true);
            Check(shots.Count == 0, "distant NPCs cannot activate the short range sneeze projectile");
            dummy.position = origin; player.Player.maxMinions = 1;
            Update(drySaria, false); Update(drySaria, true);
            Check(shots.Count == 0, "weakened Saria retains her existing no-damage restriction");
            player.Player.maxMinions = 3;
            foreach (int form in new[] { 0, 1, 3, 4, 5, 6, 7 })
            {
                drySaria.Transform = form; int before = sounds.Count;
                Update(drySaria, false); Update(drySaria, true);
                Check(sounds.Count == before && shots.Count == 0, "other forms keep their original sneeze behavior");
            }
            flame.SetDefaults();
            Check(flame.Projectile.friendly && !flame.Projectile.hostile && flame.Projectile.tileCollide
                && flame.Projectile.timeLeft == 12 && flame.Projectile.usesLocalNPCImmunity && flame.Projectile.localNPCHitCooldown == -1,
                "small friendly flame obeys tiles, expires quickly and can hit each NPC once");
            Check(flame.CanHitPvp(player.Player) == false && flame.CanCutTiles() == false, "sneeze cannot hurt players or cut tiles");
            dummy.friendly = false; dummy.buffImmune[burning.Type] = true;
            int damage = 1801, direction = 1; float knockback = 0; bool crit = false;
            flame.ModifyHitNPC(dummy, ref damage, ref knockback, ref crit, ref direction);
            Check(dummy.HasBuff(burning.Type) && dummy.buffTime[dummy.FindBuffIndex(burning.Type)] == 200 && damage == 1801,
                "actual native buff application inflicts Burning2 for the existing ember duration without changing base damage");
            Console.WriteLine("PASS: fire sneeze dust/sound, one owner spawn, both facings, dummies, NPC exclusions, full base damage, Burning2 and unchanged animation.");
        }
        finally
        {
            HookEndpointManager.Remove(dryMethod, emitDry);
            HookEndpointManager.Remove(spawnMethod, emitShot);
            HookEndpointManager.Remove(soundMethod, emitSound);
            HookEndpointManager.Remove(dustMethod, emitDust);
            GameMain.netMode = NetmodeID.SinglePlayer; GameMain.myPlayer = 0; GameMain.dedServ = true;
            foreach (NPC npc in GameMain.npc) npc.active = false;
            foreach (Projectile shot in shots) shot.active = false;
            ResetTiles();
        }
    }
}
