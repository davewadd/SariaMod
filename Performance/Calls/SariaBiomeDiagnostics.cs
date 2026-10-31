using SariaMod.Items.Strange;
using Terraria;

namespace SariaMod.Diagnostics
{
    internal static class SariaBiomeDiagnostics
    {
        private static int records;
        private static uint lastPlayerZones, lastCameraZones;

        internal static void Record(Player player, Player camera)
        {
            if (!SariaDebugUISystem.DebugEnabled)
            {
                records = 0;
                return;
            }
            if (Main.dedServ || records >= 128) return;
            uint playerZones = Pack(player), cameraZones = Pack(camera);
            if (records > 0 && playerZones == lastPlayerZones && cameraZones == lastCameraZones) return;
            lastPlayerZones = playerZones;
            lastCameraZones = cameraZones;
            records++;
            SariaDebug.LogSilent("PlayerBiomeIsolation",
                $"tick={Main.GameUpdateCount}, player={player.whoAmI}, playerCenter={player.Center}, "
                + $"cameraCenter={camera.Center}, playerZones={playerZones:X8}, cameraZones={cameraZones:X8}, "
                + $"playerSnow={player.ZoneSnow}, cameraSnow={camera.ZoneSnow}, "
                + $"playerSky={player.ZoneSkyHeight}, cameraSky={camera.ZoneSkyHeight}");
        }

        private static uint Pack(Player player) => (byte)player.zone1 | ((uint)(byte)player.zone2 << 8)
            | ((uint)(byte)player.zone3 << 16) | ((uint)(byte)player.zone4 << 24);
    }
}
