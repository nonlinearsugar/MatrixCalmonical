using System.IO;
using Microsoft.Web.WebView2.Core;

namespace MatrixCanonical;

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

    private static async Task<CoreWebView2Environment> CreateEnvironmentAsync(
        string key,
        EffectivePowerProfile powerProfile)
    {
        string userDataFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MatrixCanonical",
            $"wv2-{key.ToLowerInvariant()}");

        Directory.CreateDirectory(userDataFolder);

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
        return await CoreWebView2Environment.CreateAsync(
            browserExecutableFolder: null,
            userDataFolder: userDataFolder,
            options: options);
    }
}
