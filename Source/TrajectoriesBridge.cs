using System;
using System.Reflection;
using UnityEngine;

namespace ShuttleFlightDirector
{
    public struct TrajectoriesSnapshot
    {
        public bool Available;
        public bool HasImpact;
        public bool IsRetrograde;
        public bool IsPrograde;
        public GeoPoint ImpactPos;
        public double TimeToImpactS;
        public double DownrangeErrM; // + = overshooting beyond aim point
        public double CrossrangeErrM; // + = right of centerline
        public double DownrangeRateMs; // + = creeping forward (overshoot growing)
    }

    public sealed class TrajectoriesBridge
    {
        private bool initialized;
        private bool available;
        private MethodInfo getImpactMethod;
        private MethodInfo getTimeTillImpactMethod;
        private PropertyInfo retrogradeProp;
        private PropertyInfo progradeProp;

        private bool hasPrevFix;
        private double prevUt = -1.0;
        private double filteredDx;
        private double filteredDy;
        private double filteredDxDot;
        private string prevRwyName = "";
        private double prevGateOffset = -1.0;

        private void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;

            try
            {
                Type apiType = null;
                foreach (var loaded in AssemblyLoader.loadedAssemblies)
                {
                    if (loaded?.assembly == null) continue;
                    apiType = loaded.assembly.GetType("Trajectories.API", false);
                    if (apiType != null) break;
                }

                if (apiType == null)
                {
                    available = false;
                    return;
                }

                const BindingFlags flags = BindingFlags.Public | BindingFlags.Static;
                getImpactMethod = apiType.GetMethod("GetImpactPosition", flags);
                getTimeTillImpactMethod = apiType.GetMethod("GetTimeTillImpact", flags);
                retrogradeProp = apiType.GetProperty("RetrogradeEntry", flags);
                progradeProp = apiType.GetProperty("ProgradeEntry", flags);

                available = getImpactMethod != null;
                if (available)
                {
                    Debug.Log("[ShuttleFlightDirector] Connected to Trajectories.API (read-only).");
                }
            }
            catch (Exception ex)
            {
                available = false;
                Debug.LogWarning("[ShuttleFlightDirector] Trajectories reflection failed: " + ex.Message);
            }
        }

        public TrajectoriesSnapshot Sample(CelestialBody body, RunwaySpec rwy, double gateOffsetM, double ut)
        {
            EnsureInitialized();
            var snap = new TrajectoriesSnapshot { Available = available };
            if (!available || body == null) return snap;

            try
            {
                if (retrogradeProp != null && retrogradeProp.GetValue(null, null) is bool retro)
                {
                    snap.IsRetrograde = retro;
                }
                if (progradeProp != null && progradeProp.GetValue(null, null) is bool pro)
                {
                    snap.IsPrograde = pro;
                }

                object impactObj = getImpactMethod?.Invoke(null, null);
                if (impactObj == null)
                {
                    hasPrevFix = false;
                    return snap;
                }

                Vector3 relPos;
                if (impactObj is Vector3 v3)
                    relPos = v3;
                else
                    return snap;

                // Validate magnitude (must sit roughly on the body's surface)
                double mag = relPos.magnitude;
                if (double.IsNaN(mag) || double.IsInfinity(mag) || mag < body.Radius * 0.5 || mag > body.Radius * 1.5)
                {
                    hasPrevFix = false;
                    return snap;
                }

                Vector3d worldPos = body.position + (Vector3d)relPos;
                double lat = body.GetLatitude(worldPos);
                double lon = NavMath.Wrap180(body.GetLongitude(worldPos));
                if (double.IsNaN(lat) || double.IsNaN(lon))
                {
                    hasPrevFix = false;
                    return snap;
                }

                snap.HasImpact = true;
                snap.ImpactPos = new GeoPoint(lat, lon);

                if (getTimeTillImpactMethod != null)
                {
                    object tObj = getTimeTillImpactMethod.Invoke(null, null);
                    if (tObj is double td && !double.IsNaN(td))
                        snap.TimeToImpactS = td;
                    else if (tObj is float tf && !float.IsNaN(tf))
                        snap.TimeToImpactS = tf;
                }

                NavMath.ProjectToRunway(rwy, snap.ImpactPos, out double ipStation, out double ipCross);
                double rawDx = ipStation + gateOffsetM;
                double rawDy = ipCross;

                bool resetFilter = !hasPrevFix
                    || prevRwyName != rwy.Name
                    || Math.Abs(prevGateOffset - gateOffsetM) > 1.0
                    || ut < prevUt
                    || (ut - prevUt) > 3.0;

                if (resetFilter)
                {
                    filteredDx = rawDx;
                    filteredDy = rawDy;
                    filteredDxDot = 0.0;
                    prevUt = ut;
                    prevRwyName = rwy.Name;
                    prevGateOffset = gateOffsetM;
                    hasPrevFix = true;
                }
                else
                {
                    double dt = ut - prevUt;
                    if (dt >= 0.25)
                    {
                        double prevDx = filteredDx;
                        double alphaPos = dt / (1.5 + dt);
                        filteredDx += (rawDx - filteredDx) * alphaPos;
                        filteredDy += (rawDy - filteredDy) * alphaPos;

                        double rawRate = NavMath.Clamp((filteredDx - prevDx) / dt, -800.0, 800.0);
                        double alphaRate = dt / (2.5 + dt);
                        filteredDxDot += (rawRate - filteredDxDot) * alphaRate;
                        prevUt = ut;
                    }
                }

                snap.DownrangeErrM = filteredDx;
                snap.CrossrangeErrM = filteredDy;
                snap.DownrangeRateMs = filteredDxDot;
            }
            catch
            {
                hasPrevFix = false;
            }

            return snap;
        }
    }
}
