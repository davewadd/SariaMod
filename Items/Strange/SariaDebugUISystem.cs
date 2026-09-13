using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections.Generic;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;
using Terraria.UI;
using SariaMod.Items.Ruby;
using SariaMod.Items.Sapphire;
using SariaMod.Items.zTalking;

namespace SariaMod.Items.Strange
{
    /// <summary>
    /// Registers the Saria debug panel UI layer.
    /// Draws after "Vanilla: Mouse Text" so it appears on top.
    /// Only active when TestItemRecipes exists in the mod assembly (dev builds).
    /// </summary>
    public class SariaDebugUISystem : ModSystem
    {
        private static SariaDebugUIPanel _debugPanel;
        private UserInterface _debugInterface;
        private static bool _debugEnabled;
        private static bool _hitboxVisible;
        private static string _debugStartNodeOverride = "start";

        public static bool DebugEnabled => _debugEnabled;
        public static bool HitboxVisible
        {
            get => _hitboxVisible;
            set => _hitboxVisible = value;
        }

        /// <summary>
        /// The node ID that will be passed to DisplayDialogue when clicking Saria in debug mode.
        /// Defaults to "start". Editable via the debug panel.
        /// </summary>
        public static string DebugStartNodeOverride
        {
            get => _debugStartNodeOverride;
            set => _debugStartNodeOverride = value ?? "start";
        }

        /// <summary>
        /// Mirrors the node-selection logic in Saria.cs so the debug panel can show,
        /// without opening anything, exactly which node would be used if the player
        /// clicked Saria right now.
        /// Returns a string like "Pending → forest_cave_night" or "start".
        /// </summary>
        public static string ResolveNextDialogueNode(Player player)
        {
            if (player == null) return "?";

            var tracker = player.GetModPlayer<SariaInteractionTrackerPlayer>();
            var bestPending = tracker.GetBestAvailableCutscene();

            if (bestPending != null)
                return $"Pending → {bestPending.TargetNodeID}";

            var fairyPlayer = player.GetModPlayer<FairyPlayer>();
            if (InteractionManager.CanTriggerInteractive(fairyPlayer))
            {
                string interactiveID = InteractionManager.GetRandomInteractiveDialogue();
                if (!string.IsNullOrEmpty(interactiveID))
                    return $"Interactive → {interactiveID}";
            }

            return _debugStartNodeOverride;
        }

        public override void Load()
        {
            if (Main.dedServ)
                return;

            _debugEnabled = GetType().Assembly.GetType("SariaMod.TestItemRecipes") != null;
            if (!_debugEnabled)
                return;

            _debugPanel = new SariaDebugUIPanel();
            _debugPanel.Activate();

            _debugInterface = new UserInterface();
            _debugInterface.SetState(_debugPanel);

            On.Terraria.Main.DrawProjectiles += Hook_DrawProjectileHitboxes;
        }

        public override void Unload()
        {
            On.Terraria.Main.DrawProjectiles -= Hook_DrawProjectileHitboxes;
            _debugPanel = null;
            _debugInterface = null;
            _debugEnabled = false;
            _hitboxVisible = false;
            _debugStartNodeOverride = "start";
        }

        public override void OnWorldLoad()
        {
            _debugPanel?.ResetSelection();
        }

        public override void OnWorldUnload()
        {
            _debugPanel?.ResetSelection();
        }

        public override void UpdateUI(GameTime gameTime)
        {
            if (!_debugEnabled)
                return;

            if (_debugInterface?.CurrentState != null)
            {
                _debugInterface.Update(gameTime);
            }
        }

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            if (!_debugEnabled)
                return;

            int mouseTextIndex = layers.FindIndex(layer => layer.Name.Equals("Vanilla: Mouse Text"));
            if (mouseTextIndex != -1)
            {
                layers.Insert(mouseTextIndex, new LegacyGameInterfaceLayer(
                    "SariaMod: Debug Panel",
                    delegate
                    {
                        _debugInterface?.Draw(Main.spriteBatch, new GameTime());
                        return true;
                    },
                    InterfaceScaleType.UI
                ));
            }
        }
            private void Hook_DrawProjectileHitboxes(On.Terraria.Main.orig_DrawProjectiles orig, Main self)
            {
                orig(self);

                if (!_debugEnabled || !_hitboxVisible)
                    return;

                SpriteBatch spriteBatch = Main.spriteBatch;
                Texture2D pixel = TextureAssets.MagicPixel.Value;
                Color hitboxColor = Color.Green * 0.35f;
                Color borderColor = new Color(0, 255, 0, 200);

                spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                    DepthStencilState.None, RasterizerState.CullNone, null, Main.GameViewMatrix.TransformationMatrix);

                for (int i = 0; i < Main.maxProjectiles; i++)
                {
                    Projectile p = Main.projectile[i];
                    if (!p.active)
                        continue;

                    if (p.ModProjectile is IceBarrier
                        or IceBarrierDummy
                        or HealBarrier
                        or WaterBarrier
                        or WaterBarrier2
                        or WaterBarrier3
                        or WaterBarrierSmall
                        or Explosion
                        or Explosion2
                        or Explosion3)
                    {
                        DrawCircularHitbox(
                            spriteBatch,
                            pixel,
                            p.Center - Main.screenPosition,
                            p.width * 0.5f * p.scale,
                            hitboxColor,
                            borderColor);
                        continue;
                    }

                    if (p.ModProjectile is WaterBallFoam or WaterBallFoamUnderlay)
                        continue;

                    if (p.ModProjectile is IceImbuedWaterBall)
                    {
                        DrawCircularHitbox(
                            spriteBatch,
                            pixel,
                            p.Center - Main.screenPosition,
                            WaterBall.HitboxRadius * p.scale,
                            hitboxColor,
                            borderColor);
                        DrawCircularHitbox(
                            spriteBatch,
                            pixel,
                            p.Center - Main.screenPosition,
                            IceImbuedWaterBall.InnerCollisionRadius * p.scale,
                            new Color(0, 220, 255, 0.35f),
                            new Color(0, 255, 255, 255));
                        continue;
                    }

                    if (p.ModProjectile is WaterBall)
                    {
                        DrawCircularHitbox(
                            spriteBatch,
                            pixel,
                            p.Center - Main.screenPosition,
                            WaterBall.HitboxRadius * p.scale,
                            hitboxColor,
                            borderColor);
                        continue;
                    }

                    Rectangle hitbox = p.Hitbox;
                    Rectangle screenRect = new Rectangle(
                        (int)(hitbox.X - Main.screenPosition.X),
                        (int)(hitbox.Y - Main.screenPosition.Y),
                        hitbox.Width,
                        hitbox.Height);

                    spriteBatch.Draw(pixel, screenRect, hitboxColor);
                    spriteBatch.Draw(pixel, new Rectangle(screenRect.X, screenRect.Y, screenRect.Width, 1), borderColor);
                    spriteBatch.Draw(pixel, new Rectangle(screenRect.X, screenRect.Bottom - 1, screenRect.Width, 1), borderColor);
                    spriteBatch.Draw(pixel, new Rectangle(screenRect.X, screenRect.Y, 1, screenRect.Height), borderColor);
                    spriteBatch.Draw(pixel, new Rectangle(screenRect.Right - 1, screenRect.Y, 1, screenRect.Height), borderColor);
                }

                // Saria-specific overlay: idle dot, probe rects, rings, trail dots.
                // Drawn here so it stays visible even when Saria is off-screen.
                for (int i = 0; i < Main.maxProjectiles; i++)
                {
                    Projectile p = Main.projectile[i];
                    if (!p.active || p.type != ModContent.ProjectileType<Saria>())
                        continue;
                    if (p.ModProjectile is Saria saria)
                        saria.DrawDebugOverlay(spriteBatch);
                }

                spriteBatch.End();
            }

            private static void DrawCircularHitbox(
                SpriteBatch spriteBatch,
                Texture2D pixel,
                Vector2 center,
                float radius,
                Color fillColor,
                Color borderColor)
            {
                int integerRadius = (int)Math.Ceiling(radius);
                for (int y = -integerRadius; y <= integerRadius; y++)
                {
                    float horizontalRadius = (float)Math.Sqrt(Math.Max(0f, radius * radius - y * y));
                    int width = Math.Max(1, (int)Math.Ceiling(horizontalRadius * 2f));
                    int left = (int)Math.Round(center.X - horizontalRadius);
                    int top = (int)Math.Round(center.Y + y);
                    spriteBatch.Draw(pixel, new Rectangle(left, top, width, 1), fillColor);
                }

                const int segmentCount = 512;
                for (int i = 0; i < segmentCount; i++)
                {
                    float angle = MathHelper.TwoPi * i / segmentCount;
                    Vector2 current = center + angle.ToRotationVector2() * radius;
                    spriteBatch.Draw(
                        pixel,
                        new Rectangle((int)Math.Round(current.X) - 1, (int)Math.Round(current.Y) - 1, 2, 2),
                        borderColor);
                }
            }
        }
    }
