using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    // Pellet heads and tails light the tiles around them. Every Lighting.AddLight
    // call appends one entry to the lighting engine's per-frame list, which the
    // next lighting pass merges into its tile with Vector3.Max
    // (LightingEngine.ApplyPerFrameLights). A 999 pellet volley added thousands
    // of entries a frame, many on the same tiles (the user, 2026-11-01: the more
    // tiles are lit, the heavier the game). Pellet lights are now merged per
    // tile with the same Max here and handed over once per frame, after drawing
    // and before the next lighting pass, so the lighting is exactly the same.
    // Same open-addressing table as PsychicFieldReserveVisuals.Lighting.cs.
    // A pellet light inside a solid tile adds no light (the user, 2026-11-01:
    // no lighting while covered by tiles). The pellets still look fully lit:
    // their tails and heads use fixed colors and never read tile lighting.
    public sealed class LocatorPelletLights : ModSystem
    {
        private const int Capacity = 32768;
        private static readonly ulong[] keys = new ulong[Capacity];
        private static readonly uint[] stamps = new uint[Capacity];
        private static readonly Vector3[] colors = new Vector3[Capacity];
        private static readonly int[] entries = new int[Capacity];
        private static uint stamp = 1;
        private static int count;

        public override void Load()
        {
            if (!Main.dedServ) Main.OnPostDraw += Flush;
        }

        // Lights added during the update (pellet shape points, LocatorLightShapeDust)
        // are handed over right after it, so they reach the same frame's lighting
        // pass as when they were added directly.
        public override void PostUpdateEverything() => Flush(null);

        public override void Unload()
        {
            Main.OnPostDraw -= Flush;
            Array.Clear(stamps, 0, stamps.Length);
            count = 0;
        }

        // Same tile as Lighting.AddLight(Vector2, Vector3) picks: position / 16, truncated.
        internal static void Add(Vector2 position, Vector3 color)
        {
            if (Main.dedServ) return;
            int x = (int)(position.X / 16f), y = (int)(position.Y / 16f);
            if (WorldGen.InWorld(x, y) && WorldGen.SolidTile(x, y)) return;
            if (count >= Capacity / 2)
            {
                Lighting.AddLight(x, y, color.X, color.Y, color.Z);
                return;
            }
            ulong key = ((ulong)(uint)x << 32) | (uint)y;
            int slot = (int)(Mix(key) & (Capacity - 1));
            while (stamps[slot] == stamp && keys[slot] != key) slot = (slot + 1) & (Capacity - 1);
            if (stamps[slot] != stamp)
            {
                stamps[slot] = stamp; keys[slot] = key; colors[slot] = color;
                entries[count++] = slot;
            }
            else colors[slot] = Vector3.Max(colors[slot], color);
        }

        private static void Flush(GameTime gameTime)
        {
            for (int i = 0; i < count; i++)
            {
                int slot = entries[i];
                ulong key = keys[slot];
                Vector3 color = colors[slot];
                Lighting.AddLight(unchecked((int)(key >> 32)), unchecked((int)key), color.X, color.Y, color.Z);
            }
            count = 0;
            if (++stamp == 0) { Array.Clear(stamps, 0, stamps.Length); stamp = 1; }
        }

        private static ulong Mix(ulong value)
        {
            value ^= value >> 33; value *= 0xff51afd7ed558ccdUL;
            value ^= value >> 33; value *= 0xc4ceb9fe1a85ec53UL;
            return value ^ (value >> 33);
        }
    }
}
