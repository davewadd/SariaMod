using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent.UI.Elements;
using Terraria.GameContent.UI.States;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.UI;

namespace SariaMod
{
    /// <summary>
    /// What starts Saria's electric dash: a button, a double tap of a direction, or nothing.
    /// All of it is chosen in its row of the mod controls.
    /// </summary>
    public sealed class SariaElectricDashKeybind : ModSystem
    {
        // Stands where the name of a button would. So the row shows it, saves it and replaces it like one.
        internal const string DoubleTap = "Double Tap";
        private const string BindName = "Saria Electric Dash";
        internal const string RowName = nameof(SariaMod) + ": " + BindName;

        // The row is as wide as the others: the button takes its place from the name, and the reset stays where it is.
        private const float NameWidth = 0.52f;
        private const float DoubleTapLeft = 0.54f;
        private const float DoubleTapWidth = 0.14f;

        // The game keeps its controls menu when the mod is unloaded.
        private static readonly Dictionary<InputMode, UIElement> rows = new Dictionary<InputMode, UIElement>();

        internal static ModKeybind Dash { get; private set; }
        internal static bool UsesDoubleTap
            => Dash?.GetAssignedKeys(PlayerInput.UsingGamepad ? InputMode.XBoxGamepad : InputMode.Keyboard).Contains(DoubleTap) == true;

        public override void Load()
        {
            if (Main.dedServ) return;
            Dash = KeybindLoader.RegisterKeybind(Mod, BindName, Keys.F);
            On.Terraria.GameContent.UI.States.UIManageControls.CreatePanel += CreateRow;
        }

        public override void Unload()
        {
            Dash = null;
            if (Main.dedServ) return;
            On.Terraria.GameContent.UI.States.UIManageControls.CreatePanel -= CreateRow;
            foreach (UIElement row in rows.Values) row.RemoveAllChildren();
            rows.Clear();
        }

        private static UIElement CreateRow(On.Terraria.GameContent.UI.States.UIManageControls.orig_CreatePanel orig, UIManageControls self,
            string bind, InputMode currentInputMode, Color color)
        {
            UIElement row = orig(self, bind, currentInputMode, color);
            if (bind == RowName && currentInputMode is InputMode.Keyboard or InputMode.XBoxGamepad) AddDoubleTap(row, currentInputMode, color);
            return row;
        }

        private static void AddDoubleTap(UIElement row, InputMode mode, Color color)
        {
            UIElement name = row.Children.OfType<UIKeybindingListItem>().First();
            name.Width.Set(0f, NameWidth);
            var button = new UIKeybindingSimpleListItem(() => DoubleTap, color);
            button.Left.Set(0f, DoubleTapLeft);
            button.Width.Set(0f, DoubleTapWidth);
            button.Height.Set(0f, 1f);
            button.OnClick += (_, _) => ToggleDoubleTap(mode);
            row.Append(button);
            rows[mode] = row;
        }

        // Choosing it again unbinds the row, like pressing the same button again does.
        private static void ToggleDoubleTap(InputMode mode)
        {
            if (!PlayerInput.CurrentProfile.AllowEditting) return;
            List<string> chosen = PlayerInput.CurrentProfile.InputModes[mode].KeyStatus[RowName];
            bool wasChosen = chosen.Contains(DoubleTap);
            chosen.Clear();
            if (!wasChosen) chosen.Add(DoubleTap);
            SoundEngine.PlaySound(SoundID.MenuTick);
        }
    }
}
