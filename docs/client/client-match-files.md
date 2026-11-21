# Client match files

The desktop client opens `.pocketmatch` files through **Resume match** and **Open replay**. A file can contain a match in progress, including a match waiting for a choice, or a completed match.

## Compatibility across updates

Saved matches and replays are intended for use with compatible game versions. Compatibility across releases and long-term replay preservation are not guaranteed. Releases do not deliberately invalidate files: an older file may continue to work when its formats, game data and recorded behavior remain compatible.

Resume rebuilds the match by replaying its recorded actions through the engine. Before opening a file, the client checks its formats and the rules, cards and random-number configuration, then verifies the reconstructed result. UI-only or external-art changes generally do not affect those checks. Changes to game data or engine behavior can make a file incompatible, even when a format version has not changed. Finish an unfinished match before updating if you need to avoid that risk.

If a file cannot be opened, the original file is left unchanged and a failed open leaves the current match available. The message should identify whether the problem is an unsupported format, incompatible/missing game content, invalid or damaged data, replay divergence or file access. Incompatibility is not itself evidence of corruption. A matching original engine/data bundle may help recover access, but recovery is not guaranteed; do not edit compatibility fields to bypass verification.

These are the accepted D4 policy and player-facing statement. Stable localized failure codes/messages and producing-build metadata remain implementation work; the current client already distinguishes several failure categories but does not yet implement every planned message.

The approved next identity design will check the gameplay definitions relevant to a match: both starting decks and dependencies such as generated/rental cards. Unrelated card additions and presentation-only translations should then leave compatibility intact. The current file format still checks the full loaded card database; that behavior remains until the versioned identity change is implemented and tested.

## Formats

| Format | What it contains | Compatibility checks |
| --- | --- | --- |
| Engine save (`SaveGame`, version 4) | Game state, pending decisions and continuations, and the current random-number state. | The engine checks the save schema version, ruleset ID and rules hash, card database ID and content hash, and RNG algorithm and version. It checks the loaded state before replacing the current game. |
| Recorded game (`RecordedGame`, version 1) | An opening setup or an embedded engine save, followed by accepted actions and the expected outcome, turn number, and final-state hash. | The engine checks the recording version, the save schema version used to compute the final-state hash, and the same rules, cards, and RNG identities. Replay reapplies each action and verifies the outcome and final state. |
| Local match file (`LocalMatchFile`, version 1) | A JSON envelope with two ordered seat controllers, optional MCTS search settings, and the recording as a JSON string. | The local host checks the envelope and settings and requires a standard two-player recording from the opening. The recording then has to pass engine compatibility and replay checks. |

See the [engine save format](../engine/save-format.md) and [recording and replay contract](../engine/agents-and-replay.md#recording-and-replaying-a-game) for the underlying formats.

## Opening and resuming

- **Resume match** reconstructs the recorded position and viewer-specific history before replacing the current match. It recreates the saved seat controllers and reopens the next human decision.
- **Open replay** verifies the recording in the background before opening a read-only window at the first action. Verification plays the actions once, and stepping through the window plays them again to produce the visible frames. The live match remains available when the window closes.
- A malformed file, unsupported version, incompatible rules or cards, or replay divergence leaves the live match available. For an identity mismatch, open the file with the engine and data used to record it. For a damaged file or diverging recording, try another copy. A divergence reports how many actions were verified before the first refusal or final-state mismatch. The client writes diagnostic details to the .NET trace output.

The version-1 test fixture uses a small fixed card database and ruleset so it can continue to check compatibility as released card sets change. The Windows client test exercises both open commands with an active match and verifies that failed opens leave its decision available.
