using System;
using System.Reflection;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using Terraria;
using Terraria.Graphics.Light;
using Terraria.ModLoader;

namespace SariaMod
{
    public sealed class SariaLinkCableCameraSystem : ModSystem
    {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        private MethodInfo cameraUpdate;
        private MethodInfo lightTiles;
        private FieldInfo firstTileX, lastTileX, firstTileY, lastTileY;
        private FieldInfo newLightingEngine, lightingState;
        private Projectile previousSubject;
        private Vector2 previousScreen;
        private bool hasCameraFrame;
        private bool refreshLighting;

        public override void Load()
        {
            if (Main.dedServ) return;
            cameraUpdate = typeof(Main).GetMethod("DoDraw_UpdateCameraPosition", BindingFlags.Static | BindingFlags.NonPublic)
                ?? throw new MissingMethodException(typeof(Main).FullName, "DoDraw_UpdateCameraPosition");
            firstTileX = GetDrawField("firstTileX");
            lastTileX = GetDrawField("lastTileX");
            firstTileY = GetDrawField("firstTileY");
            lastTileY = GetDrawField("lastTileY");
            lightTiles = typeof(Lighting).GetMethod(nameof(Lighting.LightTiles));
            newLightingEngine = typeof(Lighting).GetField("NewEngine", BindingFlags.Static | BindingFlags.NonPublic)
                ?? throw new MissingFieldException(typeof(Lighting).FullName, "NewEngine");
            lightingState = typeof(LightingEngine).GetField("_state", PrivateInstance)
                ?? throw new MissingFieldException(typeof(LightingEngine).FullName, "_state");
            HookEndpointManager.Add(cameraUpdate, (Action<Action>)UpdateCamera);
            HookEndpointManager.Add(lightTiles,
                (Action<Action<int, int, int, int>, int, int, int, int>)RefreshDestinationLighting);
        }

        private static FieldInfo GetDrawField(string name) =>
            typeof(Main).GetField(name, PrivateInstance)
                ?? throw new MissingFieldException(typeof(Main).FullName, name);

        public override void Unload()
        {
            if (cameraUpdate != null)
                HookEndpointManager.Remove(cameraUpdate, (Action<Action>)UpdateCamera);
            if (lightTiles != null)
                HookEndpointManager.Remove(lightTiles,
                    (Action<Action<int, int, int, int>, int, int, int, int>)RefreshDestinationLighting);
            cameraUpdate = null;
            lightTiles = null;
            ResetCamera();
        }

        public override void OnWorldUnload() => ResetCamera();

        private void ResetCamera()
        {
            previousSubject = null;
            previousScreen = Vector2.Zero;
            hasCameraFrame = false;
            refreshLighting = false;
        }

        internal static Vector2 PositionOnSaria(Vector2 vanillaScreen, Player player, Vector2 center)
        {
            Vector2 halfScreen = new Vector2(Main.screenWidth, Main.screenHeight) * 0.5f;
            Vector2 pan = new Vector2(Main.CurrentPan.X, Main.CurrentPan.Y * player.gravDir);
            Vector2 playerOrigin = new Vector2(player.Center.X + Main.cameraX,
                player.position.Y + player.height - 21f + player.gfxOffY) - halfScreen + pan;
            // Snap complete screen origins once. Separately truncating subject
            // centers leaked the hidden player's fractional pan/viewport phase.
            Vector2 effects = vanillaScreen - PixelPosition(playerOrigin);
            return PixelPosition(center - halfScreen + pan) + effects;
        }

        private static Vector2 PixelPosition(Vector2 position) => new Vector2((int)position.X, (int)position.Y);

        private void UpdateCamera(Action orig)
        {
            if (Main.gameMenu || Main.dedServ)
            {
                ResetCamera();
                orig();
                return;
            }
            Projectile subject = null;
            Player local = Main.LocalPlayer;
            if (local != null && local.TryGetModPlayer(out FairyPlayer controls))
                controls.TryGetCameraSaria(out _, out subject);
            bool changed = subject != previousSubject && (hasCameraFrame || subject != null);
            if (subject != null || changed)
                Main.SetCameraLerp(0f, 0);

            orig(); // Includes mod camera hooks and the final native world clamp.

            bool jumped = hasCameraFrame && subject != null
                && (Math.Abs(Main.screenPosition.X - previousScreen.X) > Main.screenWidth * 0.5f
                    || Math.Abs(Main.screenPosition.Y - previousScreen.Y) > Main.screenHeight * 0.5f);
            if ((changed || jumped) && Main.instance != null)
            {
                // The native renderNow path rebuilds scene targets before draw.
                // Supply destination bounds and finish the lighting pipeline in
                // its first LightTiles call, before those targets are rendered.
                Main.GetAreaToLight(out int left, out int right, out int top, out int bottom);
                firstTileX.SetValue(Main.instance, left);
                lastTileX.SetValue(Main.instance, right);
                firstTileY.SetValue(Main.instance, top);
                lastTileY.SetValue(Main.instance, bottom);
                refreshLighting = true;
                Main.renderNow = true;
            }
            previousSubject = subject;
            previousScreen = Main.screenPosition;
            hasCameraFrame = true;
        }

        private void RefreshDestinationLighting(Action<int, int, int, int> orig,
            int left, int right, int top, int bottom)
        {
            if (!refreshLighting || Main.gameMenu || Main.dedServ)
            {
                orig(left, right, top, bottom);
                return;
            }
            refreshLighting = false;
            int state = -1;
            int passes = 3;
            if (Lighting.UsingNewLighting)
            {
                // Color lighting publishes only after Scan then Blur/Present.
                // Starting at Blur first publishes the OLD pending scan, so it
                // needs a full further cycle. Read the stage, never reset it.
                state = Convert.ToInt32(lightingState.GetValue(newLightingEngine.GetValue(null)));
                passes = state == 3 ? 5 : 4 - state;
            }
            else
            {
                // Legacy refresh: scan at 0, process at 1, publish at 2.
                // Vanilla's two calls stop one stage before the copy to RGB.
                Main.renderCount = 99;
            }
            for (int i = 0; i < passes; i++)
                orig(left, right, top, bottom);
        }
    }
}
