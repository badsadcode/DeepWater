namespace DeepWater.Sim;

public readonly record struct LatLon(double Lat, double Lon);

public sealed record Port(string Code, string Name, LatLon Position, double UtcOffsetHours);

/// <summary>A route between two ports, as legs between waypoints along rough sea lanes.</summary>
public sealed record Route(string Id, string From, string To, IReadOnlyList<LatLon> Waypoints)
{
    public double DistanceNm => Geo.PathLengthNm(Waypoints);
}

/// <summary>
/// Real geography, approximate lanes. Waypoints keep the ship off the land, not inside
/// a traffic separation scheme: proper passage plans are a later job (see docs/ARCHITECTURE.md).
/// </summary>
public static class Geo
{
    public const double EarthRadiusNm = 3440.065;

    public static readonly IReadOnlyDictionary<string, Port> Ports = new[]
    {
        new Port("PLGDN", "Gdańsk", new(54.40, 18.67), 1),
        new Port("NLRTM", "Rotterdam", new(51.96, 4.05), 1),
        new Port("USNYC", "New York", new(40.67, -74.05), -5),
        new Port("SGSIN", "Singapore", new(1.26, 103.84), 8),
        new Port("CNSHA", "Shanghai", new(30.62, 122.07), 8),
        new Port("JPYOK", "Yokohama", new(35.45, 139.66), 9),
        new Port("CAVAN", "Vancouver", new(49.29, -123.11), -8),
    }.ToDictionary(p => p.Code);

    public static readonly IReadOnlyList<Route> Routes = new[]
    {
        new Route("gdansk-rotterdam", "PLGDN", "NLRTM", new LatLon[]
        {
            new(54.40, 18.67), new(54.95, 18.40), new(55.05, 15.20), new(54.45, 12.20), new(54.60, 11.10),
            new(55.10, 10.95), new(55.80, 11.05), new(56.80, 11.70), new(57.95, 10.75), new(55.50, 6.50),
            new(53.50, 4.20), new(51.96, 4.05),
        }),
        new Route("rotterdam-newyork", "NLRTM", "USNYC", new LatLon[]
        {
            new(51.96, 4.05), new(51.40, 2.00), new(51.00, 1.45), new(50.25, -1.00), new(49.80, -5.30),
            new(42.00, -50.00), new(40.45, -69.00), new(40.46, -73.83), new(40.67, -74.05),
        }),
        new Route("singapore-shanghai", "SGSIN", "CNSHA", new LatLon[]
        {
            new(1.26, 103.84), new(1.25, 104.10), new(2.50, 105.50), new(7.00, 108.50), new(11.50, 110.00),
            new(17.00, 113.00), new(22.00, 117.50), new(24.50, 119.60), new(28.00, 122.30), new(30.62, 122.07),
        }),
        new Route("yokohama-vancouver", "JPYOK", "CAVAN", new LatLon[]
        {
            new(35.45, 139.66), new(35.00, 139.90), new(48.49, -124.78), new(48.40, -123.20),
            new(48.75, -123.25), new(49.15, -123.45), new(49.29, -123.11),
        }),
    };

    /// <summary>Great-circle distance in nautical miles (haversine).</summary>
    public static double DistanceNm(LatLon a, LatLon b)
    {
        double p1 = SeaFrame.Rad(a.Lat), p2 = SeaFrame.Rad(b.Lat);
        double dp = p2 - p1, dl = SeaFrame.Rad(b.Lon - a.Lon);
        double h = Math.Sin(dp / 2) * Math.Sin(dp / 2) + Math.Cos(p1) * Math.Cos(p2) * Math.Sin(dl / 2) * Math.Sin(dl / 2);
        return 2 * EarthRadiusNm * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }

    /// <summary>Initial great-circle course from a to b, nautical radians.</summary>
    public static double InitialCourse(LatLon a, LatLon b)
    {
        double p1 = SeaFrame.Rad(a.Lat), p2 = SeaFrame.Rad(b.Lat), dl = SeaFrame.Rad(b.Lon - a.Lon);
        double y = Math.Sin(dl) * Math.Cos(p2);
        double x = Math.Cos(p1) * Math.Sin(p2) - Math.Sin(p1) * Math.Cos(p2) * Math.Cos(dl);
        return SeaFrame.WrapHeading(Math.Atan2(y, x));
    }

    public static double PathLengthNm(IReadOnlyList<LatLon> points)
    {
        double d = 0;
        for (int i = 1; i < points.Count; i++) d += DistanceNm(points[i - 1], points[i]);
        return d;
    }

    /// <summary>
    /// Index of the next waypoint: the nearest one that still lies ahead (within 90° of the heading).
    /// Simple, and right for ocean passages; a proper leg/cross-track model comes with the passage planner.
    /// </summary>
    public static int NextWaypoint(Route route, LatLon pos, double heading)
    {
        int best = route.Waypoints.Count - 1;
        double bestDist = double.MaxValue;
        for (int i = 0; i < route.Waypoints.Count; i++)
        {
            var wp = route.Waypoints[i];
            double d = DistanceNm(pos, wp);
            if (d < 0.5) continue;
            if (Math.Abs(SeaFrame.WrapDelta(InitialCourse(pos, wp) - heading)) < Math.PI / 2 && d < bestDist)
            {
                best = i;
                bestDist = d;
            }
        }
        return best;
    }

    /// <summary>Distance to go (nm): to the next waypoint, then along the remaining legs.</summary>
    public static double DistanceToGoNm(Route route, LatLon pos, int nextWaypoint)
    {
        double d = DistanceNm(pos, route.Waypoints[nextWaypoint]);
        for (int i = nextWaypoint + 1; i < route.Waypoints.Count; i++) d += DistanceNm(route.Waypoints[i - 1], route.Waypoints[i]);
        return d;
    }

    /// <summary>
    /// Local tangent plane around an origin: sea-frame metres ↔ lat/lon. The sim runs in metres;
    /// re-anchor the plane every few hundred miles to keep distortion negligible.
    /// </summary>
    public static (double East, double North) ToLocal(LatLon origin, LatLon p)
    {
        double north = SeaFrame.Rad(p.Lat - origin.Lat) * EarthRadiusNm * SeaFrame.MetresPerNauticalMile;
        double dLon = SeaFrame.WrapDelta(SeaFrame.Rad(p.Lon - origin.Lon));
        double east = dLon * Math.Cos(SeaFrame.Rad((p.Lat + origin.Lat) / 2)) * EarthRadiusNm * SeaFrame.MetresPerNauticalMile;
        return (east, north);
    }

    public static LatLon FromLocal(LatLon origin, double east, double north)
    {
        double r = EarthRadiusNm * SeaFrame.MetresPerNauticalMile;
        double lat = origin.Lat + SeaFrame.Deg(north / r);
        double lon = origin.Lon + SeaFrame.Deg(east / (r * Math.Cos(SeaFrame.Rad((lat + origin.Lat) / 2))));
        if (lon > 180) lon -= 360;
        if (lon < -180) lon += 360;
        return new LatLon(lat, lon);
    }
}
