# Client match files

The desktop client opens `.pocketmatch` files through **Resume match** and **Open replay**. A file can contain a match in progress, including a match waiting for a choice, or a completed match.

| Format | What it contains | Compatibility checks |
| --- | --- | --- |
| Engine save (`SaveGame`, version 4) | Game state, pending decisions and continuations, and the current random-number state. | The engine checks the save schema version, ruleset ID and rules hash, card database ID and content hash, and RNG algorithm and version. It checks the loaded state before replacing the current game. |
| Recorded game (`RecordedGame`, version 1) | An opening setup or an embedded engine save, followed by accepted actions and the expected outcome, turn number, and final-state hash. | The engine checks the recording version, the save schema version used to compute the final-state hash, and the same rules, cards, and RNG identities. Replay reapplies each action and verifies the outcome and final state. |
| Local match file (`LocalMatchFile`, version 1) | A JSON envelope with two ordered seat controllers, optional MCTS search settings, and the recording as a JSON string. | The local host checks the envelope and settings and requires a standard two-player recording from the opening. The recording then has to pass engine compatibility and replay checks. |

See the [engine save format](save-format.md) and [recording and replay contract](agents-and-replay.md#recording-and-replaying-a-game) for the underlying formats.

## Opening and resuming

- **Resume match** reconstructs the recorded position and viewer-specific history before replacing the current match. It recreates the saved seat controllers and reopens the next human decision.
- **Open replay** verifies the recording in the background before opening a read-only window at the first action. Verification plays the actions once, and stepping through the window plays them again to produce the visible frames. The live match remains available when the window closes.
- A malformed file, unsupported version, incompatible rules or cards, or replay divergence leaves the live match available. For an identity mismatch, open the file with the engine and data used to record it. For a damaged file or diverging recording, try another copy. A divergence reports how many actions were verified before the first refusal or final-state mismatch. The client writes diagnostic details to the .NET trace output.

The version-1 test fixture uses a small fixed card database and ruleset so it can continue to check compatibility as released card sets change. The Windows client test exercises both open commands with an active match and verifies that failed opens leave its decision available.
