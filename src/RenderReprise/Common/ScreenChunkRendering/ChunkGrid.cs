using Microsoft.Xna.Framework;

namespace RenderReprise.Common;

internal readonly record struct ChunkGrid(Point Extent, Point Viewport)
{
    public readonly record struct Chunk(Point Offset, Rectangle Source)
    {
        public Vector2 Destination => new(Offset.X + Source.X, Offset.Y + Source.Y);
    }

    public int Columns => (Extent.X - 1) / Viewport.X + 1;

    public int Rows => (Extent.Y - 1) / Viewport.Y + 1;

    public int Count => Columns * Rows;

    public Chunk this[int index]
    {
        get
        {
            var x = index % Columns * Viewport.X;
            var y = index / Columns * Viewport.Y;
            var left = int.Clamp(Extent.X - Viewport.X, 0, x);
            var top = int.Clamp(Extent.Y - Viewport.Y, 0, y);

            return new Chunk(
                new Point(left, top),
                new Rectangle(x - left, y - top, int.Min(Viewport.X, Extent.X - x), int.Min(Viewport.Y, Extent.Y - y))
            );
        }
    }
}
