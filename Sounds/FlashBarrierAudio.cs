using Microsoft.Xna.Framework.Audio;
using ReLogic.Content;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SariaMod
{
    public sealed class FlashBarrierAudio : ModSystem
    {
        public override void PostSetupContent()
        {
            if (Main.dedServ) return;
            // Decode during content loading, before either cue can interrupt play.
            ModContent.Request<SoundEffect>("SariaMod/Sounds/FlashBarrierLoop", AssetRequestMode.ImmediateLoad);
            SoundID.Item4.GetRandomSound();
        }
    }
}
