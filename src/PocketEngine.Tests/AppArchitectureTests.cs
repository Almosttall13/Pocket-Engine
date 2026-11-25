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
    }
}
