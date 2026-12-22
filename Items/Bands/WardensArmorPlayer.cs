using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.Graphics.Shaders;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.DataStructures;
using ReLogic.Content;

namespace SariaMod.Items.Bands
{
    public class WardensArmorPlayer : ModPlayer
    {
        private bool wardenArmorVisible;

        public override void ResetEffects()
        {
            wardenArmorVisible = false;
        }

        public override void UpdateVisibleVanityAccessories()
        {
            wardenArmorVisible = IsWardenArmorVisible();
        }

        public override void FrameEffects()
        {
            if (!wardenArmorVisible)
                return;

            ApplyWardenArmorVisuals();
        }

        public override void ModifyDrawInfo(ref PlayerDrawSet drawInfo)
        {
            if (!wardenArmorVisible)
                return;

            // FrameEffects already prepares the visible Warden equipment during
            // Player.Frame. Draw info can be requested by multiple draw passes,
            // so only copy the prepared values here.
            drawInfo.colorArmorBody = Color.White;

            drawInfo.drawPlayer.head = Player.head;
            drawInfo.drawPlayer.body = Player.body;
            drawInfo.drawPlayer.legs = Player.legs;
            drawInfo.cHead = Player.cHead;
            drawInfo.cBody = Player.cBody;
            drawInfo.cLegs = Player.cLegs;
            drawInfo.cBack = Player.cBack;
            drawInfo.cFront = Player.cFront;
            drawInfo.cShield = Player.cShield;
            drawInfo.cWings = Player.cWings;
            drawInfo.cNeck = Player.cNeck;
        }

        private bool IsWardenArmorVisible()
        {
            int wardenArmorType = ModContent.ItemType<WardensArmor>();

            for (int slot = 13; slot < 20; slot++)
            {
                if (!Player.IsAValidEquipmentSlotForIteration(slot))
                    continue;

                if (Player.armor[slot].type == wardenArmorType)
                    return true;
            }

            return false;
        }

        private void ApplyWardenArmorVisuals()
        {
            Player.head = ContentSamples.ItemsByType[ItemID.TitaniumMask].headSlot;
            Player.body = ContentSamples.ItemsByType[ItemID.TitaniumBreastplate].bodySlot;
            Player.legs = ContentSamples.ItemsByType[ItemID.TitaniumLeggings].legSlot;
            Player.UpdateVisibleAccessory(0, ContentSamples.ItemsByType[ItemID.WinterCape], false);
            Player.UpdateVisibleAccessory(0, ContentSamples.ItemsByType[ItemID.SquireShield], false);
            Item wardenWings = ContentSamples.ItemsByType[ItemID.FoodBarbarianWings];
            Player.UpdateVisibleAccessories(wardenWings, true, 0, false);

            HookshotPlayer hookshotPlayer = Player.GetModPlayer<HookshotPlayer>();
            bool isHookshotPulling = hookshotPlayer.pullVelocity != Vector2.Zero &&
                                     hookshotPlayer.pullTargetPosition != Vector2.Zero;
            if (isHookshotPulling)
                Player.wings = wardenWings.wingSlot;

            int lokiDye = GameShaders.Armor.GetShaderIdFromItemId(ItemID.LokisDye);
            int grimDye = GameShaders.Armor.GetShaderIdFromItemId(ItemID.GrimDye);
            WardensArmorShader.TryRegister();
            int wardenGrimShader = WardensArmorShader.ShaderId;
            if (wardenGrimShader < 0)
                wardenGrimShader = 0;

            Player.cHead = lokiDye;
            Player.cBody = lokiDye;
            Player.cLegs = grimDye;
            Player.cBack = wardenGrimShader;
            Player.cFront = wardenGrimShader;
            Player.cShield = lokiDye;
            Player.cWings = wardenGrimShader;
            Player.cNeck = lokiDye;
        }
    }

    internal static class WardensArmorShader
    {
        private const string EffectPath = "SariaMod/Effects/WardenGrimArmor.fxb";
        private const string PaletteAssetPath = "SariaMod/Effects/WardenGrimPalette";
        private static Effect wardenGrimEffect;

        public static int ShaderId { get; private set; } = -1;

        public static bool TryRegister()
        {
            if (Main.dedServ)
                return false;

            if (ShaderId >= 0)
                return true;

            if (registrationAttempted)
                return false;

            if (Main.graphics == null || Main.graphics.GraphicsDevice == null)
                return false;

            registrationAttempted = true;

            try
            {
                if (!ModContent.FileExists(EffectPath))
                    return false;

                byte[] effectBytes = ModContent.GetFileBytes(EffectPath);

                Asset<Texture2D> paletteAsset = ModContent.Request<Texture2D>(
                    PaletteAssetPath,
                    AssetRequestMode.ImmediateLoad);

                wardenGrimEffect = new Effect(Main.graphics.GraphicsDevice, effectBytes);

                var wardenGrimShader = new WardenGrimArmorShaderData(
                    new Ref<Effect>(wardenGrimEffect),
                    "WardenGrimTexture",
                    paletteAsset)
                    .UseColor(0.1f, 0.1f, 0.1f)
                    .UseSecondaryColor(0.4f, 0.05f, 0.025f);

                int wardenArmorType = ModContent.ItemType<WardensArmor>();
                GameShaders.Armor.BindShader(wardenArmorType, wardenGrimShader);
                ShaderId = GameShaders.Armor.GetShaderIdFromItemId(wardenArmorType);
                return true;
            }
            catch
            {
                wardenGrimEffect?.Dispose();
                wardenGrimEffect = null;
                ShaderId = -1;
                return false;
            }
        }

        private sealed class WardenGrimArmorShaderData : ArmorShaderData
        {
            private readonly Texture2D paletteTexture;

            public WardenGrimArmorShaderData(
                Ref<Effect> shader,
                string passName,
                Asset<Texture2D> paletteAsset)
                : base(shader, passName)
            {
                paletteTexture = paletteAsset.Value;
                Shader.Parameters["uImageSize1"]?.SetValue(
                    new Vector2(paletteTexture.Width, paletteTexture.Height));
            }

            public override void Apply(
                Terraria.Entity entity,
                Terraria.DataStructures.DrawData? drawData = null)
            {
                base.Apply(entity, drawData);
                Main.graphics.GraphicsDevice.Textures[1] = paletteTexture;
            }
        }

        public static void Unload()
        {
            Effect old = wardenGrimEffect;
            wardenGrimEffect = null;
            if (old != null) Main.QueueMainThreadAction(old.Dispose);
            ShaderId = -1;
            registrationAttempted = false;
        }

        private static bool registrationAttempted;
    }
}
