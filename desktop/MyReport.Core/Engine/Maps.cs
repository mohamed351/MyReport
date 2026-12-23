using System.Globalization;
using MyReport.Model;

namespace MyReport.Engine;

/// <summary>A marker: where (degrees) and its label.</summary>
public sealed record MapPoint(double Lat, double Lng, string Label);

/// <summary>One 256-px tile at its position inside the map box (may stick out; clip to the box).</summary>
public sealed record MapTile(string Url, double Left, double Top, double Size);

/// <summary>A marker's centre inside the map box.</summary>
public sealed record MapMarker(double X, double Y, string Label);

public sealed record MapLayout(int Zoom, List<MapTile> Tiles, List<MapMarker> Markers);

/// <summary>
/// Street maps on Web Mercator tiles (OpenStreetMap and compatible servers), the same math as engine/map.ts:
/// fit the markers into the box, list the tiles that cover it, place the markers.
/// </summary>
public static class Maps
{
    public const string DefaultTileUrl = "https://tile.openstreetmap.org/{z}/{x}/{y}.png";
    public const string DefaultAttribution = "© OpenStreetMap contributors";
    private const double TileSize = 256;
    private const double MaxLat = 85.05112878;

    /// <summary>The markers of <paramref name="rows"/>: rows without a valid latitude/longitude are skipped.</summary>
    public static List<MapPoint> Points(MapSpec spec, IReadOnlyList<Row> rows, EvalContext ctx)
    {
        var list = new List<MapPoint>();
        if (spec.LatField == "" || spec.LngField == "") return list;
        foreach (var row in rows)
        {
            var lat = Num(Expressions.GetPath(row, spec.LatField));
            var lng = Num(Expressions.GetPath(row, spec.LngField));
            if (lat is not { } a || lng is not { } b || Math.Abs(a) > 90 || Math.Abs(b) > 180) continue;
            var label = spec.Label.Trim() == "" ? "" : Expressions.Render(spec.Label, ctx with { Row = row }, Formatter.None);
            list.Add(new MapPoint(a, b, label));
        }
        return list;
    }

    private static double? Num(object? v) => v switch
    {
        null => null,
        double d => double.IsFinite(d) ? d : null,
        int i => i,
        long l => l,
        decimal m => (double)m,
        float f => f,
        string s when double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) => d,
        _ => null,
    };

    /// <summary>World position in 0..1 (x east, y south).</summary>
    public static (double X, double Y) Project(double lat, double lng)
    {
        var phi = Math.Clamp(lat, -MaxLat, MaxLat) * Math.PI / 180;
        return ((lng + 180) / 360, 0.5 - Math.Log(Math.Tan(Math.PI / 4 + phi / 2)) / (2 * Math.PI));
    }

    /// <summary>Zoom, tiles and marker positions for a <paramref name="w"/> × <paramref name="h"/> box.</summary>
    public static MapLayout Layout(MapSpec spec, IReadOnlyList<MapPoint> points, double w, double h)
    {
        var pad = Math.Max(8, spec.MarkerSize) + 6;
        int zoom;
        double cx, cy; // centre, world 0..1
        if (points.Count == 0)
        {
            zoom = spec.Zoom > 0 ? spec.Zoom : 1;
            (cx, cy) = (0.5, 0.5);
        }
        else
        {
            var ps = points.Select(p => Project(p.Lat, p.Lng)).ToList();
            double minX = ps.Min(p => p.X), maxX = ps.Max(p => p.X), minY = ps.Min(p => p.Y), maxY = ps.Max(p => p.Y);
            (cx, cy) = ((minX + maxX) / 2, (minY + maxY) / 2);
            if (spec.Zoom > 0) zoom = spec.Zoom;
            else
            {
                // the closest zoom at which every marker fits inside the padded box
                var maxZ = Math.Clamp(spec.MaxZoom, 1, 19);
                zoom = 0;
                for (var z = maxZ; z >= 0; z--)
                {
                    var world = TileSize * Math.Pow(2, z);
                    if ((maxX - minX) * world <= Math.Max(1, w - 2 * pad) && (maxY - minY) * world <= Math.Max(1, h - 2 * pad)) { zoom = z; break; }
                }
            }
        }
        zoom = Math.Clamp(zoom, 0, 19);
        var size = TileSize * Math.Pow(2, zoom);
        var originX = cx * size - w / 2;
        var originY = cy * size - h / 2;

        var tiles = new List<MapTile>();
        var n = 1 << zoom;
        var url = string.IsNullOrWhiteSpace(spec.TileUrl) ? DefaultTileUrl : spec.TileUrl.Trim();
        for (var ty = (int)Math.Floor(originY / TileSize); ty * TileSize < originY + h; ty++)
        {
            if (ty < 0 || ty >= n) continue;
            for (var tx = (int)Math.Floor(originX / TileSize); tx * TileSize < originX + w; tx++)
            {
                var wx = ((tx % n) + n) % n; // the world repeats east-west
                tiles.Add(new MapTile(TileUrl(url, zoom, wx, ty), tx * TileSize - originX, ty * TileSize - originY, TileSize));
            }
        }
        var markers = points.Select(p =>
        {
            var (x, y) = Project(p.Lat, p.Lng);
            return new MapMarker(x * size - originX, y * size - originY, p.Label);
        }).ToList();
        return new MapLayout(zoom, tiles, markers);
    }

    public static string TileUrl(string template, int z, int x, int y) => template
        .Replace("{z}", z.ToString(CultureInfo.InvariantCulture))
        .Replace("{x}", x.ToString(CultureInfo.InvariantCulture))
        .Replace("{y}", y.ToString(CultureInfo.InvariantCulture))
        .Replace("{s}", "abc"[(x + y) % 3].ToString());
}
