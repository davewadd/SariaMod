using System;
using System.IO;
using System.Text.Json;
using Microsoft.Xna.Framework;
using Terraria;

namespace SariaMod.UI
{
    internal sealed class SariaPanelPosition
    {
        private Vector2? saved;
        private Vector2 dragOffset;
        internal bool Dragging { get; private set; }

        internal Point Resolve(Point screen, Point size, Point fallback)
        {
            Vector2 position = saved ?? fallback.ToVector2();
            return new Point((int)Math.Clamp(position.X, 8, Math.Max(8, screen.X - size.X - 8)),
                (int)Math.Clamp(position.Y, 8, Math.Max(8, screen.Y - size.Y - 8)));
        }

        internal void BeginDrag(Point mouse, Point position)
        {
            dragOffset = mouse.ToVector2() - position.ToVector2();
            Dragging = true;
        }

        internal void Move(Point mouse, Point screen, Point size)
        {
            if (!Dragging) return;
            saved = mouse.ToVector2() - dragOffset;
            saved = Resolve(screen, size, Point.Zero).ToVector2();
        }

        internal void EndDrag() => Dragging = false;

        internal void Reset()
        {
            saved = null;
            Dragging = false;
        }

        internal void Load(string path)
        {
            Reset();
            if (!File.Exists(path)) return;
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (document.RootElement.TryGetProperty("X", out var x) && x.TryGetSingle(out float left)
                && document.RootElement.TryGetProperty("Y", out var y) && y.TryGetSingle(out float top)
                && float.IsFinite(left) && float.IsFinite(top))
                saved = new Vector2(left, top);
        }

        internal void Save(string path)
        {
            if (!saved.HasValue) return;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(new { saved.Value.X, saved.Value.Y }));
            File.Move(temporary, path, true);
        }
    }
}
