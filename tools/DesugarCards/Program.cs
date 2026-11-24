using PocketEngine.Targeting;

// Usage: dotnet run --project tools/DesugarCards -- <input cards dir> <output dir>
// Rewrites every card-set JSON file so all effect targets are in canonical TargetSpec form (docs/targeting-schema.md §16).
if (args.Length != 2) { Console.Error.WriteLine("usage: DesugarCards <input dir> <output dir>"); return 2; }
Directory.CreateDirectory(args[1]);
int n = 0;
// Card files live in per-set subfolders; the desugared copies are flat, so file names must be unique across the tree.
var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
foreach (var file in Directory.GetFiles(args[0], "*.json", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
{
    if (!seen.Add(Path.GetFileName(file))) { Console.Error.WriteLine($"duplicate card file name: {Path.GetFileName(file)}"); return 1; }
    // Released sets are written flat; review-needed / work-in-progress keep their folder, so loading the desugared tree skips them exactly as loading the source does.
    var top = Path.GetRelativePath(args[0], file).Split(Path.DirectorySeparatorChar)[0];
    var outDir = top is PocketEngine.Model.CardDatabase.ReviewNeededFolder or PocketEngine.Model.CardDatabase.WorkInProgressFolder ? Path.Combine(args[1], top) : args[1];
    Directory.CreateDirectory(outDir);
    var output = Path.Combine(outDir, Path.GetFileName(file));
    var text = CardSetDesugarer.DesugarText(File.ReadAllText(file));
    // Avoid rewriting unchanged files, which may be mapped by an editor on Windows.
    if (!File.Exists(output) || File.ReadAllText(output) != text) File.WriteAllText(output, text);
    n++;
}
Console.WriteLine($"desugared {n} card file(s) -> {args[1]}");
return 0;
