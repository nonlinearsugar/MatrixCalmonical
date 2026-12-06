using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace MatrixCanonical;

public static class EngineExtractor
{
    private const string ResourceName = "MatrixCanonical.Assets.EngineBundle.zip";
    private const string HashResourceName = "MatrixCanonical.Assets.EngineBundle.sha256";
    private const string StampFileName = ".bundle.sha256";
    private const string ExtractMutexName = @"Local\MatrixCanonical_EngineExtract";

    public static string EngineDirectory =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MatrixCanonical",
            "engine");

    public static string EnsureExtracted()
    {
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

        string targetDir = EngineDirectory;
        string stampPath = Path.Combine(targetDir, StampFileName);
        string indexPath = Path.Combine(targetDir, "index.html");
        string noticesPath = Path.Combine(targetDir, "THIRD_PARTY_NOTICES.md");

        if (!string.IsNullOrEmpty(embeddedSha) &&
            Directory.Exists(targetDir) &&
            File.Exists(stampPath) &&
            File.Exists(indexPath) &&
            File.Exists(noticesPath))
        {
            string existing = File.ReadAllText(stampPath, Encoding.ASCII).Trim();
            if (string.Equals(existing, embeddedSha, StringComparison.OrdinalIgnoreCase))
            {
                return targetDir;
            }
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

            if (Directory.Exists(targetDir) &&
                File.Exists(stampPath) &&
                File.Exists(indexPath) &&
                File.Exists(noticesPath))
            {
                string existing = File.ReadAllText(stampPath, Encoding.ASCII).Trim();
                if (string.Equals(existing, bundleSha, StringComparison.OrdinalIgnoreCase))
                {
                    return targetDir;
                }
            }
        }

        string parentDir = Path.GetDirectoryName(targetDir)!;
        Directory.CreateDirectory(parentDir);

        using var extractMutex = new Mutex(initiallyOwned: false, name: ExtractMutexName);
        bool mutexAcquired = false;
        try
        {
            try
            {
                mutexAcquired = extractMutex.WaitOne(TimeSpan.FromSeconds(15));
            }
            catch (AbandonedMutexException)
            {
                mutexAcquired = true;
            }

            // Re-check inside lock in case another process just completed extraction
            if (Directory.Exists(targetDir) &&
                File.Exists(stampPath) &&
                File.Exists(indexPath) &&
                File.Exists(noticesPath))
            {
                string existing = File.ReadAllText(stampPath, Encoding.ASCII).Trim();
                if (string.Equals(existing, bundleSha, StringComparison.OrdinalIgnoreCase))
                {
                    return targetDir;
                }
            }

            string stagingDir = Path.Combine(parentDir, $"engine.staging.{Environment.ProcessId}");
            if (mutexAcquired)
            {
                SweepStaleWorkDirectories(parentDir);
            }
            if (Directory.Exists(stagingDir))
            {
                Directory.Delete(stagingDir, recursive: true);
            }
            Directory.CreateDirectory(stagingDir);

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
                string backupDir = Path.Combine(parentDir, $"engine.old.{Environment.ProcessId}");
                if (Directory.Exists(backupDir))
                {
                    try { Directory.Delete(backupDir, recursive: true); } catch { }
                }

                try
                {
                    Directory.Move(targetDir, backupDir);
                    Directory.Move(stagingDir, targetDir);
                    try { Directory.Delete(backupDir, recursive: true); } catch { }
                }
                catch
                {
                    // Fallback if targetDir is locked by another process: copy files in-place
                    CopyDirectoryOverwrite(stagingDir, targetDir);
                    try { Directory.Delete(stagingDir, recursive: true); } catch { }
                }
            }
            else
            {
                Directory.Move(stagingDir, targetDir);
            }
        }
        finally
        {
            if (mutexAcquired)
            {
                try { extractMutex.ReleaseMutex(); } catch { }
            }
        }

        if (!File.Exists(indexPath))
        {
            throw new FileNotFoundException("Extracted engine bundle is missing index.html.", indexPath);
        }

        return targetDir;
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
        string relativePath = entryFullName.Replace('/', Path.DirectorySeparatorChar);
        destPath = Path.GetFullPath(Path.Combine(stagingDir, relativePath));
        return destPath.StartsWith(stagingFull, StringComparison.OrdinalIgnoreCase);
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
            if (string.Equals(file, sourceStamp, StringComparison.OrdinalIgnoreCase))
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
