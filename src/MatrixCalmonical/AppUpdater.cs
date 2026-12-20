using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace MatrixCalmonical;

/// <summary>
/// Strictly opt-in, user-triggered release updater for MatrixCalmonical.
/// Never executes during screensaver playback, startup, or background timers;
/// only runs when the user explicitly clicks "Check for Updates" or passes --update.
/// </summary>
internal static class AppUpdater
{
    internal const string RepoSlug = "nonlinearsugar/MatrixCalmonical";
    internal const string LatestReleaseApiUrl = $"https://api.github.com/repos/{RepoSlug}/releases/latest";

    internal sealed record UpdateReleaseInfo(
        string TagName,
        string Version,
        string HtmlUrl,
        string AssetName,
        string AssetDownloadUrl,
        string Sha256DownloadUrl,
        long AssetSizeBytes);

    internal sealed record UpdateCheckResult(
        string CurrentVersion,
        string? LatestVersion,
        bool IsUpdateAvailable,
        UpdateReleaseInfo? Release,
        string? ErrorMessage);

    internal static string GetCurrentAssemblyVersion()
    {
        var asm = typeof(AppUpdater).Assembly;
        string? infoVer = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infoVer))
        {
            return infoVer.Split('+')[0].Trim();
        }
        return asm.GetName().Version?.ToString(3) ?? "0.0.0";
    }

    internal static bool TryParseSemVer(string? raw, out Version parsed)
    {
        parsed = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string s = raw.Trim();
        if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase))
        {
            s = s[1..];
        }
        int cut = s.IndexOfAny(new[] { '+', '-' });
        if (cut >= 0)
        {
            s = s[..cut];
        }

        string[] parts = s.Split('.');
        if (parts.Length < 2 || parts.Length > 4)
        {
            return false;
        }
        if (!int.TryParse(parts[0], out int major) || !int.TryParse(parts[1], out int minor))
        {
            return false;
        }
        int patch = 0;
        if (parts.Length >= 3 && !int.TryParse(parts[2], out patch))
        {
            return false;
        }
        if (major < 0 || minor < 0 || patch < 0)
        {
            return false;
        }

        parsed = new Version(major, minor, patch);
        return true;
    }

    internal static bool IsNewerVersion(string? currentVersion, string? candidateVersion)
    {
        if (!TryParseSemVer(currentVersion, out var cur) || !TryParseSemVer(candidateVersion, out var cand))
        {
            return false;
        }
        return cand > cur;
    }

    internal static string SelectPlatformAssetName(
        OSPlatform? osOverride = null,
        Architecture? archOverride = null,
        bool preferMsiOnWindows = true)
    {
        Architecture arch = archOverride ?? RuntimeInformation.OSArchitecture;
        bool isArm64 = arch == Architecture.Arm64;

        bool isWin = osOverride.HasValue ? osOverride.Value == OSPlatform.Windows : OperatingSystem.IsWindows();
        bool isMac = osOverride.HasValue ? osOverride.Value == OSPlatform.OSX : OperatingSystem.IsMacOS();

        if (isWin)
        {
            string ext = preferMsiOnWindows ? "msi" : "scr";
            return isArm64 ? $"MatrixCalmonical-win-arm64.{ext}" : $"MatrixCalmonical-win-x64.{ext}";
        }
        if (isMac)
        {
            return isArm64 ? "MatrixCalmonical-macos-arm64.tar.gz" : "MatrixCalmonical-macos-x64.tar.gz";
        }
        return isArm64 ? "MatrixCalmonical-linux-arm64.tar.gz" : "MatrixCalmonical-linux-x64.tar.gz";
    }

    internal static UpdateCheckResult ParseLatestReleaseJson(
        string json,
        string currentVersion,
        string expectedAssetName)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            string tagName = root.TryGetProperty("tag_name", out var tagEl) ? (tagEl.GetString() ?? "").Trim() : "";
            string htmlUrl = root.TryGetProperty("html_url", out var urlEl)
                ? (urlEl.GetString() ?? $"https://github.com/{RepoSlug}/releases/latest")
                : $"https://github.com/{RepoSlug}/releases/latest";

            if (!TryParseSemVer(tagName, out var latestSemVer))
            {
                return new UpdateCheckResult(currentVersion, null, false, null, $"Unrecognized release tag '{tagName}'.");
            }

            string latestVersionStr = $"{latestSemVer.Major}.{latestSemVer.Minor}.{latestSemVer.Build}";
            string? assetUrl = null;
            string? shaUrl = null;
            long assetSize = 0;

            if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                string expectedShaName = expectedAssetName + ".sha256";
                foreach (var asset in assetsEl.EnumerateArray())
                {
                    string name = asset.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? "") : "";
                    string dl = asset.TryGetProperty("browser_download_url", out var dEl) ? (dEl.GetString() ?? "") : "";
                    if (string.Equals(name, expectedAssetName, StringComparison.OrdinalIgnoreCase))
                    {
                        assetUrl = dl;
                        if (asset.TryGetProperty("size", out var sEl) && sEl.TryGetInt64(out long sz))
                        {
                            assetSize = sz;
                        }
                    }
                    else if (string.Equals(name, expectedShaName, StringComparison.OrdinalIgnoreCase))
                    {
                        shaUrl = dl;
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(assetUrl) || string.IsNullOrWhiteSpace(shaUrl))
            {
                return new UpdateCheckResult(
                    currentVersion,
                    latestVersionStr,
                    IsNewerVersion(currentVersion, latestVersionStr),
                    null,
                    $"Release {tagName} is missing asset '{expectedAssetName}' or its .sha256 sidecar.");
            }

            var release = new UpdateReleaseInfo(
                tagName,
                latestVersionStr,
                htmlUrl,
                expectedAssetName,
                assetUrl,
                shaUrl,
                assetSize);

            bool newer = IsNewerVersion(currentVersion, latestVersionStr);
            return new UpdateCheckResult(currentVersion, latestVersionStr, newer, release, null);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(currentVersion, null, false, null, $"Failed to parse GitHub release metadata: {ex.Message}");
        }
    }

    internal static bool VerifyFileSha256(string filePath, string sha256SidecarText, out string actualHex, out string expectedHex)
    {
        actualHex = "";
        expectedHex = "";
        if (!File.Exists(filePath) || string.IsNullOrWhiteSpace(sha256SidecarText))
        {
            return false;
        }

        string[] tokens = sha256SidecarText.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0)
        {
            return false;
        }
        expectedHex = tokens[0].Trim().ToLowerInvariant();
        if (expectedHex.Length != 64)
        {
            return false;
        }

        using var fs = File.OpenRead(filePath);
        byte[] hash = SHA256.HashData(fs);
        actualHex = Convert.ToHexString(hash).ToLowerInvariant();
        return CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.ASCII.GetBytes(actualHex),
            System.Text.Encoding.ASCII.GetBytes(expectedHex));
    }

    private static HttpClient CreateHttpClient(string currentVersion)
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("MatrixCalmonical", currentVersion));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    internal static async Task<UpdateCheckResult> CheckForUpdateAsync(
        string? currentVersion = null,
        bool preferMsiOnWindows = true,
        CancellationToken ct = default)
    {
        string cur = string.IsNullOrWhiteSpace(currentVersion) ? GetCurrentAssemblyVersion() : currentVersion.Trim();
        string assetName = SelectPlatformAssetName(preferMsiOnWindows: preferMsiOnWindows);

        try
        {
            using var http = CreateHttpClient(cur);
            using var resp = await http.GetAsync(LatestReleaseApiUrl, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(cur, null, false, null, $"GitHub API returned HTTP {(int)resp.StatusCode}.");
            }
            string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return ParseLatestReleaseJson(json, cur, assetName);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(cur, null, false, null, $"Update check failed: {ex.Message}");
        }
    }

    internal static async Task<string> DownloadAndVerifyAssetAsync(
        UpdateReleaseInfo release,
        string destinationDir,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(destinationDir);
        string binPath = Path.Combine(destinationDir, release.AssetName);
        string shaPath = binPath + ".sha256";

        using var http = CreateHttpClient(GetCurrentAssemblyVersion());

        string shaText = await http.GetStringAsync(release.Sha256DownloadUrl, ct).ConfigureAwait(false);
        await File.WriteAllTextAsync(shaPath, shaText, ct).ConfigureAwait(false);

        using (var resp = await http.GetAsync(release.AssetDownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
        {
            resp.EnsureSuccessStatusCode();
            long total = resp.Content.Headers.ContentLength ?? release.AssetSizeBytes;
            await using var netStream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using var fileStream = File.Create(binPath);

            byte[] buffer = new byte[81920];
            long received = 0;
            int read;
            while ((read = await netStream.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false)) > 0)
            {
                await fileStream.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                received += read;
                if (total > 0)
                {
                    progress?.Report(Math.Clamp((double)received / total, 0.0, 1.0));
                }
            }
        }

        if (!VerifyFileSha256(binPath, shaText, out string actualHex, out string expectedHex))
        {
            try { File.Delete(binPath); } catch { }
            throw new InvalidDataException(
                $"SHA-256 verification failed for '{release.AssetName}' (expected {expectedHex}, actual {actualHex}).");
        }

        progress?.Report(1.0);
        return binPath;
    }

    internal static bool LaunchWindowsUpgradeDetached(string verifiedPackagePath, bool passiveUi = true)
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(verifiedPackagePath))
        {
            return false;
        }

        if (verifiedPackagePath.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
        {
            string uiFlag = passiveUi ? "/passive" : "/qn";
            var psi = new ProcessStartInfo
            {
                FileName = "msiexec.exe",
                Arguments = $"/i \"{verifiedPackagePath}\" {uiFlag} /norestart",
                UseShellExecute = true
            };
            Process.Start(psi);
            return true;
        }

        if (verifiedPackagePath.EndsWith(".scr", StringComparison.OrdinalIgnoreCase))
        {
            var psi = new ProcessStartInfo
            {
                FileName = verifiedPackagePath,
                Arguments = "--install",
                UseShellExecute = true
            };
            Process.Start(psi);
            return true;
        }

        return false;
    }
}
