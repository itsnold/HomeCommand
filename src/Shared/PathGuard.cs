using System.Runtime.InteropServices;

namespace HomeCommandAgent.Shared;

public sealed class PathGuard
{
    private readonly string _trustedDeleteRoot;
    private readonly IReadOnlyList<string> _allowedRoots;
    private readonly IReadOnlyList<string> _sensitiveRoots;
    private readonly IReadOnlyList<string> _sensitiveExactPaths;
    private readonly StringComparison _comparison;

    public PathGuard(IEnumerable<string> allowedRoots, string? trustedDeleteRoot = null)
    {
        _comparison = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        _trustedDeleteRoot = NormalizeOptionalRoot(trustedDeleteRoot);
        _allowedRoots = allowedRoots
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(NormalizeRoot)
            .Distinct(StringComparerFromComparison(_comparison))
            .ToList();
        _sensitiveRoots = BuildSensitiveRoots().ToList();
        _sensitiveExactPaths = BuildSensitiveExactPaths().ToList();
    }

    public string RequireAllowedPath(string path, string? baseDirectory = null)
    {
        var fullPath = NormalizeFullPath(path, baseDirectory);

        if (IsUnderAny(fullPath, _sensitiveRoots))
        {
            throw new UnauthorizedAccessException($"Refusing sensitive system path: {fullPath}");
        }

        if (_allowedRoots.Count == 0 || !IsUnderAny(fullPath, _allowedRoots))
        {
            throw new UnauthorizedAccessException($"Path is outside configured allowed roots: {fullPath}");
        }

        return fullPath;
    }

    public void RequireDeleteAllowed(string path, bool force, string? baseDirectory = null)
    {
        var fullPath = RequireAllowedPath(path, baseDirectory);
        if (_sensitiveExactPaths.Any(sensitivePath => PathsEqual(sensitivePath, fullPath)))
        {
            throw new UnauthorizedAccessException($"Refusing to delete sensitive root path: {fullPath}");
        }

        if (!force && (string.IsNullOrWhiteSpace(_trustedDeleteRoot) || !IsUnder(fullPath, _trustedDeleteRoot)))
        {
            throw new UnauthorizedAccessException("Delete outside the trusted delete root requires --force.");
        }
    }

    public bool IsUnderTrustedDeleteRoot(string path)
    {
        if (string.IsNullOrWhiteSpace(_trustedDeleteRoot))
        {
            return false;
        }

        return IsUnder(NormalizeFullPath(path), _trustedDeleteRoot);
    }

    private IEnumerable<string> BuildSensitiveRoots()
    {
        foreach (var folder in new[]
        {
            Environment.SpecialFolder.Windows,
            Environment.SpecialFolder.ProgramFiles,
            Environment.SpecialFolder.ProgramFilesX86,
            Environment.SpecialFolder.CommonStartup,
            Environment.SpecialFolder.Startup
        })
        {
            var path = Environment.GetFolderPath(folder);
            if (!string.IsNullOrWhiteSpace(path))
            {
                yield return NormalizeRoot(path);
            }
        }
    }

    private IEnumerable<string> BuildSensitiveExactPaths()
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(userProfile))
        {
            yield return NormalizeFullPath(userProfile);
        }

        var systemDrive = Path.GetPathRoot(Environment.SystemDirectory);
        if (!string.IsNullOrWhiteSpace(systemDrive))
        {
            yield return NormalizeFullPath(systemDrive);
        }
    }

    private bool IsUnderAny(string path, IEnumerable<string> roots) => roots.Any(root => IsUnder(path, root));

    private bool IsUnder(string path, string root)
    {
        var normalizedPath = EnsureTrailingSeparator(NormalizeFullPath(path));
        var normalizedRoot = EnsureTrailingSeparator(NormalizeRoot(root));
        return normalizedPath.StartsWith(normalizedRoot, _comparison);
    }

    private bool PathsEqual(string left, string right) =>
        NormalizeFullPath(left).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Equals(
                NormalizeFullPath(right).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                _comparison);

    private static string NormalizeOptionalRoot(string? path) =>
        string.IsNullOrWhiteSpace(path) ? "" : NormalizeRoot(path);

    private static string NormalizeRoot(string path) => EnsureTrailingSeparator(NormalizeFullPath(path));

    private static string NormalizeFullPath(string path, string? baseDirectory = null)
    {
        var expanded = Environment.ExpandEnvironmentVariables(path);
        if (!Path.IsPathRooted(expanded) && !string.IsNullOrWhiteSpace(baseDirectory))
        {
            expanded = Path.Combine(baseDirectory, expanded);
        }

        return Path.GetFullPath(expanded);
    }

    private static string EnsureTrailingSeparator(string path)
    {
        var trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return trimmed + Path.DirectorySeparatorChar;
    }

    private static StringComparer StringComparerFromComparison(StringComparison comparison) =>
        comparison == StringComparison.OrdinalIgnoreCase
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;
}
