# Windows reference tests

## Phase 2b cold/fault and process shutdown follow-up

Run **Run-Shutdown.cmd** on `low-memory-win10` and `win11-16gb` and return each `Results/...zip`. This is the follow-up to the accepted bounded-close runs. It uses the bundled runtime and checks 20 fresh processes: startup with no match, close during construction, construction/disposal/service/settings/reporter failures, held workers/services, and real MCTS cancellation. Match and artwork cleanup must finish before services/settings, and all resources must drain at the reported endpoint. Injected failures and deferred timeouts are expected and classified; they do not count as clean shutdowns.

The run takes several minutes on slower machines. Leave its windows alone; the outer watchdog is one hour and each child has a 60-second watchdog. Those are functional safeguards, not performance thresholds. It records true process-exit observations without the previous GC/idle probes, plus monotonic stage timestamps. The timestamped payload is unchanged by the test; results are written under `Results`. Fresh-process/JIT-cold means no application prewarming; OS disk caches are uncontrolled. Physical-machine timing still needs engineering review. No preference file is written: the settings stage currently tests ordering/fault handling with an in-memory callback; preference persistence remains later roadmap work.

## Phase 2b bounded close follow-up

For a **Phase2b** package, run **Run-BoundedClose.cmd** first, using `low-memory-win10` or `win11-16gb` as the machine label. It records machine/DPI information, checks UI responsiveness and timeout ownership, then measures a read during real MCTS and joined window close in three fresh processes at the machine's native CPU settings. Keep the resulting `Results/...zip`, including any failure. Timing on these machines needs engineering review; a successful runner does not close all Phase 2b gates. These are fresh-process runs, not proof of cold disk caches or tail latency. Process-exit times include diagnostic collection/idle probes.

The other launchers below remain available for comparison with Phase 0, especially `Run-Diagnostics.cmd` for the low-memory MCTS workflow. The normal ten-second workflow watchdog and production search defaults are unchanged. Manual templates remain unperformed until filled by an operator.

Internal test package for **64-bit Windows 10/11**. The .NET runtime and test content are included; no SDK, runtime installation, administrator access or network connection is needed. Extract the entire ZIP to a writable folder before running. Do not run from inside the ZIP.

Use this exact package on every machine and display-scale run. Its manifest records binary/content hashes, the source snapshot, commit and dirty-worktree status. Official art remains an internal stand-in with attribution; this package is not for public distribution. Runtime notices are under `runtime/`.

## First run on each machine

1. Use the 4 GiB machine after its Windows 10 upgrade first, then the Windows 10 and Windows 11 comparison machines. This is an x64 package; it will not run on a 32-bit Windows installation.
2. Leave Windows at its usual resolution and scale for the first run. Close heavy background applications, use AC power on laptops, and keep the same primary display throughout a run. Note remote desktop or unusual load in the results notes.
3. Double-click **Run-All.cmd**. Enter a short label such as `low-memory-win10`, `win10-16gb` or `win11-16gb`. Confirm the scale shown by Windows Settings; the runner checks it against observed DPI.
4. Leave test windows alone. The run is automatic and includes complete Human/Heuristic/MCTS play, save, resume and replay, artwork accounting/fault cases and the profile. It can take several minutes, especially on the low-memory machine. Every process has a 20-minute watchdog; an individual profile workflow also has its own watchdog. Slow timings are reports, not automatic performance failures.
5. Keep the resulting **Results/...zip**. The console prints the exact path. A failed run is also retained with logs; do not delete it or report it as a pass.

The CMD launchers allow their PowerShell script for that process only; they do not change the machine's execution-policy setting. Nothing is uploaded automatically.

## Display-scale runs

After the first All run, use Windows Settings to select another available scale and sign out/in if Windows requests it. Run **Run-Profile.cmd** once at each available **100%, 125%, 150% and 200%** setting. Prioritize the normal scale and 100/125% on the 1366×768 reference, then the remaining settings where practical. Record unavailable scales or unusable/clipped layouts as such; do not force a custom scale or claim a missing run passed. Restore your usual setting afterwards.

Each run captures actual OS edition/build, CPU, available logical processors/affinity, physical/available RAM, runtime/architecture, primary-display DPI and display bounds. The runner removes the development-only two-CPU settings from its child processes. All CPUs naturally available to the test process are used; no affinity restriction is imposed.

For a noninteractive run from Windows PowerShell:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Run-Phase0.ps1 -Mode All -MachineLabel low-memory-win10 -ExpectedScale 100
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Run-Phase0.ps1 -Mode Profile -MachineLabel low-memory-win10 -ExpectedScale 125
```

`-Mode Checks` runs the normal Windows suite without profiling. `-Mode Info` only verifies the package and records inventory. Those modes never count as a complete All run. `-TimeoutSeconds` changes the outer per-process watchdog for diagnosis; it does not change the test suite's internal waits. Results record each actual exit code and timeout.

## Focused GDI/MCTS follow-up

Use **Run-Diagnostics.cmd** for the Phase 0 findings. On the Win11 computer, run once with the usual second display connected and once with it disconnected. Record each display's Windows scale in the returned notes; the diagnostic also records owner/dialog DPI. It opens and closes three batches of ten enlarged card windows with an offscreen owner and on every connected display. Counts before/after diagnostic-only garbage collection distinguish collectible wrappers from retained resources. It does not change display settings.

On the low-memory machine, run Diagnostics at the normal scale while other heavy work is idle. It measures the exact four-turn MCTS fixture from the normal suite, with production AI defaults and the existing profiling 60-second wait. `mcts-workflow.json` reports command/agent timing and `run.json` flags commands exceeding the unchanged normal ten-second watchdog. A completed diagnostic is **not** a normal-suite timing pass or a no-leak verdict. Return failed attempts too. The issued earlier package and its results remain separate evidence.

Interactive scale input accepts `150`, `150%`, `observed`, or Enter. The command-line `-ExpectedScale` parameter remains numeric.

## Manual motion check steps

1. Double-click **Open-Client.cmd** and start a match. Find **Reduce motion** and **Use system motion**. Select Use system motion to clear any explicit app override.
2. Change Windows's animation-effects setting OFF. Return to the app and record whether Reduce motion follows it and cosmetic motion is reduced.
3. Change the setting ON. Record whether the app follows it. Try an explicit app override, then Use system motion again.
4. Fill in owner, date, observed results and notes in the run folder's **manual-notes.md**. Restore your preferred Windows setting. Include screenshots only if useful; avoid private desktop content.

The generated notes start as NOT PERFORMED. Automated results do not grant manual acceptance or mark Phase 0 complete. Edit the notes before zipping that folder again if adding evidence after the automated ZIP was created.

## Returning results

Return the small Results ZIPs, not the whole runtime/art package. Each includes `run.json` (mode/outcome, package ID, actual exit codes and errors), `machine.json`, logs, and `profile.json` for successful/attempted profile runs. Incomplete profiles may exist after failure; trust the exit status and Completed marker, not JSON presence alone. Keep manual observations separate from automated success.

A scale mismatch or changed/missing payload fails before benchmarking. Extract a fresh copy to repair payload integrity. If the run fails or times out, keep its ZIP and describe what was visible; no silent retry or acceptance credit is applied. The package changes no display, animation, power or machine-wide runtime settings.
