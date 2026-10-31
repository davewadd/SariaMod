using System;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Graphics;
using MonoMod.RuntimeDetour.HookGen;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    public sealed class PsychicVisualSystem : ModSystem
    {
        private static readonly int[] first = new int[Main.maxNPCs];
        private static readonly int[] next = new int[Main.maxProjectiles];
        private static readonly PsychicVisuals[] visuals = new PsychicVisuals[Main.maxProjectiles];
        private static readonly Projectile[] owners = new Projectile[Main.maxProjectiles];
        private static readonly uint[] registered = new uint[Main.maxProjectiles];
        private static uint generation = 1;
        private static readonly int[] foreground = new int[Main.maxProjectiles];
        private static readonly bool[] foregroundQueued = new bool[Main.maxProjectiles];
        private static int foregroundCount;
        private static MethodInfo drawCachedProjectiles;

        public override void Load()
        {
            if (Main.dedServ) return;
            drawCachedProjectiles = typeof(Main).GetMethod("DrawCachedProjs", BindingFlags.Instance | BindingFlags.NonPublic);
            HookEndpointManager.Add(drawCachedProjectiles,
                (Action<Action<Main, List<int>, bool>, Main, List<int>, bool>)DrawAfterCachedProjectiles);
        }

        private static void DrawAfterCachedProjectiles(Action<Main, List<int>, bool> original,
            Main game, List<int> cache, bool startSpriteBatch)
        {
            original(game, cache, startSpriteBatch);
            if (!ReferenceEquals(cache, game.DrawCacheProjsOverWiresUI) || foregroundCount == 0) return;
            // This is the last native world-projectile pass, after players and
            // both ordinary and over-player projectiles, before screen/UI effects.
            // DrawCapture uses this same pass but owns a separate sprite batch.
            if (startSpriteBatch)
                Main.spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState,
                    DepthStencilState.None, Main.Rasterizer, null, Main.Transform);
            try
            {
                for (int i = 0; i < foregroundCount; i++)
                {
                    int index = foreground[i];
                    if (owners[index] is { active: true } owner && ReferenceEquals(Main.projectile[index], owner)
                        && visuals[index]?.IsActive == true)
                        visuals[index].DrawFront(Main.screenPosition);
                }
            }
            finally
            {
                for (int i = 0; i < foregroundCount; i++) foregroundQueued[foreground[i]] = false;
                foregroundCount = 0;
                if (startSpriteBatch) Main.spriteBatch.End();
            }
        }

        internal static bool QueueFront(PsychicVisuals visual, Projectile owner)
        {
            int index = owner.whoAmI;
            if (drawCachedProjectiles == null || (uint)index >= owners.Length) return false;
            owners[index] = owner;
            visuals[index] = visual;
            if (!foregroundQueued[index])
            {
                foregroundQueued[index] = true;
                foreground[foregroundCount++] = index;
            }
            return true;
        }

        public override void PostSetupContent()
        {
            Reset();
            if (!Main.dedServ)
            {
                ModContent.Request<SoundEffect>(Psychic.SoundPath, AssetRequestMode.ImmediateLoad);
                ModContent.Request<SoundEffect>(Psychic.MissSoundPath, AssetRequestMode.ImmediateLoad);
                ModContent.Request<SoundEffect>(PsychicPelletGroup.ReleaseSoundPath, AssetRequestMode.ImmediateLoad);
                Main.QueueMainThreadAction(PsychicSpriteBatch.Prepare);
            }
        }

        public override void PreUpdateProjectiles()
        {
            Array.Fill(first, -1);
            if (++generation == 0) { Array.Clear(registered, 0, registered.Length); generation = 1; }
        }
        public override void OnWorldLoad() => Reset();
        public override void PreUpdateDusts() => PsychicDustVisuals.BeforeDustUpdate();
        public override void PostUpdateDusts() => PsychicDustVisuals.AfterDustUpdate();
        public override void OnWorldUnload() => Reset();
        public override void Unload()
        {
            if (drawCachedProjectiles != null)
                HookEndpointManager.Remove(drawCachedProjectiles,
                    (Action<Action<Main, List<int>, bool>, Main, List<int>, bool>)DrawAfterCachedProjectiles);
            drawCachedProjectiles = null;
            Reset();
            if (!Main.dedServ) Main.QueueMainThreadAction(() => { PsychicSpriteBatch.Dispose(); PsychicSpriteBatch.DisposeRingDust(); });
        }

        private static void Reset()
        {
            PsychicDustVisuals.Clear();
            Dusts.PsychicRingShapeDust.Clear();
            Dusts.LocatorLightShapeDust.Clear();
            Array.Fill(first, -1);
            Array.Fill(next, -1);
            Array.Clear(visuals, 0, visuals.Length);
            Array.Clear(owners, 0, owners.Length);
            Array.Clear(registered, 0, registered.Length);
            Array.Clear(foregroundQueued, 0, foregroundQueued.Length);
            foregroundCount = 0;
            generation = 1;
        }

        internal static void Register(PsychicVisuals visual, Projectile owner, int npc)
        {
            int index = owner.whoAmI;
            if ((uint)index >= owners.Length || (uint)npc >= first.Length) return;
            owners[index] = owner;
            visuals[index] = visual;
            if (registered[index] == generation) return;
            registered[index] = generation;
            next[index] = first[npc];
            first[npc] = index;
        }

        private static bool Valid(int index, int npc) => owners[index] is { active: true } p
            && ReferenceEquals(Main.projectile[index], p) && (int)p.ai[0] - 1 == npc && visuals[index]?.IsActive == true;

        internal static void DrawBack(NPC npc, Vector2 screenPosition)
        {
            if ((uint)npc.whoAmI >= first.Length) return;
            for (int index = first[npc.whoAmI], count = 0; index >= 0 && count++ < owners.Length; index = next[index])
                if (Valid(index, npc.whoAmI)) visuals[index].DrawBack(screenPosition);
        }

        internal static void Tint(NPC npc, ref Color color)
        {
            if ((uint)npc.whoAmI >= first.Length) return;
            float strongest = 0f;
            Color tint = Color.White;
            for (int index = first[npc.whoAmI], count = 0; index >= 0 && count++ < owners.Length; index = next[index])
            {
                if (!Valid(index, npc.whoAmI)) continue;
                Color candidate = visuals[index].TargetTint(out float amount);
                if (amount > strongest) { strongest = amount; tint = candidate; }
            }
            if (strongest <= 0) return;
            float brightness = Math.Max(color.R, Math.Max(color.G, color.B)) / 255f;
            byte alpha = color.A;
            color = Color.Lerp(color, tint * brightness, strongest);
            color.A = alpha;
        }
    }
}
