using System.Text;
using System.Text.Json.Nodes;
using ReviewCards;

// ReviewCards: the review loop for card files (docs/reviewing-cards.md).
//
//   fetch   [--dataset FILE]               refresh data/reference/cards.json for every card in data/cards (downloads the dataset unless --dataset is given)
//   sheet   [ID...]                        the review sheet (markdown) for the cards in review-needed/ (default: all), or the named cards
//   check                                  the mechanical checks and the ledger for every card; exit 1 on any error (the CI test runs the same code)
//   promote ID... --by NAME [--waive CHECK=WHY]... [--untested WHY]
//                                          move reviewed cards out of review-needed/ into their set's folder and record the review in the ledger
//   accept  ID... --by NAME [--waive CHECK=WHY]...
//                                          record a new review of a released card that was edited on purpose
//   clone-prints --dataset FILE [--dry-run]  Phase 5 (decision D1a): for every Trainer print in the dataset that has no card file but is word-for-word the same card as one that has, write a file for the print
//                                          (copy of the original with its own id and set; next to the original: released originals get a ledger note "identical to <id>", review-needed originals stay in review-needed/)
//   baseline [--by NAME]                   one-off: record every released card that has no ledger entry as reviewed by "baseline"
var repo = Repo.Find(AppContext.BaseDirectory);
var rest = args.Skip(1).ToList();
string? Opt(string name) { int i = rest.IndexOf(name); if (i < 0) return null; var v = rest[i + 1]; rest.RemoveRange(i, 2); return v; }
List<string> Opts(string name) { var all = new List<string>(); string? v; while ((v = Opt(name)) != null) all.Add(v); return all; }

switch (args.FirstOrDefault())
{
    case "fetch": return Commands.Fetch(repo, Opt("--dataset"));
    case "sheet": return Commands.Sheet(repo, rest);
    case "check": return Commands.Check(repo);
    case "promote": { var by = Opt("--by"); var waive = Opts("--waive"); var untested = Opt("--untested"); return Commands.Promote(repo, rest, by, waive, untested); }
    case "accept": { var by = Opt("--by"); var waive = Opts("--waive"); return Commands.Accept(repo, rest, by, waive); }
    case "clone-prints": { var ds = Opt("--dataset"); bool dry = rest.Remove("--dry-run"); return Commands.ClonePrints(repo, ds, dry); }
    case "baseline": return Commands.Baseline(repo, Opt("--by") ?? "baseline");
    default: Console.Error.WriteLine("usage: ReviewCards fetch|sheet|check|promote|accept|baseline (see the comment at the top of tools/ReviewCards/Program.cs)"); return 2;
}
