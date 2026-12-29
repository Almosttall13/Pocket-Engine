# Milestone 11: LAN play

**Status:** Done 2026-12-29, with two results over their targets that the owner accepted ([exit review](#exit-review)). Planned and accepted the same day, with the seven decisions below.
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
| N0 Trial | The Moto G and the PC talk to each other over Wi-Fi, each hosting once | Small | Phone and PC on the same Wi-Fi | Done 2026-12-29 ([results](#n0-results)) |
| N1 Two players, one match | Two tables play one match inside one program: each waits for the other, both place at once, every move is animated | Medium | – | Done 2026-12-29 (`SharedMatchTests`) |
| N2 Connection | Two copies on one computer play full matches over a real connection | Medium | N1 | Done 2026-12-29 (`LanMatchTests`, `LanWireTests`) |
| N3 Host and join | Screens to host, join with a code or QR code, choose decks and play again | Medium | N0, N2 | Done 2026-12-29 (`LanLobbyTests`, `NearbyChecks`, and matches between the Moto G and the PC, each hosting, joined by code and by QR code) |
| N4 Dropouts | Lost Wi-Fi, a locked phone, a closed app and leaving are all handled | Large | N3 | Done 2026-12-29 (`LanDropTests`, `NearbyChecks`; [how it works](#n4-how-a-match-survives-a-lost-connection)). On the Moto G and the PC a match came back in 10 of 10 tries, and after the phone was locked for 4 minutes |
| N5 Nearby matches | Join lists the matches on the network, so no code is needed | Small | N0, N3 | Done 2026-12-29 (`LanSearchTests`, `NearbyChecks`, and the Moto G and the PC, each hosting: found within 0.62 s in 10 of 10 tries, and joined from the list) |
| N6 Exit review | Every target measured, and a playtest | Small | All | Done 2026-12-29: both matches passed, and the owner accepted two results over their targets ([exit review](#exit-review)) |

N0 and N1 can start side by side. N4 and N5 can too, once N3 is done. If the milestone has to shrink, N5 goes first: codes still work without it.

### Success criteria

- **N0:** each device has connected to the other, with the delay measured. It is known what Windows Firewall asks, how long a locked phone stays connected, and whether nearby matches can be found.
- **N1:** 200 simulated matches between two tables finish, and each replays to the same result. Matches against the computer are unchanged.
- **N2:** the same 200 matches finish over the connection with the same results. A scan of everything sent to the guest finds no card its player may not see. Damaged, oversized or late messages are refused without stopping the match.
- **N3:** a Windows and an Android player get from the start screen to a match in both directions. Different versions, an illegal deck and a wrong code each get a clear message, in English and Spanish.
- **N4:** with the connection cut at any point in a simulated match, the guest returns and the match goes on with nothing lost or played twice.
- **N5:** a hosted match shows up on the other device within 3 seconds.
- **N6:** every exit target below has a measured result.

## N0 results

Measured on 2026-12-29 with a throwaway app, since removed: the Moto G Power (Android 12) on 5 GHz Wi-Fi and the Windows 10 PC on a network cable, on the same home router. Updates were 6 KB, with an occasional 14 KB one.

| Measure | Phone hosts, PC joins | PC hosts, phone joins |
| --- | --- | --- |
| Guest's tap to the host, and the new view back (60 taps) | Median 32 ms, 95% within 103 ms | Median 14 ms, 95% within 36 ms |
| Host's move to the guest, and its confirmation back (60 moves) | Median 11 ms, 95% within 36 ms | Median 45 ms, 95% within 101 ms |
| Host found when the guest asks the network | 60 of 60 | 60 of 60 |

Both are inside the 150 ms and 250 ms targets. The times are for the network only, without the engine or the table.

**Windows Firewall**

- It asks nothing when the PC joins a match or asks the network for one.
- It asks as soon as the PC hosts, or listens for hosts announcing themselves. Until the prompt is answered, nothing gets in.
- The prompt has separate boxes for private and public networks. The PC's home network was marked Public in Windows, and the answer given allowed only private ones, so the phone stayed blocked. Setting the network to Private in Windows Settings fixed it.

**Phone in the background or locked**

- In the background with the screen on, the connection held for the full 8 minutes, and every reply came within a second.
- Locked and on battery, the app was paused for up to 20 seconds at a time, and the connection was lost after about 2 minutes. In the next 23 minutes it came back twice by itself, for 3 to 4 seconds each. It came back again shortly before the phone was plugged in. This was one run, with the phone as guest.

**Android version:** the build targets Android 16 (API 36), so Android 17's local network permission doesn't apply yet.

**What this means for the later phases**

- **N3:** when the PC hosts and nobody can connect, say that Windows may be blocking it: allow the app, and set a home network to Private. Suggest that the phone hosts instead.
- **N4:** treat a locked phone as a dropout. Keep the screen on during a match, and reconnect when the app is back in front.
- **N5:** the guest asks and the host answers. Listening for announcements would show the firewall prompt to a player who only wants to join.

## N4: how a match survives a lost connection

- **Nothing is lost or repeated.** Each device keeps what it sent until the other has confirmed it. After a loss the guest connects again, each says how far it had read, and the rest is sent again (`LanLine`).
- **Noticing a loss.** Each device says every 2 seconds that it is there. After 8 seconds of silence the connection counts as lost.
- **Coming back.** The guest tries again about once a second for as long as the match is on its table, and at once when the app is back in front. The host keeps listening. Only the guest who was dealt the match can come back to it.
- **While it lasts** both tables say so. After 2 minutes each player can end the match without a winner. A player who was away hears that when they reconnect, if the match is still on the other's screen.
- **Leaving on purpose** counts as conceding: starting another match, or closing the window on Windows. The other player sees the result.
- **An app that is closed by force, or by Android, does not come back** to the match on either side. The other player can end it after 2 minutes.

**On the Moto G and the PC, 2026-12-29** (commit `ac2dd5c`)

| Test | Result | Loss noticed | Match back |
| --- | --- | --- | --- |
| Phone hosts, its Wi-Fi off for 30 seconds | 5 of 5 | Phone about 1 s, PC 7 to 9 s | 3 to 7 s after Wi-Fi was switched on |
| PC hosts, the phone's Wi-Fi off for 30 seconds | 5 of 5 | Phone about 1 s, PC 6 to 8 s | 6 to 7 s after Wi-Fi was switched on |
| Phone hosts and is locked for 4 minutes, on simulated battery with USB plugged in | 1 of 1 | PC 121 s after locking | 1 s after the screen woke |
| Loss of over 2 minutes, ended by the host | 1 of 1 | PC 7 s | – |
| The PC leaves on purpose, once as host and once as guest | 2 of 2 | – | – |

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

### Exit review

2026-12-29, on main at `c7f6da6`, which holds every earlier phase, with the timing added in `ae3e872` ([PR 178](https://github.com/Almosttall13/Pocket-Engine/pull/178)). The move times come from the owner's two matches.

| Measure | Result | Met |
| --- | --- | --- |
| A move reaches the other device | From the phone: median 25 ms, 95% within 36 ms (12 moves). From the PC: median 71 ms, 95% within 109 ms (13 moves). Until confirmed, so a little longer than until it arrived | Yes |
| The guest's own tap is accepted by the host | PC hosting: median 13 ms, 95% within 40 ms (13 taps). Phone hosting: median 65 ms, 95% within 291 ms (18 taps) | With the PC hosting. **Not with the phone hosting**; accepted by the owner |
| Wi-Fi off for 30 seconds, 10 tries | 10 of 10, 5 with each device hosting ([N4](#n4-how-a-match-survives-a-lost-connection), at `ac2dd5c`). Only the phone's Wi-Fi was switched off, because the PC is on a cable | Yes |
| Hidden cards sent to the guest in 200 matches | 0 (`LanMatchTests`, on every build) | Yes |
| Layout grid violations | 0: 272 tables and 14,700 surfaces at 17 sizes, in both languages and text sizes, with the host, join and lost connection screens | Yes |
| Startup on the Moto G Power | 4.63 s to the start screen (median of 16 launches, 4.56 to 4.78 s), against 4.55 s | **No, 0.08 s over**; accepted by the owner |
| Owner playtest | Both matches passed: one with the phone hosting and one lost connection, which came back, and one with the PC hosting | Yes |

**The slow tap:** with 18 taps, 95% is the slowest one, and the other 17 were not logged one by one, so it is not known which tap it was or why. On a computer the first answer of a process takes about ten times as long as most later ones, which may be the cause.

**The startup:** the older version was not timed in the same sitting, so it is not known whether the 0.08 s is normal variation or comes from this milestone.

**Tried on simulated screens only:** a guest whose host has left is no longer offered another match, and the notice after ending a match says that nobody won. Both came after the tests on the devices in N4, and the playtest did not cover them. **Tried once:** a locked phone, hosting, with USB plugged in.

**The game now times its own moves.** N0 used a throwaway app without the engine, so the review added the timing to the game. Each match writes one line, `PocketEngine.Lan`, to the console (the log on Android). The host's line says how long its moves took until the guest had confirmed them, a little longer than until they arrived. The guest's says how long its own took until the host had accepted them.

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
| Windows Firewall blocks the PC from hosting | Confirmed in N0, also after Allow if the network is marked Public. The app explains it and suggests that the phone hosts, because joining from the PC needs no permission |
| Android cuts the connection when the phone is locked or the app is in the background | N0 lost the connection about 2 minutes after locking. The screen stays on during a LAN match, and N4 reconnects |
| Some routers and guest networks keep devices apart | The app says that the devices can't reach each other, and suggests another network or a phone hotspot |
| The PC has several network addresses, such as a VPN | The QR code carries all of them, and Join tries each one |
| Event data loses its exact type when it is sent | N2 sends every event type both ways in a test, and a new type without support fails the build |
| Newer Android versions ask permission to use the local network | Only once the app targets Android 17 ([Android's page](https://developer.android.com/privacy-and-security/local-network-permission)). N0 confirmed that the build targets Android 16 |
