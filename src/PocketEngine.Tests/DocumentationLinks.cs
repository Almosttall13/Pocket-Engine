using System.Text.RegularExpressions;

namespace PocketEngine.Tests;

/// <summary>File targets of inline Markdown links. Fragments are not file paths; external URLs are not fetched by tests.</summary>
internal static class DocumentationLinks
{
    internal static IEnumerable<(string Target, string Path)> LocalTargets(string document)
    {
        foreach (Match match in Regex.Matches(File.ReadAllText(document), @"\[[^\]\r\n]+\]\((?<target><[^>]+>|[^\s)]+)(?:\s+""[^""]*"")?\)"))
        {
            string target = match.Groups["target"].Value.Trim('<', '>');
            if (target.StartsWith('#') || Uri.TryCreate(target, UriKind.Absolute, out _)) continue;
            string file = Uri.UnescapeDataString(target.Split('#', '?')[0]);
            if (file.Length > 0) yield return (target, System.IO.Path.GetFullPath(System.IO.Path.Combine(
                System.IO.Path.GetDirectoryName(document)!, file.Replace('/', System.IO.Path.DirectorySeparatorChar))));
        }
    }
}
