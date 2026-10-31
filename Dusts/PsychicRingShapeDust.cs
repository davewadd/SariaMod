using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Dusts
{
    // A ring, its glow and its echoes share one native dust slot. Saria's two
    // existing depth passes draw it, instead of the ordinary all-in-front dust pass.
    public sealed class PsychicRingShapeDust : ModDust
    {
        internal const int PointCount = 48;
        private static readonly Shape[] shapes = new Shape[Main.maxDust];
        private static uint nextGeneration;
        private sealed class Shape
        {
            internal uint Generation;
            internal int Life;
            internal Dust Dust;
            internal Projectile Owner;
            internal int Identity;
        }

        internal readonly struct Handle
        {
            internal readonly Dust Dust;
            private readonly uint generation;
            internal Handle(Dust dust, uint generation) { Dust = dust; this.generation = generation; }
            internal bool Active => Dust is { active: true, customData: Shape shape }
                && shape.Generation == generation && ReferenceEquals(shape.Dust, Dust);
        }

        public override string Texture => "SariaMod/Dusts/Psychic3";
        public override Color? GetAlpha(Dust dust, Color lightColor) => Color.Transparent;
        public override bool Update(Dust dust)
        {
            if (dust.customData is not Shape shape || !ReferenceEquals(shape.Dust, dust)
                || --shape.Life <= 0 || shape.Owner == null || !shape.Owner.active || shape.Owner.identity != shape.Identity)
            {
                dust.active = false;
                if (dust.customData is Shape expired) expired.Owner = null;
            }
            return false;
        }

        internal static void Touch(ref Handle handle, Projectile owner, Vector2 center)
        {
            if (Main.dedServ) return;
            if (!owner.active) { Release(ref handle); return; }
            if (!handle.Active)
            {
                if (!VisualDustLimiter.TryReserveHalfCapacitySlot()) return;
                Dust dust = Dust.NewDustPerfect(center, 267, Vector2.Zero, 0, Color.Transparent, 1f);
                int slot = dust.dustIndex;
                if ((uint)slot >= shapes.Length || !dust.active || !ReferenceEquals(Main.dust[slot], dust)) return;
                Shape shape = shapes[slot] ??= new Shape();
                shape.Generation = ++nextGeneration;
                shape.Dust = dust;
                dust.type = ModContent.DustType<PsychicRingShapeDust>();
                dust.customData = shape;
                dust.velocity = Vector2.Zero;
                dust.color = Color.Transparent;
                dust.scale = 1f;
                dust.frame = new Rectangle(0, 10, 8, 8);
                dust.noGravity = dust.noLight = true;
                dust.shader = null;
                handle = new Handle(dust, shape.Generation);
            }
            Shape live = (Shape)handle.Dust.customData;
            live.Owner = owner;
            live.Identity = owner.identity;
            live.Life = 3;
            handle.Dust.position = center;
        }

        internal static void Release(ref Handle handle)
        {
            if (handle.Active)
            {
                ((Shape)handle.Dust.customData).Owner = null;
                handle.Dust.active = false;
            }
            handle = default;
        }

        internal static void Clear()
        {
            foreach (Shape shape in shapes)
                if (shape != null)
                {
                    if (shape.Dust is Dust dust && ReferenceEquals(dust.customData, shape)) dust.active = false;
                    shape.Owner = null;
                    shape.Dust = null;
                }
        }

        public override void Unload() { Clear(); Array.Clear(shapes, 0, shapes.Length); }
    }
}
