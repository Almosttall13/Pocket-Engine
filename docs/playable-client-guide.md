# Windows Playable Client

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
2. Choose a Basic Pokémon as your Active and select any eligible Bench Pokémon you want to place. Select **Submit placement**.
3. Select a card on the board or in your hand to inspect it. Use the legal action list to bench or evolve Pokémon, attach Energy, play Trainers, use abilities, attack, or end the turn. Select **Submit action** to play the highlighted action.
4. When a decision appears, follow its prompt. The editor shows the number of selections or units required and how to skip an optional choice. If the engine refuses a response, the draft stays visible so you can correct it. A stale request refreshes the available decision or returns to handoff.
5. Watch the turn banner and match history for the outcome. Longer AI decisions show **AI is thinking**. In **Two humans**, pass the device at the handoff screen and have the next player select **Ready**. The previous seat's hand, choices, artwork preview, and history are cleared before the next view is revealed.

The battlefield mat frames the two boards, with navy around the opponent board and teal around yours. Windows High Contrast uses system colors. The hand is a horizontal strip. Use the arrow keys or scroll bar to reach more cards. A dashed **Target** outline identifies where the selected card can act. The text in **Card actions** identifies the offered action and its printed Energy cost when available.

Use **Card details** or F6 to open the inspector, then select **View card** for a larger image and its illustrator credit. Use **History** or F7 to open the event list. Keep the supplied `data/images` folder with the client data for offline art. Cards without local art have a named fallback tile. **Reduce motion** turns off transient cues while keeping the turn and recent events visible.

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

The desktop suite drives the actual match window through full games in all three modes. It supplies file paths and confirmation responses at the dialog boundary. It also drives all seven choice kinds through the decision controls with fixed fixtures and plays live decisions through the session host.

### Native dialog smoke test

1. Launch the published executable and start a match. Finish opening placement and stop at an available decision.
2. Open **Save game**, cancel the dialog, and confirm the same decision is still available.
3. Open **Save game** again. Choose a writable folder, enter a new filename containing spaces, and verify that the `.pocketmatch` file appears there.
4. Open **Resume match**, choose the saved file, and decline replacement once. Open it again and accept replacement. Check the restored decision and visible history.
5. Finish the match, save to a second filename, and open it with **Open replay**. Use **Step**, **Restart**, and **Play**. Verify the replay reaches the live result.
