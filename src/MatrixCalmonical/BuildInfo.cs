using System.Globalization;
using System.Reflection;

namespace MatrixCalmonical;

internal sealed record AppBuildMetadata(
    string Version,
    string? CommitShortSha,
    string BuildDateLocal,
    string BuildTimeLocal,
    string UtcOffsetText,
    string BuildTimestampUtc,
    string VersionBadgeText,
    string BuildStampLine,
    string FullTooltipText);

internal static class BuildInfo
{
    public static AppBuildMetadata Current { get; } =
        ResolveFromAssembly(typeof(BuildInfo).Assembly, TimeZoneInfo.Local);

    internal static AppBuildMetadata ResolveFromAssembly(Assembly assembly, TimeZoneInfo localZone)
    {
        string? infoVer = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        string? rawUtc = assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => string.Equals(a.Key, "BuildTimestampUtc", StringComparison.Ordinal))
            ?.Value;

        return FormatMetadata(infoVer, assembly.GetName().Version, rawUtc, localZone);
    }

    internal static AppBuildMetadata FormatMetadata(
        string? informationalVersion,
        Version? assemblyVersion,
        string? rawBuildTimestampUtc,
        TimeZoneInfo localZone)
    {
        string version = "0.0.0";
        string? shortSha = null;

        if (!string.IsNullOrWhiteSpace(informationalVersion))
        {
            string[] parts = informationalVersion.Split('+', 2);
            if (!string.IsNullOrWhiteSpace(parts[0]))
            {
                version = parts[0].Trim();
            }
            if (parts.Length > 1 && !string.IsNullOrWhiteSpace(parts[1]))
            {
                string sha = parts[1].Trim();
                shortSha = sha.Length > 7 ? sha[..7] : sha;
            }
        }
        else if (assemblyVersion is not null)
        {
            version = assemblyVersion.ToString(3);
        }

        string badge = string.IsNullOrEmpty(shortSha) ? $"v{version}" : $"v{version} ({shortSha})";

        if (!string.IsNullOrWhiteSpace(rawBuildTimestampUtc) &&
            DateTimeOffset.TryParse(
                rawBuildTimestampUtc.Trim(),
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var utcDto))
        {
            var localDto = TimeZoneInfo.ConvertTime(utcDto, localZone);
            string dateLocal = localDto.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            string timeLocal = localDto.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            string offset = localDto.ToString("zzz", CultureInfo.InvariantCulture);
            string utcText = utcDto.ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture);
            string stampLine = $"Build: {dateLocal} · {timeLocal} ({offset})";
            string tooltip = $"Version {version}" +
                             (string.IsNullOrEmpty(shortSha) ? "" : $" (commit {shortSha})") +
                             $" · Local: {dateLocal} {timeLocal} {offset} · {utcText}";

            return new AppBuildMetadata(
                version,
                shortSha,
                dateLocal,
                timeLocal,
                offset,
                utcText,
                badge,
                stampLine,
                tooltip);
        }

        return new AppBuildMetadata(
            version,
            shortSha,
            "unknown",
            "unknown",
            "",
            "unknown",
            badge,
            $"Version {version} · Build timestamp unavailable",
            $"Version {version}");
    }
}
