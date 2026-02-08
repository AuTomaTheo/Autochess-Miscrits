using OpenTK.Mathematics;

namespace AutoChessGame.Game;

/// <summary>
/// Single tile on the board: grid coords, occupation, world position for placement.
/// </summary>
public class BoardTile
{
    public int Col { get; set; }
    public int Row { get; set; }
    public bool IsOccupied => CreatureInstanceId >= 0;
    /// <summary>Instance ID of creature on this tile, or -1 if empty.</summary>
    public int CreatureInstanceId { get; set; } = -1;

    public Vector3 WorldPosition { get; set; }
}

/// <summary>
/// 7×4 grid, tile-based placement, frontline/backline, world positions for units.
/// </summary>
public class BoardSystem
{
    public const int Cols = 7;
    public const int Rows = 4;
    /// <summary>World-space size of one tile (X and Z).</summary>
    public const float TileSize = 2f;

    /// <summary>Row 0 = backline (our back), Row 3 = frontline (closest to enemy).</summary>
    public static int FrontlineRow => Rows - 1;
    public static int BacklineRow => 0;

    private readonly BoardTile[,] _tiles = new BoardTile[Cols, Rows];

    public BoardSystem()
    {
        for (int c = 0; c < Cols; c++)
            for (int r = 0; r < Rows; r++)
                _tiles[c, r] = new BoardTile
                {
                    Col = c,
                    Row = r,
                    WorldPosition = GetTileWorldPosition(c, r)
                };
    }

    /// <summary>Vertical offset for unit placement so models sit on the tile (GLB origin often above base). Negative = lower.</summary>
    public const float UnitYOffset = -0.5f;

    /// <summary>World position for a tile (center of tile, Y=0). Grid centered on X; Z increases toward frontline.</summary>
    public static Vector3 GetTileWorldPosition(int col, int row)
    {
        float x = (col - (Cols - 1) * 0.5f) * TileSize;
        float z = row * TileSize;
        return new Vector3(x, 0f, z);
    }

    /// <summary>World position for placing a unit on a tile (same XZ as tile, Y offset so model is centered on tile).</summary>
    public static Vector3 GetUnitWorldPosition(int col, int row)
    {
        var p = GetTileWorldPosition(col, row);
        return new Vector3(p.X, p.Y + UnitYOffset, p.Z);
    }

    public BoardTile GetTile(int col, int row)
    {
        if (col < 0 || col >= Cols || row < 0 || row >= Rows)
            throw new ArgumentOutOfRangeException();
        return _tiles[col, row];
    }

    public bool IsInBounds(int col, int row) => col >= 0 && col < Cols && row >= 0 && row < Rows;

    /// <summary>True if tile is in bounds and (empty or allowReplace).</summary>
    public bool IsValidPlacement(int col, int row, bool allowReplace = false)
    {
        if (!IsInBounds(col, row)) return false;
        var t = _tiles[col, row];
        return !t.IsOccupied || allowReplace;
    }

    /// <summary>Place creature instance on tile. Returns true if placed.</summary>
    public bool PlaceCreature(int col, int row, int creatureInstanceId)
    {
        if (!IsValidPlacement(col, row, true)) return false;
        var t = _tiles[col, row];
        t.CreatureInstanceId = creatureInstanceId;
        return true;
    }

    /// <summary>Remove creature from tile (on death or sell).</summary>
    public void RemoveCreature(int col, int row)
    {
        if (!IsInBounds(col, row)) return;
        _tiles[col, row].CreatureInstanceId = -1;
    }

    /// <summary>Find tile containing this instance ID. Returns (col, row) or (-1,-1).</summary>
    public (int col, int row) FindTileByCreature(int creatureInstanceId)
    {
        for (int c = 0; c < Cols; c++)
            for (int r = 0; r < Rows; r++)
                if (_tiles[c, r].CreatureInstanceId == creatureInstanceId)
                    return (c, r);
        return (-1, -1);
    }

    /// <summary>Enumerate all tiles (for visual or iteration).</summary>
    public IEnumerable<BoardTile> AllTiles()
    {
        for (int c = 0; c < Cols; c++)
            for (int r = 0; r < Rows; r++)
                yield return _tiles[c, r];
    }

    /// <summary>Convert world XZ to tile (col, row). Returns (-1,-1) if out of bounds.</summary>
    public static (int col, int row) WorldPositionToTile(float worldX, float worldZ)
    {
        int col = (int)MathF.Round(worldX / TileSize + (Cols - 1) * 0.5f);
        int row = (int)MathF.Round(worldZ / TileSize);
        if (col < 0 || col >= Cols || row < 0 || row >= Rows)
            return (-1, -1);
        return (col, row);
    }
}
