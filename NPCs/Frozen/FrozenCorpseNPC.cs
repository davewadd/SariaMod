using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SariaMod.Buffs;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod
{
    // World entity is deliberately a harmless dummy. Original types exist only
    // in the drawing proxy, so a dead boss cannot block summons or run its AI.
    public sealed class FrozenCorpseNPC : ModNPC
    {
        internal FrozenCorpseSnapshot Snapshot;
        private NPC drawingProxy;
        internal static NPC DrawingProxy { get; private set; }
        internal static int DrawingSeed { get; private set; }
        public override string Texture => "Terraria/Images/NPC_1";

        public override void SetStaticDefaults() => DisplayName.SetDefault("Frozen remains");

        public override void SetDefaults()
        {
            NPC.width = NPC.height = 20;
            NPC.lifeMax = 1;
            NPC.damage = NPC.defense = 0;
            NPC.knockBackResist = 0;
            NPC.npcSlots = 1f;
            NPC.value = 0;
            NPC.aiStyle = -1;
            NPC.noGravity = NPC.noTileCollide = true;
            NPC.chaseable = false;
            NPC.netAlways = true;
        }

        public override bool CheckActive() => false;
        public override bool PreKill() => false;
        public override bool? CanBeHitByProjectile(Projectile projectile)
            => SapphireColdStatus.PreservesFrozenRemains(projectile) ? false : null;

        internal void Initialize(FrozenCorpseSnapshot snapshot)
        {
            Snapshot = snapshot;
            drawingProxy = null;
            NPC.width = snapshot.Width;
            NPC.height = snapshot.Height;
            NPC.position = snapshot.Position;
            NPC.rotation = snapshot.Rotation;
            NPC.direction = snapshot.Direction;
            NPC.spriteDirection = snapshot.SpriteDirection;
            NPC.GetGlobalNPC<FairyGlobalNPC>().ReceiveBodyVisualPattern(NPC, snapshot.Pattern);
        }

        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write(Snapshot != null);
            Snapshot?.Write(writer);
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            if (!reader.ReadBoolean()) return;
            FrozenCorpseSnapshot received = FrozenCorpseSnapshot.Read(reader);
            // Metadata is immutable for this dummy's lifetime. Frequent motion
            // snapshots must not reconstruct textures/proxies or reset placement.
            if (Snapshot != null && Snapshot.SourceLifetime == received.SourceLifetime) return;
            Vector2 position = NPC.position;
            Initialize(received);
            NPC.position = position;
        }

        public override bool PreDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            if (Snapshot == null) return false;
            drawingProxy ??= Snapshot.CreateDrawingProxy(NPC.whoAmI);
            Snapshot.ApplyDrawingPose(drawingProxy, NPC.position);
            NPC previous = DrawingProxy;
            int previousSeed = DrawingSeed;
            DrawingProxy = drawingProxy;
            DrawingSeed = Snapshot.VisualSeed;
            try { Main.instance.DrawNPCDirect(spriteBatch, drawingProxy, NPC.behindTiles, screenPos); }
            finally { DrawingProxy = previous; DrawingSeed = previousSeed; }
            return false;
        }
    }

    internal sealed class FrozenCorpseSnapshot
    {
        private const int MaximumExtraBytes = 16384;
        internal int Type, NetId, Width, Height, FrameX, FrameRow, Direction, SpriteDirection, Alpha, VisualSeed;
        internal uint SourceLifetime, Color;
        internal byte Pattern;
        internal Vector2 Position, Velocity, OldVelocity;
        internal float Scale, Rotation, GfxOffY;
        internal double FrameCounter;
        internal readonly float[] AI = new float[4], LocalAI = new float[4];
        internal byte[] ModData = Array.Empty<byte>();

        internal static FrozenCorpseSnapshot Capture(NPC npc)
        {
            FairyGlobalNPC fairy = npc.GetGlobalNPC<FairyGlobalNPC>();
            var result = new FrozenCorpseSnapshot
            {
                Type = npc.type, NetId = npc.netID, Width = npc.width, Height = npc.height,
                FrameX = npc.frame.X, FrameRow = npc.frame.Y / (Main.dedServ ? 1 : Math.Max(1, npc.frame.Height)),
                FrameCounter = npc.frameCounter, Direction = npc.direction, SpriteDirection = npc.spriteDirection,
                Alpha = npc.alpha, Color = npc.color.PackedValue, Position = npc.position,
                Scale = npc.scale, Rotation = npc.rotation, GfxOffY = npc.gfxOffY,
                Velocity = npc.velocity, OldVelocity = npc.oldVelocity, Pattern = fairy.GetBodyVisualPattern(npc),
                SourceLifetime = fairy.FrozenLifetime, VisualSeed = npc.whoAmI
            };
            Array.Copy(npc.ai, result.AI, 4);
            Array.Copy(npc.localAI, result.LocalAI, 4);
            if (npc.ModNPC != null)
            {
                using var memory = new MemoryStream();
                using var writer = new BinaryWriter(memory);
                npc.ModNPC.SendExtraAI(writer);
                if (memory.Length <= MaximumExtraBytes) result.ModData = memory.ToArray();
            }
            return result;
        }

        internal NPC CreateDrawingProxy(int slot)
        {
            // SetDefaults invokes globals. An out-of-range index keeps that
            // preparation from resetting a live NPC's attachment/freeze caches.
            var proxy = new NPC { whoAmI = Main.maxNPCs };
            proxy.SetDefaults(NetId == 0 ? Type : NetId);
            proxy.whoAmI = slot;
            proxy.active = true;
            proxy.life = proxy.lifeMax;
            proxy.GetGlobalNPC<FairyGlobalNPC>().ReceiveBodyVisualPattern(proxy, Pattern);
            if (proxy.ModNPC != null && ModData.Length > 0)
                using (var reader = new BinaryReader(new MemoryStream(ModData))) proxy.ModNPC.ReceiveExtraAI(reader);
            return proxy;
        }

        internal void ApplyDrawingPose(NPC proxy, Vector2 position)
        {
            // Load native artwork and consume its one-time frame initialization
            // before restoring the captured pose, including on late-joining clients.
            proxy.SetFrameSize();
            proxy.position = position;
            proxy.width = Width; proxy.height = Height;
            proxy.scale = Scale; proxy.rotation = Rotation; proxy.gfxOffY = GfxOffY;
            proxy.direction = Direction; proxy.spriteDirection = SpriteDirection;
            proxy.alpha = Alpha; proxy.color = new Color { PackedValue = Color };
            proxy.velocity = Velocity; proxy.oldVelocity = OldVelocity;
            proxy.frameCounter = FrameCounter;
            Array.Copy(AI, proxy.ai, 4); Array.Copy(LocalAI, proxy.localAI, 4);
            int frameHeight = Math.Max(1, TextureAssets.Npc[Type].Height() / Math.Max(1, Main.npcFrameCount[Type]));
            proxy.frame = new Rectangle(FrameX, FrameRow * frameHeight, TextureAssets.Npc[Type].Width(), frameHeight);
            proxy.netOffset = Vector2.Zero;
        }

        internal void Write(BinaryWriter writer)
        {
            writer.Write(Type); writer.Write(NetId); writer.Write(SourceLifetime); writer.Write((short)VisualSeed);
            writer.Write(Width); writer.Write(Height); writer.Write(FrameX); writer.Write(FrameRow);
            writer.Write(FrameCounter); writer.Write((sbyte)Direction); writer.Write((sbyte)SpriteDirection);
            writer.Write((byte)Alpha); writer.Write(Color); writer.Write(Pattern);
            writer.Write(Position.X); writer.Write(Position.Y); writer.Write(Scale); writer.Write(Rotation); writer.Write(GfxOffY);
            writer.Write(Velocity.X); writer.Write(Velocity.Y); writer.Write(OldVelocity.X); writer.Write(OldVelocity.Y);
            for (int i = 0; i < 4; i++) { writer.Write(AI[i]); writer.Write(LocalAI[i]); }
            writer.Write((ushort)ModData.Length); writer.Write(ModData);
        }

        internal static FrozenCorpseSnapshot Read(BinaryReader reader)
        {
            var result = new FrozenCorpseSnapshot
            {
                Type = reader.ReadInt32(), NetId = reader.ReadInt32(), SourceLifetime = reader.ReadUInt32(), VisualSeed = reader.ReadInt16(),
                Width = reader.ReadInt32(), Height = reader.ReadInt32(), FrameX = reader.ReadInt32(), FrameRow = reader.ReadInt32(),
                FrameCounter = reader.ReadDouble(), Direction = reader.ReadSByte(), SpriteDirection = reader.ReadSByte(),
                Alpha = reader.ReadByte(), Color = reader.ReadUInt32(), Pattern = reader.ReadByte(),
                Position = new Vector2(reader.ReadSingle(), reader.ReadSingle()), Scale = reader.ReadSingle(), Rotation = reader.ReadSingle(), GfxOffY = reader.ReadSingle(),
                Velocity = new Vector2(reader.ReadSingle(), reader.ReadSingle()), OldVelocity = new Vector2(reader.ReadSingle(), reader.ReadSingle())
            };
            for (int i = 0; i < 4; i++) { result.AI[i] = reader.ReadSingle(); result.LocalAI[i] = reader.ReadSingle(); }
            int length = reader.ReadUInt16();
            if (length > MaximumExtraBytes) throw new InvalidDataException("Frozen corpse metadata exceeds its limit.");
            result.ModData = reader.ReadBytes(length);
            if (result.ModData.Length != length || result.Type <= 0 || result.Type >= NPCLoader.NPCCount
                || result.NetId < -NPCID.Count || result.NetId >= NPCLoader.NPCCount
                || result.SourceLifetime == 0 || result.VisualSeed < 0 || result.VisualSeed >= Main.maxNPCs
                || result.Width <= 0 || result.Width > 8192 || result.Height <= 0 || result.Height > 8192
                || result.FrameX < 0 || result.FrameX > 1048576 || result.FrameRow < 0 || result.FrameRow > 65535
                || Math.Abs(result.Direction) > 1 || Math.Abs(result.SpriteDirection) > 1 || result.Pattern > 3
                || !double.IsFinite(result.FrameCounter) || !float.IsFinite(result.Scale) || result.Scale <= 0 || result.Scale > 100
                || !Finite(result.Position) || !Finite(result.Velocity) || !Finite(result.OldVelocity)
                || !float.IsFinite(result.Rotation) || !float.IsFinite(result.GfxOffY)
                || Array.Exists(result.AI, value => !float.IsFinite(value)) || Array.Exists(result.LocalAI, value => !float.IsFinite(value)))
                throw new InvalidDataException("Invalid frozen corpse metadata.");
            return result;
        }

        private static bool Finite(Vector2 value) => float.IsFinite(value.X) && float.IsFinite(value.Y);
    }
}
