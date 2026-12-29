# Milestone 11: LAN play

**Status:** Accepted by the owner on 2026-12-29, with the seven decisions below. N1 and N2 done 2026-12-29.
**Follows:** [Milestone 10: a stronger computer opponent](milestone-10-stronger-opponent.md), closed 2026-12-28.

## Goal

A player taps Host a match, a second player on the same network joins, and they play a full match on the table the game has now. Windows and Android can each host or join. A short loss of Wi-Fi does not end the match.

| | Host device | Guest device |
| --- | --- | --- |
| Holds | The rules engine, both decks and both hands | A connection to the host. No engine, and no hidden cards of the opponent |
| Sends | The guest's view, after each move | The guest's choices |
| Shows | The table as the host player sees it | The table as the guest player sees it |

The host's engine is the only one running, so the two devices can't disagree about the game. The guest's device never receives the host player's hand or either deck's order.

## Starting point

The engine side is mostly ready. The work is in the connection, the waiting, and what happens when a device drops out. As read in the code on main at `423fa0b`:

| Part | Today | Where |
| --- | --- | --- |
| A match with two people | Works in the session, and was built for passing one device around | `LocalGameSession`, `MatchController` |
| Hiding cards | Each player's view and events already leave out what they may not see | `GameView`, `EventRedaction` |
| Refusing late or wrong moves | Every answer names the decision it is for | `DecisionToken` |
| Checking that both devices have the same cards and rules | Content fingerprints exist, for saved matches | `SaveCompatibility` |
| Waiting for the other player | **Missing.** The table would ask you to hand over the device | `MatchController.ShowHandoff` |
| Placing opening Pokémon at the same time | **Missing.** The session asks one person, then the other. The engine accepts either order | `LocalGameSession.Actor` |
| Animating each of the other player's moves | **Missing.** Quick moves would arrive merged into one update | `MatchController.ReachDecisionAsync` |
| Sending views and events | **Missing.** Moves can be turned into text and back; events cannot | `ActionJson`, `GameEvents` |
| Network code | **Missing.** The Android app does not declare internet access | `clients/PocketEngine.Client.Android` |
| Player names | **Missing.** The seats are Player 1 and Player 2 | `MatchController` |

**The amount of data is small.** In 30 simulated matches with two human seats under `pocket-v4`, one update for the guest is about 6 KB, 14 KB at most, or 2 KB at most when compressed. A match has about 56 updates. All 1,617 views came back unchanged after being turned into JSON and read again. This ran on one computer on 2026-12-29, with no network involved.

## Phase status

| Phase | Result | Size | Needs | Status |
| --- | --- | --- | --- | --- |
| N0 Trial | The Moto G and the PC talk to each other over Wi-Fi, each hosting once | Small | Phone and PC on the same Wi-Fi | Not started |
| N1 Two players, one match | Two tables play one match inside one program: each waits for the other, both place at once, every move is animated | Medium | – | Done 2026-12-29 (`SharedMatchTests`) |
| N2 Connection | Two copies on one computer play full matches over a real connection | Medium | N1 | Done 2026-12-29 (`LanMatchTests`, `LanWireTests`) |
| N3 Host and join | Screens to host, join with a code or QR code, choose decks and play again | Medium | N0, N2 | Not started |
| N4 Dropouts | Lost Wi-Fi, a locked phone, a closed app and leaving are all handled | Large | N3 | Not started |
| N5 Nearby matches | Join lists the matches on the network, so no code is needed | Small | N0, N3 | Not started |
| N6 Exit review | Every target measured, and a playtest | Small | All | Not started |

N0 and N1 can start side by side. N4 and N5 can too, once N3 is done. If the milestone has to shrink, N5 goes first: codes still work without it.

### Success criteria

- **N0:** each device has connected to the other, with the delay measured. It is known what Windows Firewall asks, how long a locked phone stays connected, and whether nearby matches can be found.
- **N1:** 200 simulated matches between two tables finish, and each replays to the same result. Matches against the computer are unchanged.
- **N2:** the same 200 matches finish over the connection with the same results. A scan of everything sent to the guest finds no card its player may not see. Damaged, oversized or late messages are refused without stopping the match.
- **N3:** a Windows and an Android player get from the start screen to a match in both directions. Different versions, an illegal deck and a wrong code each get a clear message, in English and Spanish.
- **N4:** with the connection cut at any point in a simulated match, the guest returns and the match goes on with nothing lost or played twice.
- **N5:** a hosted match shows up on the other device within 3 seconds.
- **N6:** every exit target below has a measured result.

## Rules

- **The host's engine decides.** The guest's device only shows its view and sends choices, and the host checks each one.
- **A connection speaks for one player.** The host ignores any other player name in a message.
- **Network code lives in one place:** a new project under `src/` that uses only what .NET includes. The engine, the table and the screens don't know about it. N2 updates [the architecture contract](../architecture/contracts/01-application-architecture.md), which rules out networking today.
- **Nothing listens until you host.** The app opens no connection before you tap Host or Join, and closes them when you leave.
- **No rule changes and no new packages.**

**Out of scope:** play over the internet, accounts, chat, spectators, more than two players, tournaments, trading decks, and iPhone. The connection is shared code, so iPhone and Linux versions could use it later.

## Exit targets

| Measure | Target |
| --- | --- |
| A move reaches the other device, Moto G and PC on home Wi-Fi | 95% within 250 ms |
| The guest's own tap is accepted by the host | 95% within 150 ms |
| Wi-Fi off for 30 seconds on either device, 10 tries | The match goes on every time |
| Hidden cards sent to the guest in 200 matches | 0 |
| Layout grid violations, new screens included | 0 |
| Startup on the Moto G Power | No worse than 4.55 s beyond normal variation |
| Owner playtest | Two matches between Windows and the Moto G, each hosting once, one with Wi-Fi switched off midway |

## Owner decisions

Accepted with the plan on 2026-12-29. Each can be changed later.

| # | Question | Decision |
| --- | --- | --- |
| 1 | How does the second player join? | From a list of nearby matches, or with a short code or QR code. The host accepts the player by name |
| 2 | What happens when the other player drops out? | The match waits. After 2 minutes, the one still there can keep waiting or end it without a winner. Leaving on purpose counts as conceding |
| 3 | What if the host closes the app? | The match is lost. Picking it up again would be a later addition |
| 4 | Is there a turn timer? | No |
| 5 | Is the connection encrypted? | No. Someone on the same Wi-Fi with the right tools could read the cards, so it suits a home network |
| 6 | What are players called? | A name typed the first time you host or join, kept on the device |
| 7 | Must both have the same version? | Yes, the same cards and rules. Otherwise the app says to update |

The host's device holds both hands, so a player who changes the app could look. This suits friends, not strangers.

## Risks

| Risk | Handling |
| --- | --- |
| Windows Firewall blocks the PC from hosting | N0 shows what it asks. The app then suggests that the phone hosts, because joining from the PC is an outgoing connection |
| Android cuts the connection when the phone is locked or the app is in the background | N0 measures it. The screen stays on during a LAN match, and N4 reconnects |
| Some routers and guest networks keep devices apart | The app says that the devices can't reach each other, and suggests another network or a phone hotspot |
| The PC has several network addresses, such as a VPN | The QR code carries all of them, and Join tries each one |
| Event data loses its exact type when it is sent | N2 sends every event type both ways in a test, and a new type without support fails the build |
| Newer Android versions ask permission to use the local network | Only once the app targets Android 17 ([Android's page](https://developer.android.com/privacy-and-security/local-network-permission)). N0 confirms which version the build targets |
