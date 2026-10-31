using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace SariaMod.SubWorlds
{
    public sealed class TrainingDimensionPlayer : ModPlayer
    {
        internal Guid OwnerId { get; private set; }

        public override void Initialize() => OwnerId = Guid.NewGuid();

        public override void SaveData(TagCompound tag) => tag["TrainingDimensionOwner"] = OwnerId.ToString("N");

        public override void LoadData(TagCompound tag)
        {
            if (Guid.TryParse(tag.GetString("TrainingDimensionOwner"), out Guid saved) && saved != Guid.Empty)
                OwnerId = saved;
        }

        public override void OnEnterWorld(Player player)
        {
            if (player.whoAmI == Main.myPlayer)
                TrainingDimensionTravel.Arrive(player);
        }

        public override void SetControls()
        {
            if (Player.whoAmI != Main.myPlayer) return;
            if (Performance.TrainingDimensionOverlay.BlocksMouse)
            {
                Player.mouseInterface = true;
                Player.controlUseItem = Player.controlUseTile = Player.channel = false;
            }
            if (Performance.TrainingDimensionOverlay.BlocksKeyboard)
            {
                Player.controlLeft = Player.controlRight = Player.controlUp = Player.controlDown = false;
                Player.controlJump = Player.controlHook = Player.controlMount = false;
                Player.controlInv = Player.controlThrow = Player.controlQuickHeal = Player.controlQuickMana = false;
                Player.controlUseItem = Player.controlUseTile = Player.channel = false;
            }
        }

        public override void PreUpdateMovement()
        {
            if (!TrainingDimensionTravel.InTraining || Player.whoAmI != Main.myPlayer
                || !TrainingDimensionSession.AnchorPlayer)
                return;
            Player.mount.Dismount(Player);
            Player.velocity = Vector2.Zero;
            Player.position = TrainingDimensionTravel.PlayerAnchor;
            Player.fallStart = (int)(Player.position.Y / 16f);
        }

        public override void PostUpdate()
        {
            if (!TrainingDimensionTravel.InTraining || Player.whoAmI != Main.myPlayer)
                return;
            if (TrainingDimensionSession.AnchorPlayer)
            {
                Player.position = TrainingDimensionTravel.PlayerAnchor;
                Player.velocity = Vector2.Zero;
            }
        }
    }
}
