# 0.9.0-rc.1 / Windows release candidate (unreleased)

* Prepared per-user Setup, portable and source packages with an offline SHA-256 list.
* Added matching-version repair and protected rollback for compatible builds. Setup remains unsigned.
* Expanded Windows candidate checks and included synthetic examples for independent review.

# 0.9.0-beta.22 / Windows preview (unreleased)

* Added per-user setup, upgrade recovery and removal from Windows Apps. Rollback preserves current integration choices.
* Added a manual release check for local checksum lists and packages. No automatic downloads.
* Added a gallery of synthetic examples and a setup guide.

# 0.9.0-beta.21 / Windows preview (unreleased)

* Reject pre-sleep readings, reset stale counters and stagger remote reconnects after resume.
* Expanded offline testing for clock changes, unreliable providers and repeated wake cycles.

# 0.9.0-beta.20 / Windows preview (unreleased)

* Added four independent SSH device slots for Linux, NAS, Raspberry Pi, macOS and Windows targets. Each has its own view, theme, interval and offline alerts.
* Preserved the original NAS in slot 1. The next saved connection file uses version 3. To downgrade, restore the previous executable and its matching settings backup together.
* Added isolated background reads, bounded probes, cancellation on edits and tests for profile upgrades and privacy.

# 0.9.0-beta.19 / Windows preview (unreleased)

* Added optional NAS monitoring, local Ollama models, Codex and Claude Code usage, weather forecasts and public IP to the public edition.
* Added Control center → Integrations with independent consent, one-time checks and disconnect controls. Added protected per-user storage and offline isolation tests.

# 0.9.0-beta.18 / Windows preview (unreleased)

* Show theme and layout options only where they apply. Follow the selected widget's material for Glass controls and keep settings when hidden.
* Show OLED on Onyx and Afterglow boards. The Afterglow preview now reflects the shared OLED setting.

# 0.9.0-beta.17 / Windows preview (unreleased)

* Redesigned Glass optics, engraved gauges, clock and chart markers. Added live board and per-widget transparency controls independent of content opacity.
* Group theme changes reset per-widget material overrides by default. Individual materials can be preserved on request or matched back to the board at any time.
* Added draft, inheritance, portable settings, hit-target and pixel coverage checks.

# 0.9.0-beta.16 / Windows preview (unreleased)

* Glass, Carbon, Minimal and Afterglow materials, per-card overrides, typeface, corner and spacing controls.
* Classic, Bento, Dock and Focus layouts with inline meter history. Keep independent windows and their positions.

# 0.9.0-beta.15 / Maintenance (unreleased)

* Sampled UI delay and recovery warnings with sleep suppression. Drive activity recovery requires valid counter pairs.
* Bound slow sweep retries, reject stale results and avoid duplicate failure reports when a worker cannot respond.
* Load the wallpaper only on demand. One shared prefiltered texture replaces repeated live blur effects.

# 0.9.0-beta.14 / Windows preview (unreleased)

* Unified settings and the widget gallery into Control Center with sample previews, card designs, alert thresholds, spacing and snooze controls.
* Added compact strips, Core rings, OLED pixel shifting, idle dimming and heat outlines.
* Added optional power saving, worker deadlines for disk health, bounded retries for slow system queries and chart gaps for missing readings.
* Fixed temporary tray alert cleanup and explicitly resolved the system log viewer.

# 0.9.0-beta.11 · Windows preview (unreleased)

* Fixed a hidden board losing its widget selection when applying a theme. The gallery now handles desktop visibility separately.
* Added the optional Onyx theme, a static clock wave, highlighted chart endpoints, and redesigned gauges and status indicators.
* Onyx travels with the layout. Older builds read the same layout as Frost.

# 0.9.0-beta.10 · Windows preview

- Added versioned JSON preferences and layouts with automatic migration and recovery. Existing text files remain available for rollback.
- Added per-monitor scaling, screen-relative placement, snapping and temporary placement when a screen disconnects.
- Made the .NET Framework 4.8 target explicit and embedded a Per-Monitor V2 application manifest.
- Updated portable layout export and retained support for importing five earlier formats.

# 0.9.0-beta.9 · Windows preview

- Added an optional live Internet quality card with latency, jitter, packet loss and a rolling chart.
- Added a slowdown report with system load, drive activity and the leading CPU and memory processes.
- Added disk health and temperature alerts with per-disk recovery.
- Shift-drag reorders grouped cards. Layout version 5 stores the order per profile and still reads versions 1 through 4.

# 0.9.0-beta.8 · Windows preview

- Drive capacity and CPU sensor checks now run in a separate process with a time limit. A stalled drive shows as unavailable while other drives continue updating.
- Failed monitors keep the error visible during the retry countdown.
- Network Auto follows the Windows IPv4 routing table. The tooltip shows whether transfer totals are saved locally and reports write failures.
- Settings reuses its open window and verifies the startup path. Desktop cards stay out of Alt+Tab. The clock follows the Windows hour format and glass backgrounds refresh after wallpaper changes.

# 0.9.0-beta.7 · Windows preview

- Added a local error log, `pulse.log`, and Open error log in the menu. It records error types and codes, never exception messages. Repeated errors are counted instead of rewritten.
- One failing card no longer stops the others. After five unexpected errors in a minute Pulse restarts once, and stays closed if the new copy also fails within ten minutes.
- CPU, memory, video memory, network and drive space alerts are no longer lost during full-screen apps, presentations or while the PC is locked. They appear afterwards with their start time and whether the problem has ended. Several waiting alerts share one notification.
- Alerts also work when all tray indicators are turned off.

# 0.9.0-beta.6 · Windows preview

- Added an optional Clock card with analog hands, digital time, weekday and date. It uses the existing refresh timer and follows the system clock.
- Added a clock position and visibility flag to layout version 4. Existing layouts still load and keep their original card selection.

# 0.9.0-beta.5 · Windows preview

- Choose a separate design for CPU, RAM, GPU and VRAM from the card or tray menu. Choose All four to match them again.
- Pulse preserves previous shared preferences and restores the last backup if the saved choices are invalid.

# 0.9.0-beta.4 · Windows preview

- Added speedometer, ring and segmented displays for CPU, RAM, GPU and VRAM. Graphs remain the default and details retain the sample history.
- A short click opens details. Moving beyond the Windows drag threshold moves the board or detached card. Background blur updates after the drag. Pulse groups rapid position and scale changes into one save.
- Moved network and NVIDIA sensor reads off the window thread. Only one sample per source runs at a time, and delayed results are discarded.

# 0.9.0-beta.3 · Windows preview

- Added optional Disk health and GPU compute cards, a Live monitors menu and detail panels with manual refresh.
- Disk health separates reported drive status, SMART availability, endurance wear and temperature. Local volume growth estimates stay in memory.
- GPU compute shows activity by process and device-wide memory and power when available.
- Added per-profile visibility, detached positions, resizing and opacity for monitor cards. Earlier profiles and layout imports remain supported. Layout exports use version 2.

# 0.9.0-beta.2 · Windows preview

- Hover over metric cards for recent averages and peaks, and over drives for read and write rates.
- Added observed daily and monthly transfer totals with optional local storage. Manual adapter selection stays offline when disconnected. Long sample gaps are excluded.
- Reuse drive rows, color brushes and the network tray icon. Show small nonzero activity as <1%.
- Fixed GPU and I/O ranking details, detached positions inherited from another profile, and stale samples after resume. Recover settings from a backup and skip individual damaged history rows.
- Use an explicit source list for the portable build. The public hardware report no longer queries a local model server.

# 0.9.0-beta.1 · Windows preview

- Standalone desktop and tray cards, settings and an optional per-user install.
- Compact drive usage with a separate active-time number; bidirectional adapter graphs.
- Independent placement, snapping, resizing, click-through, accents, graph motion and opacity.
- Optional temperature, power and fan displays; CPU, memory, GPU-engine and process I/O rankings.
- Persistent minute summaries when enabled, profile backup recovery and display-change handling.
- Removed private integrations, personal defaults, test captures and workstation-specific deployment tools from the public distribution.

Extraction note: use Windows PowerShell `Expand-Archive` or extract to a regular local drive. A test using Python zipfile on a pooled volume produced a .NET FileLoadException despite matching checksums. Native extraction on that volume and extraction on an ordinary local volume passed. The cause is unresolved.

Known limitations: provider-dependent readings; GPU fallback is not a measurement of all GPUs combined; mixed-DPI, sleep/resume and fullscreen behavior require wider testing. This is a beta, not a stable release.
