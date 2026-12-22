using System.Text.RegularExpressions;

namespace HCM.Application.Tests;

/// <summary>Every page of the web app is reachable from the server-seeded navigation, so a new screen is not left out of the menu.</summary>
public partial class MenuGuardTests
{
    // Pages opened from elsewhere (sign-in, the hire button, the bell) rather than from the menu.
    private static readonly HashSet<string> NotInMenu = ["/", "/notifications", "/employees/new", "/auth", "/login", "/forgot-password", "/reset-password", "/signup"];

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "web", "src", "router"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    [Fact]
    public void Every_static_page_has_a_menu_entry()
    {
        var router = File.ReadAllText(Path.Combine(Root(), "web", "src", "router", "index.ts"));
        var seeder = File.ReadAllText(Path.Combine(Root(), "src", "HCM.Infrastructure", "Seeding", "PlatformSeeder.cs"));
        var menu = MenuRoute().Matches(seeder).Select(m => m.Groups[1].Value).ToHashSet();
        var pages = RouterPath().Matches(router).Concat(ResourcePath().Matches(router)).Select(m => "/" + m.Groups[1].Value.TrimStart('/'))
            .Where(p => !p.Contains(':') && !NotInMenu.Contains(p)).Distinct().ToList();
        var missing = pages.Where(p => !menu.Contains(p)).ToList();
        Assert.Empty(missing);
    }

    [GeneratedRegex(@"""(/[^""]*)"", \d+, ")]
    private static partial Regex MenuRoute();

    [GeneratedRegex(@"path: '([^']*)'")]
    private static partial Regex RouterPath();

    [GeneratedRegex(@"resource\('([^']+)'")]
    private static partial Regex ResourcePath();
}
