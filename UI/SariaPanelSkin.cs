using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria.ModLoader;

namespace SariaMod.UI
{
    /// <summary>Reusable nine-slice panel: each corner is sampled separately from the original artwork.</summary>
    public static class SariaPanelSkin
    {
        public const string TexturePath = "SariaMod/Items/zTalking/BlankUIPanel";
        public const int Border = 10;

        // The 60 x 36 artwork has asymmetric corners and a right/bottom shadow.
        // A ten-pixel inset keeps all UI content entirely inside its dark center.
        public static Rectangle ContentBounds(Rectangle bounds) => new Rectangle(
            bounds.X + Border, bounds.Y + Border,
            System.Math.Max(0, bounds.Width - Border * 2),
            System.Math.Max(0, bounds.Height - Border * 2));

        public static void Draw(SpriteBatch spriteBatch, Rectangle bounds, Color color)
        {
            if (bounds.Width < Border * 2 || bounds.Height < Border * 2) return;
            Texture2D texture = ModContent.Request<Texture2D>(TexturePath).Value;
            for (int row = 0; row < 3; row++)
            {
                int sourceY = row == 0 ? 0 : row == 1 ? Border : texture.Height - Border;
                int sourceHeight = row == 1 ? texture.Height - Border * 2 : Border;
                int destY = row == 0 ? bounds.Top : row == 1 ? bounds.Top + Border : bounds.Bottom - Border;
                int destHeight = row == 1 ? bounds.Height - Border * 2 : Border;
                for (int column = 0; column < 3; column++)
                {
                    int sourceX = column == 0 ? 0 : column == 1 ? Border : texture.Width - Border;
                    int sourceWidth = column == 1 ? texture.Width - Border * 2 : Border;
                    int destX = column == 0 ? bounds.Left : column == 1 ? bounds.Left + Border : bounds.Right - Border;
                    int destWidth = column == 1 ? bounds.Width - Border * 2 : Border;
                    if (destWidth > 0 && destHeight > 0)
                        spriteBatch.Draw(texture, new Rectangle(destX, destY, destWidth, destHeight),
                            new Rectangle(sourceX, sourceY, sourceWidth, sourceHeight), color);
                }
            }
        }
    }
}
