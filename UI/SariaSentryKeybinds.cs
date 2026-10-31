using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.UI
{
    public sealed class SariaSentryKeybinds : ModSystem
    {
        internal static ModKeybind TogglePanel { get; private set; }

        public override void Load()
        {
            if (!Main.dedServ)
                TogglePanel = KeybindLoader.RegisterKeybind(Mod, "Toggle Saria Sentries", Keys.None);
        }

        public override void Unload() => TogglePanel = null;
    }
}
