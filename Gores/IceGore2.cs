using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.DataStructures;
using System;
using System.Runtime.CompilerServices;
namespace SariaMod.Gores
{
    public class IceGore2 : ModGore
    {
        private sealed class SpawnSize { internal float Scale; }
        private static readonly ConditionalWeakTable<Gore, SpawnSize> sizes = new();

        public override void OnSpawn(Gore gore, IEntitySource source)
        {
            sizes.Remove(gore); // Native gore slots reuse the same mutable object.
            sizes.Add(gore, new SpawnSize { Scale = gore.scale });
            gore.timeLeft = 100;
        }

        public override bool Update(Gore gore)
        {
            if (!sizes.TryGetValue(gore, out SpawnSize size))
            { OnSpawn(gore, null); sizes.TryGetValue(gore, out size); }
            gore.scale = Math.Max(0f, gore.scale - size.Scale / 100f);
            gore.alpha += 2;
            // Optional: Make the gore freeze in place after a few ticks.
            // if (gore.timeLeft > 80)
            // {
            //     gore.velocity *= 0.9f;
            // }
            FrozenGoreSystem.AddIceGoreLight(gore, gore.position, gore.scale * 0.5f);
            // This must be returned to allow for the default TModLoader gore updating to also happen,
            // which includes the alpha fade-out over time.
            return true;
        }
    }
}
