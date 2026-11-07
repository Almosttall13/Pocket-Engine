using System.Text.Json;

namespace PocketEngine.Tests;

/// <summary>
/// A deliberately tiny test harness with zero external dependencies. This
/// repo has no NuGet package feed configured (see /NuGet.Config) so a real
/// framework like xUnit or NUnit isn't available to `dotnet restore` in a
/// network-restricted environment; this gives the same "list of named tests,
/// pass/fail summary, non-zero exit on failure" contract that
/// `npm test` (node --test) had in the original JS project.
///
/// If your environment *does* have NuGet access, swapping this project for
/// xUnit is a drop-in replacement - see README.md.
/// </summary>
public static class TestRunner
{
    private static readonly List<(string Name, Action Body)> Tests = new();

    /// <summary>The group a test is registered under while its class is being registered: shown as "[group] name". Null outside <see cref="RegisterDiscovered"/>.</summary>
    private static string? _group;

    /// <summary>The full names of every registered test, "[group] name".</summary>
    internal static IReadOnlyList<string> RegisteredNames => Tests.Select(t => t.Name).ToList();

    public static void Test(string name, Action body) => Tests.Add((_group == null ? name : $"[{_group}] {name}", body));

    /// <summary>"InvariantSmokeTests" is the group "invariant-smoke".</summary>
    public static string GroupOf(Type type)
    {
        var name = type.Name.EndsWith("Tests", StringComparison.Ordinal) ? type.Name[..^"Tests".Length] : type.Name;
        return System.Text.RegularExpressions.Regex.Replace(name, "(?<=[a-z0-9])(?=[A-Z])", "-").ToLowerInvariant();
    }

    /// <summary>
    /// Registers every test in the assembly, so a test file cannot be forgotten: each static class (public or internal) that has
    ///   <c>IEnumerable&lt;(string, Action)&gt; All()</c>      - the tests, returned, or
    ///   <c>void RegisterAll()</c>                              - which registers its own through <see cref="Test"/>
    /// is picked up, in the order of the class names, each under its own group. A static class whose name ends in "Tests" and offers neither is an error: it would silently never run.
    /// </summary>
    public static void RegisterDiscovered(System.Reflection.Assembly assembly)
    {
        var silent = new List<string>();
        foreach (var type in assembly.GetTypes().Where(t => t.IsAbstract && t.IsSealed && !t.IsNested).OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            var all = type.GetMethod("All", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static, Type.EmptyTypes);
            var register = type.GetMethod("RegisterAll", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static, Type.EmptyTypes);
            if (all != null && typeof(IEnumerable<(string, Action)>).IsAssignableFrom(all.ReturnType))
            {
                _group = GroupOf(type);
                try { foreach (var (name, body) in (IEnumerable<(string, Action)>)all.Invoke(null, null)!) Test(name, body); }
                finally { _group = null; }
            }
            else if (register != null && register.ReturnType == typeof(void))
            {
                _group = GroupOf(type);
                try { register.Invoke(null, null); }
                finally { _group = null; }
            }
            else if (type.Name.EndsWith("Tests", StringComparison.Ordinal)) silent.Add(type.Name);
        }
        if (silent.Count > 0) throw new InvalidOperationException($"These test classes offer no tests (no static All() or RegisterAll()), so nothing in them would ever run: {string.Join(", ", silent)}");
    }

    /// <summary>
    /// Command line (after `--` with dotnet run), or the matching environment variable:
    ///   --filter TEXT   run only tests whose name contains TEXT (case-insensitive); repeat for "or"; `re:PATTERN` is a regular expression
    ///   --skip TEXT     leave out tests whose name contains TEXT (same forms)
    ///   --list          print the names of the tests that would run, and stop
    ///   --times         print how long each test took, slowest first
    ///   --fail-fast     stop at the first failing test (the mutation tool uses it: one failure is all it needs to know)
    ///   --no-trace      failures show the message only (default: message plus the stack, without framework frames)
    /// Environment: POCKET_TEST_FILTER (';'-separated), POCKET_TEST_SKIP, POCKET_TEST_TIMES=1, POCKET_TEST_TRACE=0.
    /// </summary>
    public sealed record Options(List<string> Filters, List<string> Skips, bool List, bool Times, bool Trace, bool FailFast = false)
    {
        public static Options Parse(string[] args)
        {
            var filters = (Environment.GetEnvironmentVariable("POCKET_TEST_FILTER") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).ToList();
            var skips = (Environment.GetEnvironmentVariable("POCKET_TEST_SKIP") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).ToList();
            bool failFast = false;
            bool list = false, times = Environment.GetEnvironmentVariable("POCKET_TEST_TIMES") == "1", trace = Environment.GetEnvironmentVariable("POCKET_TEST_TRACE") != "0";
            for (int i = 0; i < args.Length; i++)
                switch (args[i])
                {
                    case "--filter" when i + 1 < args.Length: filters.Add(args[++i]); break;
                    case "--skip" when i + 1 < args.Length: skips.Add(args[++i]); break;
                    case "--list": list = true; break;
                    case "--times": times = true; break;
                    case "--fail-fast": failFast = true; break;
                    case "--no-trace": trace = false; break;
                    default: throw new ArgumentException($"unknown test option '{args[i]}' (see TestRunner.Options)");
                }
            return new Options(filters, skips, list, times, trace, failFast);
        }
    }

    public static bool Matches(string name, string pattern) =>
        pattern.StartsWith("re:", StringComparison.Ordinal)
            ? System.Text.RegularExpressions.Regex.IsMatch(name, pattern[3..], System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            : name.Contains(pattern, StringComparison.OrdinalIgnoreCase);

    public static int RunAll(string[]? args = null)
    {
        var o = Options.Parse(args ?? Array.Empty<string>());
        var selected = Tests.Where(t => (o.Filters.Count == 0 || o.Filters.Any(f => Matches(t.Name, f))) && !o.Skips.Any(f => Matches(t.Name, f))).ToList();
        if (o.List) { foreach (var (n, _) in selected) Console.WriteLine(n); Console.WriteLine($"# {selected.Count} of {Tests.Count} tests would run"); return 0; }
        if (selected.Count == 0) { Console.WriteLine($"# no test matches the filter ({string.Join(", ", o.Filters)}); {Tests.Count} tests exist"); return 2; }

        int passed = 0, failed = 0;
        var times = new List<(string Name, long Ms)>();
        foreach (var (name, body) in selected)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                body();
                Console.WriteLine($"ok - {name}");
                passed++;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"not ok - {name}");
                Console.WriteLine(Indent(Describe(ex, o.Trace)));
                failed++;
                if (o.FailFast) { times.Add((name, watch.ElapsedMilliseconds)); break; }
            }
            times.Add((name, watch.ElapsedMilliseconds));
        }
        Console.WriteLine();
        if (o.Times)
        {
            Console.WriteLine($"# time {times.Sum(t => t.Ms) / 1000.0:F1}s in tests; slowest:");
            foreach (var (n, ms) in times.OrderByDescending(t => t.Ms).Take(25)) Console.WriteLine($"#   {ms,7} ms  {n}");
        }
        if (selected.Count != Tests.Count) Console.WriteLine($"# filtered: {selected.Count} of {Tests.Count} tests ran");
        Console.WriteLine($"# tests {selected.Count}");
        Console.WriteLine($"# pass {passed}");
        Console.WriteLine($"# fail {failed}");
        return failed == 0 ? 0 : 1;
    }

    private static string Indent(string text) => string.Join("\n", text.Split('\n').Select(l => "    " + l.TrimEnd('\r')));

    /// <summary>The exception's type and message, then (when asked) its stack with the runtime's and the harness's own frames left out - what is left is the code that failed.</summary>
    private static string Describe(Exception ex, bool trace)
    {
        var text = new System.Text.StringBuilder($"{ex.GetType().Name}: {ex.Message}");
        if (!trace) return text.ToString();
        for (var e = ex; e != null; e = e.InnerException)
        {
            if (e != ex) text.Append($"\n--> {e.GetType().Name}: {e.Message}");
            var frames = (e.StackTrace ?? "").Split('\n').Select(l => l.Trim())
                .Where(l => l.Length > 0 && !l.StartsWith("at System.") && !l.StartsWith("at Microsoft.") && !l.Contains("TestRunner.") && !l.Contains("Check.") && !l.Contains("Assert.") && !l.Contains("Diff."));
            foreach (var f in frames.Take(12)) text.Append("\n  ").Append(f);
        }
        return text.ToString();
    }
}

/// <summary>Where two texts first differ, shown so the eye lands on it: for a single line the column with a caret, for several lines the first differing line with its neighbours.</summary>
public static class Diff
{
    public static string Strings(string? expected, string? actual)
    {
        expected ??= "<null>"; actual ??= "<null>";
        if (expected == actual) return "(identical)";
        if (!expected.Contains('\n') && !actual.Contains('\n') && expected.Length < 160 && actual.Length < 160)
            return $"expected: {expected}\n  actual: {actual}\n          {new string(' ', FirstDifference(expected, actual))}^ first difference at column {FirstDifference(expected, actual)}";
        var e = expected.Split('\n'); var a = actual.Split('\n');
        int line = 0; while (line < e.Length && line < a.Length && e[line] == a[line]) line++;
        var sb = new System.Text.StringBuilder($"first difference at line {line + 1} (expected {e.Length} lines, actual {a.Length} lines)");
        for (int i = Math.Max(0, line - 2); i < line; i++) sb.Append($"\n    {i + 1,4}   {Clip(e[i])}");
        sb.Append($"\n  - {line + 1,4}   {Clip(line < e.Length ? e[line] : "<no such line>")}");
        sb.Append($"\n  + {line + 1,4}   {Clip(line < a.Length ? a[line] : "<no such line>")}");
        if (line < e.Length && line < a.Length) sb.Append($"\n             {new string(' ', Math.Min(FirstDifference(e[line], a[line]), 200))}^ column {FirstDifference(e[line], a[line])}");
        return sb.ToString();
    }

    private static string Clip(string s) => s.Length <= 220 ? s : s[..220] + $"... (+{s.Length - 220})";

    private static int FirstDifference(string x, string y)
    {
        int i = 0; while (i < x.Length && i < y.Length && x[i] == y[i]) i++;
        return i;
    }
}

public static class Assert
{
    /// <summary>How many assertions have run: a per-card test that asserts nothing proves nothing (see CardBehaviorTests).</summary>
    public static int Count;
    public static void Equal<T>(T expected, T actual, string? message = null)
    {
        Count++;
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"{message ?? "Assert.Equal failed"}: " + (expected is string es && actual is string ac ? Diff.Strings(es, ac) : $"expected <{expected}>, got <{actual}>"));
    }

    public static void DeepEqualJson(object? expected, object? actual, string? message = null)
    {
        Count++;
        var e = JsonSerializer.Serialize(expected);
        var a = JsonSerializer.Serialize(actual);
        if (e != a)
            throw new Exception($"{message ?? "Assert.DeepEqualJson failed"}:\n  expected: {e}\n  actual:   {a}");
    }

    public static void True(bool condition, string? message = null)
    {
        Count++;
        if (!condition) throw new Exception(message ?? "Assert.True failed");
    }

    public static void False(bool condition, string? message = null)
    {
        Count++;
        if (condition) throw new Exception(message ?? "Assert.False failed");
    }

    public static void Throws<TException>(Action action, string? message = null) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }
        catch (Exception ex)
        {
            throw new Exception($"{message ?? "Assert.Throws failed"}: expected {typeof(TException).Name}, got {ex.GetType().Name} ({ex.Message})");
        }
        throw new Exception($"{message ?? "Assert.Throws failed"}: expected {typeof(TException).Name}, but nothing was thrown");
    }
}
