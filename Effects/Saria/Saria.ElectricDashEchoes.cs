using System;
using Microsoft.Xna.Framework;
using SariaMod.Items.Topaz;
using Terraria;

namespace SariaMod.Items.Strange
{
    public partial class Saria
    {
        private const int ElectricDashEchoTicks = 2;
        private const float ElectricDashEchoStrength = 0.55f;
        private readonly DashImage[] electricDashEchoes = new DashImage[9];
        private int electricDashEchoIndex;

        // Images of her stay behind in the color of her electricity. They go on fading after the dash.
        private void UpdateElectricDashEchoes()
        {
            if (Main.dedServ) return;
            for (int i = 0; i < electricDashEchoes.Length; i++)
                if (electricDashEchoes[i].Life > 0) electricDashEchoes[i].Life--;
            if (IsInElectricBall && Main.GameUpdateCount % ElectricDashEchoTicks == 0)
                AddDashImage(electricDashEchoes, ref electricDashEchoIndex, Projectile.frame);
        }

        private void DrawElectricDashEchoes()
        {
            if (!Array.Exists(electricDashEchoes, echo => echo.Life > 0)) return;
            Color color = SariaElectricity.GetColors(Main.player[Projectile.owner]).color * ElectricDashEchoStrength;
            color.A = 0;
            DrawDashImages(electricDashEchoes, electricDashEchoIndex, Transform, color);
        }
    }
}
