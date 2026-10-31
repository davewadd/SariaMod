using System;
using Microsoft.Xna.Framework;

namespace SariaMod.UI
{
    internal static class SariaPanelCollision
    {
        private const int Gap = 4;

        internal static Rectangle KeepClear(Rectangle desired, Rectangle obstacle, Rectangle screen)
        {
            obstacle.Inflate(Gap, Gap);
            return ResolveOverlap(Clamp(desired, screen), obstacle, screen);
        }

        internal static Rectangle Move(Rectangle previous, Rectangle desired, Rectangle obstacle, Rectangle screen)
        {
            obstacle.Inflate(Gap, Gap);
            previous = ResolveOverlap(Clamp(previous, screen), obstacle, screen);
            desired = Clamp(desired, screen);
            int x = desired.X, y = desired.Y;
            if (previous.Top < obstacle.Bottom && previous.Bottom > obstacle.Top)
            {
                if (previous.Right <= obstacle.Left && desired.Right > obstacle.Left)
                    x = Math.Min(x, obstacle.Left - desired.Width);
                else if (previous.Left >= obstacle.Right && desired.Left < obstacle.Right)
                    x = Math.Max(x, obstacle.Right);
            }
            if (x < obstacle.Right && x + desired.Width > obstacle.Left)
            {
                if (previous.Bottom <= obstacle.Top && desired.Bottom > obstacle.Top)
                    y = Math.Min(y, obstacle.Top - desired.Height);
                else if (previous.Top >= obstacle.Bottom && desired.Top < obstacle.Bottom)
                    y = Math.Max(y, obstacle.Bottom);
            }
            return ResolveOverlap(Clamp(new Rectangle(x, y, desired.Width, desired.Height), screen), obstacle, screen);
        }

        private static Rectangle Clamp(Rectangle bounds, Rectangle screen) => new Rectangle(
            Math.Clamp(bounds.X, screen.Left, Math.Max(screen.Left, screen.Right - bounds.Width)),
            Math.Clamp(bounds.Y, screen.Top, Math.Max(screen.Top, screen.Bottom - bounds.Height)), bounds.Width, bounds.Height);

        private static Rectangle ResolveOverlap(Rectangle desired, Rectangle obstacle, Rectangle screen)
        {
            if (!desired.Intersects(obstacle)) return desired;
            Rectangle best = desired;
            long bestDistance = long.MaxValue;
            Consider(new Rectangle(obstacle.Left - desired.Width, desired.Y, desired.Width, desired.Height));
            Consider(new Rectangle(obstacle.Right, desired.Y, desired.Width, desired.Height));
            Consider(new Rectangle(desired.X, obstacle.Top - desired.Height, desired.Width, desired.Height));
            Consider(new Rectangle(desired.X, obstacle.Bottom, desired.Width, desired.Height));
            return best;

            void Consider(Rectangle candidate)
            {
                if (!screen.Contains(candidate) || candidate.Intersects(obstacle)) return;
                long dx = candidate.X - desired.X, dy = candidate.Y - desired.Y;
                long distance = dx * dx + dy * dy;
                if (distance >= bestDistance) return;
                best = candidate;
                bestDistance = distance;
            }
        }
    }
}
