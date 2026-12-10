using System.Globalization;

namespace PocketEngine.Tests;

public static class ClientContractCoverageTests
{
    private static readonly DateOnly Today = new(2026, 11, 17);

    private static ClientContractCoverage.Input Fixture(string contract = "**APP-1 [now]** invariant", string status = "Not started",
        string manual = "", string exceptions = "", string[]? names = null, string decisions = "") => new(
        new Dictionary<string, string> { ["contract.md"] = contract },
        "| Phase | Status |\n|---|---|\n" + string.Join("\n", new[] { "P0", "P1a", "P1b", "P2a", "P2b", "P3", "P4", "P5", "P6" }.Select(p => $"| {p} | {status} |")),
        decisions, manual, exceptions, names ?? []);

    private static string ExceptionRow(string id, string owner = "Codex", string review = "2026-12-01", string reason = "adoption baseline") =>
        $"| Requirement ID | Reason | Owner | Review by | Added |\n|---|---|---|---|---|\n| {id} | {reason} | {owner} | {review} | 2026-11-01 |";

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("staged implementation exceptions cannot complete their owning phase even before their review date", () =>
        {
            foreach (string phase in new[] { "P0", "P1a", "P1b", "P2a", "P2b", "P3", "P4", "P5", "P6" })
            {
                string reason = phase + " implementation pending: staged work";
                string definition = "**APP-1 [next " + phase + "]** invariant";
                Check.True(ClientContractCoverage.Evaluate(Fixture(definition, "Started", exceptions: ExceptionRow("APP-1", reason: reason)), Today).Passed);
                Check.False(ClientContractCoverage.Evaluate(Fixture(definition, "Done", exceptions: ExceptionRow("APP-1", reason: reason)), Today).Passed);
            }
        });
        yield return ("adoption scope corrections are enforced at their existing roadmap phase and P2b needs no baseline", () =>
        {
            var input = ClientContractCoverage.ReadRepository(World.RepoRoot());
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var completed = input with { Roadmap = input.Roadmap.Replace("| P2b | Started |", "| P2b | Done |", StringComparison.Ordinal) };
            Check.True(ClientContractCoverage.Evaluate(completed, today).Passed, "all current adoption obligations must be verified");
            var isolated = input with
            {
                Contracts = input.Contracts.ToDictionary(pair => pair.Key, pair => string.Join("\n", pair.Value.Split('\n')
                    .Where(line => System.Text.RegularExpressions.Regex.IsMatch(line, @"^\*\*(?:INT-1|INT-3|IMG-14|PRS-10) ")))),
                ManualChecks = "", Exceptions = "", TestNames = [],
            };
            foreach (var (phase, ids) in new[] { ("P3", new[] { "INT-1", "INT-3" }), ("P4", new[] { "IMG-14" }), ("P6", new[] { "PRS-10" }) })
            {
                var active = isolated with { Roadmap = System.Text.RegularExpressions.Regex.Replace(input.Roadmap,
                    $@"(?m)^\| {phase} \| [^|]+\|\r?$", $"| {phase} | Started |") };
                var report = ClientContractCoverage.Evaluate(active, today);
                foreach (string id in ids) Check.True(report.Uncovered.Any(requirement => requirement.Id == id), "phase entry must fail until " + id + " is implemented and verified");
            }
        });
        yield return ("client contracts have real coverage or dated exceptions for all active requirements", () =>
        {
            string root = World.RepoRoot();
            var input = ClientContractCoverage.ReadRepository(root);
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var report = ClientContractCoverage.Evaluate(input, today);
            if (Environment.GetEnvironmentVariable("POCKET_UPDATE_CLIENT_BASELINE") == "1")
            {
                string owner = Environment.GetEnvironmentVariable("POCKET_CLIENT_BASELINE_OWNER") ?? "";
                string date = Environment.GetEnvironmentVariable("POCKET_CLIENT_BASELINE_REVIEW_BY") ?? "";
                Check.True(DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var review),
                    "set POCKET_CLIENT_BASELINE_REVIEW_BY=yyyy-MM-dd and POCKET_CLIENT_BASELINE_OWNER to generate the one-time baseline");
                ClientContractCoverage.WriteAdoptionBaseline(root, input, report, owner, review, today);
                report = ClientContractCoverage.Evaluate(ClientContractCoverage.ReadRepository(root), today);
            }
            foreach (string warning in report.Warnings) Console.WriteLine("# client coverage: " + warning);
            Console.WriteLine($"# client coverage: {report.Requirements.Count} requirements, {report.Uncovered.Count} uncovered active requirements");
            Check.True(report.Passed, report.Describe());
        });

        yield return ("coverage requires current invariants and activates future work when its phase starts or finishes", () =>
        {
            const string definitions = "**APP-1 [now]** current\n**APP-2 [next P1b, design]** future";
            var unopened = ClientContractCoverage.Evaluate(Fixture(definitions), Today);
            Assert.Equal("APP-1", unopened.Uncovered.Single().Id);
            foreach (string phase in new[] { "Started", "Done" })
            {
                var report = ClientContractCoverage.Evaluate(Fixture(definitions, phase, names: ["[architecture] APP-1 engine"]), Today);
                Assert.Equal("APP-2", report.Uncovered.Single().Id);
            }
        });

        yield return ("coverage gates require acceptance of every named decision", () =>
        {
            const string contract = "**MFL-15 [gated on D4/D8]** archive";
            string Decisions(string second) => "| ID | Decision | Recommendation | Status | Owner | Due |\n|---|---|---|---|---|---|\n"
                + "| D4 | compatibility | strict | Accepted | User | P0 |\n"
                + $"| D8 | reveal | defer | {second} | User | later |";
            Check.True(ClientContractCoverage.Evaluate(Fixture(contract, decisions: Decisions("Proposed")), Today).Passed);
            Check.True(ClientContractCoverage.Evaluate(Fixture(contract, decisions: Decisions("Deferred")), Today).Passed);
            Check.True(ClientContractCoverage.Evaluate(Fixture(contract, decisions: Decisions("Not accepted")), Today).Passed);
            Assert.Equal(1, ClientContractCoverage.Evaluate(Fixture(contract, decisions: Decisions("Accepted")), Today).Uncovered.Count);
        });

        yield return ("coverage never credits unfinished manual templates", () =>
        {
            string Manual(string owner) => "| Check | Requirement IDs | Owner | Environment | Steps | Expected result | Evidence location |\n"
                + "|---|---|---|---|---|---|---|\n"
                + $"| MC-1 | APP-1 | {owner} | Windows 10 | Run workflow | Pass | evidence/check.txt |";
            Check.False(ClientContractCoverage.Evaluate(Fixture(manual: Manual("TBD")), Today).Passed);
            Check.True(ClientContractCoverage.Evaluate(Fixture(manual: Manual("Codex")), Today).Passed);
        });

        yield return ("coverage rejects expired, incomplete and duplicate exceptions and retires the baseline at its phase deadline", () =>
        {
            Check.True(ClientContractCoverage.Evaluate(Fixture(exceptions: ExceptionRow("APP-1")), Today).Passed);
            foreach (string row in new[] { ExceptionRow("APP-1", review: "2026-11-16"), ExceptionRow("APP-1", owner: "TBD"),
                ExceptionRow("APP-1") + "\n| APP-1 | adoption baseline | Codex | 2026-12-01 | 2026-11-01 |" })
                Check.False(ClientContractCoverage.Evaluate(Fixture(exceptions: row), Today).Passed);
            Check.False(ClientContractCoverage.Evaluate(Fixture(status: "Done", exceptions: ExceptionRow("APP-1")), Today).Passed);
            Check.False(ClientContractCoverage.Evaluate(Fixture(status: "Done", exceptions: ExceptionRow("APP-1", reason: "P0 implementation pending: instrumentation")), Today).Passed);
        });

        yield return ("coverage reports obsolete exceptions even after a test covers the requirement", () =>
        {
            var report = ClientContractCoverage.Evaluate(Fixture(exceptions: ExceptionRow("APP-1"), names: ["APP-1 test"]), Today);
            Check.True(report.Passed);
            Check.True(report.Warnings.Any(w => w.Contains("redundant", StringComparison.Ordinal)));
            Check.False(ClientContractCoverage.Evaluate(Fixture(exceptions: ExceptionRow("APP-1", review: "2026-11-16"), names: ["APP-1 test"]), Today).Passed);
        });

        yield return ("coverage fails closed for duplicate definitions, unknown references, malformed tags and missing phase statuses", () =>
        {
            foreach (var input in new[] {
                Fixture("**APP-1 [now]** first\n**APP-1 [now]** duplicate"),
                Fixture(names: ["APP-999 misspelled ID"]),
                Fixture("**APP-1 [next P99]** wrong phase"),
                Fixture("**APP-1 [later]** malformed tag"),
                Fixture("**APP-1 [gated]** unnamed decision"),
                Fixture("**APP-1 [gated D999]** unknown decision"),
                Fixture() with { Roadmap = "" }, Fixture() with { Contracts = new Dictionary<string, string>() }
            }) Check.True(ClientContractCoverage.Evaluate(input, Today).Errors.Count > 0);
        });

        yield return ("baseline generation is explicit and cannot absorb new requirements after adoption", () =>
        {
            string root = Path.Combine(Path.GetTempPath(), "pocket-contract-baseline-" + Guid.NewGuid().ToString("N"));
            string directory = Path.Combine(root, ClientContractCoverage.ArchitecturePath);
            Directory.CreateDirectory(directory);
            string file = Path.Combine(directory, "verification-exceptions.md");
            try
            {
                var input = Fixture(exceptions: "| Requirement ID | Reason | Owner | Review by | Added |\n|---|---|---|---|---|\n| *(none yet)* | | | | |");
                File.WriteAllText(file, input.Exceptions);
                var report = ClientContractCoverage.Evaluate(input, Today);
                Check.False(report.Passed);
                Assert.Equal(input.Exceptions, File.ReadAllText(file), "plain evaluation never writes exceptions");
                ClientContractCoverage.WriteAdoptionBaseline(root, input, report, "Codex", Today.AddDays(14), Today);
                string generated = File.ReadAllText(file);
                var adopted = input with { Exceptions = generated };
                Check.True(ClientContractCoverage.Evaluate(adopted, Today).Passed);
                var extended = adopted with { Contracts = new Dictionary<string, string> { ["contract.md"] = "**APP-1 [now]** old\n**APP-2 [now]** new" } };
                var changed = ClientContractCoverage.Evaluate(extended, Today);
                Assert.Equal("APP-2", changed.Uncovered.Single().Id);
                Assert.Throws<InvalidOperationException>(() => ClientContractCoverage.WriteAdoptionBaseline(root, extended, changed, "Codex", Today.AddDays(14), Today));
                Assert.Equal(generated, File.ReadAllText(file), "the adoption baseline cannot be silently widened");
            }
            finally { File.Delete(file); Directory.Delete(directory); Directory.Delete(Path.GetDirectoryName(directory)!); Directory.Delete(Path.Combine(root, "docs")); Directory.Delete(root); }
        });

        yield return ("every credited client check name is reported by exactly one passing assertion in the client smoke suite", () =>
        {
            // The catalog is credited without running the Avalonia suite here (it needs .NET 10 and runs in client-acceptance CI).
            // Each name must at least be printed from one Passed(...) call that follows its assertions, and only once.
            string smoke = Path.Combine(World.RepoRoot(), "clients", "PocketEngine.Client.Smoke");
            string sources = string.Join("\n", Directory.EnumerateFiles(smoke, "*.cs").Where(f => Path.GetFileName(f) != "ContractCatalog.cs").Select(File.ReadAllText));
            foreach (var field in typeof(Client.Smoke.ContractCatalog).GetFields(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static))
                Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(sources, @"\bPassed\(ContractCatalog\." + field.Name + @"\)").Count, field.Name);
            Assert.Equal(Client.Smoke.ContractCatalog.Names.Count, Client.Smoke.ContractCatalog.Names.Distinct(StringComparer.Ordinal).Count());
        });
    }
}
