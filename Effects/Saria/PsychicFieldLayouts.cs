using System;
using Microsoft.Xna.Framework;

namespace SariaMod.Items.Strange
{
    internal readonly struct PsychicFieldLayout
    {
        internal readonly float Rotation, Phase;
        internal readonly Vector2 Stretch;
        internal readonly int IncomingPair;
        internal PsychicFieldLayout(float rotation, float phase, Vector2 stretch, int incomingPair)
        { Rotation = rotation; Phase = phase; Stretch = stretch; IncomingPair = incomingPair; }

        internal Vector2 Transform(Vector2 point)
        {
            point *= Stretch;
            float c = MathF.Cos(Rotation), s = MathF.Sin(Rotation);
            return new Vector2(point.X * c - point.Y * s, point.X * s + point.Y * c);
        }

        internal static PsychicFieldLayout For(byte layout) => layout switch
        {
            1 => new(.78f, 1.35f, new Vector2(.82f, 1.08f), 2),
            2 => new(.12f, 2.7f, new Vector2(-1.08f, .82f), 0),
            3 => new(-.84f, 4.05f, new Vector2(.88f, .88f), 2),
            4 => new(2.12f, 5.4f, new Vector2(1.02f, .94f), 1),
            _ => new(0f, 0f, Vector2.One, 0)
        };
    }
}
