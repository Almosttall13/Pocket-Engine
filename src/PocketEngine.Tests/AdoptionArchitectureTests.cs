using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PocketEngine.Presentation;

namespace PocketEngine.Tests;

public static class AdoptionArchitectureTests
{
    private static IEnumerable<string> Sources(string project) => Directory.EnumerateFiles(
        Path.Combine(World.RepoRoot(), "src", project), "*.cs", SearchOption.AllDirectories)
        .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"));

    // The shipping client: the shared Scene and its desktop and Android hosts (verification-only Smoke and ResourceProbe excluded).
    private static IEnumerable<string> ClientSources() =>
        new[] { "PocketEngine.Client.Avalonia", "PocketEngine.Client.Desktop", "PocketEngine.Client.Android" }.SelectMany(project =>
            Directory.EnumerateFiles(Path.Combine(World.RepoRoot(), "clients", project), "*.cs", SearchOption.AllDirectories)
                .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj")));

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("PRS-15 ordinary client surfaces cannot acquire privileged diagnostics or introduce unreviewed clipboard export", () =>
        {
            foreach (string file in ClientSources())
            {
                string text = File.ReadAllText(file);
                Check.True(!Regex.IsMatch(text, @"\b(?:ISessionDiagnostics|IShutdownDiagnostics|DiagnosticJournal)\b"), file);
                Check.True(!Regex.IsMatch(text, @"\bClipboard\s*\."), "new export surface needs a redaction test: " + file);
            }
        });
        yield return ("APP-5 only the session-owned journal applies live actions to the engine", () =>
        {
            foreach (string file in Sources("PocketEngine.App").Concat(ClientSources()))
                if (Regex.IsMatch(File.ReadAllText(file), @"\.\s*(?:PerformAction|TryPerformAction)\s*\("))
                    Check.Eq("SubmissionJournal.cs", Path.GetFileName(file));
            string journal = File.ReadAllText(Path.Combine(World.RepoRoot(), "src/PocketEngine.App/SubmissionJournal.cs"));
            Check.True(journal.Contains("internal sealed class", StringComparison.Ordinal));
        });
        yield return ("APP-7 LIF-12 application boundaries have no DI/MVVM packages, undeclared interfaces or network transport", () =>
        {
            var interfaces = new HashSet<string>(StringComparer.Ordinal)
                { "IMatchSession", "ISharedSeat", "ISessionDiagnostics", "IShutdownDiagnostics", "ILegacyActionSubmission" };
            Check.True(!typeof(PocketEngine.App.ILegacyActionSubmission).IsPublic, "raw action compatibility is an internal test/spike seam");
            foreach (string project in new[] { "PocketEngine.App", "PocketEngine.Presentation" })
            {
                var xml = XDocument.Load(Path.Combine(World.RepoRoot(), "src", project, project + ".csproj"));
                Check.True(!xml.Descendants("PackageReference").Any(), "boundary packages need explicit architectural review");
                foreach (string file in Sources(project))
                {
                    string text = File.ReadAllText(file);
                    Check.True(!Regex.IsMatch(text, @"\bSystem\.Net\b|\b(?:HttpClient|WebRequest|TcpClient|UdpClient|NetworkStream)\b"), file);
                    foreach (Match match in Regex.Matches(text, @"\binterface\s+(I\w+)\s*[:{]"))
                        Check.True(interfaces.Remove(match.Groups[1].Value), "unreviewed boundary " + match.Value);
                }
            }
            Check.Eq(0, interfaces.Count);
            foreach (string file in ClientSources())
                Check.True(!Regex.IsMatch(File.ReadAllText(file), @"\bSystem\.Net\b|\b(?:HttpClient|WebRequest|TcpClient|UdpClient|NetworkStream)\b"), file);
        });
        yield return ("INT-5 presentation models contain no focus, hover, pointer capture or animation ownership", () =>
        {
            foreach (Type type in typeof(BattlefieldPresentation).Assembly.GetExportedTypes())
                foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                    Check.True(!Regex.IsMatch(property.Name, "Focus|Hover|PointerCapture|Animation|Timer", RegexOptions.IgnoreCase), type.Name + "." + property.Name);
        });
    }
}
