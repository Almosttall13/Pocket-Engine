namespace Mutate;

/// <summary>Checks the scanner on a small known file, so a change to it cannot quietly start mutating comments and strings (run by tools/ci.sh).</summary>
public static class SelfTest
{
    public static int Run()
    {
        const string source = """
            class C
            {
                // if (a == b) is only a comment, and so is 42
                int F(int a, int b)
                {
                    var s = "a == b && 7";           /* x != y */
                    var v = @"verbatim ""quoted"" == 5";
                    var i = $"interp {a + 1} == 3";
                    char q = '=';
                    if (a == b && !flag) return a + 3;
                    return a < b ? 10 : 20;
                }
            }
            """;
        var all = Scanner.Find("C.cs", source);
        var failures = new List<string>();
        void Expect(bool ok, string what) { if (!ok) failures.Add(what); }

        string Line(Mutant m) => Scanner.SourceLine(source, m);
        Expect(all.All(m => !Line(m).StartsWith("//", StringComparison.Ordinal)), "mutated inside a line comment");
        Expect(!all.Any(m => Line(m).Contains("var s =", StringComparison.Ordinal) && m.Operator != "number + 1" && m.Before is "==" or "&&"), "mutated inside a string");
        Expect(!all.Any(m => Line(m).Contains("verbatim", StringComparison.Ordinal)), "mutated inside a verbatim string");
        Expect(!all.Any(m => Line(m).Contains("x != y", StringComparison.Ordinal) && m.Operator == "!= to =="), "mutated inside a block comment");
        var onIf = all.Where(m => Line(m).StartsWith("if (a == b", StringComparison.Ordinal)).Select(m => m.Operator).ToList();
        foreach (var op in new[] { "== to !=", "&& to ||", "! removed", "if condition forced false", "if condition forced true", "+ to -", "number + 1" })
            Expect(onIf.Contains(op), $"missed '{op}' on the if line (found: {string.Join(", ", onIf)})");
        var onReturn = all.Where(m => Line(m).StartsWith("return a < b", StringComparison.Ordinal)).Select(m => m.Operator).ToList();
        Expect(onReturn.Contains("< to <="), "missed '< to <=' on the return line");
        Expect(onReturn.Count(op => op == "number + 1") == 2, "should find both numbers on the return line");
        var applied = Scanner.Apply(source, all.First(m => m.Operator == "== to !=" && Line(m).StartsWith("if (", StringComparison.Ordinal)));
        Expect(applied.Contains("if (a != b && !flag)", StringComparison.Ordinal) && applied.Length == source.Length, "Apply did not make exactly the one change");

        foreach (var f in failures) Console.Error.WriteLine("self-test FAILED: " + f);
        Console.WriteLine(failures.Count == 0 ? $"self-test ok ({all.Count} sites found in the sample)" : $"{failures.Count} self-test failure(s)");
        return failures.Count == 0 ? 0 : 1;
    }
}
