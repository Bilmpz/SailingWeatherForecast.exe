using System.Globalization;
using System.Text.Json;

namespace Sejlvejr.Core;

public static class Geo
{
    private const double EarthRadiusKm = 6371.0088;
    private const double KmPerDegreeLat = 111.195;

    private static double ToRad(double degrees) => degrees * Math.PI / 180;

    /// <summary>Great-circle distance in kilometres between two WGS84 points.</summary>
    public static double HaversineKm(double lat1, double lon1, double lat2, double lon2)
    {
        var dLat = ToRad(lat2 - lat1);
        var dLon = ToRad(lon2 - lon1);
        var a = Math.Pow(Math.Sin(dLat / 2), 2) + Math.Cos(ToRad(lat1)) * Math.Cos(ToRad(lat2)) * Math.Pow(Math.Sin(dLon / 2), 2);
        return 2 * EarthRadiusKm * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    /// <summary>Four positions <paramref name="km"/> north, east, south and west of a point.</summary>
    public static IReadOnlyList<(double Lat, double Lon)> RingAround(double lat, double lon, double km)
    {
        var dLat = km / KmPerDegreeLat;
        var dLon = km / (KmPerDegreeLat * Math.Cos(ToRad(lat)));
        return new[] { (lat + dLat, lon), (lat, lon + dLon), (lat - dLat, lon), (lat, lon - dLon) };
    }

    /// <summary>"west,south,east,north" for a box reaching <paramref name="km"/> in every direction.</summary>
    public static string Bbox(double lat, double lon, double km)
    {
        var dLat = km / KmPerDegreeLat;
        var dLon = km / (KmPerDegreeLat * Math.Max(0.2, Math.Cos(ToRad(lat))));
        return string.Join(",", new[] { lon - dLon, lat - dLat, lon + dLon, lat + dLat }
            .Select(v => v.ToString("F4", CultureInfo.InvariantCulture)));
    }

    /// <summary>WKT polygon for the same box. Longitude comes first.</summary>
    public static string BoxWkt(double lat, double lon, double km)
    {
        var parts = Bbox(lat, lon, km).Split(',');
        var (w, s, e, n) = (parts[0], parts[1], parts[2], parts[3]);
        return $"POLYGON(({w} {s}, {e} {s}, {e} {n}, {w} {n}, {w} {s}))";
    }

    public static bool TryPosition(JsonElement element, out double lon, out double lat)
    {
        lon = 0;
        lat = 0;
        if (element.ValueKind != JsonValueKind.Array || element.GetArrayLength() < 2) return false;
        var first = element[0];
        var second = element[1];
        if (first.ValueKind != JsonValueKind.Number || second.ValueKind != JsonValueKind.Number) return false;
        lon = first.GetDouble();
        lat = second.GetDouble();
        return double.IsFinite(lon) && double.IsFinite(lat);
    }

    /// <summary>
    /// Distance in km from a point to a GeoJSON geometry, feature or feature collection: zero inside a polygon,
    /// otherwise the distance to the nearest point, line or edge. Null if there is no geometry.
    /// </summary>
    public static double? DistanceToGeoJson(JsonElement geo, double lat, double lon)
    {
        if (geo.ValueKind != JsonValueKind.Object) return null;
        var type = geo.Str("type");
        if (type == "FeatureCollection") return Nearest(geo.Arr("features"), lat, lon);
        if (type == "Feature") return geo.TryProp("geometry", out var geometry) ? DistanceToGeoJson(geometry, lat, lon) : null;
        if (type == "GeometryCollection") return Nearest(geo.Arr("geometries"), lat, lon);
        if (!geo.TryProp("coordinates", out var coordinates)) return null;

        if (type == "Polygon" && coordinates.ValueKind == JsonValueKind.Array && coordinates.GetArrayLength() > 0 &&
            RingContains(coordinates[0], lat, lon))
        {
            return 0;
        }
        if (type == "MultiPolygon" && coordinates.ValueKind == JsonValueKind.Array)
        {
            foreach (var polygon in coordinates.EnumerateArray())
            {
                if (polygon.ValueKind == JsonValueKind.Array && polygon.GetArrayLength() > 0 && RingContains(polygon[0], lat, lon)) return 0;
            }
        }

        var paths = new List<List<(double Lon, double Lat)>>();
        CollectPaths(coordinates, type == "MultiPoint", paths);
        return paths.Count == 0 ? null : paths.Min(path => DistanceToPath(path, lat, lon));
    }

    private static double? Nearest(IEnumerable<JsonElement> parts, double lat, double lon)
    {
        double? best = null;
        foreach (var part in parts)
        {
            if (DistanceToGeoJson(part, lat, lon) is double distance && (best is null || distance < best)) best = distance;
        }
        return best;
    }

    private static void CollectPaths(JsonElement coordinates, bool separatePoints, List<List<(double Lon, double Lat)>> into)
    {
        if (TryPosition(coordinates, out var lon, out var lat))
        {
            into.Add(new List<(double, double)> { (lon, lat) });
            return;
        }
        if (coordinates.ValueKind != JsonValueKind.Array || coordinates.GetArrayLength() == 0) return;

        var positions = new List<(double Lon, double Lat)>();
        var allPositions = true;
        foreach (var item in coordinates.EnumerateArray())
        {
            if (TryPosition(item, out var pLon, out var pLat)) positions.Add((pLon, pLat));
            else
            {
                allPositions = false;
                break;
            }
        }
        if (allPositions)
        {
            if (separatePoints) into.AddRange(positions.Select(p => new List<(double, double)> { p }));
            else into.Add(positions);
            return;
        }
        foreach (var item in coordinates.EnumerateArray()) CollectPaths(item, separatePoints, into);
    }

    /// <summary>Distance to the nearest spot on a path's segments, in a flat projection around the point.</summary>
    private static double DistanceToPath(List<(double Lon, double Lat)> path, double lat, double lon)
    {
        var scale = Math.Cos(ToRad(lat)) * KmPerDegreeLat;
        var xy = path.Select(p => ((p.Lon - lon) * scale, (p.Lat - lat) * KmPerDegreeLat)).ToList();
        var best = xy.Min(p => Math.Sqrt(p.Item1 * p.Item1 + p.Item2 * p.Item2));
        for (var i = 1; i < xy.Count; i++)
        {
            var (ax, ay) = xy[i - 1];
            var (bx, by) = xy[i];
            var lengthSquared = (bx - ax) * (bx - ax) + (by - ay) * (by - ay);
            if (lengthSquared == 0) continue;
            var t = Math.Clamp(-(ax * (bx - ax) + ay * (by - ay)) / lengthSquared, 0, 1);
            var px = ax + t * (bx - ax);
            var py = ay + t * (by - ay);
            best = Math.Min(best, Math.Sqrt(px * px + py * py));
        }
        return best;
    }

    private static bool RingContains(JsonElement ring, double lat, double lon)
    {
        if (ring.ValueKind != JsonValueKind.Array) return false;
        var points = ring.EnumerateArray()
            .Select(p => TryPosition(p, out var x, out var y) ? (Ok: true, Lon: x, Lat: y) : (Ok: false, Lon: 0d, Lat: 0d))
            .Where(p => p.Ok)
            .ToList();
        var inside = false;
        for (int i = 0, j = points.Count - 1; i < points.Count; j = i++)
        {
            var a = points[i];
            var b = points[j];
            if ((a.Lat > lat) != (b.Lat > lat) && lon < (b.Lon - a.Lon) * (lat - a.Lat) / (b.Lat - a.Lat) + a.Lon) inside = !inside;
        }
        return inside;
    }
}
