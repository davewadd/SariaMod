using System;
using Microsoft.Xna.Framework;
using SariaMod.SubWorlds;
using SariaMod.UI;
using Terraria;
using Terraria.Audio;
using Terraria.GameInput;
using Terraria.ID;

namespace SariaMod.Performance
{
    public sealed partial class TrainingDimensionOverlay
    {
        private static readonly SariaPanelPosition position = new();
        private static Guid layoutOwner;
        private static Point ScreenSize => PlayerInput.OriginalScreenSize.X > 0 && PlayerInput.OriginalScreenSize.Y > 0
            ? PlayerInput.OriginalScreenSize.ToPoint() : new Point(Main.screenWidth, Main.screenHeight);
        private static Point ExpandedSize => new(Math.Max(300, Math.Min(440, ScreenSize.X - 32)), 400);
        private static Point PanelSize => new(selectingSection ? ExpandedSize.X : Math.Min(380, ExpandedSize.X),
            selectingSection ? 440 : open ? 388 : 284);
        private static Rectangle Panel
        {
            get
            {
                EnsurePosition();
                Point point = position.Resolve(ScreenSize, PanelSize, new Point(16, ScreenSize.Y - ExpandedSize.Y - 16));
                return new Rectangle(point.X, point.Y, PanelSize.X, PanelSize.Y);
            }
        }

        private static void EnsurePosition()
        {
            Guid owner = TrainingDimensionWorld.Owner;
            if (layoutOwner == owner) return;
            layoutOwner = owner;
            position.Reset();
            if (owner == Guid.Empty) return;
            try { position.Load(TrainingDimensionStorage.MenuPositionPath(owner)); }
            catch (Exception error) { TrainingDimensionDiagnostics.MenuLayoutFailure("load", error); }
        }

        private static void FinishDrag()
        {
            if (!position.Dragging) return;
            position.EndDrag();
            if (layoutOwner == Guid.Empty) return;
            try { position.Save(TrainingDimensionStorage.MenuPositionPath(layoutOwner)); }
            catch (Exception error) { TrainingDimensionDiagnostics.MenuLayoutFailure("save", error); }
        }

        private static void MenuSound(int type)
        {
            if (Main.dedServ) return;
            SoundEngine.PlaySound(type == 0 ? SoundID.MenuTick : type == 1 ? SoundID.MenuOpen : SoundID.MenuClose);
        }
    }
}
