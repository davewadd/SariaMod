using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.ID;
using Terraria.Map;

internal static partial class WaterSummonDrawRuntimeTests
{
    private sealed class MapCaptureComplete : Exception { }
    private delegate Color MapColorOriginal(ref MapTile tile);
    private delegate Color MapColorHook(MapColorOriginal original, ref MapTile tile);

    private static void CheckFieldMap()
    {
        foreach (Projectile p in Main.projectile) if (p != null) p.active = false;
        Projectile ball = Attach(typeof(WaterBall), 66, 300, 911);
        ball.Center = new Vector2(1608, 1608); ball.scale = 1;
        WorldMap oldMap = Main.Map;
        bool oldEnabled = Main.mapEnabled, oldUpdate = Main.updateMap;
        double oldSurface = Main.worldSurface;
        int oldCount = MapHelper.numUpdateTile;
        short[] oldXs = MapHelper.updateTileX, oldYs = MapHelper.updateTileY;
        var system = new WaterBallMapSystem();
        var reads = new WaterBallLiquidReads();
        var visible = (Func<WorldMap, int, int, MapTile>)typeof(WaterBallMapSystem)
            .GetMethod("ReadMapTile", All).CreateDelegate(typeof(Func<WorldMap, int, int, MapTile>));
        MethodInfo invalidate = typeof(WaterBallLiquidReads).GetMethod("Invalidate", All);
        MethodInfo atlas = typeof(Lang).GetMethod("BuildMapAtlas", All);
        Action noAtlas = () => { };
        MethodInfo checkMap = typeof(Main).GetMethod("checkMap", All);
        Func<Main, int, int, bool> ready = (_, _, _) => true;
        MethodInfo colorMethod = typeof(MapHelper).GetMethod("GetMapTileXnaColor", All);
        var rendered = new List<Color>();
        MapColorHook capture = (MapColorOriginal original, ref MapTile tile) =>
        {
            Color color = original(ref tile); rendered.Add(color);
            if (rendered.Count == 30000) throw new MapCaptureComplete();
            return color;
        };
        void Tick()
        {
            invalidate.Invoke(null, null);
            system.PostUpdateEverything();
        }
        HashSet<Point> Drain()
        {
            var changed = new HashSet<Point>();
            for (int frame = 0; frame < 100; frame++)
            {
                for (int i = 0; i < MapHelper.numUpdateTile; i++)
                {
                    int x = MapHelper.updateTileX[i], y = MapHelper.updateTileY[i];
                    changed.Add(new Point(x, y)); Main.Map.ConsumeUpdate(x, y);
                }
                MapHelper.numUpdateTile = 0;
                Tick();
                if (MapHelper.numUpdateTile == 0) return changed;
            }
            throw new InvalidOperationException("Map update queue did not drain.");
        }
        Color[] RenderSection()
        {
            rendered.Clear();
            try { typeof(Main).GetMethod("DrawToMap_Section", All).Invoke(Main.instance, new object[] { 0, 0 }); }
            catch (TargetInvocationException ex) when (ex.InnerException is MapCaptureComplete) { }
            if (rendered.Count != 30000) throw new InvalidOperationException("Native map section did not produce every pixel.");
            return rendered.ToArray();
        }
        try
        {
            Main.Map = new WorldMap(256, 256); Main.mapEnabled = true; Main.worldSurface = 180;
            MapHelper.numUpdateTile = 0;
            MapHelper.updateTileX = new short[MapHelper.maxUpdateTile]; MapHelper.updateTileY = new short[MapHelper.maxUpdateTile];
            HookEndpointManager.Add(atlas, noAtlas);
            MapHelper.Initialize();
            HookEndpointManager.Remove(atlas, noAtlas);
            for (int x = 0; x < 256; x++)
            for (int y = 0; y < 256; y++)
            {
                Main.tile[x, y].ClearEverything();
                Main.Map.Update(x, y, 180); Main.Map.ConsumeUpdate(x, y);
            }
            reads.OnWorldLoad(); system.Load();
            // Install the broad gameplay adapter too: it must leave the scoped
            // map reader and the ordinary persisted map update path alone.
            typeof(WaterBallLiquidReads).GetMethod("InstallType", All).Invoke(null, new object[] { typeof(WaterBallMapSystem) });
            typeof(WaterBallLiquidReads).GetMethod("InstallType", All).Invoke(null, new object[] { typeof(MapHelper) });
            Tile sample = Main.tile[100, 100];
            MapTile dry = Main.Map[100, 100];
            sample.LiquidAmount = 255;
            MapTile nativeWater = MapHelper.CreateMapTile(100, 100, dry.Light);
            sample.LiquidAmount = 0;
            Tick();
            MapTile core = visible(Main.Map, 100, 100);
            Check(core.Equals(ref nativeWater), "core water ball uses the exact native water map entry");
            Check(Main.Map[100, 100].Equals(ref dry) && sample.LiquidAmount == 0,
                "map display never writes virtual water into saved exploration or world liquid");
            Check(Drain().Contains(new Point(100, 100)), "core creation queues a native map redraw");
            ball.scale = 304f / 28f; Tick();
            Check(MapHelper.numUpdateTile <= 512, "map expansion has bounded per-frame update work");
            HashSet<Point> growth = Drain();
            Check(growth.Count > 1000 && growth.Contains(new Point(118, 100)), "growing field queues its full circular extent across frames");
            MapTile edge = visible(Main.Map, 118, 100), outside = visible(Main.Map, 120, 100);
            Check(edge.Type == nativeWater.Type && outside.Type != nativeWater.Type, "map water follows the field boundary");
            Tick(); Check(MapHelper.numUpdateTile == 0, "stationary field does not refresh unchanged map cells");

            MapTile dim = dry.WithLight(63); Main.Map.SetTile(100, 100, ref dim);
            Check(visible(Main.Map, 100, 100).Light == 63, "field map color retains explored brightness");
            MapTile hidden = default; Main.Map.SetTile(101, 100, ref hidden);
            Check(visible(Main.Map, 101, 100).Equals(ref hidden), "field does not reveal unexplored map cells");
            sample.HasTile = true; sample.TileType = TileID.Stone; sample.TileColor = 3;
            MapTile stone = MapHelper.CreateMapTile(100, 100, 63);
            MapTile wetStone = visible(Main.Map, 100, 100);
            Check(wetStone.Equals(ref stone), "native solid tile and paint priority is preserved on the map");
            sample.ClearEverything(); sample.WallType = WallID.Stone;
            Check(visible(Main.Map, 100, 100).Type == nativeWater.Type, "native water map priority covers background walls");
            foreach (int liquid in new[] { LiquidID.Water, LiquidID.Lava, LiquidID.Honey })
            {
                sample.LiquidAmount = 255; sample.LiquidType = liquid;
                MapTile native = MapHelper.CreateMapTile(100, 100, 63);
                Check(visible(Main.Map, 100, 100).Equals(ref native), "existing world liquid retains its native map entry, type=" + liquid);
            }
            sample.ClearEverything(); Main.Map.Update(100, 100, 255); Main.Map.Update(101, 100, 255);
            Check(Main.Map[100, 100].Type == dry.Type, "ordinary map updates remain dry while the field is active");
            HookEndpointManager.Add(checkMap, ready); HookEndpointManager.Add(colorMethod, capture);
            Color[] active = RenderSection();
            MapTile water = visible(Main.Map, 100, 100);
            Color waterColor = MapHelper.GetMapTileXnaColor(ref water);
            rendered.Clear();
            Check(active[100 * 200 + 100] == waterColor, "actual native map section renderer receives water pixels");
            ball.active = false; Tick(); HashSet<Point> dismissed = Drain();
            Color[] inactive = RenderSection();
            int differing = active.Where((color, i) => color != inactive[i]).Count();
            Check(differing > 1000 && dismissed.Contains(new Point(100, 100)) && dismissed.Contains(new Point(118, 100)),
                "dismissal restores the whole native map section without leftover water");
            Console.WriteLine($"Water map diagnostic: nativeColor={waterColor}, fieldPixels={differing}, dismissalUpdates={dismissed.Count}.");

            ball.active = true; Tick(); Drain();
            ball.Center += new Vector2(640, 0); Tick();
            Check(visible(Main.Map, 100, 100).Type == dry.Type && visible(Main.Map, 140, 100).Type == nativeWater.Type,
                "moving a water ball restores its old map position and displays the new one");
            HashSet<Point> moved = Drain();
            Check(moved.Contains(new Point(100, 100)) && moved.Contains(new Point(140, 100)), "movement invalidates both old and new map positions");

            ball.active = false; Tick(); Drain();
            Projectile summon = Attach(typeof(WaterSummon), 67, 300, 912);
            summon.Center = new Vector2(1608, 1608);
            Projectile field = Attach(typeof(WaterSummonField), 68, 300, 913);
            field.ai[0] = summon.identity;
            MethodInfo synchronize = typeof(WaterSummonField).GetMethod("SynchronizeWithCore", All);
            synchronize.Invoke(field.ModProjectile, new object[] { summon });
            Tick(); Drain();
            Check(visible(Main.Map, 118, 100).Type != nativeWater.Type, "unformed summon field adds no map water");
            typeof(WaterSummonField).GetField("growthAge", All).SetValue(field.ModProjectile, 120);
            synchronize.Invoke(field.ModProjectile, new object[] { summon });
            MapHelper.numUpdateTile = MapHelper.maxUpdateTile;
            Tick();
            Check(MapHelper.numUpdateTile == MapHelper.maxUpdateTile, "a full native map queue cannot overflow during field formation");
            MapHelper.numUpdateTile = 0;
            Tick();
            Check(Drain().Contains(new Point(118, 100)) && visible(Main.Map, 118, 100).Type == nativeWater.Type,
                "real bound summon field appears after formation and retains updates deferred by the native queue");
            typeof(WaterSummon).GetMethod("BeginUnsummon", All).Invoke(summon.ModProjectile, null);
            Tick();
            Check(summon.active && field.active && visible(Main.Map, 118, 100).Type != nativeWater.Type
                && Drain().Contains(new Point(118, 100)), "normal summon dismissal removes map water while its burst animation is still active");
            summon.active = field.active = false;
            Main.Map = new WorldMap(256, 256); Tick();
            Check(MapHelper.numUpdateTile == 0 && visible(Main.Map, 140, 100).Light == 0, "a new unexplored world inherits no map water or pending updates");
        }
        finally
        {
            system.Unload(); reads.Unload(); ball.active = false;
            HookEndpointManager.Remove(atlas, noAtlas); HookEndpointManager.Remove(checkMap, ready);
            HookEndpointManager.Remove(colorMethod, capture);
            Main.Map = oldMap; Main.mapEnabled = oldEnabled; Main.updateMap = oldUpdate; Main.worldSurface = oldSurface;
            MapHelper.numUpdateTile = oldCount; MapHelper.updateTileX = oldXs; MapHelper.updateTileY = oldYs;
        }
    }
}
