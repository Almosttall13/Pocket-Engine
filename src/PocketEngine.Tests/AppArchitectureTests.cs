using System.Xml.Linq;

namespace PocketEngine.Tests;

public static class AppArchitectureTests
{
    public static IEnumerable<(string, Action)> All()
    {
        yield return ("APP-1 engine project has no application, presentation or client dependency", () =>
        {
            var project = XDocument.Load(Path.Combine(World.RepoRoot(), "src/PocketEngine/PocketEngine.csproj"));
            var references = project.Descendants("ProjectReference").Select(e => e.Attribute("Include")!.Value);
            Check.True(!references.Any(), "the engine may depend on .NET only");
        });
        yield return ("APP-3 APP-9 App project and source have no WinForms or System.Drawing dependency", () =>
        {
            string root = Path.Combine(World.RepoRoot(), "src/PocketEngine.App");
            var project = XDocument.Load(Path.Combine(root, "PocketEngine.App.csproj"));
            Check.True(!project.Descendants().Any(e => e.Name.LocalName is "UseWindowsForms" or "UseWPF"), "App has no Windows UI project switch");
            var references = project.Descendants().Where(e => e.Name.LocalName is "ProjectReference" or "Reference" or "FrameworkReference" or "PackageReference")
                .Select(e => e.Attribute("Include")?.Value ?? "").ToList();
            Check.True(references.All(r => r.Replace('\\', '/').EndsWith("/PocketEngine/PocketEngine.csproj", StringComparison.Ordinal)
                || r.Replace('\\', '/').EndsWith("/PocketEngine.Presentation/PocketEngine.Presentation.csproj", StringComparison.Ordinal)),
                "App references only Engine and Presentation");
            foreach (string file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
                .Where(f => !Path.GetRelativePath(root, f).Split(Path.DirectorySeparatorChar).Any(p => p is "bin" or "obj")))
            {
                string text = File.ReadAllText(file);
                Check.True(!text.Contains("System.Windows.Forms", StringComparison.Ordinal) && !text.Contains("System.Drawing", StringComparison.Ordinal),
                    "App source has no UI namespaces: " + Path.GetFileName(file));
            }
        });
        yield return ("APP-2 APP-3 APP-4 D19 new UI packages and shared Scene preserve portable boundaries", () =>
        {
            string clients = Path.Combine(World.RepoRoot(), "clients");
            var allowed = new HashSet<string>(StringComparer.Ordinal)
            {
                "Avalonia", "Avalonia.Themes.Fluent", "Avalonia.Desktop", "Avalonia.Android",
                "Avalonia.Headless", "Avalonia.Skia", "SkiaSharp",
            };
            var projectDirectories = Directory.GetDirectories(clients, "PocketEngine.Client.*");
            foreach (string projectFile in projectDirectories.SelectMany(directory => Directory.EnumerateFiles(directory, "*.csproj", SearchOption.TopDirectoryOnly)))
            {
                var project = XDocument.Load(projectFile);
                foreach (var package in project.Descendants("PackageReference"))
                {
                    // ZXing.Net reads QR codes for the deck code library alone, which has no UI and no engine (Milestone 8, B5).
                    string name = package.Attribute("Include")?.Value ?? "";
                    Check.True(allowed.Contains(name) || (name == "ZXing.Net" && Path.GetFileName(projectFile) == "PocketEngine.Client.DeckCodes.csproj"),
                        "unreviewed UI dependency: " + projectFile);
                    string version = package.Attribute("Version")?.Value ?? "";
                    Check.True(version.Length > 0 && !version.Contains('*'), "pin direct UI package versions: " + projectFile);
                }
                if (Path.GetFileName(projectFile) == "PocketEngine.Client.Avalonia.csproj")
                    Check.True(project.Descendants("ProjectReference").All(reference =>
                        (reference.Attribute("Include")?.Value ?? "").Replace('\\', '/') is var include
                        && (include.EndsWith("/PocketEngine.App/PocketEngine.App.csproj", StringComparison.Ordinal)
                            || include.EndsWith("/PocketEngine.Client.Core/PocketEngine.Client.Core.csproj", StringComparison.Ordinal)
                            // Hosting and joining on the local network, which LanPlay alone uses (APP-14).
                            || include.EndsWith("/PocketEngine.Lan/PocketEngine.Lan.csproj", StringComparison.Ordinal)
                            // Reads and draws QR codes: pixels and text, no engine and no UI.
                            || include.EndsWith("/PocketEngine.Client.DeckCodes/PocketEngine.Client.DeckCodes.csproj", StringComparison.Ordinal))),
                        "shared Scene references App, the client core (APP-13), LAN play (APP-14) and the deck code reader, not engine internals");
            }
            foreach (string source in projectDirectories.SelectMany(directory => Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories))
                .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj")))
            {
                if (Path.GetFileName(source) is "Program.cs" or "AndroidApp.cs" or "CompositionRoot.cs") continue;
                Check.True(!System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(source),
                    @"\bPocketEngine\.(?:Engine|Model|Actions|Ai|Events|Effects|Targeting|Util)\b"),
                    "shared Scene/view cannot consume engine types: " + source);
            }
        });
        yield return ("APP-12 portable solution stays on .NET 8 with no packages; clients/ keeps its own SDK and feed", () =>
        {
            string repo = World.RepoRoot();
            var projects = new[] { "src", "tools" }
                .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(repo, folder), "*.csproj", SearchOption.AllDirectories))
                .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))
                .ToList();
            Check.True(projects.Count > 0, "found the portable projects");
            foreach (string projectFile in projects)
            {
                var project = XDocument.Load(projectFile);
                string name = Path.GetRelativePath(repo, projectFile);
                Check.True(!project.Descendants().Any(e => e.Name.LocalName is "PackageReference" or "PackageVersion"),
                    "portable projects take no NuGet packages: " + name);
                var frameworks = project.Descendants()
                    .Where(e => e.Name.LocalName is "TargetFramework" or "TargetFrameworks")
                    .SelectMany(e => e.Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    .ToList();
                Check.True(frameworks.Count > 0 && frameworks.All(f => f is "net8.0" or "net8.0-windows"),
                    "portable projects target .NET 8 only: " + name);
                Check.True(project.Descendants("ProjectReference").All(reference =>
                        !(reference.Attribute("Include")?.Value ?? "").Replace('\\', '/').Contains("/clients/", StringComparison.Ordinal)),
                    "portable projects never reference clients/: " + name);
            }
            Check.True(!File.Exists(Path.Combine(repo, "Directory.Packages.props")), "no central package management at the root");
            var feeds = XDocument.Load(Path.Combine(repo, "NuGet.Config")).Descendants("packageSources").Single();
            Check.True(feeds.Elements("clear").Any() && !feeds.Elements("add").Any(), "root NuGet.Config clears every package source");
            using var globalJson = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(repo, "global.json")));
            string sdk = globalJson.RootElement.GetProperty("sdk").GetProperty("version").GetString() ?? "";
            Check.True(sdk.StartsWith("8.", StringComparison.Ordinal), "root global.json pins the .NET 8 SDK");
            string solution = File.ReadAllText(Path.Combine(repo, "PocketEngine.sln"));
            Check.True(!solution.Contains("clients\\", StringComparison.Ordinal) && !solution.Contains("clients/", StringComparison.Ordinal),
                "PocketEngine.sln holds no clients/ project");
        });
    }
}
