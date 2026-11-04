using System;
using Microsoft.Xna.Framework;
using SariaMod.TileGlow;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    // The Testing Staff's "Tile effect area" entry. It is not a projectile: using
    // the staff with it selected turns a tile effect on or off around the player,
    // out past the edges of the screen, so each effect can be measured on the same
    // ground with no barrier running. The effects are ticked in its panel
    // (TestingStaffUIPanel.TileArea.cs). Fire and ice fade normally once it is off.
    // Only this client's game has it, even in multiplayer: nothing is sent.
    public sealed class TestingStaffTileArea : ModSystem
    {
        // Past the screen by more than fast travel crosses before the next refresh.
        private const int ViewMargin = 320;
        // Every tile is refreshed this often, the Rova center's cadence. One band
        // of rows per tick, so no single frame pays for the whole area.
        private const int RefreshTicks = 15;

        internal static bool Visible => TestingStaffUISystem.SelectedProjectileIndex == TestingStaffUISystem.TileAreaIndex;
        internal static byte TileEffects = TestingStaffFieldOptions.PsychicTiles;
        internal static bool IsOn { get; private set; }
        private static int damage;
        private static uint startedTick, fireProtectedUntil;
        private static bool tintsPsychic;
        private static Rectangle tileBounds;

        internal static Rectangle PsychicTileBounds => tintsPsychic ? tileBounds : Rectangle.Empty;
        internal static bool TintsTile(int x, int y) => tintsPsychic && tileBounds.Contains(x, y);
        internal static float Fade(int ticks) => Math.Min(1f, (Main.GameUpdateCount - startedTick) / (float)ticks);
        // The area is always under the player's feet, so its heat cannot burn them,
        // neither while it is on nor while the ground fades afterward.
        internal static bool ProtectsFromFire(Player player) => player.whoAmI == Main.myPlayer && Main.GameUpdateCount < fireProtectedUntil;

        internal static void Toggle(int selectedDamage)
        {
            IsOn = !IsOn;
            damage = selectedDamage;
            startedTick = Main.GameUpdateCount;
            if (!IsOn) tintsPsychic = false;
            if (!Main.dedServ)
                CombatText.NewText(Main.LocalPlayer.Hitbox, IsOn ? Color.LightGreen : Color.LightGray, IsOn ? "Tile area on" : "Tile area off");
        }

        public override void PostUpdatePlayers() => Update();
        public override void OnWorldLoad() => Reset();
        public override void OnWorldUnload() => Reset();
        public override void Unload() => Reset();

        private static void Reset()
        {
            IsOn = tintsPsychic = false;
            tileBounds = Rectangle.Empty;
            damage = 0;
            fireProtectedUntil = 0;
        }

        internal static void Update()
        {
            tintsPsychic = false;
            if (!IsOn || (uint)Main.myPlayer >= Main.maxPlayers) return;
            Player player = Main.player[Main.myPlayer];
            if (!player.active || player.dead) return;
            Vector2 zoom = Main.GameViewMatrix?.Zoom ?? Vector2.One;
            Vector2 half = new Vector2(Main.screenWidth / Math.Clamp(Math.Abs(zoom.X), .1f, 1f),
                Main.screenHeight / Math.Clamp(Math.Abs(zoom.Y), .1f, 1f)) * .5f + new Vector2(ViewMargin);
            Vector2 center = player.Center;
            int left = Math.Max(0, (int)((center.X - half.X) / 16f)), top = Math.Max(0, (int)((center.Y - half.Y) / 16f));
            int right = Math.Min(Main.maxTilesX, (int)((center.X + half.X) / 16f) + 1);
            int bottom = Math.Min(Main.maxTilesY, (int)((center.Y + half.Y) / 16f) + 1);
            if (right <= left || bottom <= top) return;
            tileBounds = new Rectangle(left, top, right - left, bottom - top);
            tintsPsychic = (TileEffects & TestingStaffFieldOptions.PsychicTiles) != 0;
            bool fire = (TileEffects & TestingStaffFieldOptions.FireTiles) != 0, ice = (TileEffects & TestingStaffFieldOptions.IceTiles) != 0;
            if (fire) fireProtectedUntil = Main.GameUpdateCount + TileHeatManager.DefaultHeatDuration + 1;
            if (!fire && !ice) return;
            int band = (int)(Main.GameUpdateCount % RefreshTicks);
            int first = top + tileBounds.Height * band / RefreshTicks, next = top + tileBounds.Height * (band + 1) / RefreshTicks;
            if (next <= first) return;
            Rectangle rows = new(left, first, tileBounds.Width, next - first);
            float radius = half.Length();
            if (fire) TileHeatManager.ApplyHeatInBand(center, radius, rows, TileHeatManager.DefaultHeatDuration, player.whoAmI, damage);
            if (ice) TileGlowManager.ApplyGlowInBand(center, radius, rows, TileGlowManager.DefaultGlowDuration);
        }
    }
}
