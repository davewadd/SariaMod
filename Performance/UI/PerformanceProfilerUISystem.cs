using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using Terraria.UI;

namespace SariaMod.Performance.UI
{
    /// <summary>
    /// Registers the universal in-game profiler dashboard. Unlike development
    /// diagnostics, the compact PERF button is available in normal mod builds.
    /// </summary>
    public sealed class PerformanceProfilerUISystem : ModSystem
    {
        private UserInterface _userInterface;
        private PerformanceProfilerUIPanel _panel;

        public override void Load()
        {
            if (Main.dedServ)
                return;

            _panel = new PerformanceProfilerUIPanel();
            _panel.Activate();

            _userInterface = new UserInterface();
            _userInterface.SetState(_panel);
        }

        public override void Unload()
        {
            _userInterface = null;
            _panel = null;
            PerformanceProfilerUiAdapter.Unload();
        }

        public override void UpdateUI(GameTime gameTime)
        {
            using (PerformanceProfilerUiAdapter.MeasureUi())
            {
                PerformanceProfilerUiAdapter.Refresh(gameTime);

                if (_userInterface?.CurrentState != null)
                    _userInterface.Update(gameTime);
            }
        }

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            int index = layers.FindIndex(layer => layer.Name.Equals("Vanilla: Mouse Text"));
            if (index < 0)
                return;

            layers.Insert(index, new LegacyGameInterfaceLayer(
                "SariaMod: Performance Profiler",
                delegate
                {
                    _userInterface?.Draw(Main.spriteBatch, new GameTime());
                    return true;
                },
                InterfaceScaleType.UI));
        }
    }
}
