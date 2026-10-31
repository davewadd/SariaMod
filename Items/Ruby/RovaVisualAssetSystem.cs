using Microsoft.Xna.Framework.Audio;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Ruby
{
    public sealed class RovaVisualAssetSystem : ModSystem
    {
        public override void PostSetupContent()
        {
            // Read back pixels and upload derived textures during loading, before
            // combat needs them. Graphics resources must be prepared on the main thread.
            if (!Main.dedServ)
                Main.RunOnMainThread(() =>
                {
                    RovaLavaCoreVisual.PrepareAssets();
                    // Populate the same asset cache used by the existing audio players.
                    // This does not create, play, or change any sound instances.
                    ModContent.Request<SoundEffect>("SariaMod/Sounds/RovaFire", AssetRequestMode.ImmediateLoad);
                    ModContent.Request<SoundEffect>("SariaMod/Sounds/RovaBeamLoop", AssetRequestMode.ImmediateLoad);
                }).GetAwaiter().GetResult();
        }
    }
}
