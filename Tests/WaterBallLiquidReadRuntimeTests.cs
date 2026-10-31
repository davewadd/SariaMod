using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.ID;
using GameMain = Terraria.Main;

internal static partial class WaterSummonRuntimeTests
{
    private delegate byte LiquidReader(ref Tile tile);
    private delegate int LiquidTypeReader(ref Tile tile);

    private static void CheckSharedLiquidReads(WaterSummonField field, Player player)
    {
        var system = new WaterBallLiquidReads();
        MethodInfo install = typeof(WaterBallLiquidReads).GetMethod("InstallAssembly", All);
        var amount = (LiquidReader)typeof(WaterBallLiquidReads).GetMethod("ReadAmount", All).CreateDelegate(typeof(LiquidReader));
        var type = (LiquidTypeReader)typeof(WaterBallLiquidReads).GetMethod("ReadType", All).CreateDelegate(typeof(LiquidTypeReader));
        void Refresh() => typeof(WaterBallLiquidReads).GetMethod("Invalidate", All).Invoke(null, null);
        var watch = Stopwatch.StartNew();
        try
        {
            Check((int)install.Invoke(null, new object[] { typeof(GameMain).Assembly }) > 30, "shared reader hooks cover native gameplay methods");
            Check((int)install.Invoke(null, new object[] { typeof(WaterBall).Assembly }) > 10, "shared reader hooks cover mod gameplay methods automatically");
            Console.WriteLine($"Shared liquid hook installation: {watch.Elapsed.TotalMilliseconds:F1} ms during loading.");
            int x = (int)field.Projectile.Center.X / 16, y = (int)field.Projectile.Center.Y / 16;
            Tile tile = GameMain.tile[x, y];
            typeof(WaterBallLiquidReads).GetMethod("InstallType", All).Invoke(null, new object[] { typeof(LiquidReaderFixture) });
            Check(LiquidReaderFixture.Amount(tile) == 255 && LiquidReaderFixture.Data(tile) == 255,
                "unrelated consumers using standard and generic tile data reads both see field water");
            LiquidReaderFixture.Write(tile, 80);
            LiquidReaderFixture.Decrease(tile);
            Check(tile.LiquidAmount == 79 && LiquidReaderFixture.Amount(tile) == 255,
                "writable tile references still modify only native storage without materializing the field");
            tile.LiquidAmount = 0;
            Check(amount(ref tile) == 255 && type(ref tile) == LiquidID.Water, "empty world tile reads as full water inside the field");
            Check(tile.LiquidAmount == 0, "the underlying world array remains dry");
            tile.LiquidType = LiquidID.Lava;
            Check(type(ref tile) == LiquidID.Water, "stale liquid types on empty cells do not classify field water as lava");
            tile.LiquidAmount = 127;
            Check(amount(ref tile) == 127 && type(ref tile) == LiquidID.Lava, "actual lava retains its amount and classification inside a field");
            tile.LiquidType = LiquidID.Honey;
            Check(type(ref tile) == LiquidID.Honey, "actual honey is preserved inside a field");
            tile.LiquidType = 7;
            Check(type(ref tile) == 7, "non-vanilla liquid classification is not overwritten");
            tile.LiquidType = LiquidID.Water;
            Check(amount(ref tile) == 255, "existing shallow water combines with the field volume");
            tile.LiquidAmount = 0;

            Type pathfinder = typeof(WaterBall).Assembly.GetType("SariaMod.Items.Strange.SariaPathfinder", true);
            MethodInfo penalty = pathfinder.GetMethod("GetSupportPenalty", All);
            int surface = y;
            Tile surfaceTile;
            do { surfaceTile = GameMain.tile[x, --surface]; } while (amount(ref surfaceTile) > 0);
            surface++;
            object[] args = { x, surface - 1, 1, 1, false };
            float fieldPenalty = (float)penalty.Invoke(null, args);
            Check(fieldPenalty == 0, "unmodified Saria pathfinding recognizes field water directly through tile reads");
            args[4] = true;
            Check((float)penalty.Invoke(null, args) > fieldPenalty, "Saria's existing second-form water policy receives the same water type");
            field.Projectile.active = false;
            Refresh();
            Tile formerField = GameMain.tile[x + 6, y];
            Console.WriteLine($"Dismissal liquid diagnostic: core={LiquidReaderFixture.Amount(tile)}, former field={LiquidReaderFixture.Amount(formerField)}, raw={formerField.LiquidAmount}.");
            Check(LiquidReaderFixture.Amount(formerField) == 0 && LiquidReaderFixture.Data(formerField) == 0,
                "ordinary consumers lose the virtual water on dismissal without residual liquid");
            args[4] = false;
            Check((float)penalty.Invoke(null, args) > 0, "Saria's tile-based pathfinding sees dry air again after field removal");
            GameMain.tile[x, surface].LiquidAmount = 255;
            Check((float)penalty.Invoke(null, args) == fieldPenalty, "field water and real water produce identical pathfinding decisions");
            GameMain.tile[x, surface].LiquidAmount = 0;
            field.Projectile.active = true;
            Refresh();

            amount(ref tile);
            watch.Restart();
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            int sum = 0;
            for (int i = 0; i < 100000; i++) sum += amount(ref tile);
            Console.WriteLine($"Shared liquid hot reads: {watch.Elapsed.TotalMilliseconds:F2} ms/100000, allocations={GC.GetAllocatedBytesForCurrentThread() - allocated} bytes.");
            Check(sum == 25500000, "repeated native-style reads consistently see the same water volume");
            GameMain.instance ??= (GameMain)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(GameMain));
            GC.SuppressFinalize(GameMain.instance);
            FieldInfo chum = typeof(GameMain).GetField("ChumBucketProjectileHelper", All);
            chum.SetValue(GameMain.instance, Activator.CreateInstance(chum.FieldType));
            CheckNativeWater(field, player);
        }
        finally { system.Unload(); }
    }
}

internal static class LiquidReaderFixture
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static byte Amount(Tile tile) => tile.LiquidAmount;
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static int Data(Tile tile) => tile.Get<LiquidData>().Amount + tile.Get<LiquidData>().LiquidType * 256;
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void Write(Tile tile, byte amount) => tile.LiquidAmount = amount;
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void Decrease(Tile tile) => tile.LiquidAmount--;
}
