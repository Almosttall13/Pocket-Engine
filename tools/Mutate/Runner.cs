using System.Diagnostics;
using System.Text;

namespace Mutate;

public enum Verdict { Killed, Survived, Invalid, TimedOut }

public sealed record Result(Mutant Mutant, Verdict Verdict, string Detail, double Seconds);

public sealed record RunOptions(string Root, List<string> Files, List<string> TestArgs, int Max, int Seed, (int From, int To)? Lines, int TimeoutSeconds, bool ListOnly, string? ReportPath, bool Keep);

/// <summary>
/// Runs each mutant in a COPY of the repository (the real files are never touched): write the mutated file, build the test project, run the tests with --fail-fast. A build that fails
/// means the mutant was not valid C# (discarded); a failing test or a hang means the tests noticed (killed); all green means the tests did not (survived).
/// </summary>
public static class Runner
{
    private static readonly string[] SkippedDirs = { "bin", "obj", ".git", ".vs", "TestResults" };

    public static int Run(RunOptions o)
    {
        var mutants = new List<Mutant>();
        foreach (var rel in o.Files)
        {
            var path = Path.Combine(o.Root, rel);
            if (!File.Exists(path)) { Console.Error.WriteLine($"No such file: {rel}"); return 2; }
            mutants.AddRange(Scanner.Find(rel, File.ReadAllText(path)).Where(m => o.Lines is not { } r || (m.Line >= r.From && m.Line <= r.To)));
        }
        if (mutants.Count == 0) { Console.Error.WriteLine("No mutation sites found (check the file and --lines)."); return 2; }
        int found = mutants.Count;
        if (o.Max > 0 && mutants.Count > o.Max)
        {
            var rng = new Random(o.Seed);
            mutants = mutants.OrderBy(_ => rng.Next()).Take(o.Max).OrderBy(m => m.File, StringComparer.Ordinal).ThenBy(m => m.Index).ToList();
        }
        Console.WriteLine($"# {found} mutation sites in {o.Files.Count} file(s); running {mutants.Count}{(o.Max > 0 && found > o.Max ? $" (a random sample, seed {o.Seed})" : "")}");
        if (o.ListOnly)
        {
            foreach (var m in mutants) Console.WriteLine($"{m.File}:{m.Line}  {m.Operator}   {Scanner.SourceLine(File.ReadAllText(Path.Combine(o.Root, m.File)), m)}");
            return 0;
        }

        var work = Directory.CreateTempSubdirectory("pocket-mutate-").FullName;
        try
        {
            Console.WriteLine($"# working copy: {work}");
            CopyRepo(o.Root, work);
            var testProject = Path.Combine("src", "PocketEngine.Tests");
            Console.WriteLine("# baseline: building and running the unmutated copy");
            var build = Exec("dotnet", $"build {testProject} -c Release --nologo -v q -p:TreatWarningsAsErrors=false -p:EnforceCodeStyleInBuild=false", work, 600);
            if (build.ExitCode != 0) { Console.Error.WriteLine("The unmutated copy does not build:\n" + Tail(build.Output)); return 2; }
            var baseline = RunTests(work, o);
            if (baseline.ExitCode != 0 || baseline.TimedOut) { Console.Error.WriteLine("The unmutated copy fails its tests, so no mutant can be judged:\n" + Tail(baseline.Output)); return 2; }
            Console.WriteLine($"# baseline passes in {baseline.Seconds:F0} s; per-mutant timeout {o.TimeoutSeconds} s");

            var originals = o.Files.ToDictionary(f => f, f => File.ReadAllText(Path.Combine(work, f)));
            var results = new List<Result>();
            int n = 0;
            foreach (var m in mutants)
            {
                n++;
                var watch = Stopwatch.StartNew();
                var file = Path.Combine(work, m.File);
                File.WriteAllText(file, Scanner.Apply(originals[m.File], m));
                Verdict verdict; string detail;
                try
                {
                    var b = Exec("dotnet", $"build {testProject} -c Release --nologo -v q --no-restore -p:TreatWarningsAsErrors=false -p:EnforceCodeStyleInBuild=false", work, 600);
                    if (b.ExitCode != 0) { verdict = Verdict.Invalid; detail = "does not compile"; }
                    else
                    {
                        var t = RunTests(work, o);
                        if (t.TimedOut) { verdict = Verdict.TimedOut; detail = "tests did not finish (an endless loop is a kill)"; }
                        else if (t.ExitCode == 0) { verdict = Verdict.Survived; detail = ""; }
                        else { verdict = Verdict.Killed; detail = FirstFailure(t.Output); }
                    }
                }
                finally { File.WriteAllText(file, originals[m.File]); }
                results.Add(new Result(m, verdict, detail, watch.Elapsed.TotalSeconds));
                Console.WriteLine($"[{n}/{mutants.Count}] {verdict,-8} {m.File}:{m.Line}  {m.Operator}  ({watch.Elapsed.TotalSeconds:F0} s){(verdict == Verdict.Killed ? "  <- " + Shorten(detail, 90) : "")}");
            }
            var report = Report(o, results);
            Console.WriteLine();
            Console.WriteLine(report);
            if (o.ReportPath != null) File.WriteAllText(o.ReportPath, report);
            return 0;
        }
        finally
        {
            if (o.Keep) Console.WriteLine($"# kept {work}");
            else { try { Directory.Delete(work, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }
    }

    private static string Report(RunOptions o, List<Result> results)
    {
        int killed = results.Count(r => r.Verdict is Verdict.Killed or Verdict.TimedOut), survived = results.Count(r => r.Verdict == Verdict.Survived), invalid = results.Count(r => r.Verdict == Verdict.Invalid);
        var sb = new StringBuilder();
        sb.AppendLine($"# Mutation report: {string.Join(", ", o.Files)}");
        sb.AppendLine($"Tests: {(o.TestArgs.Count == 0 ? "(all)" : string.Join(" ", o.TestArgs))}");
        sb.AppendLine($"{results.Count} mutants: {killed} killed, {survived} survived, {invalid} did not compile (discarded).");
        if (killed + survived > 0) sb.AppendLine($"Score: {100.0 * killed / (killed + survived):F0}% of the valid mutants were noticed by the tests.");
        if (survived > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Survivors: a fault the tests did not notice");
            sb.AppendLine("Each is either a missing test or an *equivalent* change (the program means the same thing). Read the line and decide; the tool cannot.");
            sb.AppendLine();
            foreach (var r in results.Where(r => r.Verdict == Verdict.Survived))
                sb.AppendLine($"- `{r.Mutant.File}:{r.Mutant.Line}`  {r.Mutant.Operator}:  `{r.Mutant.Before}` -> `{(r.Mutant.After.Length == 0 ? "(removed)" : r.Mutant.After)}`   in   `{Shorten(SourceLineOf(o, r.Mutant), 140)}`");
        }
        return sb.ToString();
    }

    private static string SourceLineOf(RunOptions o, Mutant m) => Scanner.SourceLine(File.ReadAllText(Path.Combine(o.Root, m.File)), m);

    private static string Shorten(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

    private static string FirstFailure(string output) => output.Split('\n').FirstOrDefault(l => l.StartsWith("not ok - ", StringComparison.Ordinal))?.Substring(9).Trim() ?? "the test run failed";

    private static string Tail(string output) => string.Join('\n', output.Split('\n').TakeLast(25));

    private sealed record Outcome(int ExitCode, string Output, bool TimedOut, double Seconds);

    private static Outcome RunTests(string work, RunOptions o)
    {
        var dll = Directory.GetFiles(Path.Combine(work, "src", "PocketEngine.Tests", "bin", "Release"), "PocketEngine.Tests.dll", SearchOption.AllDirectories).First();
        var args = new StringBuilder($"\"{dll}\" --fail-fast --no-trace");
        foreach (var a in o.TestArgs) args.Append(' ').Append(a.Contains(' ') ? $"\"{a}\"" : a);
        return Exec("dotnet", args.ToString(), work, o.TimeoutSeconds);
    }

    private static Outcome Exec(string exe, string args, string cwd, int timeoutSeconds)
    {
        var watch = Stopwatch.StartNew();
        var psi = new ProcessStartInfo(exe, args) { WorkingDirectory = cwd, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        psi.Environment["POCKET_SMOKE_GAMES"] = "100"; // the sweep is a gate for CI; a mutant needs far fewer games to be noticed
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("could not start " + exe);
        var output = new StringBuilder();
        p.OutputDataReceived += (_, e) => { if (e.Data != null) lock (output) output.AppendLine(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (output) output.AppendLine(e.Data); };
        p.BeginOutputReadLine(); p.BeginErrorReadLine();
        if (!p.WaitForExit(timeoutSeconds * 1000))
        {
            try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            p.WaitForExit();
            return new Outcome(-1, output.ToString(), true, watch.Elapsed.TotalSeconds);
        }
        p.WaitForExit(); // flush the output handlers
        return new Outcome(p.ExitCode, output.ToString(), false, watch.Elapsed.TotalSeconds);
    }

    private static void CopyRepo(string from, string to)
    {
        foreach (var dir in Directory.GetDirectories(from))
        {
            var name = Path.GetFileName(dir);
            if (SkippedDirs.Contains(name)) continue;
            Directory.CreateDirectory(Path.Combine(to, name));
            CopyRepo(dir, Path.Combine(to, name));
        }
        foreach (var file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite: true);
    }
}
