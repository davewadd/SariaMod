using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using SariaMod.Items.Bands;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.Audio;
using Terraria.ModLoader;
using Terraria.UI;

namespace SariaMod.UI
{
    // Saria's form change wheel. A short HealBall click sets Saria.ChangeForm = 1
    // (Saria.HandleChannelRelease); this system then runs the wheel once per tick on
    // the owner's game and SariaFormChangeUIPanel draws it in screen space.
    // It replaces the old FormChangeOverlay projectile, which was drawn at the screen
    // centre but hit tested around the player, and which test Sarias killed every tick.
    public sealed class SariaFormChangeUISystem : ModSystem
    {
        internal const int SlotCount = 8;

        // The slot index is the form number written to Saria.PendingTransform.
        // Offsets are world pixels from the screen centre, as the overlay drew them.
        internal static readonly Vector2[] SlotOffsets =
        {
            new Vector2(0f, -175f),    // 0 Psyshock
            new Vector2(-130f, -125f), // 1 AquaRing
            new Vector2(-175f, 0f),    // 2 Eruption
            new Vector2(-130f, 125f),  // 3 ThunderBolt
            new Vector2(0f, 175f),     // 4 PowerGem
            new Vector2(130f, 125f),   // 5 AttackOrder
            new Vector2(175f, 0f),     // 6 ShadowBall
            new Vector2(130f, -125f),  // 7 MoonBlast
        };

        private static readonly string[] SlotNames =
        {
            "Psyshock", "AquaRing", "Eruption", "ThunderBolt",
            "PowerGem", "AttackOrder", "ShadowBall", "MoonBlast",
        };

        // The wheel keeps the size it had at 188% zoom in a 1009 pixel tall window
        // (scale 1.15): about 83% of the window's shorter side, at any zoom and on
        // any monitor. The game view matrix multiplies by zoom, so it is divided out.
        // Spacing, orbs, icons, highlight, vignette and hit circles all use this.
        private const float WheelScalePerPixel = 1.15f * 1.88f / 1009f;
        internal static float WheelScale =>
            GetWheelScale(Main.screenWidth, Main.screenHeight, Main.GameViewMatrix.Zoom.X);

        internal static float GetWheelScale(int width, int height, float zoom) =>
            WheelScalePerPixel * Math.Min(width, height) / zoom;

        // Opening: the orbs ease out from the centre to their slots and fade in.
        // Closing: they move back to the centre and fade out. The wheel only takes
        // input once fully open, never while opening or closing.
        internal const int OpenTicks = 12;
        internal const int CloseTicks = 10;

        // Hit circle = the drawn orb: FormIcon.png is 30x30, drawn at OrbScale
        // (1.25) x WheelScale, shifted right by OrbOffsetX. World pixels.
        internal const float OrbScale = 1.25f;
        internal const float OrbOffsetX = 1.5f;
        private const float OrbTextureRadius = 15f;
        private const float HitRadius = OrbTextureRadius * OrbScale; // times WheelScale
        private static readonly Color LabelColor = new Color(135, 206, 180);

        // The wheel is screen space, so all of its sounds are UI sounds.
        private static readonly SoundStyle HoverSound = new SoundStyle("SariaMod/Sounds/MenuCursor");
        private static readonly SoundStyle OptionSelectSound = new SoundStyle("SariaMod/Sounds/OptionSelect");
        private static readonly SoundStyle CancelSound = new SoundStyle("SariaMod/Sounds/ZtargetCancel");

        private static readonly Predicate<GameInterfaceLayer> IsMouseTextLayer =
            layer => layer.Name.Equals("Vanilla: Mouse Text");

        // Hover is measured once per tick and the panel draws that same result.
        internal static int HoveredSlot { get; private set; } = -1;

        // Ticks since the wheel opened, for the opening animation and vignette.
        private static int openAge;
        // Ticks since the wheel started closing (-1 = not closing), and how far it
        // had opened when it started closing.
        private static int closeAge = -1;
        private static float closeFrom;

        // Fully open and not closing: the only time it takes input.
        private static bool Ready => wasOpen && openAge >= OpenTicks && closeAge < 0;

        // Drawn while open, opening or closing.
        internal static bool IsVisible => wasOpen || closeAge >= 0;

        private static bool hoverSoundLatched;
        private static bool wasOpen;

        // The local player's real Saria, looked up again only when it is gone.
        private static Projectile cachedProjectile;
        private static Saria cachedSaria;
        // When the player owns only test Sarias, the failed lookup is reused until
        // their Saria count changes (or 30 ticks pass) instead of scanning every tick.
        private static int failedLookupCount = -1;
        private static uint failedLookupTick;

        // Built once, so the label and layer cost no allocation per frame.
        private static string[] unlockedLabels;
        private static string lockedLabel;
        private static int sariaType;
        private static int healBallType;
        private static int blankItemType;

        private static UserInterface wheelInterface;
        private static SariaFormChangeUIPanel wheelPanel;
        private static LegacyGameInterfaceLayer wheelLayer;
        private static readonly GameTime LayerGameTime = new GameTime();

        public override void Load()
        {
            if (Main.dedServ)
                return;

            wheelPanel = new SariaFormChangeUIPanel();
            wheelPanel.Activate();
            wheelInterface = new UserInterface();
            wheelInterface.SetState(wheelPanel);
            wheelLayer = new LegacyGameInterfaceLayer("SariaMod: Form Change UI", DrawWheelLayer, InterfaceScaleType.Game);

            unlockedLabels = new string[SlotCount];
            for (int i = 0; i < SlotCount; i++)
                unlockedLabels[i] = MiscUtilities.ColorMessage(SlotNames[i], LabelColor);
            lockedLabel = MiscUtilities.ColorMessage("???", LabelColor);
        }

        public override void PostSetupContent()
        {
            sariaType = ModContent.ProjectileType<Saria>();
            healBallType = ModContent.ItemType<HealBall>();
            blankItemType = ModContent.ItemType<Blank>();
            SariaFormChangeUIPanel.CacheIconTypes();
        }

        public override void Unload()
        {
            ResetWheel();
            cachedProjectile = null;
            cachedSaria = null;
            wheelInterface = null;
            wheelPanel = null;
            wheelLayer = null;
            unlockedLabels = null;
            lockedLabel = null;
            SariaFormChangeUIPanel.ClearCache();
        }

        public override void OnWorldUnload()
        {
            ResetWheel();
            cachedProjectile = null;
            cachedSaria = null;
            failedLookupCount = -1;
        }

        // Runs after every projectile's AI, which is where the overlay used to run
        // (after Saria's channel and release handling for the same tick).
        public override void PostUpdateProjectiles()
        {
            if (Main.dedServ || Main.gameMenu || Main.myPlayer < 0 || Main.myPlayer >= Main.maxPlayers)
                return;

            Player player = Main.LocalPlayer;
            Saria saria = player.active ? RefreshOwnedSaria(player) : null;
            if (!IsOpenFor(saria))
            {
                // Saria went away while the wheel was open (the overlay's count <= 0 path).
                // Closing because of a selection, a cancel or talking plays nothing extra.
                if (wasOpen && saria == null)
                    SoundEngine.PlaySound(CancelSound);
                if (wasOpen)
                    BeginClosing();
                else
                    AdvanceClosing();
                return;
            }

            if (!wasOpen)
            {
                // Opening (again, if it was still closing).
                openAge = 0;
                closeAge = -1;
            }
            else if (openAge < OpenTicks)
                openAge++;
            wasOpen = true;
            FairyPlayer modPlayer = player.GetModPlayer<FairyPlayer>();
            HoveredSlot = Ready ? FindHoveredSlot() : -1;

            // Other UI owns the mouse: keep the wheel open but ignore its input.
            if (modPlayer.HealBallMouseInputBlocked)
                return;

            if (player.HeldItem.type != healBallType)
            {
                SoundEngine.PlaySound(CancelSound);
                saria.ChangeForm = 0;
                BeginClosing();
                return;
            }

            // Raw button level, as before: every held tick belongs to the wheel, so a
            // click never starts a HealBall charge, but it only selects or cancels
            // once the wheel is fully open.
            bool click = Main.mouseLeft;
            if (click)
                saria.ConsumeFormOverlayHealBallUse();
            if (!Ready)
                return;
            bool selectForm = click && !saria.IsSummonWeakened;

            if (HoveredSlot >= 0)
            {
                if (!hoverSoundLatched)
                {
                    SoundEngine.PlaySound(HoverSound);
                    hoverSoundLatched = true;
                }
            }
            else
            {
                hoverSoundLatched = false;
            }

            if (HoveredSlot >= 0 && selectForm && IsUnlocked(modPlayer, HoveredSlot))
            {
                saria.PendingTransform = HoveredSlot;
                saria.TransformTimer = Saria.TransformDuration;
                saria.CantAttackTimer = 120;
                SoundEngine.PlaySound(OptionSelectSound);
                saria.ChangeForm = 0;
            }
            // A click anywhere else cancels, unless it is on Saria: Saria.Draw opens
            // the dialogue for that click instead.
            else if (click && !saria.SelectSound)
            {
                SoundEngine.PlaySound(CancelSound);
                saria.ChangeForm = 0;
            }

            if (click && saria.ChangeForm <= 0)
                saria.Projectile.netUpdate = true;

            if (saria.ChangeForm <= 0)
                BeginClosing();
        }

        private static void BeginClosing()
        {
            closeFrom = OpenProgress();
            HoveredSlot = -1;
            hoverSoundLatched = false;
            wasOpen = false;
            openAge = 0;
            closeAge = 0;
        }

        private static void AdvanceClosing()
        {
            if (closeAge < 0)
                return;
            if (++closeAge > CloseTicks)
                closeAge = -1;
        }

        // Animation state for the panel. spread: 0 = all orbs at the centre, 1 = in
        // place. alpha: wheel opacity. vignette: vignette strength (0 to 1).
        // vignetteGrowth: 1 = clear circle at the wheel's size; larger pushes the
        // darkness out (it comes in on opening and moves out on closing).
        internal static void GetAnimation(out float spread, out float alpha, out float vignette, out float vignetteGrowth)
        {
            if (closeAge >= 0)
            {
                float c = Math.Clamp((float)closeAge / CloseTicks, 0f, 1f);
                spread = closeFrom * (1f - c * c);
                alpha = closeFrom * (1f - c);
                vignette = closeFrom * (1f - c);
                vignetteGrowth = 1f + c;
                return;
            }
            float p = OpenProgress();
            spread = p;
            alpha = p;
            vignette = p;
            vignetteGrowth = 2f - p;
        }

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            if (wheelLayer == null)
                return;

            // Directly after Mouse Text, so every UI that other systems insert before
            // Mouse Text (and PostDrawInterface, which draws inside it) is underneath.
            // The cursor, the cursor item icon that carries the slot name, and the
            // pending mouse text (Interface Logic 4) still draw on top.
            int mouseTextIndex = layers.FindIndex(IsMouseTextLayer);
            if (mouseTextIndex < 0)
                return;
            layers.Insert(mouseTextIndex + 1, wheelLayer);
        }

        private static bool DrawWheelLayer()
        {
            if (wheelInterface != null && IsVisible && !Main.gameMenu)
                wheelInterface.Draw(Main.spriteBatch, LayerGameTime);
            return true;
        }

        // Shows the hovered slot's name the same way the overlay did: the Blank item
        // icon with coloured cursor text, and no item throwing while it is shown.
        internal static void ApplyHoverLabel(Player player, FairyPlayer modPlayer)
        {
            int slot = HoveredSlot;
            if (slot < 0)
                return;
            player.noThrow = 2;
            player.cursorItemIconEnabled = true;
            player.cursorItemIconID = blankItemType;
            player.cursorItemIconText = IsUnlocked(modPlayer, slot) ? unlockedLabels[slot] : lockedLabel;
        }

        internal static bool IsUnlocked(FairyPlayer modPlayer, int slot) => slot switch
        {
            0 => true,
            1 => modPlayer.SariaUnlockWater,
            2 => modPlayer.SariaUnlockFire,
            3 => modPlayer.SariaUnlockElectric,
            4 => modPlayer.SariaUnlockRock,
            5 => modPlayer.SariaUnlockBug,
            6 => modPlayer.SariaUnlockGhost,
            7 => modPlayer.SariaUnlockFairy,
            _ => false,
        };

        private static bool IsOpenFor(Saria saria) =>
            saria != null && saria.ChangeForm >= 1 && !saria.SariaTalking;

        // One anchor for drawing and hit testing: the world point under the screen
        // centre. Main.MouseWorld is in world zoom here (set by the local Player.Update),
        // and it mirrors with gravity the same way the panel's draw matrix does.
        // Only when fully open. The cursor must be inside a drawn orb circle.
        private static int FindHoveredSlot()
        {
            float scale = WheelScale;
            float hitRadius = HitRadius * scale;
            Vector2 mouse = Main.MouseWorld;
            Vector2 anchor = Main.screenPosition + new Vector2(Main.screenWidth, Main.screenHeight) * 0.5f
                + new Vector2(OrbOffsetX * scale, 0f);
            for (int i = 0; i < SlotCount; i++)
            {
                if (Vector2.DistanceSquared(mouse, anchor + SlotOffsets[i] * scale) < hitRadius * hitRadius)
                    return i;
            }
            return -1;
        }

        // 0 when the wheel has just opened, 1 once the orbs are in place. Eased out
        // (fast start, gentle stop).
        internal static float OpenProgress()
        {
            float t = Math.Clamp((float)openAge / OpenTicks, 0f, 1f);
            float inverse = 1f - t;
            return 1f - inverse * inverse * inverse;
        }

        private static bool IsCachedSariaValid(int owner) =>
            cachedProjectile != null
            && cachedProjectile.active
            && cachedProjectile.owner == owner
            && ReferenceEquals(cachedProjectile.ModProjectile, cachedSaria);

        // TryGetOwnedSaria skips test Sarias, so they can never open, drive or close
        // the wheel. It only scans when the cached Saria is gone and the player owns one.
        private static Saria RefreshOwnedSaria(Player player)
        {
            if (cachedSaria != null && IsCachedSariaValid(player.whoAmI))
                return cachedSaria;

            cachedProjectile = null;
            cachedSaria = null;
            int owned = sariaType > 0 ? player.ownedProjectileCounts[sariaType] : 0;
            if (owned <= 0)
                return null;
            if (owned == failedLookupCount && Main.GameUpdateCount - failedLookupTick < 30)
                return null;
            if (player.GetModPlayer<FairyPlayer>().TryGetOwnedSaria(out Saria saria, out Projectile projectile))
            {
                cachedProjectile = projectile;
                cachedSaria = saria;
                failedLookupCount = -1;
            }
            else
            {
                failedLookupCount = owned;
                failedLookupTick = Main.GameUpdateCount;
            }
            return cachedSaria;
        }

        private static void ResetWheel()
        {
            HoveredSlot = -1;
            hoverSoundLatched = false;
            wasOpen = false;
            openAge = 0;
            closeAge = -1;
        }
    }
}
