using System;
using System.Collections.Generic;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public sealed class SariaSentryGlobalProjectile : GlobalProjectile
    {
        private static readonly Dictionary<Type, SariaSentryAttribute> Definitions = new();
        private static ulong nextSpawnOrder;

        public override bool InstancePerEntity => true;
        internal ulong SpawnOrder { get; private set; }

        public override void SetDefaults(Projectile projectile) => SpawnOrder = 0;

        public override void OnSpawn(Projectile projectile, IEntitySource source)
        {
            if (GetDefinition(projectile) != null)
                SpawnOrder = ++nextSpawnOrder;
        }

        internal static SariaSentryAttribute GetDefinition(Projectile projectile)
        {
            Type type = projectile?.ModProjectile?.GetType();
            if (type == null)
                return null;

            if (!Definitions.TryGetValue(type, out SariaSentryAttribute definition))
            {
                definition = (SariaSentryAttribute)Attribute.GetCustomAttribute(type, typeof(SariaSentryAttribute), false);
                Definitions[type] = definition;
            }
            return definition;
        }

        internal static ulong GetSpawnOrder(Projectile projectile)
        {
            var state = projectile.GetGlobalProjectile<SariaSentryGlobalProjectile>();
            if (state.SpawnOrder == 0)
                state.SpawnOrder = ++nextSpawnOrder;
            return state.SpawnOrder;
        }

        internal static string GetBindingId(Projectile projectile) => projectile.ModProjectile.FullName;

        internal static void ResetWorld() => nextSpawnOrder = 0;
        public override void Unload()
        {
            Definitions.Clear();
            nextSpawnOrder = 0;
        }
    }
}
