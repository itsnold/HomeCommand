using HomeCommandAgent.Shared;

namespace Shared.Tests;

public sealed class PathGuardTests
{
    [Fact]
    public void RequireAllowedPath_accepts_path_under_allowed_root()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var guard = new PathGuard([root], root);

        var result = guard.RequireAllowedPath(Path.Combine(root, "child.txt"));

        Assert.EndsWith("child.txt", result);
    }

    [Fact]
    public void RequireAllowedPath_rejects_path_outside_allowed_root()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var outside = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "x.txt");
        var guard = new PathGuard([root], root);

        Assert.Throws<UnauthorizedAccessException>(() => guard.RequireAllowedPath(outside));
    }

    [Fact]
    public void RequireDeleteAllowed_requires_force_outside_trusted_delete_root()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var trusted = Path.Combine(root, "trusted");
        var downloads = Path.Combine(root, "downloads");
        var guard = new PathGuard([trusted, downloads], trusted);

        Assert.Throws<UnauthorizedAccessException>(() =>
            guard.RequireDeleteAllowed(Path.Combine(downloads, "old.zip"), force: false));
    }

    [Fact]
    public void RequireAllowedPath_resolves_relative_path_from_base_directory()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var guard = new PathGuard([root], root);

        var result = guard.RequireAllowedPath("child.txt", root);

        Assert.Equal(Path.Combine(root, "child.txt"), result);
    }
}
