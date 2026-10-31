using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.Diagnostics;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod.Items.Sapphire
{
    public sealed class WaterBallLiquidReads : ModSystem
    {
        // Tile.LiquidAmount returns a writable reference. Replacing that getter
        // would redirect liquid storage writes as well as reads. Adapt read sites
        // once during mod loading so existing engine/mod consumers share the same
        // volume while saves, liquid flow and writable references retain map data.
        private static readonly List<MethodBase> hooks = new();
        private static readonly object sync = new();
        private static Dictionary<uint, byte> amounts = new();
        private static readonly List<Vector3> volumes = new();
        private static readonly List<Vector3> scratch = new();
        private static (WaterBall Ball, Vector2 Center, float Scale)[] owners = Array.Empty<(WaterBall, Vector2, float)>();
        private static readonly List<(WaterBall Ball, Vector2 Center, float Scale)> ownerScratch = new();
        private static ulong snapshotTick = ulong.MaxValue;
        private static Projectile[] snapshotProjectiles;
        private static LiquidData[] snapshotTiles;
        private static bool dirty = true;
        private static readonly Dictionary<short, System.Reflection.Emit.OpCode> opcodes = typeof(System.Reflection.Emit.OpCodes)
            .GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.FieldType == typeof(System.Reflection.Emit.OpCode))
            .Select(f => (System.Reflection.Emit.OpCode)f.GetValue(null)).ToDictionary(op => op.Value);

        public override void PostSetupContent()
        {
            var assemblies = new HashSet<Assembly> { typeof(Main).Assembly };
            foreach (Mod mod in ModLoader.Mods) assemblies.Add(mod.Code);
            foreach (Assembly assembly in assemblies) InstallAssembly(assembly);
        }

        public override void Unload()
        {
            foreach (MethodBase method in hooks) HookEndpointManager.Unmodify(method, (ILContext.Manipulator)PatchReads);
            hooks.Clear(); Reset();
        }

        public override void OnWorldLoad() => Reset();
        public override void OnWorldUnload() => Reset();
        internal static void Invalidate() => dirty = true;
        internal static IReadOnlyDictionary<uint, byte> GetAmounts() => Snapshot();

        private static void Reset()
        {
            lock (sync)
            {
                amounts = new(); volumes.Clear(); scratch.Clear(); ownerScratch.Clear();
                owners = Array.Empty<(WaterBall, Vector2, float)>();
                snapshotTick = ulong.MaxValue; snapshotProjectiles = null; snapshotTiles = null; dirty = true;
            }
        }

        private static Dictionary<uint, byte> Snapshot()
        {
            if (SnapshotIsCurrent()) return amounts;
            lock (sync)
            {
                if (SnapshotIsCurrent()) return amounts;
                scratch.Clear();
                ownerScratch.Clear();
                foreach (Projectile projectile in Main.projectile)
                    if (projectile?.active == true && projectile.ModProjectile is WaterBall ball
                        && ReferenceEquals(ball.Projectile, projectile) && ball.IsWaterActive)
                    {
                        scratch.Add(new Vector3(projectile.Center, WaterBall.HitboxRadius * projectile.scale));
                        ownerScratch.Add((ball, projectile.Center, projectile.scale));
                    }
                LiquidData[] tiles = Main.tile.GetData<LiquidData>();
                bool changed = !ReferenceEquals(snapshotTiles, tiles) || !scratch.SequenceEqual(volumes);
                if (changed)
                {
                    var next = new Dictionary<uint, byte>();
                    int width = Main.tile.Width, height = Main.tile.Height;
                    foreach (Vector3 volume in scratch)
                    {
                        float radius = volume.Z;
                        int left = Math.Max(0, (int)MathF.Floor((volume.X - radius) / 16f));
                        int right = Math.Min(width - 1, (int)MathF.Floor((volume.X + radius) / 16f));
                        int top = Math.Max(0, (int)MathF.Floor((volume.Y - radius) / 16f));
                        int bottom = Math.Min(height - 1, (int)MathF.Floor((volume.Y + radius) / 16f));
                        for (int x = left; x <= right; x++)
                        {
                            float dx = x * 16f + 8f - volume.X;
                            if (Math.Abs(dx) >= radius) continue;
                            float halfDepth = MathF.Sqrt(radius * radius - dx * dx);
                            for (int y = top; y <= bottom; y++)
                            {
                                float depth = Math.Min((y + 1) * 16f, volume.Y + halfDepth)
                                    - Math.Max(y * 16f, volume.Y - halfDepth);
                                if (depth <= 0f) continue;
                                byte amount = (byte)Math.Clamp((int)MathF.Ceiling(depth * 255f / 16f), 1, 255);
                                uint id = (uint)(x * height + y);
                                if (!next.TryGetValue(id, out byte existing) || existing < amount) next[id] = amount;
                            }
                        }
                    }
                    volumes.Clear(); volumes.AddRange(scratch);
                    amounts = next;
                    WaterBallLiquidReadDiagnostics.RecordSnapshot(volumes.Count, next.Count);
                }
                snapshotTiles = tiles; snapshotProjectiles = Main.projectile;
                if (!ownerScratch.SequenceEqual(owners)) owners = ownerScratch.ToArray();
                snapshotTick = Main.GameUpdateCount; dirty = false;
                return amounts;
            }
        }

        private static bool SnapshotIsCurrent()
        {
            if (dirty || snapshotTick != Main.GameUpdateCount || !ReferenceEquals(snapshotProjectiles, Main.projectile)) return false;
            foreach (var owner in owners)
            {
                Projectile projectile = owner.Ball.Projectile;
                if (!projectile.active || !ReferenceEquals(projectile.ModProjectile, owner.Ball)
                    || !ReferenceEquals(Main.projectile[projectile.whoAmI], projectile)
                    || projectile.Center != owner.Center || projectile.scale != owner.Scale || !owner.Ball.IsWaterActive) return false;
            }
            return true;
        }

        internal static byte ReadAmount(ref Tile tile)
        {
            ref LiquidData native = ref tile.Get<LiquidData>();
            if (native.Amount > 0 && native.LiquidType != LiquidID.Water) return native.Amount;
            uint id = Unsafe.As<Tile, uint>(ref tile);
            return Snapshot().TryGetValue(id, out byte amount) ? Math.Max(native.Amount, amount) : native.Amount;
        }

        internal static int ReadType(ref Tile tile)
        {
            ref LiquidData native = ref tile.Get<LiquidData>();
            if (native.Amount > 0) return native.LiquidType;
            return Snapshot().ContainsKey(Unsafe.As<Tile, uint>(ref tile)) ? LiquidID.Water : native.LiquidType;
        }

        private static bool ReadLava(ref Tile tile) => ReadType(ref tile) == LiquidID.Lava;
        private static bool ReadHoney(ref Tile tile) => ReadType(ref tile) == LiquidID.Honey;

        private static bool IsStorageOrRendering(MethodBase method)
        {
            Type type = method.DeclaringType;
            string name = type.FullName ?? "";
            if (name.StartsWith("SariaMod.Diagnostics.", StringComparison.Ordinal)) return true;
            for (Type parent = type; parent != null; parent = parent.DeclaringType)
                if (parent == typeof(WaterBallLiquidReads) || parent == typeof(WaterBallLiquidSystem)
                    || parent == typeof(WaterSummonLiquidSurface) || parent == typeof(WaterBallMapSystem)) return true;
            if (type.Assembly != typeof(Main).Assembly) return false;
            Type owner = type;
            while (owner.DeclaringType != null) owner = owner.DeclaringType;
            // The collision adapter retains exact circular boundaries. Storage, liquid flow,
            // world generation and terrain rendering must share the underlying map. The
            // field supplies its own artwork and light, not a second tile-liquid layer.
            return owner == typeof(Tile) || owner == typeof(Tilemap) || owner == typeof(LiquidData)
                || owner == typeof(Collision) || owner == typeof(WorldGen) || owner == typeof(Framing)
                || name.StartsWith("Terraria.Liquid", StringComparison.Ordinal)
                || name.StartsWith("Terraria.IO.", StringComparison.Ordinal)
                || name.StartsWith("Terraria.Net", StringComparison.Ordinal)
                || name.StartsWith("Terraria.ModLoader.IO.", StringComparison.Ordinal)
                || owner == typeof(NetMessage) || owner == typeof(MessageBuffer)
                || name.StartsWith("Terraria.GameContent.Liquid.", StringComparison.Ordinal)
                || name.StartsWith("Terraria.GameContent.Drawing.", StringComparison.Ordinal)
                || name.StartsWith("Terraria.Graphics.", StringComparison.Ordinal)
                || name.StartsWith("Terraria.Map.", StringComparison.Ordinal)
                || owner == typeof(Lighting)
                || name == "Terraria.WaterfallManager"
                || (owner == typeof(Main) && (method.Name.Contains("Draw") || method.Name.Contains("Render")));
        }

        internal static int InstallAssembly(Assembly assembly)
        {
            if (assembly == null || assembly.IsDynamic) return 0;
            int count = 0;
            foreach (Type type in assembly.GetTypes()) count += InstallType(type);
            WaterBallLiquidReadDiagnostics.RecordHooks(assembly.GetName().Name, count);
            return count;
        }

        internal static int InstallType(Type type)
        {
            int count = 0;
            foreach (MethodBase method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Cast<MethodBase>().Concat(type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static)))
            {
                if (method.ContainsGenericParameters || method.IsAbstract || IsStorageOrRendering(method) || !HasLiquidRead(method)) continue;
                HookEndpointManager.Modify(method, (ILContext.Manipulator)PatchReads);
                hooks.Add(method);
                count++;
            }
            return count;
        }

        private static bool IsLiquidAccessor(MethodBase method)
            => method?.DeclaringType == typeof(Tile) && (method.Name == "get_LiquidAmount" || method.Name == "get_liquid"
                || method.Name == "get_LiquidType" || (method.GetParameters().Length == 0
                    && (method.Name == "liquidType" || method.Name == "lava" || method.Name == "honey"))
                || (method.Name == "Get" && method.IsGenericMethod && method.GetGenericArguments()[0] == typeof(LiquidData)));

        private static bool HasLiquidRead(MethodBase method)
        {
            byte[] bytes = method.GetMethodBody()?.GetILAsByteArray();
            if (bytes == null) return false;
            for (int i = 0; i < bytes.Length;)
            {
                short value = bytes[i++];
                if (value == 0xfe) value = (short)(0xfe00 | bytes[i++]);
                System.Reflection.Emit.OpCode opcode = opcodes[value];
                if (opcode.OperandType == System.Reflection.Emit.OperandType.InlineMethod)
                {
                    MethodBase called = method.Module.ResolveMethod(BitConverter.ToInt32(bytes, i),
                        method.DeclaringType.GetGenericArguments(), method.IsGenericMethod ? method.GetGenericArguments() : null);
                    if (IsLiquidAccessor(called)) return true;
                }
                i += opcode.OperandType switch
                {
                    System.Reflection.Emit.OperandType.InlineNone => 0,
                    System.Reflection.Emit.OperandType.ShortInlineBrTarget or System.Reflection.Emit.OperandType.ShortInlineI
                        or System.Reflection.Emit.OperandType.ShortInlineVar => 1,
                    System.Reflection.Emit.OperandType.InlineVar => 2,
                    System.Reflection.Emit.OperandType.InlineI8 or System.Reflection.Emit.OperandType.InlineR => 8,
                    System.Reflection.Emit.OperandType.InlineSwitch => 4 + BitConverter.ToInt32(bytes, i) * 4,
                    _ => 4
                };
            }
            return false;
        }

        internal static void PatchReads(ILContext il)
        {
            foreach (Instruction instruction in il.Body.Instructions)
            {
                if (instruction.OpCode != OpCodes.Call || instruction.Operand is not MethodReference method
                    || method.DeclaringType.FullName != typeof(Tile).FullName) continue;
                string reader = null;
                bool consumeNext = false;
                if ((method.Name == "get_LiquidAmount" || method.Name == "get_liquid") && instruction.Next?.OpCode == OpCodes.Ldind_U1)
                { reader = nameof(ReadAmount); consumeNext = true; }
                else if (method.Name == "get_LiquidType" || (method.Name == "liquidType" && method.Parameters.Count == 0)) reader = nameof(ReadType);
                else if (method.Name == "lava" && method.Parameters.Count == 0) reader = nameof(ReadLava);
                else if (method.Name == "honey" && method.Parameters.Count == 0) reader = nameof(ReadHoney);
                else if (method is GenericInstanceMethod generic && method.Name == "Get"
                    && generic.GenericArguments[0].FullName == typeof(LiquidData).FullName)
                {
                    if (instruction.Next?.OpCode == OpCodes.Ldfld && instruction.Next.Operand is FieldReference field && field.Name == "Amount")
                    { reader = nameof(ReadAmount); consumeNext = true; }
                    else if (instruction.Next?.OpCode == OpCodes.Call && instruction.Next.Operand is MethodReference typeGetter && typeGetter.Name == "get_LiquidType")
                    { reader = nameof(ReadType); consumeNext = true; }
                }
                if (reader == null) continue;
                instruction.Operand = il.Import(typeof(WaterBallLiquidReads).GetMethod(reader, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic));
                if (consumeNext) { instruction.Next.OpCode = OpCodes.Nop; instruction.Next.Operand = null; }
            }
        }
    }
}
