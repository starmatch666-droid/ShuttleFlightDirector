using System;

namespace ShuttleFlightDirector
{
    public struct GeoPoint
    {
        public double Lat;
        public double Lon;

        public GeoPoint(double lat, double lon)
        {
            Lat = lat;
            Lon = lon;
        }
    }

    public struct RunwaySpec
    {
        public string Name;          // "09" or "27"
        public string Label;         // "KSC 09" or "KSC 27"
        public GeoPoint Threshold;
        public GeoPoint FarEnd;
        public double HeadingDeg;
        public double AltitudeM;
        public double LengthM;
        public double AimOffsetM;
        public double PlanetRadiusM;
    }

    public static class NavMath
    {
        public const double Deg2Rad = Math.PI / 180.0;
        public const double Rad2Deg = 180.0 / Math.PI;

        // Glideslope geometry matching the OV-100 shuttle profile
        public const double EntryGateOffsetM = 18000.0;
        public const double OuterSlopeDeg = 14.0;
        public const double InnerSlopeDeg = 3.0;
        public const double PreFlareAltM = 650.0;
        public const double FlareAltM = 55.0;
        public const double TargetTouchdownSinkMs = 1.6;
        public const double RefLandingSpeedMs = 107.0;
        public const double DefaultGearCgHeightM = 3.5;

        // JNSQ 2.7x Kerbin KSC Runway (verified from GameData/JNSQ/JNSQ_Configs/MechJeb2.cfg)
        private static readonly GeoPoint JnsqRwy09Start = new GeoPoint(0.01779, -91.84733);
        private static readonly GeoPoint JnsqRwy09End = new GeoPoint(0.01779, -91.75900);
        private const double JnsqRunwayAlt = 318.0;

        // Stock Kerbin KSC Runway fallback
        private static readonly GeoPoint StockRwy09Start = new GeoPoint(-0.04855, -74.72634);
        private static readonly GeoPoint StockRwy09End = new GeoPoint(-0.05023, -74.49070);
        private const double StockRunwayAlt = 70.0;

        public static double Wrap180(double deg)
        {
            return deg - 360.0 * Math.Floor((deg + 180.0) / 360.0);
        }

        public static double Wrap360(double deg)
        {
            double r = deg % 360.0;
            return r < 0.0 ? r + 360.0 : r;
        }

        public static double Clamp(double val, double min, double max)
        {
            if (val < min) return min;
            if (val > max) return max;
            return val;
        }

        public static double DistanceM(GeoPoint a, GeoPoint b, double radiusM)
        {
            double dLat = (b.Lat - a.Lat) * Deg2Rad;
            double dLon = (b.Lon - a.Lon) * Deg2Rad;
            double sinLat = Math.Sin(dLat * 0.5);
            double sinLon = Math.Sin(dLon * 0.5);
            double h = sinLat * sinLat
                + Math.Cos(a.Lat * Deg2Rad) * Math.Cos(b.Lat * Deg2Rad) * sinLon * sinLon;
            h = Clamp(h, 0.0, 1.0);
            return 2.0 * radiusM * Math.Asin(Math.Sqrt(h));
        }

        public static double BearingDeg(GeoPoint a, GeoPoint b)
        {
            double phi1 = a.Lat * Deg2Rad;
            double phi2 = b.Lat * Deg2Rad;
            double dLon = (b.Lon - a.Lon) * Deg2Rad;
            double y = Math.Sin(dLon) * Math.Cos(phi2);
            double x = Math.Cos(phi1) * Math.Sin(phi2)
                - Math.Sin(phi1) * Math.Cos(phi2) * Math.Cos(dLon);
            return Wrap360(Math.Atan2(y, x) * Rad2Deg);
        }

        public static GeoPoint Destination(GeoPoint origin, double bearingDeg, double meters, double radiusM)
        {
            double angDist = meters / radiusM;
            double az = bearingDeg * Deg2Rad;
            double phi1 = origin.Lat * Deg2Rad;
            double lam1 = origin.Lon * Deg2Rad;

            double sinPhi2 = Clamp(Math.Sin(phi1) * Math.Cos(angDist)
                + Math.Cos(phi1) * Math.Sin(angDist) * Math.Cos(az), -1.0, 1.0);
            double phi2 = Math.Asin(sinPhi2);
            double y = Math.Sin(az) * Math.Sin(angDist) * Math.Cos(phi1);
            double x = Math.Cos(angDist) - Math.Sin(phi1) * sinPhi2;
            double lam2 = lam1 + Math.Atan2(y, x);
            return new GeoPoint(phi2 * Rad2Deg, Wrap180(lam2 * Rad2Deg));
        }

        /// <summary>
        /// Projects point onto runway frame:
        /// stationM > 0 means past threshold along runway heading.
        /// crossTrackM > 0 means right of runway centerline.
        /// </summary>
        public static void ProjectToRunway(RunwaySpec rwy, GeoPoint point, out double stationM, out double crossTrackM)
        {
            double d = DistanceM(rwy.Threshold, point, rwy.PlanetRadiusM) / rwy.PlanetRadiusM;
            double da = (BearingDeg(rwy.Threshold, point) - rwy.HeadingDeg) * Deg2Rad;
            stationM = rwy.PlanetRadiusM * Math.Atan2(Math.Sin(d) * Math.Cos(da), Math.Cos(d));
            crossTrackM = rwy.PlanetRadiusM * Math.Asin(Clamp(Math.Sin(d) * Math.Sin(da), -1.0, 1.0));
        }

        public static RunwaySpec GetRunway(CelestialBody body, string rwyName)
        {
            double radius = body != null ? body.Radius : 1600000.0;
            bool isStock = radius < 900000.0;
            GeoPoint east = isStock ? StockRwy09Start : JnsqRwy09Start;
            GeoPoint west = isStock ? StockRwy09End : JnsqRwy09End;
            double alt = isStock ? StockRunwayAlt : JnsqRunwayAlt;
            double len = DistanceM(east, west, radius);

            if (rwyName == "27")
            {
                return new RunwaySpec
                {
                    Name = "27",
                    Label = "KSC 27",
                    Threshold = west,
                    FarEnd = east,
                    HeadingDeg = 270.0,
                    AltitudeM = alt,
                    LengthM = len,
                    AimOffsetM = 200.0,
                    PlanetRadiusM = radius
                };
            }

            return new RunwaySpec
            {
                Name = "09",
                Label = "KSC 09",
                Threshold = east,
                FarEnd = west,
                HeadingDeg = 90.0,
                AltitudeM = alt,
                LengthM = len,
                AimOffsetM = 200.0,
                PlanetRadiusM = radius
            };
        }

        public static string AutoSelectRunway(CelestialBody body, GeoPoint here, double courseDeg)
        {
            RunwaySpec r09 = GetRunway(body, "09");
            ProjectToRunway(r09, here, out double station, out _);
            double dist = DistanceM(here, r09.Threshold, r09.PlanetRadiusM);
            double side = Clamp((r09.LengthM * 0.5 - station) / 15000.0, -1.0, 1.0);
            double t = Clamp(dist / 200000.0, 0.0, 1.0);
            double wt = 0.9 + (0.35 - 0.9) * t;
            return Math.Cos((courseDeg - 90.0) * Deg2Rad) + wt * side >= 0.0 ? "09" : "27";
        }

        /// <summary>
        /// Computes target glideslope wheel-contact height and slope angle at remaining distance to aim point.
        /// </summary>
        public static void GlideslopeReference(double remainToAimM, out double refHeightM, out double refSlopeDeg)
        {
            double innerGrad = Math.Tan(InnerSlopeDeg * Deg2Rad);
            double outerGrad = Math.Tan(OuterSlopeDeg * Deg2Rad);
            double endGrad = TargetTouchdownSinkMs / RefLandingSpeedMs;
            double roundLen = 2.0 * FlareAltM / (innerGrad + endGrad);
            const double flatLen = 200.0;
            double knee = roundLen + flatLen;
            double kneeH = FlareAltM + flatLen * innerGrad;
            double span = 2.0 * (PreFlareAltM - kneeH) / (innerGrad + outerGrad);
            double s = Math.Max(0.0, remainToAimM);

            if (s < roundLen)
            {
                double m = endGrad + (innerGrad - endGrad) * Clamp(s / roundLen, 0.0, 1.0);
                refHeightM = s * (endGrad + m) * 0.5;
                refSlopeDeg = Math.Atan(m) * Rad2Deg;
                return;
            }
            if (s < knee)
            {
                refHeightM = FlareAltM + (s - roundLen) * innerGrad;
                refSlopeDeg = InnerSlopeDeg;
                return;
            }
            if (s < knee + span)
            {
                double m = innerGrad + (outerGrad - innerGrad) * Clamp((s - knee) / span, 0.0, 1.0);
                refHeightM = kneeH + (s - knee) * (innerGrad + m) * 0.5;
                refSlopeDeg = Math.Atan(m) * Rad2Deg;
                return;
            }

            refHeightM = PreFlareAltM + (s - knee - span) * outerGrad;
            refSlopeDeg = OuterSlopeDeg;
        }

        public static double InterceptHeading(RunwaySpec rwy, GeoPoint here, double stationM, double crossTrackM, double airspeedMs, bool onFinal)
        {
            if (onFinal)
            {
                double look = Math.Max(350.0, airspeedMs * 6.0);
                double cap = Math.Abs(crossTrackM) > 1500.0 ? 30.0 : 20.0;
                return Wrap360(rwy.HeadingDeg - Clamp(Math.Atan2(crossTrackM, look) * Rad2Deg, -cap, cap));
            }

            double aimLook = Clamp(airspeedMs * 18.0, 3000.0, 12000.0);
            double captureStation = Clamp(stationM + aimLook, -EntryGateOffsetM, rwy.AimOffsetM);
            GeoPoint capture = Destination(rwy.Threshold, rwy.HeadingDeg, captureStation, rwy.PlanetRadiusM);
            return BearingDeg(here, capture);
        }

        public static double ScheduledEntryAoA(double airspeedMs)
        {
            if (airspeedMs > 1800.0) return 39.0;
            if (airspeedMs > 1200.0) return 30.0 + (39.0 - 30.0) * (airspeedMs - 1200.0) / 600.0;
            if (airspeedMs > 750.0) return 22.0 + (30.0 - 22.0) * (airspeedMs - 750.0) / 450.0;
            if (airspeedMs > 420.0) return 14.0 + (22.0 - 14.0) * (airspeedMs - 420.0) / 330.0;
            return 10.0 + (14.0 - 10.0) * Clamp((airspeedMs - 250.0) / 170.0, 0.0, 1.0);
        }
    }
}
