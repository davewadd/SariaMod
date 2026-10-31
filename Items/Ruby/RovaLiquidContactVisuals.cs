using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using SariaMod.Items.Sapphire;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;

namespace SariaMod.Items.Ruby
{
    public sealed class RovaLiquidContactVisuals : ModSystem
    {
        private const int Lifetime = 42;
        private const int Capacity = 16;
        private sealed class Contact
        {
            internal Projectile Beam;
            internal int Identity;
            internal Vector2 Position, Normal;
            internal ulong LastTick;
            internal float Strength;
        }
        private static readonly List<Contact> contacts = new();

        internal static bool HasVisibleContacts
        {
            get
            {
                contacts.RemoveAll(contact => Main.GameUpdateCount - contact.LastTick >= Lifetime);
                return contacts.Count > 0;
            }
        }

        internal static void Touch(Projectile beam, Vector2 position, Vector2 normal, float strength)
        {
            if (Main.dedServ) return;
            Contact current = contacts.Find(contact => ReferenceEquals(contact.Beam, beam)
                && contact.Identity == beam.identity && Vector2.DistanceSquared(contact.Position, position) < 24 * 24);
            if (current == null)
            {
                if (contacts.Count >= Capacity) contacts.RemoveAt(0);
                current = new Contact { Beam = beam, Identity = beam.identity };
                contacts.Add(current);
            }
            current.Position = position;
            current.Normal = normal;
            current.LastTick = Main.GameUpdateCount;
            current.Strength = strength;
            Lighting.AddLight(position - normal * 8, new Vector3(1.1f, 0.07f, 0.025f) * strength);
        }

        internal static void Draw()
        {
            if (!HasVisibleContacts) return;
            var pixel = TextureAssets.MagicPixel.Value;
            foreach (Contact contact in contacts)
            {
                float age = Main.GameUpdateCount - contact.LastTick;
                float fade = 1f - age / Lifetime;
                float strength = contact.Strength * fade * fade;
                Vector2 screen = contact.Position - Main.screenPosition;
                const int radius = 44;
                if (screen.X < -radius || screen.X > Main.screenWidth + radius
                    || screen.Y < -radius || screen.Y > Main.screenHeight + radius) continue;
                // Tint only liquid pixels, after the water foreground pass.
                // Small strips preserve the water's curved or partial-tile edge.
                for (int y = -radius; y < radius; y += 2)
                for (int x = -radius; x < radius; x += 2)
                {
                    Vector2 offset = new Vector2(x + 1, y + 1);
                    float falloff = 1 - offset.LengthSquared() / (radius * radius);
                    if (falloff <= 0 || !WaterBallLiquidSystem.ContainsExtinguishingLiquid(contact.Position + offset)) continue;
                    float alpha = falloff * falloff * strength * 0.68f;
                    Main.spriteBatch.Draw(pixel, new Rectangle((int)screen.X + x, (int)screen.Y + y, 2, 2),
                        new Color(255, 28, 12) * alpha);
                }
            }
        }

        public override void OnWorldLoad() => contacts.Clear();
        public override void OnWorldUnload() => contacts.Clear();
        public override void Unload() => contacts.Clear();
    }
}
