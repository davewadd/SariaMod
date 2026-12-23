using Microsoft.Xna.Framework;

namespace SariaMod
{
    internal enum DashDirection : byte { None, Left, Right, Up, Down }
    // Gliding is the end of a dash: it cannot be steered any more and slows down.
    internal enum DashPhase : byte { None, Dashing, Gliding, Crashed }

    /// <summary>
    /// Turns the held direction keys into the one direction of Saria's electric dash:
    /// the key pressed last wins, and letting go of it returns to the newest one still held.
    /// </summary>
    internal sealed class SariaElectricDashInput
    {
        private const int DoubleTapTicks = 15;

        // When each held direction was pressed, 0 while it is up.
        private readonly int[] pressedAt = new int[5];
        private int presses;
        private DashDirection lastTap;
        private int lastTapAge;

        internal DashDirection Newest { get; private set; }
        internal DashDirection DoubleTapped { get; private set; }

        internal void Update(bool left, bool right, bool up, bool down)
        {
            DoubleTapped = DashDirection.None;
            lastTapAge++;
            Read(DashDirection.Left, left);
            Read(DashDirection.Right, right);
            Read(DashDirection.Up, up);
            Read(DashDirection.Down, down);

            Newest = DashDirection.None;
            for (int i = 1; i < pressedAt.Length; i++)
                if (pressedAt[i] > pressedAt[(int)Newest]) Newest = (DashDirection)i;
            if (Newest == DashDirection.None) presses = 0;
        }

        private void Read(DashDirection direction, bool held)
        {
            ref int pressed = ref pressedAt[(int)direction];
            if (!held)
            {
                pressed = 0;
                return;
            }
            if (pressed != 0) return;

            pressed = ++presses;
            bool isSecondTap = lastTap == direction && lastTapAge <= DoubleTapTicks;
            if (isSecondTap) DoubleTapped = direction;
            lastTap = isSecondTap ? DashDirection.None : direction;
            lastTapAge = 0;
        }

        internal static Vector2 VectorOf(DashDirection direction) => direction switch
        {
            DashDirection.Left => -Vector2.UnitX,
            DashDirection.Right => Vector2.UnitX,
            DashDirection.Up => -Vector2.UnitY,
            DashDirection.Down => Vector2.UnitY,
            _ => Vector2.Zero,
        };

        internal static bool AreOpposite(DashDirection a, DashDirection b)
            => a != DashDirection.None && VectorOf(a) == -VectorOf(b);
    }
}
