using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;

// Copyright © Charlie Howard 2025-2026 All rights reserved

namespace PlutoPrice_Updater.Core
{
    public static class UpdateInstaller
    {
        public const string ReleasesPage = "https://github.com/ProfessorShroom/PlutoPriceUpdater/releases/latest";
        public const string FlatpakSite = "https://flatpak.professorshroom.com/";
        public const string FlatpakRepoUrl = FlatpakSite + "repo/";
        public const string FlatpakRepoFile = FlatpakSite + "professorshroom.flatpakrepo";
        private const string OldFlatpakRepoUrl = "https://plutopriceupdaterflatpak.professorshroom.com/repo/";

        public static string? FlatpakId =>
            OperatingSystem.IsLinux() && Environment.GetEnvironmentVariable("FLATPAK_ID") is { Length: > 0 } id ? id : null;

        public static bool IsFlatpak => FlatpakId != null;

        public static string? FlatpakBranch
        {
            get
            {
                if (!IsFlatpak) return null;
                try
                {
                    bool instance = false;
                    foreach (var raw in File.ReadLines("/.flatpak-info"))
                    {
                        string line = raw.Trim();
                        if (line.StartsWith('['))
                            instance = line == "[Instance]";
                        else if (instance && line.StartsWith("branch=", StringComparison.Ordinal))
                            return line["branch=".Length..];
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
                return null;
            }
        }

        public static bool IsInstalled
        {
            get
            {
                if (OperatingSystem.IsWindows())
                {
                    string? dir = Path.GetDirectoryName(Environment.ProcessPath);
                    return dir != null && File.Exists(Path.Combine(dir, "unins000.exe"));
                }
                return MacBundlePath != null;
            }
        }

        public static bool CanCheck => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() || IsFlatpak;

        public static bool CanInstall(UpdateInfo update) =>
            OperatingSystem.IsWindows() ? IsInstalled
            : OperatingSystem.IsMacOS() ? IsInstalled && update.MacUrl != null
            : IsFlatpak;

        public static string ManualDownloadUrl(UpdateInfo update) =>
            OperatingSystem.IsWindows() ? update.PortableUrl
            : OperatingSystem.IsMacOS() ? update.MacUrl ?? ReleasesPage
            : ReleasesPage;

        public static string? MacBundlePath
        {
            get
            {
                if (!OperatingSystem.IsMacOS() || Environment.ProcessPath is not { } exe) return null;
                var macOs = Directory.GetParent(exe);
                var contents = macOs?.Parent;
                var bundle = contents?.Parent;
                if (macOs?.Name != "MacOS" || contents?.Name != "Contents" || bundle == null
                    || !bundle.Name.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
                    return null;
                return bundle.FullName;
            }
        }

        public static async Task DownloadAndRunAsync(UpdateInfo update, Action<string> log)
        {
            if (OperatingSystem.IsMacOS())
            {
                await InstallMacAsync(update, log);
                return;
            }

            if (IsFlatpak)
            {
                await UpdateFlatpakAsync(update, log);
                return;
            }

            string setup = Path.Combine(Path.GetTempPath(), $"PlutoPriceUpdater-Setup-{update.Label}.exe");
            await DownloadAsync(update.DownloadUrl, setup, log);

            log("Installing update - the app will close and reopen.");
            Process.Start(new ProcessStartInfo
            {
                FileName = setup,
                Arguments = "/SILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /RELAUNCH=1",
                UseShellExecute = true,
            });
        }

        private static async Task InstallMacAsync(UpdateInfo update, Action<string> log)
        {
            string bundle = MacBundlePath ?? throw new InvalidOperationException("This copy isn't running from a .app, so it can't update itself.");
            string url = update.MacUrl ?? throw new InvalidOperationException("This release has no Mac download.");
            string parent = Path.GetDirectoryName(bundle)!;

            string work = Path.Combine(parent, $".PlutoPriceUpdater-update-{Guid.NewGuid():N}");
            try
            {
                Directory.CreateDirectory(work);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                throw new InvalidOperationException($"The app can't write to {parent}, so it can't replace itself. Download the update yourself instead.", ex);
            }

            try
            {
                string zip = Path.Combine(work, "update.zip");
                await DownloadAsync(url, zip, log);

                string extracted = Path.Combine(work, "app");
                Directory.CreateDirectory(extracted);
                await RunAsync("/usr/bin/ditto", "-x", "-k", zip, extracted);
                File.Delete(zip);

                string newApp = Directory.GetDirectories(extracted, "*.app").FirstOrDefault()
                    ?? throw new InvalidDataException("The update download doesn't contain the app.");
                if (!File.Exists(Path.Combine(newApp, "Contents", "Info.plist")))
                    throw new InvalidDataException("The update download doesn't contain a complete app.");

                log("Checking the update's signature...");
                await RunAsync("/usr/bin/codesign", "--verify", "--deep", "--strict", newApp);

                string script = Path.Combine(work, "install.sh");
                await File.WriteAllTextAsync(script, MacInstallScript);

                log("Installing update - the app will close and reopen.");
                var start = new ProcessStartInfo("/bin/sh") { UseShellExecute = false };
                foreach (var arg in new[] { script, Environment.ProcessId.ToString(), bundle, newApp, work })
                    start.ArgumentList.Add(arg);
                Process.Start(start);
            }
            catch
            {
                try { Directory.Delete(work, true); } catch { }
                throw;
            }
        }

        private static Task UpdateFlatpakAsync(UpdateInfo update, Action<string> log)
        {
            string target = update.Beta is not null || UpdateChecker.WantsBetas(AppConfig.Load()) ? "beta" : "master";
            return InstallFlatpakBranchAsync(target, $"v{update.Label}", log);
        }

        public static bool CanSwitchToBetaChannel => IsFlatpak && FlatpakBranch != "beta";

        public static Task SwitchToBetaChannelAsync(Action<string> log) =>
            InstallFlatpakBranchAsync("beta", "the newest version", log);

        private static async Task InstallFlatpakBranchAsync(string target, string label, Action<string> log)
        {
            string id = FlatpakId ?? throw new InvalidOperationException("This copy isn't running as a Flatpak.");
            string branch = FlatpakBranch ?? "master";

            string installed = $"{id}//{branch}";
            string scope = (await HostAsync("flatpak", "info", "--user", installed)).ExitCode == 0 ? "--user" : "--system";

            var origin = await HostAsync("flatpak", "info", "--show-origin", scope, installed);
            if (origin.ExitCode != 0)
                throw new InvalidOperationException(HostError("flatpak info", origin));
            string remote = origin.Output.Trim();

            var remotes = await HostAsync("flatpak", "remotes", scope, "--show-disabled", "--columns=name,url,options");
            var line = remotes.Output.Split('\n').Select(l => l.Split('\t')).FirstOrDefault(c => c[0].Trim() == remote);
            string url = line is { Length: > 1 } ? line[1].Trim() : "";
            string options = line is { Length: > 2 } ? line[2] : "";
            bool current = url.TrimEnd('/') == FlatpakRepoUrl.TrimEnd('/');
            bool old = url.TrimEnd('/') == OldFlatpakRepoUrl.TrimEnd('/');
            if (url.Length == 0 || old || (current && (options.Contains("no-gpg-verify") || options.Contains("disabled"))))
            {
                log("Connecting this copy to the ProfessorShroom Flatpak repository...");
                await ConnectFlatpakRemoteAsync(scope, remote);
            }

            string wanted = $"{id}//{target}";
            string before = (await HostAsync("flatpak", "info", "--show-commit", scope, wanted)).Output.Trim();

            (int ExitCode, string Output, string Error) result;
            if (target == branch)
            {
                log($"Updating to {label} with Flatpak...");
                result = await HostAsync("flatpak", "update", scope, "--noninteractive", "-y", wanted);
            }
            else
            {
                log(target == "beta"
                    ? $"Moving to the beta channel, {label}..."
                    : $"Moving to full releases, {label}...");
                result = await HostAsync("flatpak", "install", scope, "--noninteractive", "-y", "--or-update", remote, wanted);
            }

            string after = (await HostAsync("flatpak", "info", "--show-commit", scope, wanted)).Output.Trim();
            if (result.ExitCode != 0)
                throw new InvalidOperationException(HostError(target == branch ? "flatpak update" : "flatpak install", result));
            if (after.Length == 0 || after == before)
            {
                string warning = LastLine(result.Error);
                throw new InvalidOperationException(warning.Length > 0
                    ? $"Flatpak didn't install anything: {warning}"
                    : $"{label} isn't in the Flatpak repository yet. It's added a few minutes after each release, so try again shortly.");
            }

            log(target == branch ? "Update installed - the app will close and reopen." : "Done - the app will close and reopen.");
            string script = target == branch
                ? $"sleep 2; exec flatpak run --branch={target} {id}"
                : $"sleep 2; flatpak uninstall {scope} --noninteractive -y {installed}; flatpak make-current {scope} {id} {target}; exec flatpak run --branch={target} {id}";
            var relaunch = new ProcessStartInfo("flatpak-spawn") { UseShellExecute = false };
            foreach (var arg in new[] { "--host", "sh", "-c", script })
                relaunch.ArgumentList.Add(arg);
            Process.Start(relaunch);
        }

        private static async Task ConnectFlatpakRemoteAsync(string scope, string remote)
        {
            string repoFile;
            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(1) })
                repoFile = await http.GetStringAsync(FlatpakRepoFile);

            string key = repoFile.Split('\n').Select(l => l.Trim())
                .FirstOrDefault(l => l.StartsWith("GPGKey=", StringComparison.Ordinal))?["GPGKey=".Length..]
                ?? throw new InvalidDataException("The Flatpak repository file has no signing key.");

            string cache = Environment.GetEnvironmentVariable("XDG_CACHE_HOME") is { Length: > 0 } c ? c : Path.GetTempPath();
            Directory.CreateDirectory(cache);
            string keyFile = Path.Combine(cache, "plutopriceupdater-repo.gpg");
            await File.WriteAllBytesAsync(keyFile, Convert.FromBase64String(key));
            try
            {
                var modify = await HostAsync("flatpak", "remote-modify", scope, "--enable", $"--url={FlatpakRepoUrl}",
                    $"--gpg-import={keyFile}", "--gpg-verify", remote);
                if (modify.ExitCode != 0)
                    throw new InvalidOperationException(HostError("flatpak remote-modify", modify));
            }
            finally
            {
                File.Delete(keyFile);
            }
        }

        private static async Task<(int ExitCode, string Output, string Error)> HostAsync(params string[] args)
        {
            var start = new ProcessStartInfo("flatpak-spawn")
            {
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
            };
            start.ArgumentList.Add("--host");
            foreach (var arg in args)
                start.ArgumentList.Add(arg);

            Process process;
            try
            {
                process = Process.Start(start) ?? throw new InvalidOperationException("Couldn't run flatpak-spawn.");
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                throw new InvalidOperationException("Couldn't reach Flatpak outside the sandbox. Update with the update script or `flatpak update` instead.", ex);
            }

            using (process)
            {
                var stdout = process.StandardOutput.ReadToEndAsync();
                var stderr = process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync();
                return (process.ExitCode, await stdout, await stderr);
            }
        }

        private static string HostError(string command, (int ExitCode, string Output, string Error) result)
        {
            string detail = LastLine(result.Error);
            if (detail.Length == 0) detail = LastLine(result.Output);
            if (detail.Contains("org.freedesktop.Flatpak", StringComparison.Ordinal))
                return "This copy isn't allowed to run Flatpak outside its sandbox. Update with the update script or `flatpak update` instead.";
            return $"{command} failed{(detail.Length > 0 ? ": " + detail : $" (exit code {result.ExitCode})")}";
        }

        private static string LastLine(string text) =>
            text.Split('\n', '\r').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0) ?? "";

        private const string MacInstallScript = """
            pid="$1"; old="$2"; new="$3"; work="$4"
            while kill -0 "$pid" 2>/dev/null; do sleep 0.5; done
            backup="$work/previous.app"
            if mv "$old" "$backup"; then
              if mv "$new" "$old"; then
                rm -rf "$backup"
              else
                mv "$backup" "$old"
              fi
            fi
            xattr -dr com.apple.quarantine "$old" 2>/dev/null
            open "$old"
            rm -rf "$work"
            """;

        private static async Task RunAsync(string file, params string[] args)
        {
            var start = new ProcessStartInfo(file)
            {
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
            };
            foreach (var arg in args)
                start.ArgumentList.Add(arg);

            using var process = Process.Start(start) ?? throw new InvalidOperationException($"Couldn't run {file}.");
            var stderr = process.StandardError.ReadToEndAsync();
            await process.StandardOutput.ReadToEndAsync();
            await process.WaitForExitAsync();
            if (process.ExitCode != 0)
                throw new InvalidOperationException($"{Path.GetFileName(file)} failed: {(await stderr).Trim()}");
        }

        private static async Task DownloadAsync(string url, string destination, Action<string> log)
        {
            string partial = destination + ".download";

            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) })
            using (var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead))
            {
                response.EnsureSuccessStatusCode();
                long? total = response.Content.Headers.ContentLength;

                await using (var source = await response.Content.ReadAsStreamAsync())
                await using (var target = File.Create(partial))
                {
                    var buffer = new byte[81920];
                    long done = 0;
                    int lastReported = -1;
                    int read;
                    while ((read = await source.ReadAsync(buffer)) > 0)
                    {
                        await target.WriteAsync(buffer.AsMemory(0, read));
                        done += read;
                        if (total is > 0)
                        {
                            int percent = (int)(done * 100 / total.Value);
                            if (percent / 10 != lastReported / 10)
                            {
                                lastReported = percent;
                                log($"Downloading update: {percent}%");
                            }
                        }
                    }
                }

                if (total is > 0 && new FileInfo(partial).Length != total.Value)
                    throw new IOException("The update download was incomplete.");
            }

            File.Move(partial, destination, overwrite: true);
        }
    }
}
