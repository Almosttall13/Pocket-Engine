# Windows Playable Client

Phase 0 quick fixes: **Reduce motion** initially follows Windows client-area animation effects. Selecting it creates an app override; **Use system motion** restores the system default and subsequent system updates. The override lasts for the window's lifetime. Busy commands show feedback and are not queued. Unexpected UI/background errors show a safe reference ID; full details remain in bounded process-memory diagnostics and diagnostic Trace output. The app does not configure disk logging or network telemetry.

Run the focused Windows quick-fix and lifecycle checks with `dotnet run -c Release --project src/PocketEngine.Client.Tests -- --quick-fixes`.

The desktop client runs local Pokémon TCG Pocket matches in **Heuristic AI**, **MCTS AI**, and **Two humans** modes. It uses the rules, released cards, and decks included in the checkout.

## Launch

Install the .NET 8 SDK on Windows. Run this command from the checkout.

```powershell
dotnet run --project src/PocketEngine.Client
```

Publish and run the framework-dependent executable from the checkout.

```powershell
dotnet publish src/PocketEngine.Client -c Release --self-contained false -o src/PocketEngine.Client/bin/published
.\src\PocketEngine.Client\bin\published\PocketEngine.Client.exe
```

The published executable requires the .NET 8 Windows Desktop Runtime. The client looks for the `data` folder beside the executable or in a parent directory. If you copy the published build out of the checkout, include the matching `data` folder.

## Play a match

1. Choose a mode and a deck for each seat, then select **New match**.
2. Drag Basic Pokémon from your hand onto the Active and Bench slots, or make your picks in the setup panel. Select **Submit placement** when the opening board is ready.
3. Drag a Basic Pokémon to the highlighted Bench slot, or select it and click that slot. To attach Energy, drag the **Energy Zone** token onto an eligible Pokémon, or select the token and click a highlighted target. F8 focuses the token. Press F4 for the selected card's moves or F5 for **All moves**. Use **End turn** when you're done.
4. Required decisions open beside the board. For card choices, click an eligible card or drag it from your hand into the choice tray. Click a card in the tray to remove it, then select **Submit answer** when you're ready. After a Knock Out, a highlighted Benched Pokémon can be chosen the same way. Use **+** and **−** when an effect asks you to divide Energy or another quantity among targets.
5. Watch the turn banner and match history for the outcome. Longer AI decisions show **AI is thinking**. In **Two humans**, pass the device at the handoff screen and have the next player select **Ready**. The previous seat's hand, choices, artwork preview, and history are cleared before the next view is revealed.

Each side of the battlefield has separate Active, Bench, and match statistics zones. The center banner shows whose turn it is, with the Stadium in play beside it. Attached Tools are named on their Pokémon's tile. The hand spans the window, with arrow keys and a scroll bar to reach more cards. A dashed **Target** outline identifies where the selected card can act. The selected card's moves include the printed Energy cost when available. Windows High Contrast uses system colors.

Use **Card details** or F6 to open the inspector, then select **View card** for a larger image and its illustrator credit. Use **History** or F7 to open the event list. Keep the supplied `data/images` folder with the client data for offline art. Cards without local art have a named fallback tile. **Reduce motion** turns off transient cues while keeping the turn and recent events visible.

Drag Items, Supporters, and Stadiums to **Drop Trainer here**. Drag a Tool directly onto one of your Pokémon with room for it. To retreat, select your Active Pokémon, choose **Retreat**, then pick the Pokémon to bring forward.

New matches use Pocket Ruleset v3, which allows an opening-turn attack if its Energy cost is met. Compatible v2 saves and replays still use their original rules.

Submit becomes available when your current answer is complete and valid. Bordered guidance beside the affected Active, Bench, or choice-answer field explains what to change and distinguishes incomplete from invalid answers. An incomplete or refused answer keeps your selections so you can correct it; a new decision or seat clears them.

## Save, resume, and replay

- The toolbar shows when the match is saveable. Use **Save game** while a decision is waiting, or after the result. Enter a filename and save it as a `.pocketmatch` file.
- Use **Resume match** to restore that position, including an unanswered choice and the current seat's history. The client asks before replacing a match in progress.
- Use **Open replay** to verify and view a saved recording, or select **Replay this match** from the result. **Step** advances one action, **Play/Pause** toggles playback, and **Restart** returns to the opening frame. The replay shows its position and playback state. Closing it returns to the live match.
- Keep match files private while playing. The file contains enough data to reconstruct both seats. The replay window shows one seat's private hand.
- If the client reports incompatible rules or cards, open the file with the version and data that recorded it. If it reports damaged JSON or a diverging recording, try another copy. [Match file compatibility](client-match-files.md)

## Verification

Run the portable engine and host suite and the Windows desktop workflow suite from the checkout.

```powershell
dotnet run -c Release --project src/PocketEngine.Tests
dotnet run -c Release --project src/PocketEngine.Client.Tests
```

The desktop suite drives the actual match window through full games in all three modes. It supplies file paths and confirmation responses at the dialog boundary. It also drives all eight choice kinds through the decision controls with fixed fixtures and plays live decisions through the session host.

### Native dialog smoke test

1. Launch the published executable and start a match. Finish opening placement and stop at an available decision.
2. Open **Save game**, cancel the dialog, and confirm the same decision is still available.
3. Open **Save game** again. Choose a writable folder, enter a new filename containing spaces, and verify that the `.pocketmatch` file appears there.
4. Open **Resume match**, choose the saved file, and decline replacement once. Open it again and accept replacement. Check the restored decision and visible history.
5. Finish the match, save to a second filename, and open it with **Open replay**. Use **Step**, **Restart**, and **Play**. Verify the replay reaches the live result.
