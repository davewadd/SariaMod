using SariaMod.Items.Bands;
using SariaMod.Items.zPearls;
using SariaMod.Diagnostics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SariaMod.Items.Emerald;
using Microsoft.Xna.Framework;
using SariaMod.Buffs;
using SariaMod.Dusts;
using Microsoft.Xna.Framework.Graphics;
using Terraria.GameContent.UI.Elements;
using ReLogic.Content;
using Terraria.DataStructures;
using System;
namespace SariaMod.Gores
{
    public class IceGore1 : ModGore
    {
        internal static void CompleteBurst(
            Gore gore,
            bool allowChildGores,
            bool allowInactive = false)
        {
            if (gore == null || (!gore.active && !allowInactive))
                return;

            Vector2 burstPosition = gore.position;
            float burstScale = gore.scale;
            bool committed = FrozenGoreSystem.TryCommitIceGore1NaturalCompletion(gore);

            // Main.gore[] slots are mutable and may be reused synchronously by the
            // first child spawn. Retire the parent before spawning, then use only the
            // captured position so a reused child can never be deactivated here.
            gore.active = false;
            if (committed)
                CompleteBurstAt(burstPosition, allowChildGores, burstScale);
        }

        internal static void CompleteBurstAt(
            Vector2 position,
            bool allowChildGores,
            float childScale = 2f)
        {
            const int childGoreCount = 3;
            if (allowChildGores
                && FrozenGoreSystem.TryReserveIceGoreChildren(childGoreCount))
            {
                int reservedChildrenRemaining = childGoreCount;
                try
                {
                    int childGoreType = ModContent.GoreType<IceGore2>();
                    var entitySource = new EntitySource_WorldEvent();
                    for (int childIndex = 0; childIndex < childGoreCount; childIndex++)
                    {
                        // Consume immediately before NewGore. Once its creation hook
                        // can re-enter this system, the new active gore itself replaces
                        // this one outstanding reservation in the fresh physical scan.
                        FrozenGoreSystem.ConsumeReservedIceGoreChildSlot();
                        reservedChildrenRemaining--;
                        IceGoreTrace.RecordSource(
                            "IceGore1.CompleteBurstAt.IceGore2",
                            position,
                            $"childIndex={childIndex}");
                        int goreIndex = Gore.NewGore(
                            entitySource,
                            position,
                            new Vector2(Main.rand.Next(-6, 7), Main.rand.Next(-6, 7)),
                            childGoreType,
                            childScale);
                        if (goreIndex >= 0 && goreIndex < Main.maxGore)
                        {
                            FrozenGoreSystem.RegisterAppearanceOnlyGore(Main.gore[goreIndex]);
                        }
                    }
                }
                finally
                {
                    FrozenGoreSystem.ReleaseReservedIceGoreChildren(
                        reservedChildrenRemaining);
                }
            }

        }

        public override bool Update(Gore gore)
        {
            if (gore.timeLeft <= 1)
            {
                CompleteBurst(gore, allowChildGores: true);
                // CompleteBurst may let a child reuse this mutable gore slot. Do not
                // read or update the old reference again during the parent's callback.
                return false;
            }
            if (Main.rand.NextBool(30) && VisualDustLimiter.TryReserveHalfCapacitySlot())
            {
                float radius = (float)Math.Sqrt(Main.rand.Next(10 * 10));
                double angle = Main.rand.NextDouble() * 5.0 * Math.PI;
                Dust.NewDust(new Vector2((gore.position.X) + radius * (float)Math.Cos(angle), (gore.position.Y) + radius * (float)Math.Sin(angle)), 0, 0, ModContent.DustType<Snow2>(), 0f, 0f, 0, default(Color), 1.5f);
            }
            FrozenGoreSystem.AddIceGoreLight(gore, gore.position, 1f);
            // Optional: Make the gore freeze in place after a few ticks.
            // if (gore.timeLeft > 80)
            // {
            //     gore.velocity *= 0.9f;
            // }
            // This must be returned to allow for the default TModLoader gore updating to also happen,
            // which includes the alpha fade-out over time.
            return true;
        }
    }
}
