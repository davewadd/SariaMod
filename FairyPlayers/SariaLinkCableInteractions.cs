using System;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.Xna.Framework;
using MonoMod.RuntimeDetour.HookGen;
using SariaMod.Items.Strange;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod
{
    // Keep native hover, item/key consumption, world actions and network packets.
    // Only the pure reach predicates receive a geometry-only stand-in. The real
    // player's position, controls packet and movement update are never relocated.
    public sealed class SariaLinkCableInteractions : ModSystem
    {
        private delegate bool RangeCheck(Player player, int x, int y);
        private delegate void TileUse(Player player, int x, int y);
        private readonly List<(MethodInfo Method, Delegate Hook)> hooks = new();

        public override void Load()
        {
            foreach (string name in new[] { "IsInTileInteractionRange", "InInteractionRange", "IsInInteractionRangeToMultiTileHitbox" })
                AddHook(name, (Func<RangeCheck, Player, int, int, bool>)CheckRange);
            AddHook("TileInteractionsUse", (Action<TileUse, Player, int, int>)UseTile);
            AddHook("TileInteractionsMouseOver", (Action<TileUse, Player, int, int>)MouseOverTile);
        }

        private void AddHook(string name, Delegate hook)
        {
            MethodInfo method = typeof(Player).GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null, new[] { typeof(int), typeof(int) }, null)
                ?? throw new MissingMethodException(typeof(Player).FullName, name);
            HookEndpointManager.Add(method, hook);
            hooks.Add((method, hook));
        }

        public override void Unload()
        {
            foreach (var hook in hooks)
                HookEndpointManager.Remove(hook.Method, hook.Hook);
            hooks.Clear();
        }

        private static bool TryGetControls(Player player, out FairyPlayer controls, out Projectile saria)
        {
            controls = null;
            saria = null;
            if (!player.active || player.dead || player.whoAmI < 0 || player.whoAmI >= Main.maxPlayers
                || !ReferenceEquals(Main.player[player.whoAmI], player))
                return false;
            controls = player.GetModPlayer<FairyPlayer>();
            return controls.LinkCableControlActive && controls.TryGetOwnedSaria(out _, out saria);
        }

        private static bool CheckRange(RangeCheck orig, Player player, int x, int y)
        {
            return orig(TryGetControls(player, out FairyPlayer controls, out Projectile saria)
                ? controls.GetLinkCableInteractionGeometry(saria) : player, x, y);
        }

        internal static bool IsWorldInteraction(Tile tile)
        {
            if (!tile.HasTile) return false;
            int type = tile.TileType;
            // Let Terraria's own hover/use callbacks discover interactables.
            // Exclude actions tied to a player's body, spawn, stats or clothing,
            // rather than maintaining a list of permitted world objects.
            if (TileSetContains(TileID.Sets.CanBeSatOnForPlayers, type)
                || TileSetContains(TileID.Sets.CanBeSleptIn, type)
                || TileSetContains(TileID.Sets.BasicDresser, type))
                return false;
            return type != TileID.TeleportationPylon && type != TileID.MinecartTrack
                && type != TileID.CrystalBall && type != TileID.SharpeningStation
                && type != TileID.BewitchingTable && type != TileID.AmmoBox
                && type != TileID.SliceOfCake && type != TileID.FoodPlatter
                && type != TileID.DisplayDoll && type != TileID.HatRack;
        }

        private static bool TileSetContains(bool[] set, int type) =>
            type >= 0 && type < set.Length && set[type];

        private static void MouseOverTile(TileUse orig, Player player, int x, int y)
        {
            if (TryGetControls(player, out _, out _) && (!WorldGen.InWorld(x, y, 10) || !IsWorldInteraction(Main.tile[x, y])))
                return;
            orig(player, x, y);
        }

        private static void UseTile(TileUse orig, Player player, int x, int y)
        {
            if (player.whoAmI != Main.myPlayer || !TryGetControls(player, out FairyPlayer controls, out Projectile saria))
            {
                orig(player, x, y);
                return;
            }

            // MouseOver has just run inside Terraria.TileInteractionsCheck.
            // Reserve only a new press on its actual tile icon, never a hold
            // already being used to aim, a UI click, or a distant chest label.
            if (!player.cursorItemIconEnabled || controls.HealBallMouseInputBlocked || player.mouseInterface || Main.blockInput
                || Main.drawingPlayerChat || Main.editSign || Main.editChest
                || Items.zTalking.SariaUISystem.IsDialogueActive
                || !WorldGen.InWorld(x, y, 10) || !player.IsInTileInteractionRange(x, y)
                || !IsWorldInteraction(Main.tile[x, y])
                || x != Player.tileTargetX || y != Player.tileTargetY)
                return;
            if (!player.tileInteractAttempted || !player.releaseUseTile
                || controls.LinkCableInteractionPressConsumed || controls.HealBallRightHoldTimer > 0)
                return;

            controls.ConsumeLinkCableInteractionPress();
            Tile before = Main.tile[x, y];
            ushort beforeType = before.TileType;
            short beforeFrameX = before.TileFrameX;
            short beforeFrameY = before.TileFrameY;
            bool door = TileLoader.IsClosedDoor(before) || TileLoader.CloseDoorID(before) >= 0
                || beforeType == Terraria.ID.TileID.TallGateClosed || beforeType == Terraria.ID.TileID.TallGateOpen
                || beforeType == Terraria.ID.TileID.TrapdoorClosed || beforeType == Terraria.ID.TileID.TrapdoorOpen;
            bool chest = Terraria.ID.TileID.Sets.BasicChest[beforeType] || Terraria.ID.TileID.Sets.BasicDresser[beforeType];
            int oldChest = player.chest;
            bool wasLocked = chest && Chest.IsLocked(x, y);
            int oldCrystals = beforeType == TileID.ElderCrystalStand ? player.CountItem(ItemID.DD2ElderCrystal) : 0;
            player.tileInteractionHappened = false;
            orig(player, x, y);
            Tile after = Main.tile[x, y];
            bool changedTile = beforeType != after.TileType || beforeFrameX != after.TileFrameX || beforeFrameY != after.TileFrameY;
            bool succeeded = player.tileInteractionHappened;
            if (door) succeeded &= changedTile;
            if (beforeType == TileID.ElderCrystalStand)
                succeeded &= player.CountItem(ItemID.DD2ElderCrystal) < oldCrystals;
            if (chest)
            {
                bool pendingOpen = succeeded && oldChest == player.chest && !changedTile
                    && !wasLocked && Main.netMode == Terraria.ID.NetmodeID.MultiplayerClient;
                if (pendingOpen)
                    controls.WaitForLinkCableChest(x, y, Main.MouseWorld);
                succeeded &= oldChest != player.chest || changedTile;
            }
            if (succeeded)
            {
                Performance.TrainingDimensionRecorder.Interaction(saria, x, y, beforeType);
                PsychicInteractionProjectile.Spawn(saria, Main.MouseWorld);
            }
        }
    }

    public partial class FairyPlayer
    {
        private Player linkCableInteractionGeometry;
        private int linkCableChestWaitTicks;
        private Point linkCableChestTile;
        private Vector2 linkCableChestCursor;
        internal bool LinkCableInteractionPressConsumed { get; private set; }

        internal Player GetLinkCableInteractionGeometry(Projectile saria)
        {
            linkCableInteractionGeometry ??= new Player();
            linkCableInteractionGeometry.width = Player.width;
            linkCableInteractionGeometry.height = Player.height;
            linkCableInteractionGeometry.Center = saria.Center;
            return linkCableInteractionGeometry;
        }

        internal void ConsumeLinkCableInteractionPress()
        {
            LinkCableInteractionPressConsumed = true;
            linkCableRightControlDown = false;
            HealBallRightHoldTimer = 0;
            HealBallRightHoldActive = false;
            HealBallRightClick = false;
            healBallPrevRightDown = false;
        }

        internal void WaitForLinkCableChest(int x, int y, Vector2 cursor)
        {
            linkCableChestWaitTicks = 120;
            linkCableChestTile = new Point(x, y);
            linkCableChestCursor = cursor;
        }

        private void UpdateLinkCableChestFeedback()
        {
            if (linkCableChestWaitTicks <= 0) return;
            linkCableChestWaitTicks--;
            if (!LinkCableControlActive || Player.dead)
            {
                linkCableChestWaitTicks = 0;
                return;
            }
            // A multiplayer chest request can be refused because another
            // player is using it. Emit feedback only after the native reply.
            if (Player.chest < 0 || Player.chest >= Main.maxChests) return;
            Chest chest = Main.chest[Player.chest];
            if (chest == null || linkCableChestTile.X < chest.x || linkCableChestTile.X > chest.x + 2
                || linkCableChestTile.Y < chest.y || linkCableChestTile.Y > chest.y + 1) return;
            linkCableChestWaitTicks = 0;
            if (TryGetOwnedSaria(out _, out Projectile saria))
                PsychicInteractionProjectile.Spawn(saria, linkCableChestCursor);
        }
    }
}
