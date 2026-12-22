using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod
{
    public sealed class SariaElectricDashKeybind : ModSystem
    {
        internal static ModKeybind Dash { get; private set; }

        public override void Load()
        {
            if (!Main.dedServ)
                Dash = KeybindLoader.RegisterKeybind(Mod, "Saria Electric Dash", Keys.F);
        }

        public override void Unload() => Dash = null;
    }
}
