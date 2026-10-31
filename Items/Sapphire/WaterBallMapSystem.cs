using System;
using System.Collections.Generic;
using System.Reflection;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using Terraria;
using Terraria.Map;
using Terraria.ModLoader;

namespace SariaMod.Items.Sapphire
{
    public sealed class WaterBallMapSystem : ModSystem
    {
        private static readonly IReadOnlyDictionary<uint, byte> empty = new Dictionary<uint, byte>();
        private static IReadOnlyDictionary<uint, byte> amounts = empty;
        private static WorldMap map;
        private static int mapHeight;
        [ThreadStatic] private static bool composingWater;
        private readonly Queue<uint> pending = new();
        private readonly HashSet<uint> queued = new();

        public override void Load()
        {
            if (Main.dedServ) return;
            IL.Terraria.Map.MapHelper.CreateMapTile += PatchLiquidReads;
            IL.Terraria.Main.DrawToMap += PatchMapReads;
            IL.Terraria.Main.DrawToMap_Section += PatchMapReads;
            IL.Terraria.Main.DrawMap += PatchMapReads;
        }

        public override void Unload()
        {
            if (!Main.dedServ)
            {
                IL.Terraria.Map.MapHelper.CreateMapTile -= PatchLiquidReads;
                IL.Terraria.Main.DrawToMap -= PatchMapReads;
                IL.Terraria.Main.DrawToMap_Section -= PatchMapReads;
                IL.Terraria.Main.DrawMap -= PatchMapReads;
            }
            Reset();
        }

        public override void OnWorldLoad() => Reset();
        public override void OnWorldUnload() => Reset();

        private void Reset()
        {
            amounts = empty; map = null; mapHeight = 0;
            pending.Clear(); queued.Clear(); composingWater = false;
        }

        public override void PostUpdateEverything()
        {
            if (Main.dedServ || !Main.mapEnabled || Main.Map == null) return;
            if (!ReferenceEquals(map, Main.Map))
            {
                Reset(); map = Main.Map; mapHeight = Main.tile.Height;
            }

            IReadOnlyDictionary<uint, byte> next = WaterBallLiquidReads.GetAmounts();
            if (!ReferenceEquals(next, amounts))
            {
                foreach (var cell in amounts)
                    if (cell.Value > 32 && (!next.TryGetValue(cell.Key, out byte value) || value <= 32)) Queue(cell.Key);
                foreach (var cell in next)
                    if (cell.Value > 32 && (!amounts.TryGetValue(cell.Key, out byte value) || value <= 32)) Queue(cell.Key);
                amounts = next;
            }

            // Use the native incremental map queue, including cells outside the
            // camera. Bound work during formation and retain overflow for later frames.
            int capacity = Math.Min(MapHelper.maxUpdateTile, Math.Min(MapHelper.updateTileX.Length, MapHelper.updateTileY.Length));
            for (int count = 0; count < 512 && pending.Count > 0 && MapHelper.numUpdateTile < capacity; count++)
            {
                uint id = pending.Dequeue(); queued.Remove(id);
                int x = (int)(id / mapHeight), y = (int)(id % mapHeight);
                MapTile tile = map[x, y];
                if (tile.Light == 0) continue;
                tile.IsChanged = true;
                map.SetTile(x, y, ref tile);
                int index = MapHelper.numUpdateTile++;
                MapHelper.updateTileX[index] = (short)x; MapHelper.updateTileY[index] = (short)y;
                Main.updateMap = true;
            }
        }

        private void Queue(uint id)
        {
            int x = (int)(id / mapHeight), y = (int)(id % mapHeight);
            if (x < map.MaxWidth && y < map.MaxHeight && map[x, y].Light > 0 && queued.Add(id)) pending.Enqueue(id);
        }

        private static MapTile ReadMapTile(WorldMap source, int x, int y)
        {
            MapTile stored = source[x, y];
            if (!ReferenceEquals(source, map) || stored.Light == 0
                || !amounts.TryGetValue((uint)(x * mapHeight + y), out byte amount) || amount <= 32) return stored;

            // Compose with Terraria's tile/wall/liquid priorities and mod map
            // options only for drawing. Saved exploration stays the real world.
            bool previous = composingWater;
            composingWater = true;
            try
            {
                MapTile visible = MapHelper.CreateMapTile(x, y, stored.Light);
                visible.Light = stored.Light;
                visible.IsChanged = stored.IsChanged;
                return visible;
            }
            finally { composingWater = previous; }
        }

        private static byte ReadAmount(ref Tile tile)
            => composingWater ? WaterBallLiquidReads.ReadAmount(ref tile) : tile.LiquidAmount;

        private static int ReadType(ref Tile tile)
            => composingWater ? WaterBallLiquidReads.ReadType(ref tile) : tile.LiquidType;

        private static void PatchLiquidReads(ILContext il)
        {
            WaterBallLiquidReads.PatchReads(il);
            foreach (Instruction instruction in il.Body.Instructions)
                if (instruction.Operand is MethodReference method && method.DeclaringType.FullName == typeof(WaterBallLiquidReads).FullName
                    && (method.Name == nameof(ReadAmount) || method.Name == nameof(ReadType)))
                    instruction.Operand = il.Import(typeof(WaterBallMapSystem).GetMethod(method.Name, BindingFlags.NonPublic | BindingFlags.Static));
        }

        private static void PatchMapReads(ILContext il)
        {
            MethodInfo reader = typeof(WaterBallMapSystem).GetMethod(nameof(ReadMapTile), BindingFlags.NonPublic | BindingFlags.Static);
            int count = 0;
            foreach (Instruction instruction in il.Body.Instructions)
                if ((instruction.OpCode == OpCodes.Call || instruction.OpCode == OpCodes.Callvirt)
                    && instruction.Operand is MethodReference method && method.DeclaringType.FullName == typeof(WorldMap).FullName
                    && method.Name == "get_Item")
                {
                    instruction.OpCode = OpCodes.Call; instruction.Operand = il.Import(reader); count++;
                }
            if (count == 0) throw new InvalidOperationException("Water-ball map reads were not found in " + il.Method.Name);
        }
    }
}
