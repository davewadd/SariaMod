using System.IO;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    /// <summary>
    /// Loads every Saria image when a world starts on this client, so no part is
    /// still loading (and drawn blank) the first time it shows. That is everything
    /// in her Items/Strange folder (all forms' animation sheets, faces, masks,
    /// attack and psychic sprites), her Effects/Saria and dialogue images, plus the
    /// bubble faces, icons and dust sprites her draw code uses from other folders.
    /// Also builds every form's eating composite and the fire eating hair.
    /// Assets and the composites are shared by every Saria on the client, so this
    /// runs once per mod load.
    /// </summary>
    public class SariaSpritePreloader : ModSystem
    {
        // Every image under these folders belongs to Saria.
        private static readonly string[] FolderPrefixes =
        {
            "Items/Strange/",
            "Effects/Saria/",
            "Items/zTalking/",
        };

        // Images her draw code uses from shared folders.
        private static readonly string[] SingleImages =
        {
            "SariaIcon",
            "SariaIconLeft",
            "Items/Notice",
            "Items/Competitive",
            "Items/Smile",
            "Items/Anger",
            "Items/Sad",
            "Items/Cursed",
            "Items/Flash",
            "Items/SariaTimed",
            "Items/SariaTimedGrey",
            "Items/SariaTalk",
            "Dusts/StaticDustNormalBlue",
            "Dusts/PsychicShimmerDust",
            "Dusts/Psychic3",
        };

        private static bool _loaded;

        public override void Unload() => _loaded = false;

        // World loading can run off the main thread, so the loading itself is queued onto it.
        public override void OnWorldLoad()
        {
            if (!Main.dedServ && !_loaded)
                Main.QueueMainThreadAction(EnsureLoaded);
        }

        private static void EnsureLoaded()
        {
            if (_loaded || Main.dedServ)
                return;
            _loaded = true;

            Main.instance.LoadProjectile(ModContent.ProjectileType<Saria>());

            Mod mod = ModContent.GetInstance<SariaMod>();
            foreach (string file in mod.GetFileNames())
            {
                string path = file.Replace('\\', '/');
                string extension = Path.GetExtension(path);
                if (extension != ".rawimg" && extension != ".png")
                    continue;
                string name = path.Substring(0, path.Length - extension.Length);
                if (IsSariaFolder(path) || System.Array.IndexOf(SingleImages, name) >= 0)
                    Load($"{mod.Name}/{name}");
            }

            SariaEatingComposite.PreloadAll();
            SariaBodyComposite.PreloadAll();
            SariaArmComposite.PreloadAll();
            SariaLegComposite.PreloadAll();
            SariaArmGlowComposite.PreloadAll();
            SariaScarComposite.PreloadAll();
            SariaHornComposite.PreloadAll();
            SariaFeetComposite.PreloadAll();
            SariaChargingMaskComposite.PreloadAll();
            SariaHeadOverArm.PreloadAll();
        }

        private static bool IsSariaFolder(string path)
        {
            foreach (string prefix in FolderPrefixes)
            {
                if (path.StartsWith(prefix))
                    return true;
            }
            return false;
        }

        private static void Load(string assetPath)
        {
            if (ModContent.HasAsset(assetPath))
                ModContent.Request<Texture2D>(assetPath, AssetRequestMode.ImmediateLoad);
        }
    }
}
