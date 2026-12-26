using System;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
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
        private bool ttsEnabled = true;
        private float uiScale = 1.20f;
        private int rwyModeIndex = 0; // 0=AUTO, 1=09, 2=27
        private Rect windowRect = new Rect(40f, 110f, 440f, 430f);

        private readonly TrajectoriesBridge trBridge = new TrajectoriesBridge();
        private readonly TtsSpeaker tts = new TtsSpeaker();
        private VesselTelemetry telemetry;
        private AdvisorReport report = new AdvisorReport();
        private float lastSampleTime = -10f;
        private FlightPhase lastAnnouncedPhase = FlightPhase.Prelaunch;
        private bool hasAnnouncedPhase = false;
        private string lastVesselId = "";

        // Paper-texture UI assets
        private Texture2D paperBgTex;
        private Texture2D paperCardTex;
        private Texture2D paperBtnNormal;
        private Texture2D paperBtnHover;
        private Texture2D paperBtnActive;
        private Texture2D paperRuleTex;

        private GUIStyle windowStyle;
        private GUIStyle cardStyle;
        private GUIStyle headerStyle;
        private GUIStyle sectionStyle;
        private GUIStyle labelStyle;
        private GUIStyle metricStyle;
        private GUIStyle adviceStyle;
        private GUIStyle checkStyle;
        private GUIStyle buttonStyle;
        private GUIStyle activeButtonStyle;
        private GUIStyle ruleStyle;
        private float lastStyleScale = -1f;
        private bool stylesReady = false;

        public void Awake()
        {
            settingsPath = Path.Combine(KSPUtil.ApplicationRootPath, "GameData", "ShuttleFlightDirector", "Settings.cfg");
            LoadSettings();
            tts.Enabled = ttsEnabled;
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
            tts.Dispose();
            RemoveToolbarButton();
            DestroyTex(ref buttonTex);
            DestroyTex(ref paperBgTex);
            DestroyTex(ref paperCardTex);
            DestroyTex(ref paperBtnNormal);
            DestroyTex(ref paperBtnHover);
            DestroyTex(ref paperBtnActive);
            DestroyTex(ref paperRuleTex);
        }

        private static void DestroyTex(ref Texture2D tex)
        {
            if (tex != null)
            {
                Destroy(tex);
                tex = null;
            }
        }

        private void OnSceneSwitch(GameEvents.FromToAction<GameScenes, GameScenes> data)
        {
            SaveSettings();
            showWindow = false;
            tts.Stop();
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
            var bg = new Color32(243, 236, 216, 255);     // cream paper
            var header = new Color32(38, 52, 69, 255);    // navy header band
            var accent = new Color32(200, 75, 49, 255);   // NASA red-orange stripe
            var border = new Color32(90, 78, 60, 255);    // dark graphite border
            var ink = new Color32(35, 31, 26, 255);       // dark ink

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
                    if (x <= 1 || x >= size - 2 || y <= 1 || y >= size - 2)
                        tex.SetPixel(x, y, border);
                    else if (y >= size - 8)
                        tex.SetPixel(x, y, header);
                    else if (y >= size - 10)
                        tex.SetPixel(x, y, accent);
                    else
                        tex.SetPixel(x, y, bg);
                }
            }

            DrawGlyph(tex, fGlyph, 7, 8, 2, ink);
            DrawGlyph(tex, dGlyph, 21, 8, 2, ink);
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
            Vessel active = FlightGlobals.ActiveVessel;
            if (active == null) return;

            // Keep sampling even when closed only if TTS is on and window was opened; actually sample whenever visible OR TTS enabled on shuttle
            if (!showWindow && !ttsEnabled) return;

            float now = Time.unscaledTime;
            if (now - lastSampleTime >= 0.25f)
            {
                lastSampleTime = now;
                string vid = active.id.ToString();
                if (vid != lastVesselId)
                {
                    lastVesselId = vid;
                    hasAnnouncedPhase = false;
                    tts.ResetCooldowns();
                }

                telemetry = TelemetryReader.Capture(active, RwyModes[rwyModeIndex], trBridge);
                report = FlightAdvisor.Evaluate(telemetry);

                if (ttsEnabled && telemetry.Valid && (showWindow || telemetry.IsShuttle))
                {
                    ProcessTtsCallouts(telemetry, report);
                }
            }
        }

        private void ProcessTtsCallouts(VesselTelemetry t, AdvisorReport r)
        {
            if (!hasAnnouncedPhase)
            {
                hasAnnouncedPhase = true;
                lastAnnouncedPhase = t.Phase;
                return;
            }

            if (t.Phase != lastAnnouncedPhase)
            {
                lastAnnouncedPhase = t.Phase;
                string phaseLine = PhaseVoiceLine(t);
                if (!string.IsNullOrEmpty(phaseLine))
                    tts.Speak("phase_" + t.Phase, phaseLine, true, 1.0);
                return;
            }

            // Pick highest-severity advice item to voice with smart cooldown
            AdviceItem? best = null;
            for (int i = 0; i < r.Advice.Count; i++)
            {
                AdviceItem item = r.Advice[i];
                if (item.Severity == AdviceSeverity.Crit || item.Severity == AdviceSeverity.Warn)
                {
                    if (!best.HasValue || item.Severity > best.Value.Severity)
                        best = item;
                }
            }

            if (!best.HasValue) return;

            bool urgent = best.Value.Severity == AdviceSeverity.Crit;
            double cooldown = urgent ? 8.0 : 15.0;
            string spoken = CleanForSpeech(best.Value.Text);
            if (string.IsNullOrEmpty(spoken)) return;

            string key = $"{t.Phase}_{best.Value.Severity}_{spoken.Substring(0, Math.Min(6, spoken.Length))}";
            tts.Speak(key, spoken, urgent, cooldown);
        }

        private static string PhaseVoiceLine(VesselTelemetry t)
        {
            switch (t.Phase)
            {
                case FlightPhase.Ascent: return "起飞爬升阶段";
                case FlightPhase.Orbit: return "已进入轨道";
                case FlightPhase.Deorbit: return "离轨完成，准备进入大气层";
                case FlightPhase.Entry: return "进入大气再入段，注意迎角和坡度";
                case FlightPhase.Taem: return $"进入末端消能段，目标跑道 {t.Runway.Label}";
                case FlightPhase.Final: return $"进入五边进近，对准跑道 {t.Runway.Label}";
                case FlightPhase.Flare: return "开始拉平，保持机翼水平";
                case FlightPhase.Rollout: return "已接地，立即展开尾锥减速伞";
                case FlightPhase.Secured: return "已停稳，着陆完成";
                default: return "";
            }
        }

        private static string CleanForSpeech(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            string s = text
                .Replace("→", "，")
                .Replace("·", "，")
                .Replace("!", "。")
                .Replace("+", "正")
                .Replace("~", "至")
                .Replace("°", "度")
                .Replace("%", "百分之");
            s = Regex.Replace(s, @"\s+", " ").Trim();
            return s;
        }

        public void OnGUI()
        {
            if (!showWindow || FlightGlobals.ActiveVessel == null)
                return;

            EnsurePaperAssets();
            EnsureStyles();

            float targetW = (compactMode ? 390f : 445f) * uiScale;
            windowRect.width = targetW;
            windowRect = GUILayout.Window(
                WindowId,
                windowRect,
                DrawWindow,
                "NASA 航天飞机纸质检查单 · 纯提示",
                windowStyle,
                GUILayout.Width(targetW));

            windowRect.x = Mathf.Clamp(windowRect.x, 0f, Mathf.Max(0f, Screen.width - 80f));
            windowRect.y = Mathf.Clamp(windowRect.y, 0f, Mathf.Max(0f, Screen.height - 80f));
        }

        private void EnsurePaperAssets()
        {
            if (paperBgTex != null) return;

            paperBgTex = BuildPaperBgTexture(256, 256);
            paperCardTex = BuildFlatBorderedTexture(64, 64,
                new Color32(234, 224, 198, 255), // #EAE0C6 inset card
                new Color32(191, 169, 130, 255), // #BFA982 border
                1, true);
            paperBtnNormal = BuildFlatBorderedTexture(32, 32,
                new Color32(246, 240, 224, 255),
                new Color32(90, 78, 60, 255),
                1, false);
            paperBtnHover = BuildFlatBorderedTexture(32, 32,
                new Color32(226, 215, 188, 255),
                new Color32(60, 50, 36, 255),
                1, false);
            paperBtnActive = BuildFlatBorderedTexture(32, 32,
                new Color32(38, 52, 69, 255),
                new Color32(200, 75, 49, 255),
                1, false);
            paperRuleTex = new Texture2D(1, 1, TextureFormat.ARGB32, false);
            paperRuleTex.SetPixel(0, 0, new Color32(168, 155, 132, 255)); // #A89B84
            paperRuleTex.Apply();
        }

        private static Texture2D BuildPaperBgTexture(int w, int h)
        {
            var tex = new Texture2D(w, h, TextureFormat.ARGB32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            // Warm cream cardstock #F3ECD8 -> darker edge #DDD1B4, dark navy header #263445, NASA accent #C84B31
            const int headerH = 26;
            const int accentH = 3;
            const int borderPx = 2;

            for (int y = 0; y < h; y++)
            {
                int fromTop = h - 1 - y;
                for (int x = 0; x < w; x++)
                {
                    if (x < borderPx || x >= w - borderPx || y < borderPx || y >= h - borderPx)
                    {
                        tex.SetPixel(x, y, new Color32(90, 78, 60, 255)); // #5A4E3C graphite outline
                        continue;
                    }

                    if (fromTop < headerH)
                    {
                        // Subtle brushed grain on navy header
                        float hg = HashNoise(x, y) * 6f - 3f;
                        byte r = ClampByte(38 + hg);
                        byte g = ClampByte(52 + hg);
                        byte b = ClampByte(69 + hg);
                        tex.SetPixel(x, y, new Color32(r, g, b, 250));
                        continue;
                    }

                    if (fromTop < headerH + accentH)
                    {
                        tex.SetPixel(x, y, new Color32(200, 75, 49, 255)); // #C84B31 NASA red-orange rule
                        continue;
                    }

                    // Multi-scale deterministic paper fiber grain
                    float n1 = HashNoise(x, y) * 9f - 4.5f;
                    float n2 = HashNoise(x / 3, y / 3) * 5f - 2.5f;
                    float n3 = (x % 17 == 0 && (y + x * 3) % 29 < 6) ? -2.5f : 0f;
                    float grain = n1 + n2 + n3;

                    // Soft warm vignette around page edges
                    float dx = Math.Min(x, w - 1 - x) / 28f;
                    float dy = Math.Min(y, h - 1 - y) / 28f;
                    float edge = Math.Min(1f, Math.Min(dx, dy));
                    float vig = (1f - edge) * 1.0f;

                    float baseR = 243f + (221f - 243f) * vig + grain;
                    float baseG = 236f + (209f - 236f) * vig + grain * 0.95f;
                    float baseB = 216f + (180f - 216f) * vig + grain * 0.85f;

                    // Faint horizontal ruled lines every 22 px inside paper body
                    if ((fromTop - headerH - accentH) > 8 && (fromTop - headerH - accentH) % 22 == 0)
                    {
                        baseR = baseR * 0.82f + 221f * 0.18f - 4f;
                        baseG = baseG * 0.82f + 214f * 0.18f - 4f;
                        baseB = baseB * 0.82f + 196f * 0.18f - 3f;
                    }

                    tex.SetPixel(x, y, new Color32(ClampByte(baseR), ClampByte(baseG), ClampByte(baseB), 248));
                }
            }

            tex.Apply();
            return tex;
        }

        private static Texture2D BuildFlatBorderedTexture(int w, int h, Color32 fill, Color32 border, int bPx, bool grain)
        {
            var tex = new Texture2D(w, h, TextureFormat.ARGB32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    if (x < bPx || x >= w - bPx || y < bPx || y >= h - bPx)
                    {
                        tex.SetPixel(x, y, border);
                    }
                    else if (grain)
                    {
                        float g = HashNoise(x, y) * 7f - 3.5f;
                        tex.SetPixel(x, y, new Color32(
                            ClampByte(fill.r + g),
                            ClampByte(fill.g + g * 0.95f),
                            ClampByte(fill.b + g * 0.85f),
                            fill.a));
                    }
                    else
                    {
                        tex.SetPixel(x, y, fill);
                    }
                }
            }
            tex.Apply();
            return tex;
        }

        private static float HashNoise(int x, int y)
        {
            unchecked
            {
                int n = x * 374761393 + y * 668265263;
                n = (n ^ (n >> 13)) * 1274126177;
                n ^= (n >> 16);
                return (n & 0x7FFF) / 32767f;
            }
        }

        private static byte ClampByte(float v)
        {
            if (v < 0f) return 0;
            if (v > 255f) return 255;
            return (byte)v;
        }

        private void EnsureStyles()
        {
            if (stylesReady && Mathf.Abs(lastStyleScale - uiScale) < 0.01f)
                return;

            lastStyleScale = uiScale;
            stylesReady = true;

            int baseFont = Mathf.RoundToInt(13f * uiScale);
            int hdrFont = Mathf.RoundToInt(13.5f * uiScale);
            int advFont = Mathf.RoundToInt(13.2f * uiScale);
            int topPad = Mathf.RoundToInt(30 * uiScale);

            windowStyle = new GUIStyle(HighLogic.Skin.window)
            {
                fontSize = hdrFont,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.UpperCenter,
                border = new RectOffset(6, 6, 30, 6),
                padding = new RectOffset(
                    Mathf.RoundToInt(11 * uiScale),
                    Mathf.RoundToInt(11 * uiScale),
                    topPad,
                    Mathf.RoundToInt(10 * uiScale)),
                contentOffset = new Vector2(0f, Mathf.RoundToInt(4 * uiScale))
            };
            windowStyle.normal.background = paperBgTex;
            windowStyle.onNormal.background = paperBgTex;
            windowStyle.focused.background = paperBgTex;
            windowStyle.onFocused.background = paperBgTex;
            windowStyle.normal.textColor = new Color32(247, 243, 232, 255); // #F7F3E8
            windowStyle.onNormal.textColor = new Color32(247, 243, 232, 255);
            windowStyle.focused.textColor = new Color32(247, 243, 232, 255);
            windowStyle.onFocused.textColor = new Color32(247, 243, 232, 255);

            cardStyle = new GUIStyle(GUIStyle.none)
            {
                border = new RectOffset(3, 3, 3, 3),
                padding = new RectOffset(
                    Mathf.RoundToInt(8 * uiScale),
                    Mathf.RoundToInt(8 * uiScale),
                    Mathf.RoundToInt(6 * uiScale),
                    Mathf.RoundToInt(6 * uiScale)),
                margin = new RectOffset(0, 0, 2, 4)
            };
            cardStyle.normal.background = paperCardTex;

            headerStyle = new GUIStyle(HighLogic.Skin.label)
            {
                fontSize = hdrFont,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color32(27, 59, 90, 255) } // #1B3B5A navy ink
            };

            sectionStyle = new GUIStyle(HighLogic.Skin.label)
            {
                fontSize = baseFont,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color32(27, 59, 90, 255) } // #1B3B5A
            };

            labelStyle = new GUIStyle(HighLogic.Skin.label)
            {
                fontSize = baseFont,
                wordWrap = true,
                normal = { textColor = new Color32(35, 31, 26, 255) } // #231F1A
            };

            metricStyle = new GUIStyle(HighLogic.Skin.label)
            {
                fontSize = Mathf.RoundToInt(11.8f * uiScale),
                wordWrap = true,
                normal = { textColor = new Color32(51, 48, 42, 255) } // #33302A
            };

            adviceStyle = new GUIStyle(HighLogic.Skin.label)
            {
                fontSize = advFont,
                fontStyle = FontStyle.Bold,
                wordWrap = true,
                richText = true,
                padding = new RectOffset(2, 2, 2, 2)
            };

            checkStyle = new GUIStyle(HighLogic.Skin.label)
            {
                fontSize = Mathf.RoundToInt(12.2f * uiScale),
                wordWrap = true,
                richText = true,
                normal = { textColor = new Color32(35, 31, 26, 255) }
            };

            buttonStyle = new GUIStyle(HighLogic.Skin.button)
            {
                fontSize = Mathf.RoundToInt(11.2f * uiScale),
                fontStyle = FontStyle.Bold,
                border = new RectOffset(2, 2, 2, 2),
                padding = new RectOffset(6, 6, 3, 3)
            };
            buttonStyle.normal.background = paperBtnNormal;
            buttonStyle.hover.background = paperBtnHover;
            buttonStyle.active.background = paperBtnHover;
            buttonStyle.normal.textColor = new Color32(35, 31, 26, 255);
            buttonStyle.hover.textColor = new Color32(27, 59, 90, 255);
            buttonStyle.active.textColor = new Color32(27, 59, 90, 255);

            activeButtonStyle = new GUIStyle(buttonStyle);
            activeButtonStyle.normal.background = paperBtnActive;
            activeButtonStyle.hover.background = paperBtnActive;
            activeButtonStyle.active.background = paperBtnActive;
            activeButtonStyle.normal.textColor = new Color32(247, 243, 232, 255);
            activeButtonStyle.hover.textColor = new Color32(247, 243, 232, 255);

            ruleStyle = new GUIStyle(GUIStyle.none)
            {
                fixedHeight = 1f,
                margin = new RectOffset(0, 0, 4, 4)
            };
            ruleStyle.normal.background = paperRuleTex;
        }

        private void DrawWindow(int id)
        {
            // Top bar: Phase + view/zoom/close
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

            // Runway & TTS controls
            GUILayout.BeginHorizontal();
            GUILayout.Label($"跑道：{(telemetry.Valid ? telemetry.Runway.Label : "KSC")}", labelStyle);
            GUILayout.FlexibleSpace();
            for (int i = 0; i < RwyModes.Length; i++)
            {
                GUIStyle st = i == rwyModeIndex ? activeButtonStyle : buttonStyle;
                if (GUILayout.Button(RwyModeLabels[i], st))
                {
                    rwyModeIndex = i;
                    lastSampleTime = -10f;
                    SaveSettings();
                }
            }
            GUILayout.Space(4f * uiScale);
            if (GUILayout.Button(ttsEnabled ? "语音开" : "语音关", ttsEnabled ? activeButtonStyle : buttonStyle))
            {
                ttsEnabled = !ttsEnabled;
                tts.Enabled = ttsEnabled;
                SaveSettings();
            }
            if (GUILayout.Button("试音", buttonStyle))
            {
                string rwyLabel = telemetry.Valid ? telemetry.Runway.Label : "KSC 09";
                tts.SpeakImmediate($"飞行指导语音就绪，目标跑道 {rwyLabel}");
            }
            GUILayout.EndHorizontal();

            GUILayout.Box(GUIContent.none, ruleStyle);

            // Section 1: Inset Cream Advice Card
            GUILayout.Label("■ 实时 CapCom 建议", sectionStyle);
            GUILayout.BeginVertical(cardStyle);
            for (int i = 0; i < report.Advice.Count; i++)
            {
                AdviceItem item = report.Advice[i];
                string hex = SeverityColor(item.Severity);
                string tag = SeverityTag(item.Severity);
                GUILayout.Label($"<color={hex}>{tag} {item.Text}</color>", adviceStyle);
            }
            GUILayout.EndVertical();

            // Compact telemetry block
            if (telemetry.Valid)
            {
                string tgtAoA = report.HasTargetAoA ? $"/{report.TargetAoADeg:F0}°" : "";
                string hotName = telemetry.MaxSkinTempRatio >= telemetry.MaxInternalTempRatio
                    ? telemetry.HottestSkinPart : telemetry.HottestInternalPart;
                double hotK = telemetry.MaxSkinTempRatio >= telemetry.MaxInternalTempRatio
                    ? telemetry.MaxSkinTempK : telemetry.MaxInternalTempK;
                double hotPct = Math.Max(telemetry.MaxSkinTempRatio, telemetry.MaxInternalTempRatio) * 100.0;

                GUILayout.Label(
                    $"高度 {telemetry.AltitudeM / 1000.0:F1} km · 空速 {telemetry.AirspeedMs:F0} m/s (M{telemetry.Mach:F1}) · VS {telemetry.VerticalSpeedMs:+0.0;-0.0} m/s",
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
                GUILayout.Label($"最热部件：{hotName} {hotK:F0}K ({hotPct:F0}%)", metricStyle);
            }

            // Section 2: Printed Checklist (Full mode only)
            if (!compactMode && report.Checklist.Count > 0)
            {
                GUILayout.Box(GUIContent.none, ruleStyle);
                GUILayout.Label("■ 阶段检查单", sectionStyle);
                for (int i = 0; i < report.Checklist.Count; i++)
                {
                    ChecklistItem c = report.Checklist[i];
                    string col = CheckColor(c.Status);
                    string mark = CheckMark(c.Status);
                    GUILayout.Label($"<color={col}>{mark}</color> {c.Label}：{c.Detail}", checkStyle);
                }
            }

            GUILayout.Space(2f * uiScale);
            GUI.DragWindow(new Rect(0f, 0f, windowRect.width, 32f * uiScale));
        }

        private static string SeverityColor(AdviceSeverity s)
        {
            switch (s)
            {
                case AdviceSeverity.Crit: return "#B81D13"; // crimson ink
                case AdviceSeverity.Warn: return "#9E5400"; // amber-brown ink
                case AdviceSeverity.Ok: return "#166534";   // deep green ink
                default: return "#1D4E89";                  // blueprint blue ink
            }
        }

        private static string SeverityTag(AdviceSeverity s)
        {
            switch (s)
            {
                case AdviceSeverity.Crit: return "[危险]";
                case AdviceSeverity.Warn: return "[注意]";
                case AdviceSeverity.Ok: return "[正常]";
                default: return "[建议]";
            }
        }

        private static string CheckColor(CheckStatus s)
        {
            switch (s)
            {
                case CheckStatus.Pass: return "#166534";
                case CheckStatus.Warn: return "#9E5400";
                case CheckStatus.Fail: return "#B81D13";
                default: return "#5C5549";
            }
        }

        private static string CheckMark(CheckStatus s)
        {
            switch (s)
            {
                case CheckStatus.Pass: return "[☑]";
                case CheckStatus.Warn: return "[!]";
                case CheckStatus.Fail: return "[☒]";
                default: return "[☐]";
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
                if (node.HasValue("ttsEnabled") && bool.TryParse(node.GetValue("ttsEnabled"), out bool te))
                    ttsEnabled = te;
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
                node.AddValue("ttsEnabled", ttsEnabled.ToString());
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
