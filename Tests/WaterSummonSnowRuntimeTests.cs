using System;
using System.Reflection;
using Microsoft.Xna.Framework;
using SariaMod.Items.Sapphire;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

internal static partial class WaterSummonRuntimeTests
{
    private static void CheckSummonSnowClimate()
    {
        var scan = (Func<Vector2, bool>)typeof(WaterSummon).GetMethod("HasSnowBiomeAt", All)
            .CreateDelegate(typeof(Func<Vector2, bool>));
        PropertyInfo climate = typeof(WaterSummon).GetProperty("IsInSnowBiome", All);
        FieldInfo clock = typeof(GameMain).GetField("_gameUpdateCount", All);
        uint oldTick = GameMain.GameUpdateCount;
        SceneMetrics oldScene = GameMain.SceneMetrics;
        bool oldPlayerSnow = GameMain.player[0].ZoneSnow;
        var saria = (Saria)GameMain.projectile[1].ModProjectile;
        bool oldSariaSnow = saria.SariaZoneSnow;
        Projectile oldCore = GameMain.projectile[970], oldPulse = GameMain.projectile[971];
        ushort[] types = { TileID.SnowBlock, TileID.SnowBrick, TileID.IceBlock, TileID.BreakableIce,
            TileID.HallowedIce, TileID.CorruptIce, TileID.FleshIce };
        Vector2 snowCenter = new Vector2(1600, 1600), dryCenter = new Vector2(4000, 1600);
        Tile SnowTile(int index) => GameMain.tile[75 + index % 50, 85 + index / 50];
        void Populate(bool active)
        {
            for (int i = 0; i < 1500; i++)
            {
                Tile tile = SnowTile(i);
                tile.HasTile = active;
                tile.TileType = types[i % types.Length];
            }
        }
        try
        {
            Check(SceneMetrics.SnowTileThreshold == 1500, "snow fixture uses the installed vanilla threshold");
            Populate(true);
            Tile last = SnowTile(1499);
            last.HasTile = false;
            Check(!scan(snowCenter), "1499 active snow-biome tiles do not enable freezing");
            last.HasTile = true;
            Check(scan(snowCenter), "1500 mixed vanilla snow and ice tiles enable freezing");
            Check(!scan(dryCenter) && !scan(Vector2.Zero), "snow detection stays local and clamps world-edge scans");
            Populate(false);
            Check(!scan(snowCenter), "inactive snow tile data cannot create a snow biome");

            GameMain.SceneMetrics = new SceneMetrics { SnowTileCount = 77 };
            GameMain.player[0].ZoneSnow = saria.SariaZoneSnow = true;
            clock.SetValue(null, uint.MaxValue - 100u);
            var core = Attach<WaterSummon>(970, 106);
            var update = (Action)typeof(WaterSummon).GetMethod("UpdateSnowBiome", All).CreateDelegate(typeof(Action), core);
            bool Cold() => (bool)climate.GetValue(core);
            core.OnSpawn(null);
            Check(!Cold(), "initial summon scan ignores player and Saria snow-biome flags");
            Populate(true);
            for (uint age = 1; age < 1800; age++)
            {
                clock.SetValue(null, unchecked(uint.MaxValue - 100u + age));
                update(); update();
            }
            Check(!Cold(), "extra updates do not rescan during the first 30 seconds");
            clock.SetValue(null, unchecked(uint.MaxValue - 100u + 1800u));
            update();
            Check(Cold(), "snow appears on the 30-second recheck, including across tick-counter wrap");
            core.Projectile.Center = dryCenter;
            update();
            Check(Cold(), "same-tick updates retain the cached climate even after moving");
            clock.SetValue(null, unchecked(uint.MaxValue - 100u + 3600u));
            update();
            Check(!Cold(), "later recheck uses the summon's new position and removes freezing outside snow");
            Check(GameMain.SceneMetrics.SnowTileCount == 77 && GameMain.player[0].ZoneSnow && saria.SariaZoneSnow,
                "summon climate checks do not export metrics or overwrite player or Saria biome state");

            var pulse = Attach<WaterBarrier>(971, 101);
            var freezes = (Func<bool>)typeof(WaterBarrier).GetProperty("FreezesEnemies", All).GetMethod
                .CreateDelegate(typeof(Func<bool>), pulse);
            climate.SetValue(core, true);
            pulse.OnSpawn(core.Projectile.GetSource_FromThis());
            Check(pulse.Projectile.ai[1] == core.Projectile.identity + 1 && freezes(),
                "locally spawned pulse inherits its own core's snow capability by network identity");
            var remote = Attach<WaterBarrier>(971, 101);
            remote.Projectile.ai[1] = pulse.Projectile.ai[1];
            var remoteFreezes = (Func<bool>)typeof(WaterBarrier).GetProperty("FreezesEnemies", All).GetMethod
                .CreateDelegate(typeof(Func<bool>), remote);
            Check(remoteFreezes(), "remote pulse resolves the core without relying on matching projectile slots");
            climate.SetValue(core, false);
            Check(!remoteFreezes(), "pulse policy reflects its source's cached warm climate");
            climate.SetValue(core, true);
            core.Projectile.owner = 1;
            Check(!freezes(), "pulse cannot borrow a different player's cold summon");
            core.Projectile.owner = 0;
            GameMain.projectile[970] = new Projectile();
            Check(!remoteFreezes(), "a reused slot cannot retain a stale cached cold core");
            remote.Projectile.ai[1] = 0;
            Check(!remoteFreezes(), "a pulse without a source does not gain cold behavior");
        }
        finally
        {
            for (int i = 0; i < 1500; i++) SnowTile(i).ClearEverything();
            GameMain.projectile[970] = oldCore; GameMain.projectile[971] = oldPulse;
            GameMain.player[0].ZoneSnow = oldPlayerSnow; saria.SariaZoneSnow = oldSariaSnow;
            GameMain.SceneMetrics = oldScene;
            clock.SetValue(null, oldTick);
            spawns.Clear();
        }
    }
}
