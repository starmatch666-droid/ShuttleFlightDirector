using System;
using System.Collections.Generic;

namespace ShuttleFlightDirector
{
    public enum AdviceSeverity
    {
        Ok,
        Info,
        Warn,
        Crit
    }

    public struct AdviceItem
    {
        public AdviceSeverity Severity;
        public string Text;
        public string SpokenEn;

        public AdviceItem(AdviceSeverity severity, string text)
        {
            Severity = severity;
            Text = text;
            SpokenEn = "";
        }

        public AdviceItem(AdviceSeverity severity, string text, string spokenEn)
        {
            Severity = severity;
            Text = text;
            SpokenEn = spokenEn ?? "";
        }
    }

    public enum CheckStatus
    {
        Pass,
        Warn,
        Fail,
        Info
    }

    public struct ChecklistItem
    {
        public CheckStatus Status;
        public string Label;
        public string Detail;

        public ChecklistItem(CheckStatus status, string label, string detail)
        {
            Status = status;
            Label = label;
            Detail = detail;
        }
    }

    public sealed class AdvisorReport
    {
        public string PhaseTitle = "";
        public double TargetAoADeg = 0.0;
        public bool HasTargetAoA = false;
        public double RecommendedBankDeg = 0.0;
        public bool HasRecommendedBank = false;
        public double RecommendedHeadingDeg = 0.0;
        public bool HasRecommendedHeading = false;
        public readonly List<AdviceItem> Advice = new List<AdviceItem>(6);
        public readonly List<ChecklistItem> Checklist = new List<ChecklistItem>(12);
    }

    public static class FlightAdvisor
    {
        public static string PhaseDisplayName(FlightPhase phase)
        {
            switch (phase)
            {
                case FlightPhase.Prelaunch: return "发射前准备";
                case FlightPhase.Ascent: return "爬升入轨";
                case FlightPhase.Orbit: return "在轨运行";
                case FlightPhase.Deorbit: return "离轨待再入";
                case FlightPhase.Entry: return "大气再入";
                case FlightPhase.Taem: return "末端消能 (TAEM)";
                case FlightPhase.Final: return "五边进近";
                case FlightPhase.Flare: return "拉平接地";
                case FlightPhase.Rollout: return "滑跑制动";
                case FlightPhase.Secured: return "着陆完成";
                default: return "未知阶段";
            }
        }

        public static string SpokenRunway(string rwyName)
        {
            return rwyName == "27" ? "runway two seven" : "runway zero nine";
        }

        public static AdvisorReport Evaluate(VesselTelemetry t)
        {
            var r = new AdvisorReport { PhaseTitle = PhaseDisplayName(t.Phase) };
            if (!t.Valid)
            {
                r.Advice.Add(new AdviceItem(AdviceSeverity.Info, "等待加载当前飞船..."));
                return r;
            }

            // Common thermal alert (always top priority if hot)
            double worstTempRatio = Math.Max(t.MaxSkinTempRatio, t.MaxInternalTempRatio);
            string worstPart = t.MaxSkinTempRatio >= t.MaxInternalTempRatio ? t.HottestSkinPart : t.HottestInternalPart;
            double worstTempK = t.MaxSkinTempRatio >= t.MaxInternalTempRatio ? t.MaxSkinTempK : t.MaxInternalTempK;
            string worstKind = t.MaxSkinTempRatio >= t.MaxInternalTempRatio ? "表皮" : "内部";
            if (worstTempRatio >= 0.90)
            {
                r.Advice.Add(new AdviceItem(AdviceSeverity.Crit,
                    $"高热危险：{worstPart} {worstKind} {worstTempK:F0}K ({worstTempRatio * 100:F0}%) → 立即回正机翼抬高迎角!",
                    $"Thermal warning. {worstTempK:F0} kelvin, {worstTempRatio * 100:F0} percent. Wings level and pitch up immediately."));
            }
            else if (worstTempRatio >= 0.78)
            {
                r.Advice.Add(new AdviceItem(AdviceSeverity.Warn,
                    $"温度偏高：{worstPart} {worstKind} {worstTempK:F0}K ({worstTempRatio * 100:F0}%) → 避免压低机头",
                    $"Caution, temperature elevated at {worstTempRatio * 100:F0} percent. Hold nose up."));
            }

            switch (t.Phase)
            {
                case FlightPhase.Prelaunch:
                    BuildPrelaunch(t, r);
                    break;
                case FlightPhase.Ascent:
                    BuildAscent(t, r);
                    break;
                case FlightPhase.Orbit:
                    BuildOrbit(t, r);
                    break;
                case FlightPhase.Deorbit:
                    BuildDeorbit(t, r);
                    break;
                case FlightPhase.Entry:
                    BuildEntry(t, r);
                    break;
                case FlightPhase.Taem:
                    BuildTaem(t, r);
                    break;
                case FlightPhase.Final:
                    BuildFinal(t, r);
                    break;
                case FlightPhase.Flare:
                    BuildFlare(t, r);
                    break;
                case FlightPhase.Rollout:
                    BuildRollout(t, r);
                    break;
                case FlightPhase.Secured:
                    BuildSecured(t, r);
                    break;
            }

            // Common checklist items across orbital/reentry phases
            if (t.CargoBayFound)
            {
                bool shouldBeClosed = t.Phase == FlightPhase.Prelaunch || t.Phase == FlightPhase.Ascent
                    || t.Phase == FlightPhase.Deorbit || t.Phase == FlightPhase.Entry
                    || t.Phase == FlightPhase.Taem || t.Phase == FlightPhase.Final || t.Phase == FlightPhase.Flare;
                CheckStatus st = shouldBeClosed
                    ? (t.CargoBayClosed ? CheckStatus.Pass : CheckStatus.Fail)
                    : CheckStatus.Info;
                r.Checklist.Add(new ChecklistItem(st, "货舱门", t.CargoBayClosed ? "已关闭" : "未关闭"));
            }

            if (t.FuelCellFound)
            {
                r.Checklist.Add(new ChecklistItem(
                    t.FuelCellActive ? CheckStatus.Pass : (t.EcPct < 50 ? CheckStatus.Warn : CheckStatus.Info),
                    "燃料电池", t.FuelCellActive ? "运行中" : "已关闭"));
            }

            r.Checklist.Add(new ChecklistItem(
                t.EcPct >= 40 ? CheckStatus.Pass : (t.EcPct >= 15 ? CheckStatus.Warn : CheckStatus.Fail),
                "电池电量", $"{t.EcPct:F0}%"));

            if (t.MonoPct > 0.0 || t.Phase == FlightPhase.Orbit || t.Phase == FlightPhase.Deorbit || t.Phase == FlightPhase.Entry)
            {
                r.Checklist.Add(new ChecklistItem(
                    t.MonoPct >= 20 ? CheckStatus.Pass : (t.MonoPct >= 5 ? CheckStatus.Warn : CheckStatus.Fail),
                    "单组元燃料", $"{t.MonoPct:F0}%"));
            }

            if (t.SpeedbrakeFound)
            {
                r.Checklist.Add(new ChecklistItem(CheckStatus.Info, "方向舵减速板", t.SpeedbrakeOpen ? "已展开" : "已收起"));
            }

            if (t.DragChuteFound)
            {
                string chTxt = t.DragChuteDeployed ? "已展开" : (t.DragChuteArmed ? "已待命" : "未展开");
                CheckStatus chSt = t.Phase == FlightPhase.Rollout
                    ? (t.DragChuteDeployed ? CheckStatus.Pass : CheckStatus.Fail)
                    : CheckStatus.Pass;
                r.Checklist.Add(new ChecklistItem(chSt, "尾锥减速伞", chTxt));
            }

            r.Checklist.Add(new ChecklistItem(
                t.GearDown && (t.Phase == FlightPhase.Ascent || t.Phase == FlightPhase.Entry) ? CheckStatus.Warn : CheckStatus.Info,
                "起落架", t.GearDown ? "已放下" : "已收起"));

            r.Checklist.Add(new ChecklistItem(CheckStatus.Info, "RCS / SAS",
                $"RCS {(t.RcsOn ? "开" : "关")} · SAS {(t.SasOn ? "开" : "关")}"));

            r.Checklist.Add(new ChecklistItem(
                worstTempRatio < 0.78 ? CheckStatus.Pass : (worstTempRatio < 0.90 ? CheckStatus.Warn : CheckStatus.Fail),
                "最热部件", $"{worstTempK:F0}K ({worstTempRatio * 100:F0}%)"));

            if (r.Advice.Count == 0)
            {
                r.Advice.Add(new AdviceItem(AdviceSeverity.Ok, "各项参数正常，继续保持当前姿态"));
            }

            return r;
        }

        private static void BuildPrelaunch(VesselTelemetry t, AdvisorReport r)
        {
            if (t.CargoBayFound && !t.CargoBayClosed)
                r.Advice.Add(new AdviceItem(AdviceSeverity.Warn, "货舱门未关闭 → 点火前请先关舱门", "Close payload bay doors before launch."));
            if (t.FuelCellFound && !t.FuelCellActive)
                r.Advice.Add(new AdviceItem(AdviceSeverity.Info, "燃料电池未开启 → 建议发射前开启供电", "Verify fuel cells online."));
            if (t.GearDown)
                r.Advice.Add(new AdviceItem(AdviceSeverity.Info, "起落架未收起 → 离台后记得收轮"));
            r.Advice.Add(new AdviceItem(AdviceSeverity.Ok, "就绪：确认 MJ 爬升预设与滚转程序"));
        }

        private static void BuildAscent(VesselTelemetry t, AdvisorReport r)
        {
            if (t.HasSrbActive)
                r.Advice.Add(new AdviceItem(AdviceSeverity.Info, $"固推燃烧中（剩余 {t.SrbFuelPct:F0}%），注意监控 Max-Q"));
            if (t.DynPressureKPa > 28.0)
                r.Advice.Add(new AdviceItem(AdviceSeverity.Warn, $"动压较高 {t.DynPressureKPa:F1} kPa → 保持小攻角顺向飞行",
                    "Dynamic pressure high, hold prograde."));
            if (t.CargoBayFound && !t.CargoBayClosed)
                r.Advice.Add(new AdviceItem(AdviceSeverity.Crit, "爬升中货舱门打开 → 立即关闭!",
                    "Warning, payload bay open. Close immediately."));
            if (t.ApoapsisM > t.AtmTopM + 20000 && t.AltitudeM > t.AtmTopM * 0.7)
                r.Advice.Add(new AdviceItem(AdviceSeverity.Ok, "即将出大气层，准备关注 MECO 与 OMS 圆轨"));
        }

        private static void BuildOrbit(VesselTelemetry t, AdvisorReport r)
        {
            if (t.HasTargetVessel)
            {
                if (t.TargetDistanceM < 120.0)
                    r.Advice.Add(new AdviceItem(AdviceSeverity.Info,
                        $"接近对接：距目标 {t.TargetDistanceM:F0} m，相对速度 {t.TargetRelSpeedMs:F1} m/s（建议 < 0.3 m/s）"));
                else
                    r.Advice.Add(new AdviceItem(AdviceSeverity.Info,
                        $"交会目标：距离 {t.TargetDistanceM / 1000.0:F2} km，相对速度 {t.TargetRelSpeedMs:F1} m/s"));
            }
            if (t.EcPct < 35.0)
                r.Advice.Add(new AdviceItem(AdviceSeverity.Warn,
                    t.FuelCellFound && !t.FuelCellActive ? "电量偏低 → 立即开启货舱燃料电池" : $"电量偏低 {t.EcPct:F0}%",
                    t.FuelCellFound && !t.FuelCellActive ? "Battery low. Activate fuel cells." : "Caution, battery low."));
            if (t.RcsOn && !t.HasTargetVessel)
                r.Advice.Add(new AdviceItem(AdviceSeverity.Info, "当前非对接阶段，可关闭 RCS 节省单组元"));
        }

        private static void BuildDeorbit(VesselTelemetry t, AdvisorReport r)
        {
            r.HasTargetAoA = true;
            r.TargetAoADeg = 39.0;

            if (t.CargoBayFound && !t.CargoBayClosed)
                r.Advice.Add(new AdviceItem(AdviceSeverity.Crit, "进入大气前必须关闭货舱门!",
                    "Warning, payload bay open. Close before entry interface."));
            if (t.Tr.Available && t.Tr.IsRetrograde)
                r.Advice.Add(new AdviceItem(AdviceSeverity.Warn, "Trajectories 仍为逆向模式 → 请切为【顺向】39/30/15/5",
                    "Caution, Trajectories is set to retrograde. Switch to prograde."));
            if (!t.RcsOn)
                r.Advice.Add(new AdviceItem(AdviceSeverity.Warn, "建议提前打开 RCS，便于高空建立 39° 再入迎角",
                    "Enable R C S for entry attitude control."));
            double altToEi = (t.AltitudeM - t.AtmTopM) / 1000.0;
            if (Math.Abs(t.AoADeg - 39.0) > 6.0)
                r.Advice.Add(new AdviceItem(AdviceSeverity.Info, $"距大气顶 {altToEi:F1} km → 提前抬头至 39° 迎角准备再入"));
            else
                r.Advice.Add(new AdviceItem(AdviceSeverity.Ok, $"距大气顶 {altToEi:F1} km，迎角已对准 39°，保持顺向"));

            if (t.Tr.Available && t.Tr.HasImpact)
            {
                string dir = t.Tr.DownrangeErrM >= 0 ? "超射(偏远)" : "短射(偏近)";
                r.Advice.Add(new AdviceItem(AdviceSeverity.Info,
                    $"落点预测：{dir} {Math.Abs(t.Tr.DownrangeErrM) / 1000.0:F0} km · 侧偏 {FormatSignedKm(t.Tr.CrossrangeErrM)}"));
            }
        }

        private static void BuildEntry(VesselTelemetry t, AdvisorReport r)
        {
            double targetAoA = NavMath.ScheduledEntryAoA(t.AirspeedMs);
            r.HasTargetAoA = true;
            r.TargetAoADeg = targetAoA;

            // AoA check
            double aoaErr = targetAoA - t.AoADeg;
            if (aoaErr > 5.0)
                r.Advice.Add(new AdviceItem(AdviceSeverity.Warn,
                    $"迎角偏低 ({t.AoADeg:F0}° < {targetAoA:F0}°) → 拉杆抬头保持高迎角减速!",
                    $"Angle of attack low. Pitch up to {targetAoA:F0} degrees."));
            else if (aoaErr < -6.0)
                r.Advice.Add(new AdviceItem(AdviceSeverity.Info,
                    $"迎角略高 ({t.AoADeg:F0}° > {targetAoA:F0}°) → 轻推杆降至约 {targetAoA:F0}°"));

            // Trajectories range & S-turn bank guidance
            if (t.Tr.Available && t.Tr.IsRetrograde)
            {
                r.Advice.Add(new AdviceItem(AdviceSeverity.Warn, "Trajectories 为逆向模式 → 落点不准，请切回【顺向】",
                    "Trajectories set to retrograde. Switch to prograde."));
            }
            else if (t.Tr.Available && t.Tr.HasImpact)
            {
                double dx = t.Tr.DownrangeErrM;
                double dxDot = t.Tr.DownrangeRateMs;
                double dy = t.Tr.CrossrangeErrM;
                double band = NavMath.Clamp(0.045 * t.DistanceToRwyM, 1800.0, 32000.0);
                double courseDiff = Math.Cos((t.TrackDeg - t.Runway.HeadingDeg) * NavMath.Deg2Rad);
                double sideErr = courseDiff < 0 ? -dy : dy;
                int bankSign = sideErr > 0 ? -1 : 1;
                double bankMag = NavMath.Clamp(20.0 + 62.0 * dx / Math.Max(26000.0, t.DistanceToRwyM * 0.20), 0.0, 88.0);
                if (dxDot > 80.0) bankMag = Math.Min(95.0, bankMag + NavMath.Clamp((dxDot - 80.0) * 0.08, 0.0, 18.0));
                if (t.AltitudeM > 40000 && t.VerticalSpeedMs > 5.0 && t.DynPressureKPa < 24.0)
                    bankMag = Math.Max(bankMag, 95.0);
                if (t.DynPressureKPa > 32.0 || t.FlightPathAngleDeg < -13.0)
                    bankMag = Math.Min(bankMag, 25.0);

                r.HasRecommendedBank = true;
                r.RecommendedBankDeg = bankSign * bankMag;
                string turnDir = bankSign < 0 ? "向左" : "向右";
                string turnDirEn = bankSign < 0 ? "left" : "right";

                if (dx > 40000 || dxDot > 120.0)
                {
                    r.Advice.Add(new AdviceItem(AdviceSeverity.Warn,
                        $"落点偏远 {dx / 1000.0:F0} km (前移 {dxDot:+0;-0} m/s) → {turnDir}压坡度 {bankMag:F0}° 消能!",
                        $"Overshooting by {dx / 1000.0:F0} kilometers. Roll {turnDirEn} {bankMag:F0} degrees."));
                }
                else if (dx < -35000)
                {
                    r.Advice.Add(new AdviceItem(AdviceSeverity.Warn,
                        $"落点偏近 {Math.Abs(dx) / 1000.0:F0} km → 回正机翼（坡度 {bankMag:F0}°）延长滑翔",
                        $"Short by {Math.Abs(dx) / 1000.0:F0} kilometers. Reduce bank to {bankMag:F0} degrees."));
                }
                else
                {
                    r.Advice.Add(new AdviceItem(AdviceSeverity.Ok,
                        $"能量接近走廊 (误差 {dx / 1000.0:+0;-0} km) → 维持 {turnDir}坡度 {bankMag:F0}°"));
                }

                if (Math.Abs(sideErr) > band)
                {
                    r.Advice.Add(new AdviceItem(AdviceSeverity.Info,
                        $"横偏 {Math.Abs(dy) / 1000.0:F0} km → 执行 S 弯{turnDir}反滚修正"));
                }
            }
            else
            {
                double bearing = NavMath.BearingDeg(t.GeoPos, t.Runway.Threshold);
                double err = NavMath.Wrap180(bearing - t.TrackDeg);
                r.HasRecommendedHeading = true;
                r.RecommendedHeadingDeg = bearing;
                r.Advice.Add(new AdviceItem(AdviceSeverity.Info,
                    $"无 TR 落点：直飞 {t.Runway.Label} 航向 {bearing:F0}° (偏差 {err:+0;-0}°)"));
            }

            // RCS management cue
            if (t.AltitudeM < 32000 && t.DynPressureKPa > 1.5 && t.RcsOn && Math.Abs(aoaErr) < 4.0)
            {
                r.Advice.Add(new AdviceItem(AdviceSeverity.Info, "气动舵面已充分生效，可关闭 RCS 节省燃料"));
            }
            else if (t.AltitudeM > 45000 && !t.RcsOn)
            {
                r.Advice.Add(new AdviceItem(AdviceSeverity.Warn, "高空空气稀薄 → 请开启 RCS 辅助保持迎角",
                    "High altitude. Enable R C S."));
            }
        }

        private static void BuildTaem(VesselTelemetry t, AdvisorReport r)
        {
            double recHdg = NavMath.InterceptHeading(t.Runway, t.GeoPos, t.StationM, t.CrossTrackM, t.AirspeedMs, false);
            r.HasRecommendedHeading = true;
            r.RecommendedHeadingDeg = recHdg;

            r.Advice.Add(new AdviceItem(AdviceSeverity.Info,
                $"对准 {t.Runway.Label} 延长线：建议航向 {recHdg:F0}° (距跑道 {t.DistanceToRwyM / 1000.0:F1} km)"));

            if (t.AirspeedMs < 100.0)
            {
                r.Advice.Add(new AdviceItem(AdviceSeverity.Crit,
                    $"空速偏低 {t.AirspeedMs:F0} m/s → 立即收起减速板并低头加速!",
                    "Airspeed low. Retract speedbrake and pitch down."));
            }
            else if (t.GlideslopeErrM > 250.0)
            {
                r.Advice.Add(new AdviceItem(AdviceSeverity.Warn,
                    $"高于下滑道 +{t.GlideslopeErrM:F0} m → {(t.SpeedbrakeOpen ? "保持减速板展开" : "建议展开方向舵减速板")}",
                    t.SpeedbrakeOpen ? "High on glideslope. Hold speedbrake." : "High on glideslope. Deploy speedbrake."));
            }
            else if (t.GlideslopeErrM < -250.0)
            {
                r.Advice.Add(new AdviceItem(AdviceSeverity.Warn,
                    $"低于下滑道 {t.GlideslopeErrM:F0} m → {(t.SpeedbrakeOpen ? "立即收回减速板!" : "保持最佳滑翔迎角")}",
                    t.SpeedbrakeOpen ? "Low on glideslope. Retract speedbrake." : "Low on glideslope. Maximize glide."));
            }

            if (!t.GearDown && (t.AglRunwayM < 450.0 || t.DistanceToRwyM < 3500.0))
                r.Advice.Add(new AdviceItem(AdviceSeverity.Warn, "即将进近 → 请按 G 放下起落架!", "Lower landing gear."));
        }

        private static void BuildFinal(VesselTelemetry t, AdvisorReport r)
        {
            double recHdg = NavMath.InterceptHeading(t.Runway, t.GeoPos, t.StationM, t.CrossTrackM, t.AirspeedMs, true);
            r.HasRecommendedHeading = true;
            r.RecommendedHeadingDeg = recHdg;

            if (!t.GearDown && (t.AglRunwayM < 500.0 || t.DistanceToRwyM < 3500.0))
                r.Advice.Add(new AdviceItem(AdviceSeverity.Crit, "未放起落架! 立即按 G 放轮!", "Landing gear. Deploy gear now."));

            if (t.AglRunwayM < NavMath.PreFlareAltM)
                r.Advice.Add(new AdviceItem(AdviceSeverity.Info,
                    $"预拉平段 ({t.AglRunwayM:F0} m)：从 {t.GlideslopeSlopeDeg:F0}° 平滑过渡至 3° 下滑道"));

            string side = Math.Abs(t.CrossTrackM) < 15 ? "已居中" : (t.CrossTrackM > 0 ? $"偏右 {t.CrossTrackM:F0} m" : $"偏左 {-t.CrossTrackM:F0} m");
            r.Advice.Add(new AdviceItem(Math.Abs(t.CrossTrackM) > 120 ? AdviceSeverity.Warn : AdviceSeverity.Ok,
                $"航向 {recHdg:F0}° · {side} · 下滑误差 {t.GlideslopeErrM:+0;-0} m",
                Math.Abs(t.CrossTrackM) > 120 ? $"Correct to heading {recHdg:F0}." : ""));

            if (t.AirspeedMs < 95.0)
                r.Advice.Add(new AdviceItem(AdviceSeverity.Crit,
                    $"失速警告 {t.AirspeedMs:F0} m/s → 立即低头并收减速板!",
                    "Stall warning. Nose down, retract speedbrake."));
            else if (t.GlideslopeErrM > 80.0 && !t.SpeedbrakeOpen)
                r.Advice.Add(new AdviceItem(AdviceSeverity.Warn, "略高/略快 → 可展开方向舵减速板", "High on approach. Speedbrake."));
            else if (t.GlideslopeErrM < -60.0 && t.SpeedbrakeOpen)
                r.Advice.Add(new AdviceItem(AdviceSeverity.Warn, "略低 → 建议收回减速板", "Low on approach. Retract speedbrake."));
        }

        private static void BuildFlare(VesselTelemetry t, AdvisorReport r)
        {
            if (!t.GearDown)
                r.Advice.Add(new AdviceItem(AdviceSeverity.Crit, "起落架未放! 立即按 G!", "Gear up warning. Deploy gear."));
            r.Advice.Add(new AdviceItem(AdviceSeverity.Warn,
                $"拉平阶段 ({t.AglRunwayM:F0} m)：放平机翼，控制下降率至 -1.5 ~ -2.5 m/s (当前 {t.VerticalSpeedMs:F1})",
                "Flare. Wings level, arrest sink rate."));
            if (t.SpeedbrakeOpen && t.AirspeedMs < 95.0)
                r.Advice.Add(new AdviceItem(AdviceSeverity.Warn, "拉平速度偏慢 → 建议收起减速板防硬着陆",
                    "Speed low. Retract speedbrake."));
            r.Advice.Add(new AdviceItem(AdviceSeverity.Info, $"对准跑道航向 {t.Runway.HeadingDeg:F0}°，接地后轻压机头"));
        }

        private static void BuildRollout(VesselTelemetry t, AdvisorReport r)
        {
            if (t.DragChuteFound && !t.DragChuteDeployed && t.GroundspeedMs > 25.0)
                r.Advice.Add(new AdviceItem(AdviceSeverity.Crit, "立即展开尾锥减速伞!", "Deploy drag chute."));
            if (t.SpeedbrakeFound && !t.SpeedbrakeOpen && t.GroundspeedMs > 20.0)
                r.Advice.Add(new AdviceItem(AdviceSeverity.Warn, "展开方向舵减速板辅助减速", "Open speedbrake."));
            if (!t.BrakesOn)
                r.Advice.Add(new AdviceItem(AdviceSeverity.Warn, "机头接地后按住 B（刹车）直至停稳", "Apply wheel brakes."));
            r.Advice.Add(new AdviceItem(AdviceSeverity.Info,
                $"滑跑 {t.GroundspeedMs:F1} m/s · 保持航向 {t.Runway.HeadingDeg:F0}° · 剩余跑道 {Math.Max(0, t.Runway.LengthM - t.StationM):F0} m"));
        }

        private static void BuildSecured(VesselTelemetry t, AdvisorReport r)
        {
            r.Advice.Add(new AdviceItem(AdviceSeverity.Ok,
                $"已停稳！距 {t.Runway.Label} 入口 {t.StationM:F0} m · 侧偏 {t.CrossTrackM:+0;-0} m"));
            if (t.FuelCellFound && t.FuelCellActive)
                r.Advice.Add(new AdviceItem(AdviceSeverity.Info, "任务结束，可关闭燃料电池并回收飞船"));
        }

        private static string FormatSignedKm(double meters)
        {
            double km = meters / 1000.0;
            return km >= 0 ? $"右 {km:F0} km" : $"左 {-km:F0} km";
        }
    }
}
