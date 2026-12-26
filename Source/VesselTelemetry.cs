using System;
using System.Reflection;
using UnityEngine;

namespace ShuttleFlightDirector
{
    public enum FlightPhase
    {
        Prelaunch,
        Ascent,
        Orbit,
        Deorbit,
        Entry,
        Taem,
        Final,
        Flare,
        Rollout,
        Secured
    }

    public struct VesselTelemetry
    {
        public bool Valid;
        public bool IsShuttle;
        public bool IsHomeWorld;
        public string VesselName;
        public FlightPhase Phase;

        public double AltitudeM;
        public double AtmTopM;
        public double AglRadarM;
        public double AglRunwayM;
        public double PeriapsisM;
        public double ApoapsisM;
        public double AirspeedMs;
        public double GroundspeedMs;
        public double VerticalSpeedMs;
        public double Mach;
        public double DynPressureKPa;
        public double GForce;
        public double AoADeg;
        public double BankDeg; // + = right wing down
        public double PitchDeg;
        public double HeadingDeg;
        public double TrackDeg;
        public double FlightPathAngleDeg;

        public GeoPoint GeoPos;
        public RunwaySpec Runway;
        public string ActiveRwyName;
        public double StationM;
        public double CrossTrackM;
        public double DistanceToRwyM;
        public double RemainToAimM;
        public double GlideslopeRefM;
        public double GlideslopeSlopeDeg;
        public double GlideslopeErrM; // + = high

        public bool CargoBayFound;
        public bool CargoBayClosed;
        public bool FuelCellFound;
        public bool FuelCellActive;
        public bool SpeedbrakeFound;
        public bool SpeedbrakeOpen;
        public bool DragChuteFound;
        public bool DragChuteDeployed;
        public bool DragChuteArmed;

        public bool GearDown;
        public bool BrakesOn;
        public bool RcsOn;
        public bool SasOn;
        public bool HasTargetVessel;
        public double TargetDistanceM;
        public double TargetRelSpeedMs;

        public double EcPct;
        public double MonoPct;
        public double LfoPct;
        public bool HasSrbActive;
        public double SrbFuelPct;

        public double MaxSkinTempRatio;
        public double MaxSkinTempK;
        public double MaxSkinLimitK;
        public string HottestSkinPart;
        public double MaxInternalTempRatio;
        public double MaxInternalTempK;
        public double MaxInternalLimitK;
        public string HottestInternalPart;

        public TrajectoriesSnapshot Tr;
    }

    public static class TelemetryReader
    {
        public static VesselTelemetry Capture(Vessel v, string rwyMode, TrajectoriesBridge trBridge)
        {
            var t = new VesselTelemetry();
            if (v == null || v.mainBody == null) return t;

            t.Valid = true;
            t.VesselName = v.vesselName ?? "";
            t.IsHomeWorld = v.mainBody.isHomeWorld;
            t.AltitudeM = v.altitude;
            t.AtmTopM = v.mainBody.atmosphere ? v.mainBody.atmosphereDepth : 0.0;
            t.AglRadarM = Math.Max(0.0, v.radarAltitude);
            t.PeriapsisM = v.orbit != null ? v.orbit.PeA : 0.0;
            t.ApoapsisM = v.orbit != null ? v.orbit.ApA : 0.0;
            t.AirspeedMs = v.srfSpeed;
            t.GroundspeedMs = v.horizontalSrfSpeed;
            t.VerticalSpeedMs = v.verticalSpeed;
            t.Mach = v.mach;
            t.DynPressureKPa = v.dynamicPressurekPa;
            t.GForce = v.geeForce;
            t.GeoPos = new GeoPoint(v.latitude, NavMath.Wrap180(v.longitude));

            // Orientation relative to local horizon & surface velocity
            Vector3d up = (v.CoM - v.mainBody.position).normalized;
            Vector3d north = Vector3d.Exclude(up, v.mainBody.transform.up).normalized;
            if (north.sqrMagnitude < 1e-6) north = Vector3d.forward;
            Vector3d east = Vector3d.Cross(up, north).normalized;

            Transform refT = v.ReferenceTransform != null ? v.ReferenceTransform : v.transform;
            // KSP reference transform: forward=+up (local Y), up=-forward (local -Z), right=+right (local X)
            Vector3d vesselFwd = refT.up;
            Vector3d vesselUp = -refT.forward;
            Vector3d vesselRight = refT.right;

            t.PitchDeg = 90.0 - Vector3d.Angle(vesselFwd, up);
            t.HeadingDeg = NavMath.Wrap360(Math.Atan2(Vector3d.Dot(vesselFwd, east), Vector3d.Dot(vesselFwd, north)) * NavMath.Rad2Deg);

            Vector3d levelRight = Vector3d.Cross(up, vesselFwd);
            if (levelRight.sqrMagnitude > 1e-6)
            {
                levelRight.Normalize();
                Vector3d levelUp = Vector3d.Cross(vesselFwd, levelRight).normalized;
                // Wait: verify sign so right wing down is positive
                double sinBank = Vector3d.Dot(vesselUp, levelRight);
                double cosBank = Vector3d.Dot(vesselUp, levelUp);
                t.BankDeg = Math.Atan2(sinBank, cosBank) * NavMath.Rad2Deg;
            }

            Vector3d srfVel = v.srf_velocity;
            if (srfVel.sqrMagnitude > 25.0)
            {
                t.TrackDeg = NavMath.Wrap360(Math.Atan2(Vector3d.Dot(srfVel, east), Vector3d.Dot(srfVel, north)) * NavMath.Rad2Deg);
                t.FlightPathAngleDeg = Math.Atan2(t.VerticalSpeedMs, Math.Max(1.0, t.GroundspeedMs)) * NavMath.Rad2Deg;
                // AoA: angle of velocity below nose along vesselUp axis
                t.AoADeg = Math.Atan2(-Vector3d.Dot(srfVel, vesselUp), Vector3d.Dot(srfVel, vesselFwd)) * NavMath.Rad2Deg;
            }
            else
            {
                t.TrackDeg = t.HeadingDeg;
                t.FlightPathAngleDeg = 0.0;
                t.AoADeg = 0.0;
            }

            // Action groups
            t.GearDown = v.ActionGroups[KSPActionGroup.Gear];
            t.BrakesOn = v.ActionGroups[KSPActionGroup.Brakes];
            t.RcsOn = v.ActionGroups[KSPActionGroup.RCS];
            t.SasOn = v.ActionGroups[KSPActionGroup.SAS];

            // Target rendezvous info
            if (FlightGlobals.fetch?.VesselTarget is Vessel tgtVessel && tgtVessel != v)
            {
                t.HasTargetVessel = true;
                t.TargetDistanceM = Vector3d.Distance(v.CoM, tgtVessel.CoM);
                t.TargetRelSpeedMs = (v.obt_velocity - tgtVessel.obt_velocity).magnitude;
            }

            // Scan parts (read-only)
            double ecAmt = 0, ecMax = 0;
            double monoAmt = 0, monoMax = 0;
            double lfAmt = 0, lfMax = 0, oxAmt = 0, oxMax = 0;
            double srbAmt = 0, srbMax = 0;
            bool hasWings = false;
            bool hasShuttleParts = false;

            var parts = v.parts;
            if (parts != null)
            {
                for (int i = 0; i < parts.Count; i++)
                {
                    Part p = parts[i];
                    if (p == null) continue;
                    string pName = p.partInfo != null ? p.partInfo.name : (p.name ?? "");
                    string pNorm = pName.Replace('_', '.');
                    string title = p.partInfo != null && !string.IsNullOrEmpty(p.partInfo.title) ? p.partInfo.title : pName;

                    if (pNorm.Contains("benjee10.shuttle"))
                        hasShuttleParts = true;

                    // Thermal tracking
                    if (p.skinMaxTemp > 1.0)
                    {
                        double sr = p.skinTemperature / p.skinMaxTemp;
                        if (sr > t.MaxSkinTempRatio)
                        {
                            t.MaxSkinTempRatio = sr;
                            t.MaxSkinTempK = p.skinTemperature;
                            t.MaxSkinLimitK = p.skinMaxTemp;
                            t.HottestSkinPart = title;
                        }
                    }
                    if (p.maxTemp > 1.0)
                    {
                        double ir = p.temperature / p.maxTemp;
                        if (ir > t.MaxInternalTempRatio)
                        {
                            t.MaxInternalTempRatio = ir;
                            t.MaxInternalTempK = p.temperature;
                            t.MaxInternalLimitK = p.maxTemp;
                            t.HottestInternalPart = title;
                        }
                    }

                    // Resources
                    if (p.Resources != null)
                    {
                        for (int r = 0; r < p.Resources.Count; r++)
                        {
                            PartResource res = p.Resources[r];
                            if (res == null || res.maxAmount <= 0.0) continue;
                            switch (res.resourceName)
                            {
                                case "ElectricCharge": ecAmt += res.amount; ecMax += res.maxAmount; break;
                                case "MonoPropellant": monoAmt += res.amount; monoMax += res.maxAmount; break;
                                case "LiquidFuel": lfAmt += res.amount; lfMax += res.maxAmount; break;
                                case "Oxidizer": oxAmt += res.amount; oxMax += res.maxAmount; break;
                                case "SolidFuel":
                                    if (res.amount > 0.5)
                                    {
                                        srbAmt += res.amount;
                                        srbMax += res.maxAmount;
                                    }
                                    break;
                            }
                        }
                    }

                    // Modules
                    if (p.Modules == null) continue;
                    for (int m = 0; m < p.Modules.Count; m++)
                    {
                        PartModule pm = p.Modules[m];
                        if (pm == null) continue;

                        if (pm is ModuleLiftingSurface)
                            hasWings = true;

                        if (pNorm.Contains("shuttle.midFuselage") && pm is ModuleAnimateGeneric anim)
                        {
                            t.CargoBayFound = true;
                            t.CargoBayClosed = anim.animTime >= 0.99f;
                        }

                        if (pm is ModuleResourceConverter conv && conv.ConverterName != null)
                        {
                            if (conv.ConverterName.IndexOf("Fuel", StringComparison.OrdinalIgnoreCase) >= 0
                                || conv.ConverterName.IndexOf("燃料电池", StringComparison.OrdinalIgnoreCase) >= 0
                                || pNorm.Contains("shuttle.midFuselage"))
                            {
                                t.FuelCellFound = true;
                                if (conv.IsActivated) t.FuelCellActive = true;
                            }
                        }

                        if (pNorm.Contains("shuttle.rudder") && pm is ModuleControlSurface cs)
                        {
                            t.SpeedbrakeFound = true;
                            if (cs.deploy) t.SpeedbrakeOpen = true;
                        }

                        if (pm.moduleName == "RealChuteModule")
                        {
                            t.DragChuteFound = true;
                            ReadBoolField(pm, "staged", ref t.DragChuteDeployed);
                            ReadBoolField(pm, "armed", ref t.DragChuteArmed);
                        }
                        else if (pm is ModuleParachute mp && !t.DragChuteFound)
                        {
                            t.DragChuteFound = true;
                            if (mp.deploymentState == ModuleParachute.deploymentStates.DEPLOYED
                                || mp.deploymentState == ModuleParachute.deploymentStates.SEMIDEPLOYED)
                                t.DragChuteDeployed = true;
                            else if (mp.deploymentState == ModuleParachute.deploymentStates.ACTIVE)
                                t.DragChuteArmed = true;
                        }
                    }
                }
            }

            t.IsShuttle = hasShuttleParts || hasWings;
            t.EcPct = ecMax > 0.0 ? (ecAmt / ecMax) * 100.0 : 0.0;
            t.MonoPct = monoMax > 0.0 ? (monoAmt / monoMax) * 100.0 : 0.0;
            t.LfoPct = (lfMax > 0.0 && oxMax > 0.0) ? Math.Min(lfAmt / lfMax, oxAmt / oxMax) * 100.0 : 0.0;
            if (srbMax > 100.0)
            {
                t.HasSrbActive = true;
                t.SrbFuelPct = (srbAmt / srbMax) * 100.0;
            }

            // Active runway selection (advisory only)
            string rwyName = rwyMode == "09" || rwyMode == "27"
                ? rwyMode
                : NavMath.AutoSelectRunway(v.mainBody, t.GeoPos, t.TrackDeg);
            t.ActiveRwyName = rwyName;
            t.Runway = NavMath.GetRunway(v.mainBody, rwyName);
            t.AglRunwayM = t.AltitudeM - t.Runway.AltitudeM - NavMath.DefaultGearCgHeightM;

            NavMath.ProjectToRunway(t.Runway, t.GeoPos, out t.StationM, out t.CrossTrackM);
            t.DistanceToRwyM = NavMath.DistanceM(t.GeoPos, t.Runway.Threshold, t.Runway.PlanetRadiusM);
            t.RemainToAimM = t.Runway.AimOffsetM - t.StationM;
            NavMath.GlideslopeReference(t.RemainToAimM, out t.GlideslopeRefM, out t.GlideslopeSlopeDeg);
            t.GlideslopeErrM = t.AglRunwayM - t.GlideslopeRefM;

            // Phase detection
            t.Phase = DeterminePhase(t, v);

            // Sample Trajectories relative to active aim (entry gate in reentry/deorbit, threshold in TAEM/FINAL)
            double gateOffset = (t.Phase == FlightPhase.Deorbit || t.Phase == FlightPhase.Entry)
                ? NavMath.EntryGateOffsetM
                : 0.0;
            if (trBridge != null && t.IsHomeWorld)
            {
                t.Tr = trBridge.Sample(v.mainBody, t.Runway, gateOffset, Planetarium.GetUniversalTime());
            }

            return t;
        }

        private static FlightPhase DeterminePhase(VesselTelemetry t, Vessel v)
        {
            if (v.situation == Vessel.Situations.PRELAUNCH)
                return FlightPhase.Prelaunch;

            if (v.situation == Vessel.Situations.LANDED || v.situation == Vessel.Situations.SPLASHED)
                return t.GroundspeedMs > 2.5 ? FlightPhase.Rollout : FlightPhase.Secured;

            if (t.AltitudeM >= t.AtmTopM)
            {
                if (t.PeriapsisM < t.AtmTopM - 2000.0)
                    return FlightPhase.Deorbit;
                return FlightPhase.Orbit;
            }

            // Inside atmosphere
            if (t.VerticalSpeedMs > 15.0 && (t.HasSrbActive || (v.ctrlState != null && v.ctrlState.mainThrottle > 0.05f)) && t.AltitudeM < t.AtmTopM)
            {
                return FlightPhase.Ascent;
            }

            if (t.AltitudeM >= 22500.0 || t.Mach > 2.2)
                return FlightPhase.Entry;

            bool onFinal = t.StationM > -12500.0 && t.StationM < t.Runway.AimOffsetM
                && Math.Abs(t.CrossTrackM) < 2000.0
                && Math.Abs(NavMath.Wrap180(t.TrackDeg - t.Runway.HeadingDeg)) < 40.0;

            if (onFinal && t.AglRunwayM <= NavMath.FlareAltM + 20.0)
                return FlightPhase.Flare;
            if (onFinal)
                return FlightPhase.Final;
            return FlightPhase.Taem;
        }

        private static void ReadBoolField(PartModule pm, string fieldName, ref bool dest)
        {
            try
            {
                FieldInfo fi = pm.GetType().GetField(fieldName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (fi != null && fi.FieldType == typeof(bool))
                {
                    if ((bool)fi.GetValue(pm)) dest = true;
                }
            }
            catch
            {
            }
        }
    }
}
