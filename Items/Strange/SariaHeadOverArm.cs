using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    /// <summary>
    /// The ghost form's arms with the arm cleared wherever her built head sits, so the head
    /// shows over the arm while the arm still shows over the body (the same loop as eating:
    /// arm over body, head over arm). Covers the direction arms (99 frames) and the idle arms
    /// (16 frames). Each cut sheet is built once and disposed on unload; frames whose head is
    /// still hand drawn (charging, attack) are left as they are.
    /// </summary>
    public class SariaHeadOverArm : ILoadable
    {
        private const int GhostTransform = 6;
        private const int FrameWidth = 128;
        private const int FrameHeight = 80;
        private const int FramePixels = FrameWidth * FrameHeight;
        private const int IdleArmFramesPerState = 4;
        private const int LeftArmShift = 2;   // the left direction arm is drawn 2 pixels left

        private static readonly Dictionary<(Texture2D Source, bool FacingLeft, bool Idle), Texture2D> _cache = new();

        public void Load(Mod mod) { }

        public void Unload()
        {
            var textures = new List<Texture2D>(_cache.Values);
            _cache.Clear();
            Main.QueueMainThreadAction(() =>
            {
                foreach (Texture2D texture in textures)
                    texture?.Dispose();
            });
        }

        internal static bool Applies(int transform) => transform == GhostTransform;

        /// <summary>
        /// The arm layer (SariaArmComposite.GetArmLayer, drawn like the old direction arms) cut around the head. The right arm and the
        /// body are both drawn unflipped; the left arm is not flipped while the body is, and it
        /// sits 2 pixels left, so its head spot is mirrored.
        /// </summary>
        internal static Texture2D GetDirectionArm(Texture2D arm, int transform, bool facingLeft)
            => Applies(transform) ? GetCut(arm, transform, facingLeft, idle: false) ?? arm : arm;

        /// <summary>The idle arm overlay (16 frames) cut around the idle head; it flips with the body.</summary>
        internal static Texture2D GetIdleArm(Texture2D arm, int transform)
            => Applies(transform) ? GetCut(arm, transform, false, idle: true) ?? arm : arm;

        /// <summary>Builds the ghost's cut arms now instead of on first draw.</summary>
        internal static void PreloadAll()
        {
            foreach (string side in new[] { "Right", "Left" })
            {
                Texture2D idle = SariaArmComposite.GetIdleArm(GhostTransform, side == "Right");
                if (idle != null)
                    GetIdleArm(idle, GhostTransform);
                Texture2D sneeze = SariaArmComposite.GetArmLayer(GhostTransform, side == "Right");
                if (sneeze != null)
                    GetDirectionArm(sneeze, GhostTransform, side == "Left");
            }
        }

        private static Texture2D Request(string path)
            => ModContent.HasAsset(path) ? ModContent.Request<Texture2D>(path, ReLogic.Content.AssetRequestMode.ImmediateLoad).Value : null;

        private static Texture2D GetCut(Texture2D arm, int transform, bool facingLeft, bool idle)
        {
            if (arm == null || arm.Width != FrameWidth)
                return null;
            var key = (arm, facingLeft, idle);
            if (_cache.TryGetValue(key, out Texture2D cut))
                return cut;

            Color[] head = SariaBodyComposite.GetHeadLayer(transform);
            cut = null;
            if (head != null)
            {
                var pixels = new Color[arm.Width * arm.Height];
                arm.GetData(pixels);
                int frames = arm.Height / FrameHeight;
                for (int f = 0; f < frames; f++)
                {
                    // Idle arm frame j belongs to idle body frame j % 4.
                    int headFrame = idle ? f % IdleArmFramesPerState : f;
                    int headStart = headFrame * FramePixels;
                    if (headStart + FramePixels > head.Length)
                        continue;
                    for (int y = 0; y < FrameHeight; y++)
                        for (int x = 0; x < FrameWidth; x++)
                        {
                            int i = f * FramePixels + y * FrameWidth + x;
                            if (pixels[i].A == 0)
                                continue;
                            int hx = facingLeft ? FrameWidth - 1 - (x - LeftArmShift) : x;
                            if (hx < 0 || hx >= FrameWidth)
                                continue;
                            if (head[headStart + y * FrameWidth + hx].A != 0)
                                pixels[i] = Color.Transparent;
                        }
                }
                cut = new Texture2D(arm.GraphicsDevice, arm.Width, arm.Height);
                cut.SetData(pixels);
            }
            _cache[key] = cut;
            return cut;
        }
    }
}
