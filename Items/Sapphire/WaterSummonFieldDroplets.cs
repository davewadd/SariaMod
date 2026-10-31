using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Items.Sapphire
{
    internal sealed class WaterSummonFieldDroplets
    {
        private readonly List<WaterBallDropletVisual> droplets = new(12);
        private int age;
        private int sequence;

        internal void Update(WaterSummonField field, bool formed)
        {
            for (int i = droplets.Count - 1; i >= 0; i--)
            {
                droplets[i].Update(field.Projectile);
                if (!droplets[i].Active) droplets.RemoveAt(i);
            }
            if (!formed || !field.IsWaterActive || ++age % 24 != 0 || droplets.Count >= 12) return;
            WaterBallDropletVisual droplet = WaterBallDropletVisual.CreateFieldSurface(field.Projectile, sequence++);
            if (droplet != null) droplets.Add(droplet);
        }

        internal void Draw(WaterSummonField field, Color lightColor)
        {
            float opacity = field.IsExpiring ? field.ExpirationVisualOpacity : 1f;
            Color pulse = WaterBall.GetFullyLitWaterBallColor(field.Projectile, 0.9f);
            Color tint = WaterBall.GetWaterBallTint(field.Projectile);
            foreach (WaterBallDropletVisual droplet in droplets)
                droplet.Draw(lightColor, pulse, tint, opacity);
        }
    }
}
