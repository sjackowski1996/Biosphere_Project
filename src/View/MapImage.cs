using Biosphere.Sim;
using Godot;

namespace Biosphere.View;

/// <summary>
/// Turns a <see cref="WorldMap"/> into a one-pixel-per-tile image. The game
/// draws it scaled up through the terrain shader; the new-game screen shows it
/// directly as the preview. Alpha below 1 marks an ore tile for the shader.
/// </summary>
public static class MapImage
{
    public const float OreAlpha = 0.6f;

    public static Image Build(WorldMap map, bool markers)
    {
        var data = new byte[map.Count * 4];
        for (int i = 0; i < map.Count; i++) Write(map, i, data, markers);
        var img = Image.CreateFromData(map.W, map.H, false, Image.Format.Rgba8, data);

        if (markers)
        {
            foreach (var h in map.Hives)
                for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++)
                    if (map.InBounds(h.X + dx, h.Y + dy) && dx * dx + dy * dy <= 5)
                        img.SetPixel(h.X + dx, h.Y + dy, Palette.Hive);
            foreach (var spot in map.WeakSpots)
                for (int dy = -3; dy <= 3; dy++)
                for (int dx = -3; dx <= 3; dx++)
                {
                    int x = (int)spot.CenterX + dx, y = (int)spot.CenterY + dy;
                    if (map.InBounds(x, y) && dx * dx + dy * dy <= 9) img.SetPixel(x, y, Palette.WeakSpot);
                }
            int cx = (int)map.CenterX, cy = (int)map.CenterY;
            for (int dy = -2; dy <= 2; dy++)
            for (int dx = -2; dx <= 2; dx++)
                img.SetPixel(cx + dx, cy + dy, Colors.White);
        }
        return img;
    }

    public static Color TileColor(WorldMap map, int i, bool markers)
    {
        Color c;
        bool ore = map.Deposit[i] != Deposit.None;
        c = ore ? Palette.DepositColor(map.Deposit[i]) : map.Fertile[i] ? Palette.Fertile : Palette.TerrainColor(map.Terrain[i]);

        if (!map.InDome[i])
        {
            // Outside the dome: colder and darker.
            c = c.Lerp(new Color(0.08f, 0.10f, 0.16f), 0.45f);
        }
        byte ring = map.Ring[i];
        if (markers && ring != WorldMap.RingNone)
            c = ring == WorldMap.RingSolid ? Palette.Shield : Palette.WeakSpot;

        c.A = ore && !markers ? OreAlpha : 1f;
        return c;
    }

    private static void Write(WorldMap map, int i, byte[] data, bool markers)
    {
        var c = TileColor(map, i, markers);
        data[i * 4 + 0] = (byte)(c.R * 255);
        data[i * 4 + 1] = (byte)(c.G * 255);
        data[i * 4 + 2] = (byte)(c.B * 255);
        data[i * 4 + 3] = (byte)(c.A * 255);
    }
}
