using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace MatrixCalmonical;

public static class EngineExtractor
{
    private const string ResourceName = "MatrixCalmonical.Assets.EngineBundle.zip";
    private const string HashResourceName = "MatrixCalmonical.Assets.EngineBundle.sha256";
    private const string StampFileName = ".bundle.sha256";
    private static readonly object InProcessExtractSync = new();

    private static string DefaultExtractMutexName =>
        OperatingSystem.IsWindows()
            ? @"Local\MatrixCalmonical_EngineExtract"
            : "MatrixCalmonical_EngineExtract";

    private static StringComparison PathComparison =>
        (OperatingSystem.IsLinux() || OperatingSystem.IsAndroid())
            ? StringComparison.Ordinal
            : StringComparison.OrdinalIgnoreCase;

    private static readonly string[] CoreSentinelFiles =
    [
        "index.html",
        "THIRD_PARTY_NOTICES.md",
        "js/main.js",
        "js/config.js",
        "js/regl/main.js",
        "js/regl/utils.js",
        "js/regl/rainPass.js",
        "js/regl/bloomPass.js",
        "js/regl/palettePass.js",
        "js/webgpu/main.js",
        "js/webgpu/bloomPass.js",
        "js/webgpu/rainPass.js",
        "shaders/glsl/rainPass.frag.glsl",
        "shaders/glsl/rainPass.vert.glsl",
        "shaders/glsl/palettePass.frag.glsl",
        "shaders/wgsl/rainPass.wgsl",
        "shaders/wgsl/bloomBlur.wgsl",
        "shaders/wgsl/bloomCombine.wgsl",
        "shaders/wgsl/palettePass.wgsl",
        "assets/matrixcode_msdf.png",
        "assets/megacity_msdf.png",
        "assets/resurrections_msdf.png",
        "lib/regl.min.js",
        "lib/gl-matrix.js",
        "js/mcAudio.js",
        "audio/cc0_lobby_breakbeat.ogg",
        "audio/cc0_chateau_techno.ogg",
        "audio/cc0_architect_orchestral.ogg",
        "audio/cc0_animatrix_ambient.ogg",
        "audio/cc0_detective_glitch.ogg"
    ];

    private static string GetLocalAppDataRoot()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            return localAppData;
        }

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(userProfile))
        {
            return Path.Combine(userProfile, "AppData", "Local");
        }

        return Path.GetTempPath();
    }

    public static string EngineDirectory =>
        Path.Combine(
            GetLocalAppDataRoot(),
            "MatrixCalmonical",
            "engine");

    public static string EnsureExtracted() => EnsureExtractedTo(EngineDirectory);

    internal static string EnsureExtractedTo(string targetDir, string? mutexName = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetDir);
        targetDir = Path.GetFullPath(targetDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        var assembly = Assembly.GetExecutingAssembly();
        string? embeddedSha = null;
        using (var hashStream = assembly.GetManifestResourceStream(HashResourceName))
        {
            if (hashStream is not null)
            {
                using var reader = new StreamReader(hashStream, Encoding.ASCII);
                embeddedSha = reader.ReadToEnd().Trim();
            }
        }

        if (!string.IsNullOrEmpty(embeddedSha) && HasValidExtraction(targetDir, embeddedSha))
        {
            return targetDir;
        }

        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded engine bundle '{ResourceName}' not found.");

        string bundleSha = embeddedSha ?? "";
        if (string.IsNullOrEmpty(bundleSha))
        {
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            bundleSha = Convert.ToHexString(SHA256.HashData(ms.ToArray())).ToLowerInvariant();
            stream.Position = 0;

            if (HasValidExtraction(targetDir, bundleSha))
            {
                return targetDir;
            }
        }

        string parentDir = Path.GetDirectoryName(targetDir)
            ?? throw new InvalidOperationException($"Cannot determine parent directory for '{targetDir}'.");
        Directory.CreateDirectory(parentDir);

        string effectiveMutexName = string.IsNullOrWhiteSpace(mutexName) ? DefaultExtractMutexName : mutexName;
        Mutex? extractMutex = null;
        bool mutexAcquired = false;
        Monitor.Enter(InProcessExtractSync);
        try
        {
            if (!OperatingSystem.IsAndroid() && !OperatingSystem.IsIOS())
            {
                try
                {
                    extractMutex = new Mutex(initiallyOwned: false, name: effectiveMutexName);
                    mutexAcquired = extractMutex.WaitOne(TimeSpan.FromSeconds(15));
                }
                catch (AbandonedMutexException)
                {
                    mutexAcquired = true;
                }
                catch (Exception ex) when (!OperatingSystem.IsWindows() && ex is IOException or UnauthorizedAccessException or NotSupportedException or PlatformNotSupportedException)
                {
                    // Minimal container / sandboxed Unix environments without /dev/shm named semaphores proceed in-process.
                    extractMutex?.Dispose();
                    extractMutex = null;
                    mutexAcquired = false;
                }
            }

            if (extractMutex is not null && !mutexAcquired)
            {
                throw new TimeoutException($"Timed out waiting for engine extraction mutex '{effectiveMutexName}'.");
            }

            // Re-check inside lock in case another process just completed extraction
            if (HasValidExtraction(targetDir, bundleSha))
            {
                return targetDir;
            }

            string stagingDir = Path.Combine(parentDir, $"engine.staging.{Environment.ProcessId}");
            string backupDir = Path.Combine(parentDir, $"engine.old.{Environment.ProcessId}");
            SweepStaleWorkDirectories(parentDir);
            TryDeleteDirectory(stagingDir);
            Directory.CreateDirectory(stagingDir);

            try
            {
                using (var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true))
                {
                    foreach (var entry in archive.Entries)
                    {
                        if (string.IsNullOrEmpty(entry.Name))
                        {
                            continue;
                        }

                        if (!IsSafeExtractionPath(stagingDir, entry.FullName, out string destPath))
                        {
                            throw new InvalidDataException($"Unsafe zip entry path: {entry.FullName}");
                        }

                        Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
                        entry.ExtractToFile(destPath, overwrite: true);
                    }
                }

                File.WriteAllText(Path.Combine(stagingDir, StampFileName), bundleSha, Encoding.ASCII);

                if (Directory.Exists(targetDir))
                {
                    TryDeleteDirectory(backupDir);
                    bool movedTargetToBackup = false;
                    try
                    {
                        MoveDirectoryWithRetry(targetDir, backupDir);
                        movedTargetToBackup = true;
                        MoveDirectoryWithRetry(stagingDir, targetDir);
                        TryDeleteDirectory(backupDir);
                    }
                    catch
                    {
                        if (movedTargetToBackup && !Directory.Exists(targetDir) && Directory.Exists(backupDir))
                        {
                            try { MoveDirectoryWithRetry(backupDir, targetDir); } catch { }
                        }

                        // Fallback if targetDir is locked by another process: copy files in-place
                        CopyDirectoryOverwrite(stagingDir, targetDir);
                        TryDeleteDirectory(stagingDir);
                        if (Directory.Exists(targetDir))
                        {
                            TryDeleteDirectory(backupDir);
                        }
                    }
                }
                else
                {
                    MoveDirectoryWithRetry(stagingDir, targetDir);
                }
            }
            finally
            {
                TryDeleteDirectory(stagingDir);
                if (Directory.Exists(targetDir))
                {
                    TryDeleteDirectory(backupDir);
                }
            }
        }
        finally
        {
            if (mutexAcquired && extractMutex is not null)
            {
                try { extractMutex.ReleaseMutex(); } catch { }
            }
            extractMutex?.Dispose();
            Monitor.Exit(InProcessExtractSync);
        }

        string indexPath = Path.Combine(targetDir, "index.html");
        if (!File.Exists(indexPath))
        {
            throw new FileNotFoundException("Extracted engine bundle is missing index.html.", indexPath);
        }

        return targetDir;
    }

    private static bool HasValidExtraction(string targetDir, string expectedSha)
    {
        if (string.IsNullOrEmpty(expectedSha) || !Directory.Exists(targetDir))
        {
            return false;
        }

        string stampPath = Path.Combine(targetDir, StampFileName);
        if (!File.Exists(stampPath))
        {
            return false;
        }

        try
        {
            string existing = File.ReadAllText(stampPath, Encoding.ASCII).Trim();
            if (!string.Equals(existing, expectedSha, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        foreach (string relPath in CoreSentinelFiles)
        {
            string fullPath = Path.Combine(targetDir, relPath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(fullPath))
            {
                return false;
            }
        }

        return true;
    }

    private static void MoveDirectoryWithRetry(string sourceDir, string destDir)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                Directory.Move(sourceDir, destDir);
                return;
            }
            catch (Exception ex) when (attempt < 5 && ex is IOException or UnauthorizedAccessException)
            {
                // Transient Defender real-time scan or indexer lock on newly extracted files.
                Thread.Sleep(50 * (attempt + 1));
            }
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch { }
    }

    public static string ReadThirdPartyNotices()
    {
        try
        {
            string dir = EnsureExtracted();
            string path = Path.Combine(dir, "THIRD_PARTY_NOTICES.md");
            if (File.Exists(path))
            {
                return File.ReadAllText(path, Encoding.UTF8);
            }
        }
        catch
        {
            // Fall through to direct embedded zip read
        }

        var assembly = Assembly.GetExecutingAssembly();
        using var stream = assembly.GetManifestResourceStream(ResourceName);
        if (stream is null)
        {
            return "Rezmason/matrix (MIT License) - https://github.com/Rezmason/matrix";
        }

        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        var entry = archive.GetEntry("THIRD_PARTY_NOTICES.md");
        if (entry is null)
        {
            return "Rezmason/matrix (MIT License) - https://github.com/Rezmason/matrix";
        }

        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
        return reader.ReadToEnd();
    }

    internal static bool IsSafeExtractionPath(string stagingDir, string entryFullName, out string destPath)
    {
        string stagingFull = Path.GetFullPath(stagingDir)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        string relativePath = entryFullName
            .Replace('\\', Path.DirectorySeparatorChar)
            .Replace('/', Path.DirectorySeparatorChar);
        destPath = Path.GetFullPath(Path.Combine(stagingDir, relativePath));
        return destPath.StartsWith(stagingFull, PathComparison);
    }

    private static void CopyDirectoryOverwrite(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);

        // Invalidate the stamp first and write it last, so an interrupted copy never leaves a mixed-version
        // engine directory that claims to match the embedded bundle hash.
        string destStamp = Path.Combine(destDir, StampFileName);
        if (File.Exists(destStamp))
        {
            File.Delete(destStamp);
        }

        string sourceStamp = Path.Combine(sourceDir, StampFileName);
        foreach (string file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            if (string.Equals(file, sourceStamp, PathComparison))
            {
                continue;
            }
            string rel = Path.GetRelativePath(sourceDir, file);
            string dest = Path.Combine(destDir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest, overwrite: true);
        }

        if (File.Exists(sourceStamp))
        {
            File.Copy(sourceStamp, destStamp, overwrite: true);
        }
    }

    private static void SweepStaleWorkDirectories(string parentDir)
    {
        // Remove staging / backup directories orphaned by processes that were killed mid-extraction.
        // Called while holding the extraction mutex; failures (locked files) are ignored.
        try
        {
            string ownPid = Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            foreach (string pattern in new[] { "engine.staging.*", "engine.old.*" })
            {
                foreach (string dir in Directory.EnumerateDirectories(parentDir, pattern))
                {
                    string suffix = Path.GetFileName(dir)[(pattern.Length - 1)..];
                    if (suffix == ownPid)
                    {
                        continue;
                    }
                    try { Directory.Delete(dir, recursive: true); } catch { }
                }
            }
        }
        catch { }
    }
}
