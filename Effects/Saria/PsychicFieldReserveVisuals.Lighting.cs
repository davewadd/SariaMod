using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.Items.Strange
{
    public sealed partial class PsychicFieldReserveVisuals
    {
        private const int LightCapacity = 32768;
        private static readonly ulong[] lightKeys = new ulong[LightCapacity];
        private static readonly uint[] lightStamps = new uint[LightCapacity];
        private static readonly Vector3[] lightColors = new Vector3[LightCapacity];
        private static readonly int[] lightEntries = new int[LightCapacity];
        private static uint lightStamp;
        private static int lightCount;

        private static void ClearLighting()
        {
            Array.Clear(lightStamps, 0, lightStamps.Length);
            Array.Clear(lightKeys, 0, lightKeys.Length);
            Array.Clear(lightColors, 0, lightColors.Length);
            Array.Clear(lightEntries, 0, lightEntries.Length);
            lightStamp = 0;
            lightCount = 0;
        }

        private static void UpdateLighting()
        {
            lightCount = 0;
            if (++lightStamp == 0) { Array.Clear(lightStamps, 0, lightStamps.Length); lightStamp = 1; }
            float time = Main.GlobalTimeWrappedHourly;
            Color headColor = Color.Lerp(Color.DeepPink, Color.HotPink, MathF.Sin(time * 2.2f) * .5f + .5f);
            for (int i = 0; i < spirits.Length; i++)
            {
                ref Spirit spirit = ref spirits[i];
                if (!spirit.Active) continue;
                float opacity = Math.Min(1f, spirit.Age / 15f);
                AddLight(spirit.Position, headColor.ToVector3() * (.65f * opacity));
                float progress = spirit.Age * .02f % 1.5f;
                float fade = MathHelper.Clamp(1f - progress * .8f, 0f, 1f);
                Color expand = (progress < .5f ? Color.Lerp(headColor, Color.White, progress * 2f)
                    : Color.Lerp(Color.White, Color.MediumPurple, (progress - .5f) * 2f)) * fade;
                AddLight(spirit.Position, expand.ToVector3() * (fade * .4f * opacity));
                for (int age = 0; age < spirit.HistoryCount; age += 2)
                    AddLight(History(i, spirit, age), Color.DeepPink.ToVector3() * (.22f * (1f - age / (float)spirit.HistoryCount) * opacity));
            }
            for (int i = 0; i < accents.Length; i++)
                for (int j = 0; j < accents[i].Count; j++)
                {
                    ref AccentPoint point = ref accentPoints[i * PointsPerAccent + j];
                    if (point.Scale >= .1f) AddLight(point.Position, point.Color.ToVector3() * Math.Min(1f, point.Scale * .8f));
                }
            for (int i = 0; i < lightCount; i++)
            {
                int index = lightEntries[i]; ulong key = lightKeys[index];
                Lighting.AddLight(new Vector2(unchecked((int)(key >> 32)) * 16f, unchecked((int)key) * 16f), lightColors[index]);
            }
        }

        private static void AddLight(Vector2 position, Vector3 color)
        {
            // The native lighting engine owns its processing bounds, including offscreen light reach.
            int x = (int)(position.X / 16f), y = (int)(position.Y / 16f);
            // No light from inside a solid tile (the user, 2026-11-01); the pellets still look lit.
            if (WorldGen.InWorld(x, y) && WorldGen.SolidTile(x, y)) return;
            ulong key = ((ulong)(uint)x << 32) | (uint)y;
            int slot = (int)(Mix(key) & (LightCapacity - 1));
            while (lightStamps[slot] == lightStamp && lightKeys[slot] != key) slot = (slot + 1) & (LightCapacity - 1);
            if (lightStamps[slot] != lightStamp)
            {
                lightStamps[slot] = lightStamp; lightKeys[slot] = key; lightColors[slot] = color;
                lightEntries[lightCount++] = slot;
            }
            else lightColors[slot] = Vector3.Max(lightColors[slot], color);
        }
    }
}
