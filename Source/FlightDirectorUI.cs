using System;
using System.Globalization;
using System.IO;
using KSP.UI.Screens;
using UnityEngine;

namespace ShuttleFlightDirector
{
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class FlightDirectorUI : MonoBehaviour
    {
        private const int WindowId = 92746153;
        private static readonly string[] RwyModes = { "AUTO", "09", "27" };
        private static readonly string[] RwyModeLabels = { "自动", "09", "27" };

        private string settingsPath;
        private ApplicationLauncherButton toolbarButton;
        private Texture2D buttonTex;

        private bool showWindow = false;
        private bool compactMode = false;
        private float uiScale = 1.20f;
        private int rwyModeIndex = 0; // 0=AUTO, 1=09, 2=27
        private Rect windowRect = new Rect(40f, 110f, 430f, 420f);

        private readonly TrajectoriesBridge trBridge = new TrajectoriesBridge();
        private VesselTelemetry telemetry;
        private AdvisorReport report = new AdvisorReport();
        private float lastSampleTime = -10f;

        private GUIStyle windowStyle;
        private GUIStyle headerStyle;
        private GUIStyle labelStyle;
        private GUIStyle metricStyle;
        private GUIStyle adviceStyle;
        private GUIStyle checkStyle;
        private GUIStyle buttonStyle;
        private GUIStyle sectionStyle;
        private float lastStyleScale = -1f;
        private bool stylesReady = false;

        public void Awake()
        {
            settingsPath = Path.Combine(KSPUtil.ApplicationRootPath, "GameData", "ShuttleFlightDirector", "Settings.cfg");
            LoadSettings();
        }

        public void Start()
        {
            GameEvents.onGUIApplicationLauncherReady.Add(AddToolbarButton);
            GameEvents.onGUIApplicationLauncherDestroyed.Add(RemoveToolbarButton);
            GameEvents.onGameSceneSwitchRequested.Add(OnSceneSwitch);
            if (ApplicationLauncher.Ready)
                AddToolbarButton();
        }

        public void OnDestroy()
        {
            GameEvents.onGUIApplicationLauncherReady.Remove(AddToolbarButton);
            GameEvents.onGUIApplicationLauncherDestroyed.Remove(RemoveToolbarButton);
            GameEvents.onGameSceneSwitchRequested.Remove(OnSceneSwitch);
            SaveSettings();
            RemoveToolbarButton();
            if (buttonTex != null)
            {
                Destroy(buttonTex);
                buttonTex = null;
            }
        }

        private void OnSceneSwitch(GameEvents.FromToAction<GameScenes, GameScenes> data)
        {
            SaveSettings();
            showWindow = false;
        }

        private void AddToolbarButton()
        {
            if (toolbarButton != null || ApplicationLauncher.Instance == null)
                return;

            buttonTex = CreateIconTexture();
            toolbarButton = ApplicationLauncher.Instance.AddModApplication(
                () => showWindow = true,
                () => showWindow = false,
                null,
                null,
                null,
                null,
                ApplicationLauncher.AppScenes.FLIGHT,
                buttonTex);
        }

        private void RemoveToolbarButton()
        {
            if (toolbarButton != null && ApplicationLauncher.Instance != null)
            {
                ApplicationLauncher.Instance.RemoveModApplication(toolbarButton);
                toolbarButton = null;
            }
        }

        private static Texture2D CreateIconTexture()
        {
            const int size = 38;
            var tex = new Texture2D(size, size, TextureFormat.ARGB32, false);
            var bg = new Color32(18, 36, 58, 255);
            var border = new Color32(72, 196, 162, 255);
            var fg = new Color32(236, 250, 246, 255);

            // Minimal crisp "FD" glyph in bitmap coordinates
            string[] fGlyph =
            {
                "11111",
                "10000",
                "10000",
                "11110",
                "10000",
                "10000",
                "10000"
            };
            string[] dGlyph =
            {
                "11110",
                "10001",
                "10001",
                "10001",
                "10001",
                "10001",
                "11110"
            };

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    bool isBorder = x <= 1 || x >= size - 2 || y <= 1 || y >= size - 2;
                    tex.SetPixel(x, y, isBorder ? border : bg);
                }
            }

            // Draw scaled 2x glyphs centered
            DrawGlyph(tex, fGlyph, 7, 12, 2, fg);
            DrawGlyph(tex, dGlyph, 21, 12, 2, fg);
            tex.Apply();
            return tex;
        }

        private static void DrawGlyph(Texture2D tex, string[] rows, int ox, int oy, int scale, Color32 c)
        {
            int h = rows.Length;
            for (int r = 0; r < h; r++)
            {
                string row = rows[r];
                for (int col = 0; col < row.Length; col++)
                {
                    if (row[col] != '1') continue;
                    int py = oy + (h - 1 - r) * scale;
                    int px = ox + col * scale;
                    for (int dy = 0; dy < scale; dy++)
                        for (int dx = 0; dx < scale; dx++)
                            tex.SetPixel(px + dx, py + dy, c);
                }
            }
        }

        public void Update()
        {
            if (!showWindow) return;
            Vessel active = FlightGlobals.ActiveVessel;
            if (active == null) return;

            float now = Time.unscaledTime;
            if (now - lastSampleTime >= 0.25f)
            {
                lastSampleTime = now;
                telemetry = TelemetryReader.Capture(active, RwyModes[rwyModeIndex], trBridge);
                report = FlightAdvisor.Evaluate(telemetry);
            }
        }

        public void OnGUI()
        {
            if (!showWindow || FlightGlobals.ActiveVessel == null)
                return;

            EnsureStyles();

            float targetW = (compactMode ? 380f : 430f) * uiScale;
            windowRect.width = targetW;
            windowRect = GUILayout.Window(
                WindowId,
                windowRect,
                DrawWindow,
                "航天飞机飞行指导 (纯提示)",
                windowStyle,
                GUILayout.Width(targetW));

            // Keep window on screen
            windowRect.x = Mathf.Clamp(windowRect.x, 0f, Mathf.Max(0f, Screen.width - 80f));
            windowRect.y = Mathf.Clamp(windowRect.y, 0f, Mathf.Max(0f, Screen.height - 80f));
        }

        private void EnsureStyles()
        {
            if (stylesReady && Mathf.Abs(lastStyleScale - uiScale) < 0.01f)
                return;

            lastStyleScale = uiScale;
            stylesReady = true;

            int baseFont = Mathf.RoundToInt(13f * uiScale);
            int hdrFont = Mathf.RoundToInt(14f * uiScale);
            int advFont = Mathf.RoundToInt(13.5f * uiScale);

            windowStyle = new GUIStyle(HighLogic.Skin.window)
            {
                fontSize = hdrFont,
                padding = new RectOffset(
                    Mathf.RoundToInt(10 * uiScale),
                    Mathf.RoundToInt(10 * uiScale),
                    Mathf.RoundToInt(24 * uiScale),
                    Mathf.RoundToInt(10 * uiScale))
            };

            headerStyle = new GUIStyle(HighLogic.Skin.label)
            {
                fontSize = hdrFont,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(0.45f, 0.92f, 0.78f) }
            };

            sectionStyle = new GUIStyle(HighLogic.Skin.label)
            {
                fontSize = baseFont,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(0.80f, 0.88f, 0.98f) }
            };

            labelStyle = new GUIStyle(HighLogic.Skin.label)
            {
                fontSize = baseFont,
                wordWrap = true,
                normal = { textColor = new Color(0.92f, 0.94f, 0.96f) }
            };

            metricStyle = new GUIStyle(HighLogic.Skin.label)
            {
                fontSize = Mathf.RoundToInt(12f * uiScale),
                wordWrap = true,
                normal = { textColor = new Color(0.82f, 0.90f, 0.96f) }
            };

            adviceStyle = new GUIStyle(HighLogic.Skin.label)
            {
                fontSize = advFont,
                fontStyle = FontStyle.Bold,
                wordWrap = true,
                richText = true,
                padding = new RectOffset(4, 4, 2, 2)
            };

            checkStyle = new GUIStyle(HighLogic.Skin.label)
            {
                fontSize = Mathf.RoundToInt(12.2f * uiScale),
                wordWrap = true,
                richText = true
            };

            buttonStyle = new GUIStyle(HighLogic.Skin.button)
            {
                fontSize = Mathf.RoundToInt(11.5f * uiScale),
                padding = new RectOffset(6, 6, 3, 3)
            };
        }

        private void DrawWindow(int id)
        {
            // Top control strip
            GUILayout.BeginHorizontal();
            GUILayout.Label($"阶段：{report.PhaseTitle}", headerStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(compactMode ? "完整" : "精简", buttonStyle))
            {
                compactMode = !compactMode;
                SaveSettings();
            }
            if (GUILayout.Button("−", buttonStyle, GUILayout.Width(24f * uiScale)))
            {
                uiScale = Mathf.Max(1.0f, (float)Math.Round(uiScale - 0.1f, 1));
                SaveSettings();
            }
            if (GUILayout.Button("+", buttonStyle, GUILayout.Width(24f * uiScale)))
            {
                uiScale = Mathf.Min(1.6f, (float)Math.Round(uiScale + 0.1f, 1));
                SaveSettings();
            }
            if (GUILayout.Button("×", buttonStyle, GUILayout.Width(24f * uiScale)))
            {
                showWindow = false;
                if (toolbarButton != null) toolbarButton.SetFalse(false);
            }
            GUILayout.EndHorizontal();

            // Runway & UI scale strip
            GUILayout.BeginHorizontal();
            GUILayout.Label($"目标跑道：{(telemetry.Valid ? telemetry.Runway.Label : "KSC")}", labelStyle);
            GUILayout.FlexibleSpace();
            for (int i = 0; i < RwyModes.Length; i++)
            {
                string lbl = i == rwyModeIndex ? $"[{RwyModeLabels[i]}]" : RwyModeLabels[i];
                if (GUILayout.Button(lbl, buttonStyle))
                {
                    rwyModeIndex = i;
                    lastSampleTime = -10f;
                    SaveSettings();
                }
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4f * uiScale);

            // Section 1: Real-time Advice
            GUILayout.Label("▸ 实时操作建议", sectionStyle);
            for (int i = 0; i < report.Advice.Count; i++)
            {
                AdviceItem item = report.Advice[i];
                string hex = SeverityColor(item.Severity);
                string tag = SeverityTag(item.Severity);
                GUILayout.Label($"<color={hex}>{tag} {item.Text}</color>", adviceStyle);
            }

            GUILayout.Space(4f * uiScale);

            // Compact telemetry strip
            if (telemetry.Valid)
            {
                string tgtAoA = report.HasTargetAoA ? $"/{report.TargetAoADeg:F0}°" : "";
                string hotName = telemetry.MaxSkinTempRatio >= telemetry.MaxInternalTempRatio
                    ? telemetry.HottestSkinPart : telemetry.HottestInternalPart;
                double hotK = telemetry.MaxSkinTempRatio >= telemetry.MaxInternalTempRatio
                    ? telemetry.MaxSkinTempK : telemetry.MaxInternalTempK;
                double hotPct = Math.Max(telemetry.MaxSkinTempRatio, telemetry.MaxInternalTempRatio) * 100.0;

                GUILayout.Label(
                    $"高 {telemetry.AltitudeM / 1000.0:F1} km · 速 {telemetry.AirspeedMs:F0} m/s (M{telemetry.Mach:F1}) · VS {telemetry.VerticalSpeedMs:+0.0;-0.0} m/s",
                    metricStyle);
                GUILayout.Label(
                    $"迎角 {telemetry.AoADeg:F1}°{tgtAoA} · 坡度 {telemetry.BankDeg:+0.0;-0.0}° · 动压 {telemetry.DynPressureKPa:F1} kPa · {telemetry.GForce:F1}G",
                    metricStyle);
                GUILayout.Label(
                    $"距跑道 {telemetry.DistanceToRwyM / 1000.0:F1} km · 侧偏 {telemetry.CrossTrackM:+0;-0} m · 下滑 {telemetry.GlideslopeErrM:+0;-0} m",
                    metricStyle);
                if (telemetry.Tr.Available && telemetry.Tr.HasImpact)
                {
                    GUILayout.Label(
                        $"TR落点: {(telemetry.Tr.DownrangeErrM >= 0 ? "远" : "近")} {Math.Abs(telemetry.Tr.DownrangeErrM) / 1000.0:F0} km · 前移 {telemetry.Tr.DownrangeRateMs:+0;-0} m/s · 横偏 {telemetry.Tr.CrossrangeErrM / 1000.0:+0;-0} km",
                        metricStyle);
                }
                GUILayout.Label($"最热: {hotName} {hotK:F0}K ({hotPct:F0}%)", metricStyle);
            }

            // Section 2: Checklist (Full mode only)
            if (!compactMode && report.Checklist.Count > 0)
            {
                GUILayout.Space(6f * uiScale);
                GUILayout.Label("▸ 阶段自动检查单", sectionStyle);
                for (int i = 0; i < report.Checklist.Count; i++)
                {
                    ChecklistItem c = report.Checklist[i];
                    string col = CheckColor(c.Status);
                    string mark = CheckMark(c.Status);
                    GUILayout.Label($"<color={col}>{mark}</color> {c.Label}：{c.Detail}", checkStyle);
                }
            }

            GUILayout.Space(2f * uiScale);
            GUI.DragWindow();
        }

        private static string SeverityColor(AdviceSeverity s)
        {
            switch (s)
            {
                case AdviceSeverity.Crit: return "#FF5C5C";
                case AdviceSeverity.Warn: return "#FFD166";
                case AdviceSeverity.Ok: return "#5CE1A8";
                default: return "#8AD8FF";
            }
        }

        private static string SeverityTag(AdviceSeverity s)
        {
            switch (s)
            {
                case AdviceSeverity.Crit: return "[危险]";
                case AdviceSeverity.Warn: return "[提示]";
                case AdviceSeverity.Ok: return "[正常]";
                default: return "[建议]";
            }
        }

        private static string CheckColor(CheckStatus s)
        {
            switch (s)
            {
                case CheckStatus.Pass: return "#5CE1A8";
                case CheckStatus.Warn: return "#FFD166";
                case CheckStatus.Fail: return "#FF5C5C";
                default: return "#9FB4C8";
            }
        }

        private static string CheckMark(CheckStatus s)
        {
            switch (s)
            {
                case CheckStatus.Pass: return "[✓]";
                case CheckStatus.Warn: return "[!]";
                case CheckStatus.Fail: return "[✗]";
                default: return "[·]";
            }
        }

        private void LoadSettings()
        {
            try
            {
                if (!File.Exists(settingsPath)) return;
                ConfigNode node = ConfigNode.Load(settingsPath);
                if (node == null) return;
                if (node.HasValue("x") && float.TryParse(node.GetValue("x"), NumberStyles.Float, CultureInfo.InvariantCulture, out float x))
                    windowRect.x = x;
                if (node.HasValue("y") && float.TryParse(node.GetValue("y"), NumberStyles.Float, CultureInfo.InvariantCulture, out float y))
                    windowRect.y = y;
                if (node.HasValue("uiScale") && float.TryParse(node.GetValue("uiScale"), NumberStyles.Float, CultureInfo.InvariantCulture, out float sc))
                    uiScale = Mathf.Clamp(sc, 1.0f, 1.6f);
                if (node.HasValue("compactMode") && bool.TryParse(node.GetValue("compactMode"), out bool cm))
                    compactMode = cm;
                if (node.HasValue("rwyModeIndex") && int.TryParse(node.GetValue("rwyModeIndex"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int ri))
                    rwyModeIndex = Mathf.Clamp(ri, 0, RwyModes.Length - 1);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[ShuttleFlightDirector] LoadSettings failed: " + ex.Message);
            }
        }

        private void SaveSettings()
        {
            try
            {
                string dir = Path.GetDirectoryName(settingsPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                var node = new ConfigNode("SHUTTLE_FLIGHT_DIRECTOR");
                node.AddValue("x", windowRect.x.ToString("F1", CultureInfo.InvariantCulture));
                node.AddValue("y", windowRect.y.ToString("F1", CultureInfo.InvariantCulture));
                node.AddValue("uiScale", uiScale.ToString("F2", CultureInfo.InvariantCulture));
                node.AddValue("compactMode", compactMode.ToString());
                node.AddValue("rwyModeIndex", rwyModeIndex.ToString(CultureInfo.InvariantCulture));
                node.Save(settingsPath);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[ShuttleFlightDirector] SaveSettings failed: " + ex.Message);
            }
        }
    }
}
