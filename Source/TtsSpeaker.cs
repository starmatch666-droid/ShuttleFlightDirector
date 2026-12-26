using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEngine;

namespace ShuttleFlightDirector
{
    public sealed class TtsSpeaker : IDisposable
    {
        private Process worker;
        private StreamWriter stdin;
        private bool disposed;
        private bool failed;

        private float lastAnySpeakTime = -100f;
        private readonly Dictionary<string, float> lastKeySpeakTime = new Dictionary<string, float>(StringComparer.Ordinal);
        private string lastSpokenText = "";

        public bool Enabled { get; set; } = true;
        public bool Available => !failed && !disposed;

        private const string WorkerScript =
            "Add-Type -AssemblyName System.Speech; " +
            "$s = New-Object System.Speech.Synthesis.SpeechSynthesizer; " +
            "$v = $s.GetInstalledVoices() | Where-Object { $_.Enabled -and $_.VoiceInfo.Culture.Name -eq 'en-US' } | Select-Object -First 1; " +
            "if (-not $v) { $v = $s.GetInstalledVoices() | Where-Object { $_.Enabled -and $_.VoiceInfo.Culture.Name -like 'en*' } | Select-Object -First 1 }; " +
            "if ($v) { $s.SelectVoice($v.VoiceInfo.Name) }; " +
            "$s.Rate = 1; $s.Volume = 92; " +
            "while (($line = [Console]::In.ReadLine()) -ne $null) { " +
            "  if ($line -eq '__EXIT__') { break }; " +
            "  try { " +
            "    if ($line.StartsWith('URGENT:')) { " +
            "      $s.SpeakAsyncCancelAll(); " +
            "      $b = [Convert]::FromBase64String($line.Substring(7)); " +
            "      $t = [Text.Encoding]::UTF8.GetString($b); " +
            "      [void]$s.SpeakAsync($t); " +
            "    } elseif ($line.StartsWith('NORMAL:')) { " +
            "      $b = [Convert]::FromBase64String($line.Substring(7)); " +
            "      $t = [Text.Encoding]::UTF8.GetString($b); " +
            "      [void]$s.SpeakAsync($t); " +
            "    } " +
            "  } catch {} " +
            "}; " +
            "$s.SpeakAsyncCancelAll(); $s.Dispose();";

        private bool EnsureStarted()
        {
            if (disposed || failed) return false;
            if (worker != null && !worker.HasExited && stdin != null) return true;

            try
            {
                string encodedCmd = Convert.ToBase64String(Encoding.Unicode.GetBytes(WorkerScript));
                var psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand " + encodedCmd,
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = false,
                    RedirectStandardError = false
                };

                worker = Process.Start(psi);
                if (worker == null)
                {
                    failed = true;
                    return false;
                }
                stdin = worker.StandardInput;
                stdin.AutoFlush = true;
                return true;
            }
            catch (Exception ex)
            {
                failed = true;
                UnityEngine.Debug.LogWarning("[ShuttleFlightDirector] TTS worker failed to start: " + ex.Message);
                return false;
            }
        }

        public void Speak(string eventKey, string chineseText, bool urgent, double cooldownSec)
        {
            if (!Enabled || string.IsNullOrWhiteSpace(chineseText)) return;

            float now = Time.unscaledTime;
            float minGap = urgent ? 0.8f : 2.6f;
            if (now - lastAnySpeakTime < minGap) return;

            if (!string.IsNullOrEmpty(eventKey) && lastKeySpeakTime.TryGetValue(eventKey, out float prevKeyTime))
            {
                if (now - prevKeyTime < cooldownSec) return;
            }

            if (!urgent && chineseText == lastSpokenText && now - lastAnySpeakTime < Math.Max(cooldownSec, 12.0))
                return;

            if (!SendLine(urgent ? "URGENT:" : "NORMAL:", chineseText)) return;

            lastAnySpeakTime = now;
            lastSpokenText = chineseText;
            if (!string.IsNullOrEmpty(eventKey))
                lastKeySpeakTime[eventKey] = now;
        }

        public void SpeakImmediate(string chineseText)
        {
            if (string.IsNullOrWhiteSpace(chineseText)) return;
            if (!SendLine("URGENT:", chineseText)) return;
            lastAnySpeakTime = Time.unscaledTime;
            lastSpokenText = chineseText;
        }

        public void ResetCooldowns()
        {
            lastKeySpeakTime.Clear();
            lastSpokenText = "";
        }

        private bool SendLine(string prefix, string text)
        {
            if (!EnsureStarted()) return false;
            try
            {
                string b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
                stdin.WriteLine(prefix + b64);
                stdin.Flush();
                return true;
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogWarning("[ShuttleFlightDirector] TTS write failed: " + ex.Message);
                failed = true;
                return false;
            }
        }

        public void Stop()
        {
            if (stdin != null)
            {
                try
                {
                    stdin.WriteLine("__EXIT__");
                    stdin.Flush();
                }
                catch { }
                try { stdin.Close(); } catch { }
                stdin = null;
            }

            if (worker != null)
            {
                try
                {
                    if (!worker.HasExited && !worker.WaitForExit(400))
                        worker.Kill();
                }
                catch { }
                try { worker.Dispose(); } catch { }
                worker = null;
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            Stop();
        }
    }
}
