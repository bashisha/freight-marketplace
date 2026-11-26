using NetTopologySuite.Geometries;

namespace Freight.Api.Shared;

/// <summary>Geography helpers. NetTopologySuite points are (X = longitude, Y = latitude), SRID 4326.</summary>
public static class Geo
{
    public const int Srid = 4326;
    private const double EarthRadiusKm = 6371.0088;

    public static Point ToPoint(double lat, double lng)
    {
        if (lat is < -90 or > 90 || lng is < -180 or > 180)
            throw new DomainException("location_invalid", "Latitude/longitude out of range.", StatusCodes.Status422UnprocessableEntity);
        return new Point(lng, lat) { SRID = Srid };
    }

    public static double Lat(this Point p) => p.Y;
    public static double Lng(this Point p) => p.X;

    /// <summary>Great-circle (Haversine) distance in km.</summary>
    public static double DistanceKm(Point a, Point b)
    {
        static double Rad(double d) => d * Math.PI / 180;
        var dLat = Rad(b.Y - a.Y);
        var dLng = Rad(b.X - a.X);
        var h = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Cos(Rad(a.Y)) * Math.Cos(Rad(b.Y)) * Math.Sin(dLng / 2) * Math.Sin(dLng / 2);
        return 2 * EarthRadiusKm * Math.Asin(Math.Sqrt(h));
    }
}
