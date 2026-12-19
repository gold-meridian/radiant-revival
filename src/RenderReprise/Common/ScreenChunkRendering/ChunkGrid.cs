using Microsoft.Xna.Framework;

namespace RenderReprise.Common;

public readonly record struct WorldChunk(
    int Index,
    int Count,
    Vector2 Origin,
    Point ViewSize,
    Point Offset,
    Rectangle Source,
    Vector2 Zoom
);

internal readonly record struct ChunkGrid(Point Size, Point Viewport)
{
    public readonly record struct Chunk(Point Offset, Rectangle Source)
    {
        public Vector2 Destination => new(Offset.X + Source.X, Offset.Y + Source.Y);
    }

    public int Columns => (Size.X - 1) / Viewport.X + 1;

    public int Rows => (Size.Y - 1) / Viewport.Y + 1;

    public int Count => Columns * Rows;

    public Chunk this[int index]
    {
        get
        {
            var x = index % Columns * Viewport.X;
            var y = index / Columns * Viewport.Y;
            var left = int.Clamp(Size.X - Viewport.X, 0, x);
            var top = int.Clamp(Size.Y - Viewport.Y, 0, y);

            return new Chunk(
                new Point(left, top),
                new Rectangle(x - left, y - top, int.Min(Viewport.X, Size.X - x), int.Min(Viewport.Y, Size.Y - y))
            );
        }
    }
}
