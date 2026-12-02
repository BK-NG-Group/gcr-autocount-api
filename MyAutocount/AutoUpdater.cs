using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace GCR_autocount_api
{
    /// <summary>
    /// Self-update from GitHub releases (read-only check + staged apply).
    /// Polls releases/latest for the configured repo, compares the tag against
    /// the stamped assembly version, and — when a newer stable tag exists and
    /// autoUpdate is enabled (settings.json, missing = enabled) — downloads
    /// the release zip, verifies it, stages it under update\, then hands over
    /// to a small batch file: the batch waits for this process to exit, copies
    /// the staged files over the install (never touching settings.json/logs),
    /// and relaunches the exe. Rollback = previous GitHub release (kept online).
    /// </summary>
    static class AutoUpdater
    {
        private static Timer _timer;
        private static readonly object _lock = new object();
        private static bool _checking;
        private static bool _applyInProgress;

        // First check runs a few minutes after startup so a missed release is
        // picked up soon after a restart, without racing the server coming up.
        private static readonly TimeSpan FirstCheckDelay = TimeSpan.FromMinutes(5);

        public static string LatestTag { get; private set; }
        public static string LastCheckTime { get; private set; }
        public static string LastError { get; private set; }
        public static string LastAppliedTag { get; private set; }

        public static void Start()
        {
            try
            {
                MySettings settings = ReadSettings();
                if (settings != null && !settings.AutoUpdateEnabled())
                {
                    Utils.Log("Auto-update disabled via settings.json (\"autoUpdate\": false).");
                    return;
                }
                int hours = settings != null ? settings.UpdateCheckHours() : 6;
                _timer = new Timer(OnTimer, null, FirstCheckDelay, TimeSpan.FromHours(hours));
                Utils.Log("Auto-update check scheduled (repo " + Repo(settings) + ", every " + hours + "h, first check in 5 min).");
            }
            catch (Exception ex)
            {
                Utils.Log("Auto-update scheduler failed to start: " + ex.Message);
            }
        }

        public static void Stop()
        {
            try
            {
                if (_timer != null)
                {
                    _timer.Change(Timeout.Infinite, Timeout.Infinite);
                    _timer.Dispose();
                    _timer = null;
                }
            }
            catch { }
        }

        private static void OnTimer(object state)
        {
            try
            {
                MySettings settings = ReadSettings();
                if (settings != null && !settings.AutoUpdateEnabled())
                    return;
                CheckNow(settings, allowApply: true);
            }
            catch (Exception ex)
            {
                Utils.Log("Auto-update timer error: " + ex.Message);
            }
        }

        public static object CheckNow(bool allowApply)
        {
            return CheckNow(ReadSettings(), allowApply);
        }

        private static object CheckNow(MySettings settings, bool allowApply)
        {
            lock (_lock)
            {
                if (_applyInProgress)
                    return Result(false, "An update is already being applied; please wait for the restart.");
                if (_checking)
                    return Result(false, "A check is already running; try again shortly.");
                _checking = true;
            }

            try
            {
                string current = Utils.AppVersion;
                if (string.IsNullOrEmpty(current) || current == "?")
                    return Fail("Current version unknown (unstamped local build); skipping update check.");

                string repo = Repo(settings);
                JObject release = FetchLatestRelease(repo);
                if (release == null)
                    return Fail("Could not reach GitHub releases for " + repo + " (" + LastError + ").");

                string tag = (release["tag_name"] ?? "").ToString().Trim();
                Version latest = ParseTag(tag);
                Version mine = ParseTag(current);
                LatestTag = tag;
                LastCheckTime = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                if (latest == null)
                    return Fail("Unrecognised release tag '" + tag + "'.");
                if (mine != null && latest <= mine)
                    return Result(false, "Up to date (current v" + current + ", latest " + tag + ").");

                string assetUrl = PickAsset(release, tag);
                if (string.IsNullOrEmpty(assetUrl))
                    return Fail("Release " + tag + " has no GCR-autocount-api zip asset.");

                bool enabled = settings == null || settings.AutoUpdateEnabled();
                if (!allowApply || !enabled)
                    return Result(true, "Update available: " + tag + " (current v" + current + ")." +
                        (enabled ? " Re-run with apply=true to install." : " Enable with \"autoUpdate\": true in settings.json, then re-run with apply=true."));

                if (tag == LastAppliedTag)
                    return Fail("Update " + tag + " was already installed in this session but the running build is still v" + current + "; the file copy may have failed - see update\\apply.log.");
                _applyInProgress = true;
                try
                {
                    DownloadAndStage(repo, tag, assetUrl);
                }
                catch (Exception ex)
                {
                    _applyInProgress = false;
                    return Fail("Update " + tag + " download/stage failed: " + ex.Message);
                }
                LastAppliedTag = tag;
                return new
                {
                    updateAvailable = true,
                    applied = true,
                    currentVersion = current,
                    latestTag = tag,
                    message = "Update " + tag + " staged. The server is restarting on the new build now."
                };
            }
            finally
            {
                lock (_lock) { _checking = false; }
            }
        }

        public static object GetStatus()
        {
            MySettings settings = ReadSettings();
            string current = Utils.AppVersion;
            Version latest = ParseTag(LatestTag ?? "");
            Version mine = ParseTag(current ?? "");
            return new
            {
                enabled = settings == null || settings.AutoUpdateEnabled(),
                repo = Repo(settings),
                checkHours = settings != null ? settings.UpdateCheckHours() : 6,
                currentVersion = current,
                latestTag = LatestTag,
                lastCheckTime = LastCheckTime,
                updateAvailable = latest != null && mine != null && latest > mine,
                applyingUpdate = _applyInProgress,
                lastAppliedTag = LastAppliedTag,
                lastError = LastError
            };
        }

        public static void BeginRestart()
        {
            // Called after the HTTP response has been handed to Nancy: give the
            // socket a moment to flush, then exit so the apply batch can proceed.
            try
            {
                new Timer(state => { try { Environment.Exit(0); } catch { } }, null, 2000, Timeout.Infinite);
            }
            catch
            {
                try { Environment.Exit(0); } catch { }
            }
        }

        private static MySettings ReadSettings()
        {
            try { return MySettings.GetMySettings(); } catch { return null; }
        }

        private static string Repo(MySettings settings)
        {
            try
            {
                if (settings != null)
                    return settings.UpdateRepo();
            }
            catch { }
            return MySettings.DefaultGithubRepo;
        }

        private static object Result(bool available, string message)
        {
            LastError = null;
            return new
            {
                updateAvailable = available,
                applied = false,
                currentVersion = Utils.AppVersion,
                latestTag = LatestTag,
                lastCheckTime = LastCheckTime,
                message = message
            };
        }

        private static object Fail(string message)
        {
            LastError = message;
            Utils.Log("Auto-update: " + message);
            return new
            {
                updateAvailable = false,
                applied = false,
                currentVersion = Utils.AppVersion,
                latestTag = LatestTag,
                lastCheckTime = LastCheckTime,
                message = message
            };
        }

        private static Version ParseTag(string tag)
        {
            try
            {
                string t = (tag ?? "").Trim().TrimStart('v', 'V');
                if (string.IsNullOrEmpty(t)) return null;
                Version v;
                if (Version.TryParse(t, out v)) return v;
                // Tolerate two-part tags like "1.0"
                string[] parts = t.Split('.');
                if (parts.Length == 2 && int.TryParse(parts[0], out int a) && int.TryParse(parts[1], out int b))
                    return new Version(a, b, 0);
            }
            catch { }
            return null;
        }

        private static JObject FetchLatestRelease(string repo)
        {
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
            try
            {
                var req = (HttpWebRequest)WebRequest.Create("https://api.github.com/repos/" + repo + "/releases/latest");
                req.Method = "GET";
                req.Accept = "application/vnd.github+json";
                req.UserAgent = "GCR-autocount-api/" + Utils.AppVersion;
                req.Timeout = 30000;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream()))
                {
                    return JObject.Parse(sr.ReadToEnd());
                }
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return null;
            }
        }

        private static string PickAsset(JObject release, string tag)
        {
            try
            {
                var assets = release["assets"] as JArray;
                if (assets == null) return null;
                string exact = "GCR-autocount-api-" + tag + ".zip";
                foreach (JObject a in assets)
                {
                    string name = (a["name"] ?? "").ToString();
                    if (string.Equals(name, exact, StringComparison.OrdinalIgnoreCase))
                        return (a["browser_download_url"] ?? "").ToString();
                }
                foreach (JObject a in assets)
                {
                    string name = (a["name"] ?? "").ToString();
                    if (name.StartsWith("GCR-autocount-api-", StringComparison.OrdinalIgnoreCase)
                        && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                        return (a["browser_download_url"] ?? "").ToString();
                }
            }
            catch { }
            return null;
        }

        private static void DownloadAndStage(string repo, string tag, string assetUrl)
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string updateDir = Path.Combine(baseDir, "update");
            string stageDir = Path.Combine(updateDir, "new");
            string zipPath = Path.Combine(updateDir, "GCR-autocount-api-" + tag + ".zip");
            Directory.CreateDirectory(updateDir);

            // Drop superseded zips so repeated updates don't pile up 170MB files.
            try
            {
                foreach (string old in Directory.GetFiles(updateDir, "GCR-autocount-api-*.zip"))
                {
                    if (!old.EndsWith(tag + ".zip", StringComparison.OrdinalIgnoreCase))
                        File.Delete(old);
                }
            }
            catch { }

            Utils.Log("Auto-update: downloading " + tag + " from github.com/" + repo + " ...");
            using (var wc = new WebClient())
            {
                wc.Headers.Add(HttpRequestHeader.UserAgent, "GCR-autocount-api/" + Utils.AppVersion);
                wc.DownloadFile(assetUrl, zipPath);
            }

            // Verify before touching anything live.
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                bool hasExe = zip.Entries.Any(e =>
                    string.Equals(e.FullName, "GCR-autocount-api.exe", StringComparison.OrdinalIgnoreCase));
                if (!hasExe)
                    throw new Exception("zip has no top-level GCR-autocount-api.exe; refusing to apply.");
            }

            if (Directory.Exists(stageDir))
                Directory.Delete(stageDir, true);
            Directory.CreateDirectory(stageDir);
            ZipFile.ExtractToDirectory(zipPath, stageDir);

            File.WriteAllText(Path.Combine(updateDir, "apply-update.bat"), BuildBatch());

            // In service mode the SCM owns the process lifetime, so the batch
            // restarts the service (net start) instead of launching a second
            // exe that would fight the service over the HTTP port.
            string mode = Environment.UserInteractive ? "console" : "service";
            var psi = new ProcessStartInfo
            {
                FileName = Path.Combine(updateDir, "apply-update.bat"),
                Arguments = Process.GetCurrentProcess().Id + " \"" + baseDir.TrimEnd('\\') + "\" " + mode,
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = updateDir
            };
            Process.Start(psi);
            Utils.Log("Auto-update: " + tag + " staged and apply batch launched; restarting now.");
            BeginRestart();
        }

        private static string BuildBatch()
        {
            // %1 = PID of the server process that spawned us, %2 = install dir.
            // Wait for the server to exit (its files are locked until then),
            // copy the staged build over, then relaunch with defaults and exit.
            // NOTE: xcopy /EXCLUDE matches against the FULL source path, so a
            // pattern like \update\ excludes everything staged under update\new\
            // (that bug shipped once: "0 File(s) copied", endless update loop).
            // robocopy /XD matches directory names instead, which is what we want.
            return "@echo off\r\n" +
                "setlocal\r\n" +
                "set \"LOG=%~dp0apply.log\"\r\n" +
                "echo [%DATE% %TIME%] apply-update started for PID %1 >> \"%LOG%\"\r\n" +
                ":waitpid\r\n" +
                "tasklist /FI \"PID eq %1\" 2>nul | find \"%1\" >nul\r\n" +
                "if not errorlevel 1 (\r\n" +
                "  timeout /t 2 /nobreak >nul\r\n" +
                "  goto waitpid\r\n" +
                ")\r\n" +
                "echo [%DATE% %TIME%] server stopped, copying staged files >> \"%LOG%\"\r\n" +
                "robocopy \"%~dp0new\" \"%2\" /E /IS /IT /XF settings.json /XD logs update /NFL /NDL /NJH /NJS >> \"%LOG%\" 2>&1\r\n" +
                "set RC=%ERRORLEVEL%\r\n" +
                "echo [%DATE% %TIME%] robocopy exit %RC% >> \"%LOG%\"\r\n" +
                "if %RC% GEQ 8 (\r\n" +
                "  echo [%DATE% %TIME%] COPY FAILED, not restarting >> \"%LOG%\"\r\n" +
                "  endlocal\r\n" +
                "  exit /b 1\r\n" +
                ")\r\n" +
                "rmdir /S /Q \"%~dp0new\" >> \"%LOG%\" 2>&1\r\n" +
                "if exist \"%2\\publish\" rmdir /S /Q \"%2\\publish\" >> \"%LOG%\" 2>&1\r\n" +
                "if exist \"%2\\fr.zip\" del \"%2\\fr.zip\" >> \"%LOG%\" 2>&1\r\n" +
                "if /I \"%3\"==\"service\" (\r\n" +
                "  net start \"" + MyService.WindowsServiceName + "\" >> \"%LOG%\" 2>&1\r\n" +
                ") else (\r\n" +
                "  start \"\" \"%2\\GCR-autocount-api.exe\" >> \"%LOG%\" 2>&1\r\n" +
                ")\r\n" +
                "echo [%DATE% %TIME%] relaunched, apply-update done >> \"%LOG%\"\r\n" +
                "endlocal\r\n";
        }
    }
}
