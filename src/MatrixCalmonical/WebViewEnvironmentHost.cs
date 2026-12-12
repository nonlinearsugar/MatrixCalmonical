using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;

namespace MatrixCalmonical;

public static class WebViewEnvironmentHost
{
    private static readonly object SyncLock = new();
    private static readonly Dictionary<string, Task<CoreWebView2Environment>> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static Task<CoreWebView2Environment> GetSharedEnvironmentAsync(
        EffectivePowerProfile powerProfile,
        string? explicitScope = null)
    {
        string key = string.IsNullOrWhiteSpace(explicitScope)
            ? powerProfile.ToString()
            : explicitScope;

        lock (SyncLock)
        {
            if (Cache.TryGetValue(key, out var existing) && !existing.IsFaulted && !existing.IsCanceled)
            {
                return existing;
            }

            var created = CreateEnvironmentAsync(key, powerProfile);
            Cache[key] = created;
            return created;
        }
    }

    /// <summary>
    /// Drops the cached environment for a scope. When <paramref name="failedEnvironment"/> is supplied, the cache entry
    /// is only removed if it still refers to that exact instance, so late ProcessFailed events from sibling WebViews
    /// cannot evict an environment that was already recreated (which would spawn duplicate browser processes).
    /// </summary>
    public static void InvalidateEnvironment(
        EffectivePowerProfile powerProfile,
        CoreWebView2Environment? failedEnvironment = null,
        string? explicitScope = null)
    {
        string key = string.IsNullOrWhiteSpace(explicitScope)
            ? powerProfile.ToString()
            : explicitScope;

        lock (SyncLock)
        {
            if (!Cache.TryGetValue(key, out var cached))
            {
                return;
            }

            if (failedEnvironment is not null &&
                cached.IsCompletedSuccessfully &&
                !ReferenceEquals(cached.Result, failedEnvironment))
            {
                return;
            }

            Cache.Remove(key);
        }
    }

    public static bool IsWebView2RuntimeAvailable(out string? version)
    {
        try
        {
            version = CoreWebView2Environment.GetAvailableBrowserVersionString();
            return !string.IsNullOrWhiteSpace(version);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            version = null;
            return false;
        }
        catch
        {
            version = null;
            return false;
        }
    }

    internal static IReadOnlyList<string> GetCandidateUserDataFolders(
        string key,
        string? localAppDataOverride = null,
        string? tempPathOverride = null)
    {
        string scopeSlug = SanitizeScopeSlug(key);
        string localAppData = localAppDataOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string tempRoot = tempPathOverride ?? Path.GetTempPath();
        if (string.IsNullOrWhiteSpace(tempRoot))
        {
            tempRoot = AppContext.BaseDirectory;
        }

        var candidates = new List<string>(3);
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            candidates.Add(Path.Combine(localAppData, "MatrixCalmonical", $"wv2-{scopeSlug}"));
        }

        candidates.Add(Path.Combine(tempRoot, "MatrixCalmonical", $"wv2-{scopeSlug}"));
        string shortGuid = Guid.NewGuid().ToString("N")[..8];
        candidates.Add(Path.Combine(
            tempRoot,
            "MatrixCalmonical",
            $"wv2-{scopeSlug}-{Environment.ProcessId}-{shortGuid}"));
        return candidates;
    }

    private static string SanitizeScopeSlug(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return "default";
        }

        char[] invalid = Path.GetInvalidFileNameChars();
        var chars = key.Trim().ToLowerInvariant().ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            if (Array.IndexOf(invalid, chars[i]) >= 0 || char.IsWhiteSpace(chars[i]))
            {
                chars[i] = '_';
            }
        }
        return new string(chars);
    }

    private static async Task<CoreWebView2Environment> CreateEnvironmentAsync(
        string key,
        EffectivePowerProfile powerProfile)
    {
        string gpuFlag = powerProfile == EffectivePowerProfile.LowPower
            ? "--force_low_power_gpu"
            : "--force_high_performance_gpu";

        string args =
            $"{gpuFlag} " +
            "--no-proxy-server " +
            "--disable-background-networking " +
            "--disable-component-update " +
            "--disable-sync " +
            "--disable-renderer-backgrounding " +
            "--disable-background-timer-throttling " +
            "--disable-backgrounding-occluded-windows " +
            "--disable-features=CalculateNativeWinOcclusion " +
            "--autoplay-policy=no-user-gesture-required";

        var options = new CoreWebView2EnvironmentOptions(args);
        CleanupStaleFallbackProfilesBestEffort(Path.Combine(Path.GetTempPath(), "MatrixCalmonical"));
        var candidates = GetCandidateUserDataFolders(key);
        Exception? lastError = null;

        foreach (string userDataFolder in candidates)
        {
            try
            {
                Directory.CreateDirectory(userDataFolder);
                return await CoreWebView2Environment.CreateAsync(
                    browserExecutableFolder: null,
                    userDataFolder: userDataFolder,
                    options: options);
            }
            catch (WebView2RuntimeNotFoundException)
            {
                throw;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or COMException)
            {
                lastError = ex;
            }
        }

        throw lastError ?? new IOException("Unable to initialize a writable WebView2 user data folder.");
    }

    internal static int CleanupStaleFallbackProfilesBestEffort(string? tempMatrixRoot, Func<int, bool>? isPidAliveOverride = null)
    {
        if (string.IsNullOrWhiteSpace(tempMatrixRoot) || !Directory.Exists(tempMatrixRoot))
        {
            return 0;
        }

        int removed = 0;
        try
        {
            foreach (string dir in Directory.EnumerateDirectories(tempMatrixRoot, "wv2-*-*-*"))
            {
                string name = Path.GetFileName(dir);
                // Expected fallback naming: wv2-<scopeSlug>-<pid>-<8hexGuid>
                string[] parts = name.Split('-');
                if (parts.Length < 4)
                {
                    continue;
                }

                string guidPart = parts[^1];
                string pidPart = parts[^2];
                if (guidPart.Length != 8 ||
                    !int.TryParse(pidPart, NumberStyles.Integer, CultureInfo.InvariantCulture, out int pid) ||
                    pid <= 0 ||
                    pid == Environment.ProcessId)
                {
                    continue;
                }

                bool alive = isPidAliveOverride is not null ? isPidAliveOverride(pid) : IsProcessAlive(pid);
                if (!alive)
                {
                    try
                    {
                        Directory.Delete(dir, recursive: true);
                        removed++;
                    }
                    catch { }
                }
            }
        }
        catch { }

        return removed;
    }

    private static bool IsProcessAlive(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch
        {
            return false;
        }
    }
}
