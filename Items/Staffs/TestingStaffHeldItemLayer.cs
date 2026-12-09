using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    // Swaps the swung Testing Staff for its hue-shifted copy. Vanilla's HeldItem
    // layer has already queued the sprite, so only the texture is replaced and the
    // position, rotation, lighting and draw order stay vanilla.
    public class TestingStaffHeldItemLayer : PlayerDrawLayer
    {
        public override Position GetDefaultPosition() => new AfterParent(PlayerDrawLayers.HeldItem);

        public override bool GetDefaultVisibility(PlayerDrawSet drawInfo)
            => drawInfo.drawPlayer.HeldItem?.ModItem is TestingStaff staff && staff.HueShift != 0f;

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            Item item = drawInfo.drawPlayer.HeldItem;
            Texture2D original = TextureAssets.Item[item.type].Value;
            Texture2D shifted = TestingStaffHue.GetTexture(original, ((TestingStaff)item.ModItem).HueShift);
            if (shifted == original)
                return;

            for (int i = 0; i < drawInfo.DrawDataCache.Count; i++)
            {
                DrawData data = drawInfo.DrawDataCache[i];
                if (data.texture != original)
                    continue;
                data.texture = shifted;
                drawInfo.DrawDataCache[i] = data;
            }
        }
    }
}
