using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;

namespace SariaMod.Items.Strange
{
    /// <summary>
    /// Builds Saria's eating animation at runtime from the layered part sheets
    /// (body, legs, head, arm, shared yogurt, water fin) using the rows in
    /// <see cref="SariaEatingLayout"/>. Per form it caches one 128 x (80 * 38)
    /// composite, which replaces the old full {n}SariaEat sheet for the body draw
    /// and every effect built from it (glows, masks, cursed tint, silhouette), plus
    /// the visible yogurt pixels in normal colors and in the Eating 4 recolor.
    /// The fire form's 38 frame hair is built the same way from 3ESariaHair.
    /// Feet, fire hair and faces are drawn separately, as in the notes.
    ///
    /// Textures are built on first use from draw code (main thread) and
    /// disposed on unload, like <see cref="SariaBodyMaskKey"/>.
    /// </summary>
    public class SariaEatingComposite : ILoadable
    {
        private const string StrangePath = "SariaMod/Items/Strange/";
        internal const string FacePath = StrangePath + "GlobalSariaAnimations/ESariaFace";
        private const string YogurtPath = StrangePath + "GlobalSariaAnimations/ESariaFrozenYogurt";
        private const string WaterFinPath = StrangePath + "2SariaAnimations/2ESariaHeadFin";
        private const string FireHairPath = StrangePath + "3SariaAnimations/3ESariaHair";
        private const int FormCount = 7;

        private sealed class FormTextures
        {
            public bool Attempted;
            public Texture2D Composite;
            public Texture2D Yogurt;
            public Texture2D RecoloredYogurt;
        }

        private static readonly FormTextures[] _forms = new FormTextures[FormCount];
        private static Texture2D _fireHair;
        private static bool _fireHairAttempted;

        public void Load(Mod mod) { }

        public void Unload()
        {
            FormTextures[] forms = (FormTextures[])_forms.Clone();
            Texture2D fireHair = _fireHair;
            Array.Clear(_forms, 0, _forms.Length);
            _fireHair = null;
            _fireHairAttempted = false;
            Main.QueueMainThreadAction(() =>
            {
                foreach (FormTextures form in forms)
                {
                    form?.Composite?.Dispose();
                    form?.Yogurt?.Dispose();
                    form?.RecoloredYogurt?.Dispose();
                }
                fireHair?.Dispose();
            });
        }

        // ── Eating state shared by the draw code ──

        /// <summary>
        /// The "is eating" check that replaced <c>projectile.frame &lt;= 60</c>:
        /// Eating 3 or 4, the counter under 60 and the body frame under 4.
        /// </summary>
        internal static bool IsEatingAnimationActive(Projectile projectile, int eating)
        {
            int counter = projectile.ModProjectile is Saria saria ? saria.EatingFrame : 0;
            return (eating == 3 || eating == 4) && counter < 60 && projectile.frame < 4;
        }

        /// <summary>0-based eating frame (F1 = 0, the old eating frame number) from the synced counter.</summary>
        internal static int EatingFrameIndex(Projectile projectile)
            => projectile.ModProjectile is Saria saria ? saria.EatingFrameIndex : 0;

        /// <summary>Source rectangle of eating frame <paramref name="frameIndex"/> on the composite and on 99 frame sheets.</summary>
        internal static Rectangle FrameRectangle(int frameIndex)
            => new Rectangle(0, SariaEatingLayout.ClampFrame(frameIndex) * SariaEatingLayout.FrameHeight,
                SariaEatingLayout.FrameWidth, SariaEatingLayout.FrameHeight);

        /// <summary>Source rectangle on the 16 frame idle feet sheet for this eating frame (Legs row).</summary>
        internal static Rectangle FeetRectangle(int frameIndex)
            => new Rectangle(0, SariaEatingLayout.LegsIdleFrame(frameIndex) * SariaEatingLayout.FrameHeight,
                SariaEatingLayout.FrameWidth, SariaEatingLayout.FrameHeight);

        // ── Cached textures ──

        /// <summary>The form's 38 frame eating composite, or null if its parts could not be read.</summary>
        internal static Texture2D GetComposite(int transform) => GetForm(transform)?.Composite;

        /// <summary>Only the visible yogurt pixels of the form's composite, recolored for Eating 4 when asked.</summary>
        internal static Texture2D GetYogurtOverlay(int transform, bool recolored)
        {
            FormTextures form = GetForm(transform);
            return recolored ? form?.RecoloredYogurt : form?.Yogurt;
        }

        /// <summary>The fire form's 38 frame eating hair, built from 3ESariaHair along the Head row.</summary>
        internal static Texture2D GetFireHair()
        {
            if (_fireHairAttempted)
                return _fireHair;
            _fireHairAttempted = true;
            uint[] slots = ReadSheet(FireHairPath, SariaEatingLayout.HeadSlots, SariaEatingLayout.FireForm);
            if (slots != null)
                _fireHair = CreateTexture(SariaEatingLayout.BuildHeadRowFrames(slots));
            return _fireHair;
        }

        /// <summary>
        /// Main color of the yogurt (or its Eating 4 recolor) for the faint light,
        /// and the world position of the yogurt's center on this eating frame.
        /// </summary>
        internal static void GetYogurtLight(Projectile projectile, int transform, int frameIndex, bool recolored,
            out Vector2 position, out Vector3 color)
        {
            SariaEatingLayout.GetYogurt(transform + 1, frameIndex, out _, out int left, out int top);
            // Yogurt tiles are 18 pixels wide; the center sits about 10 pixels below the top.
            Vector2 frameCenter = new Vector2(SariaEatingLayout.FrameWidth, SariaEatingLayout.FrameHeight) * 0.5f;
            Vector2 offset = new Vector2(left + 9f, top + 10f + 1f) - frameCenter;
            position = projectile.Center + offset * projectile.scale;
            uint rgb = recolored ? SariaEatingLayout.RecoloredYogurtLightColor : SariaEatingLayout.YogurtLightColor;
            color = new Color((int)((rgb >> 16) & 0xFF), (int)((rgb >> 8) & 0xFF), (int)(rgb & 0xFF)).ToVector3();
        }

        /// <summary>Builds every form's composite and the fire eating hair now, instead of on first draw.</summary>
        internal static void PreloadAll()
        {
            for (int transform = 0; transform < FormCount; transform++)
                GetForm(transform);
            GetFireHair();
        }

        private static FormTextures GetForm(int transform)
        {
            if (transform < 0 || transform >= FormCount)
                return null;
            FormTextures form = _forms[transform] ??= new FormTextures();
            if (!form.Attempted)
            {
                form.Attempted = true;
                Build(form, transform + 1);
            }
            return form;
        }

        private static void Build(FormTextures form, int formNumber)
        {
            string dir = $"{StrangePath}{formNumber}SariaAnimations/{formNumber}";
            var parts = new SariaEatingLayout.FormParts
            {
                Form = formNumber,
                Body = ReadBody(dir, formNumber),
                Legs = ReadSheet(dir + "SariaLegs", SariaLegPoses.Poses, formNumber),
                Head = ReadSheet(dir + "ESariaHead", SariaEatingLayout.HeadSlots, formNumber),
                Arm = ReadSheet(dir + "ESariaArm",
                    formNumber == SariaEatingLayout.FireForm ? SariaEatingLayout.FireArmSlots : SariaEatingLayout.ArmSlots, formNumber),
                Yogurt = ReadSheet(YogurtPath, SariaEatingLayout.YogurtTiles, formNumber),
                HeadFin = formNumber == SariaEatingLayout.WaterForm ? ReadSheet(WaterFinPath, SariaEatingLayout.HeadSlots, formNumber) : null,
                // Only forms with a wings sheet (the bug) have wings under the body.
                Wings = ModContent.HasAsset(dir + "ESariaWings") ? ReadSheet(dir + "ESariaWings", SariaEatingLayout.BodySlots, formNumber) : null,
                Back = ModContent.HasAsset(dir + "ESariaBody2")
                    ? ReadSheet(dir + "ESariaBody2", SariaEatingLayout.BodySlots, formNumber, SariaBodyComposite.BackOpacity(formNumber - 1)) : null,
                // Only forms with a hood sheet (the ghost) have the hood under the head.
                Hood = ModContent.HasAsset(dir + SariaBodyComposite.HoodExtraName)
                    ? ReadSheet(dir + SariaBodyComposite.HoodExtraName, SariaEatingLayout.BodySlots, formNumber) : null,
                // The fire scar, same slots as the body (eating is drawn facing right, so the right scar).
                Scar = formNumber == SariaEatingLayout.FireForm && ModContent.HasAsset(SariaScarComposite.EatingSlotsPath)
                    ? ReadSheet(SariaScarComposite.EatingSlotsPath, SariaEatingLayout.BodySlots, formNumber) : null,
            };
            if (parts.Body == null || parts.Legs == null || parts.Head == null || parts.Arm == null || parts.Yogurt == null
                || (formNumber == SariaEatingLayout.WaterForm && parts.HeadFin == null))
                return;

            int length = SariaEatingLayout.FrameCount * SariaEatingLayout.FramePixels;
            uint[] composite = new uint[length];
            uint[] yogurt = new uint[length];
            SariaEatingLayout.Compose(parts, composite, yogurt);
            form.Composite = CreateTexture(composite);
            form.Yogurt = CreateTexture(yogurt);
            form.RecoloredYogurt = CreateTexture(SariaEatingLayout.RecolorYogurt(yogurt));
        }

        // Reads a part sheet as packed RGBA; null (with a one-time log warning) when it is missing or has the wrong layout.
        // The body sheet with the zora's tunic laid over it, the same as the body layer (SariaBodyComposite.AddTunic).
        private static uint[] ReadBody(string dir, int formNumber)
        {
            uint[] body = ReadSheet(dir + "ESariaBody", SariaEatingLayout.BodySlots, formNumber);
            string tunicPath = dir + SariaBodyComposite.TunicExtraName;
            if (body == null || formNumber != SariaEatingLayout.WaterForm || !ModContent.HasAsset(tunicPath))
                return body;
            uint[] tunic = ReadSheet(tunicPath, SariaEatingLayout.BodySlots, formNumber);
            if (tunic == null)
                return body;
            for (int i = 0; i < body.Length && i < tunic.Length; i++)
                if ((tunic[i] >> 24) != 0)
                    body[i] = tunic[i];
            return body;
        }

        // opacity: the sheet's pixels are drawn this see-through (the zora's back of the dress uses 0).
        private static uint[] ReadSheet(string path, int slots, int formNumber, float opacity = 1f)
        {
            Texture2D texture = ModContent.HasAsset(path)
                ? ModContent.Request<Texture2D>(path, AssetRequestMode.ImmediateLoad).Value : null;
            if (texture == null || texture.Width != SariaEatingLayout.FrameWidth
                || texture.Height < slots * SariaEatingLayout.FrameHeight)
            {
                Diagnostics.SariaEatingCompositeDiagnostics.RecordBadSheet(formNumber, path,
                    texture?.Width ?? -1, texture?.Height ?? -1, slots);
                return null;
            }
            Color[] pixels = new Color[texture.Width * texture.Height];
            texture.GetData(pixels);
            uint[] packed = new uint[pixels.Length];
            for (int i = 0; i < pixels.Length; i++)
                packed[i] = (opacity >= 1f ? pixels[i] : pixels[i] * opacity).PackedValue;
            return packed;
        }

        private static Texture2D CreateTexture(uint[] packed)
        {
            Color[] pixels = new Color[packed.Length];
            for (int i = 0; i < packed.Length; i++)
                pixels[i] = new Color { PackedValue = packed[i] };
            var texture = new Texture2D(Main.graphics.GraphicsDevice, SariaEatingLayout.FrameWidth,
                packed.Length / SariaEatingLayout.FrameWidth);
            texture.SetData(pixels);
            return texture;
        }
    }
}
