namespace AiMouseDictation.Core.Mouse;

/// <summary>
/// The grid of the quick menu: eight squares in a row. A cell is so many squares wide and so many high (a standard cell
/// is two by one). The cells take their places one after another, each in the first free place where it fits — in the order
/// of the list, from left to right and from top to bottom.
/// </summary>
public static class TileGrid
{
    public const int Columns = 8, MinWidth = 1, MaxWidth = 8, MinHeight = 1, MaxHeight = 3;
    public const double Unit = 62, Gap = 8;
    /// <summary>More cells than the menu can hold are not placed (the menu would not fit on the screen).</summary>
    public const int MaxCells = 48;

    /// <summary>Where a cell stands: its column and row of the grid, and its size in squares.</summary>
    public sealed record Placement(int Column, int Row, int Width, int Height);

    public static int ClampWidth(int width) => Math.Clamp(width, MinWidth, MaxWidth);
    public static int ClampHeight(int height) => Math.Clamp(height, MinHeight, MaxHeight);

    /// <summary>The width (or height) of so many squares in the units of the menu.</summary>
    public static double SizeOf(int squares) => Math.Max(1, squares) * Unit + (Math.Max(1, squares) - 1) * Gap;

    /// <summary>Places the cells (width × height in squares; a size out of the grid's bounds is brought back into them).</summary>
    public static List<Placement> Place(IReadOnlyList<(int Width, int Height)> cells)
    {
        var taken = new HashSet<(int Row, int Column)>();
        var result = new List<Placement>(cells.Count);
        foreach (var (rawWidth, rawHeight) in cells.Take(MaxCells))
        {
            var width = ClampWidth(rawWidth);
            var height = ClampHeight(rawHeight);
            for (var row = 0; ; row++)
            {
                var column = 0;
                while (column + width <= Columns && Occupied(taken, column, row, width, height))
                    column++;
                if (column + width > Columns)
                    continue;                           // no room in this row: the next one
                for (var r = 0; r < height; r++)
                    for (var c = 0; c < width; c++)
                        taken.Add((row + r, column + c));
                result.Add(new Placement(column, row, width, height));
                break;
            }
        }
        return result;
    }

    private static bool Occupied(HashSet<(int Row, int Column)> taken, int column, int row, int width, int height)
    {
        for (var r = 0; r < height; r++)
            for (var c = 0; c < width; c++)
                if (taken.Contains((row + r, column + c)))
                    return true;
        return false;
    }
}
