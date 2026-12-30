# Candidate verification

Run `python -IB tools/release.py` with Python 3.11 or newer from a clean Windows Git checkout. Use `--desktop` in an interactive desktop session to include the full WPF check. The script verifies the source list, committed bytes, local documentation links, media hashes, public identity, embedded payload and MIT license. It creates two ZIPs, Setup and SHA256SUMS in a new build/release directory. Preserve earlier outputs separately. Each compilation can change binary hashes. Test and distribute only the same frozen outputs.

The Windows workflow runs the build, offline core checks and package validation. Desktop, upgrade and hardware tests remain separate. Regenerate examples with Windows PowerShell and tools/gallery.ps1 using FFmpeg on PATH. Review all images and inspect their metadata before replacing the media manifest.

## Installer verification

Use a fresh disposable Windows profile with networking disabled. Check initial install, reinstall, setup while the app is running, another file in the target path, opt-in sign-in and disabled sign-in, corrupted receipts, upgrade, rollback and installed removal. Verify hashes, shortcuts, settings and the uninstall entry at each step. Keep live accounts out of these tests.

External Setup accepts --install, --rollback, --repair and --uninstall for the caller's account. These switches are unattended and never open the board. Exit 0 indicates success, 1 indicates a failure or ownership conflict, 2 indicates invalid arguments and 3 indicates a running app. An installed copy handing off removal returns 0 when the maintenance process starts. Wait for the uninstall entry and target files to disappear to confirm completion. Setup uses asInvoker. Use a normal, non-elevated Windows session for the wizard. Rollback targets matching settings formats in beta.20, beta.21, beta.22 and rc.1.

## Desktop checks

Run `build.cmd` in a clean Windows checkout. Start `build\NyxPulse.exe --check` using PowerShell `Start-Process -Wait -PassThru` and inspect its ExitCode. Repeat with `NYXPULSE_GENERIC=1` to bypass NVML. These are interactive smoke tests, not verification on another physical GPU. The check uses a disposable profile, switches between detached and grouped layouts, exercises themes and settings, and checks recovery and history parsing.

Before a stable release: use a standard-user clean VM, test install/remove and opt-in startup, non-English regional settings, a disconnected adapter, missing sensors, negative monitor coordinates and multiple scales. Verify graph motion on/off, drag, Ctrl-wheel, lock, click-through recovery from the tray, corrupt settings recovery, logical vs physical storage counters, shell restart, resume and a seven-day soak. Record CPU time, private memory and handle counts. Review all published files and assets on every release; never publish a development directory or personal screenshots.

The self-check also verifies calendar rollover, long transfer gaps, handling of an unavailable network adapter, detached position reset, recovery of options, and skipping malformed history rows. It opens the network and ranking detail panels. A duplicate check of the same edition exits with code 2.

The self-check covers error log repeats, recovery entries, privacy, rotation and burst detection. It also covers alerts that are held, combined and spaced, using a simulated full-screen state. Automatic recovery is not active during `--check`, so a failed check still ends with an error.

For manual checks, hover over metric cards and drive rows. Compare live transfer deltas with the selected adapter. Verify that totals reset on the appropriate local date, survive a restart only if enabled, and are removed from disk when disabled. Build a clean archive using only the reviewed files and check that it contains the public edition and no machine-specific code or settings.

Beta 3 also checks the capacity forecast, reset after a disk size change, the widget gallery, detached monitor windows, profile serialization and detail panels. Test disconnected storage, missing device data, sleep, mixed display scales and machines with multiple GPUs before a stable release. Compare device wear and temperature with the drive manufacturer's tool when supported.

The self-check exercises the drag threshold, cancel and lock logic and all four system meter choices. On a running desktop, switch styles while sampling, open CPU and memory details, drag across monitors and release, and repeat while locked. Check that a drag never opens details, a lost capture ends movement, and both the final position and meter choice survive a restart.

The self-check also mixes all four designs, switches a detached memory card, reads a legacy preference, saves separate choices and recovers a corrupt file from backup. Verify that right-clicking the CPU card shows CPU design, then right-click RAM and check that the shortcut changes. The tray menu should offer Widget designs without a card-specific shortcut. After a restart confirm that individual selections match the displayed cards.

The self-check opens the clock in both layouts. For manual verification, enable Clock in Edit widgets, compare the weekday and date with Windows, then watch the minute roll over. In independent mode move and resize the clock, then reopen the profile. Confirm that a version 4 export restores the clock and older layouts retain their existing cards.

Run `build\NyxPulse.exe --check-core` with `Start-Process -NoNewWindow -Wait -PassThru` for the offline checks used by Windows CI. A zero exit code means the simulated stalled drive and temperature reader, monitor retries, traffic file recovery, calendar changes, capacity estimates and log tests passed. The checks use a temporary directory.

During a live run, a short-lived copy of the executable with `--sample-local` collects drive capacity and thermal readings. Check that unavailable readings clear, healthy volumes still update and the next sampling cycle recovers after reconnecting a drive.

The beta 9 checks cover meter pairing, order recovery, drop markers, legacy profiles, latency history, missing replies, slowdown thresholds, duplicate warnings and separate disk temperatures. Manually verify Shift-drag before and after a target, cancel by releasing in a gap, lock, switch profiles, restart and import a version 4 layout. Check that normal dragging still moves the board. Enable Internet quality only when outbound ICMP is appropriate and check that hiding the board stops the probes.

Beta 10 adds simulated displays at 100%, 150% and 200%, including screens left of and above the primary display. The interactive check exercises named settings, recovery from damaged JSON, export filtering and migration of five older layouts.

For physical testing, drag the board across displays with different scale factors, move a detached card to a secondary monitor, resize it and restart. Check that it stays on that monitor and respects the taskbar. Disconnect the secondary monitor, confirm that its cards remain accessible, and reconnect it. Repeat after moving a temporarily relocated card. Confirm dialogs open at the pointer's display and verify the appearance of the tray menu.

## Onyx appearance

In a disposable profile, select Onyx from the tray and from Edit widgets. Mix a CPU speedometer with a memory graph. Switch themes, detach, resize and rejoin. Verify that the clock, badges, dials and network labels fit at 100%, 125%, 150% and 200% display scaling. Export and import the layout. Confirm that reverting to Frost, Pure or Ambient removes the wave and retains the meter choices. The offline --check exercises the Onyx profile fallback, frozen mesh, tint override and mixed designs.

## Reliability, visual modes and Control Center

1. Run the core gate and desktop --check in disposable storage. Expect deadline, late reply, duplicate completion, size cap, graph gap and alert state tests to pass. Compare a normal interval with power saver enabled.
2. Verify the graph breaks during a missing reading and returns without joining the two segments. Change adapters and check that the new graph starts cleanly.
3. Choose Compact strip, Core rings and traditional designs together, detached and grouped. Exercise OLED, hover recovery, alert brightness and the heat thresholds. Save and restart. Each card should keep its choice.
4. Change a card, theme and notification threshold in Control Center. Cancel and confirm the running board is unchanged. Repeat with Save and verify persistence. Check a hidden board stays hidden. Confirm startup changes only on an explicit save.
5. Validate production sign-in, monitor unplugging, power use and extended resource consumption separately. Simulated render scale cannot qualify mixed-DPI hardware.

## Appearance controls

Use a disposable profile. Switch through all board themes and change one widget's material. Verify that the board slider appears only for Glass, while individual controls follow the effective material of the selected widget. The widget slider appears only with inheritance off. In Windows high contrast, verify Glass sliders and their hints disappear. Toggle OLED on Onyx and Afterglow and check the sample. Switch to another theme and check that the OLED switch disappears. Return and check the value.

Switch between grouped layouts, then detach and rejoin. Check tile size in Bento, spacing outside Focus, and detached size only in independent mode. Tab through each state to check for orphan labels and hidden focus targets. Repeat with Keep individual themes, Match all themes, Cancel and Save.

## Beta 15 and 16

Run both offline checks after changing layout or diagnostics. The core check exercises bounded probe results, retry windows, queue delay, sleep suppression and background filtering with generated images. Desktop checks cover saved material defaults, invalid indices, portable exports, draft cancellation, sizing, narrow and wide boards, inline history, and isolation of detached cards. For a release exercise real device changes and sleep separately from simulation. The diagnostic clock only observes a sampled queue delay. A quiet log cannot prove all user actions took less than 250 ms.

## Optional integrations

Run both desktop checks using disposable data. Cover SSH input validation, protected settings, damaged files, cross-profile isolation, public exports and draft cancellation. Verify a first launch in a fresh Windows environment without networking. Check that it does not add a sign-in entry, start provider clients or create plan history.

Before release, verify client compatibility with dedicated test accounts and devices under separate authorization. Include unknown SSH keys, wrong mount points, delayed responses, missing clients, offline forecasts and disconnect during an update. Check that pause survives a restart. Never include account output or real settings in bug reports.

## Remote devices

The offline desktop check exercises all four slots, saved layouts from the previous version, encrypted connection migration, independent alerts, cancellation, pause, forgetting, export isolation and rollback. Synthetic replies exercise the three platform parsers. For hardware qualification on authorized test systems, compare CPU, disk, memory and uptime with native readings. Check rates after two samples, a reboot and a route change. Confirm that an absent optional sensor stays blank and that editing a device during a slow read cannot display the old result. Restore the earlier binary with its matching settings when checking a downgrade.
