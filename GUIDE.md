# Nyx Pulse setup guide

[Overview and quick start](README.md) · [Privacy](PRIVACY.md) · [Testing](TESTING.md)

## Connect your own services

Open **Control center → Integrations** (Ctrl+6). On a fresh public installation all six services start off. Choose a service, review its requirements, then save. Use **Choose widgets** to display its card. Displaying a card never grants access. **Test** contacts the selected service once even when disabled. Cancel discards edits but cannot undo a test or city search.

| Service | Setup |
| --- | --- |
| Remote devices | Choose one of four slots for a computer or NAS. Each needs SSH access. See setup below. |
| AI workloads | Enable Ollama to see models loaded locally on port 11434. GPU monitoring works independently. Loaded models can be idle. |
| Plan usage | Enable ChatGPT via Codex or Claude Code independently. Use your own signed-in local clients. For Claude Code, choose Test first, then enable and save. Repeat after a client update. Pulse requires a zero-turn usage reply. An incompatible client could use a model turn during Test. Available windows and reset times vary by plan, client version and installation method. Missing readings are unavailable. |
| Weather | Choose a city or allow location by IP. Click the weather on the clock for hourly and five-day forecasts. |
| Public IP | Show the public address on Network. It may reflect a VPN. |

The **Plan usage** card includes gauges, local history and pace estimates. Use **Privacy** to pause and hide both providers without losing history. Disabling an individual provider clears its Pulse history. Enable background limit alerts separately in **Alerts**. See [Privacy](PRIVACY.md) for local storage and network use.

## Monitor a computer or NAS

1. On a device you manage, enable SSH access for a restricted account with permission to read system statistics. Windows targets need OpenSSH Server and Windows PowerShell with CIM access. For macOS, enable Remote Login. Linux targets include NAS systems and Raspberry Pi with a standard shell and system utilities.
2. From the PC running Pulse, verify the server fingerprint separately and confirm that Windows OpenSSH can sign in with your default key. Pulse uses the system client and trusted hosts. Password prompts, SSH config aliases, custom commands and automatic key acceptance are unsupported.
3. In **Integrations → Remote devices**, choose a slot and **Set up**. Give it a short name, host, username and port. Automatic detection checks the operating system on the first read. Select the platform yourself if the shell is restricted or the system is misidentified.
4. Use `/` for the root volume or Windows system drive. For Linux and macOS use exact mount points without spaces, such as `/mnt/data`. Select **Windows** to enter drive letters like `C:` and `D:`. A second volume is optional.
5. Select **Test** for a one-time check. Turn the slot on and save to show its widget. Use **Cards** to hide it and **Appearance** for its own theme. Existing NAS setups stay in the first slot with the Storage view.

**Overview** shows CPU, memory and primary disk usage. **Storage** shows two disk usage readings and the highest available CPU temperature. Open the widget for uptime, volumes, network rates and additional readings. Rates need two samples on the same interface. Temperatures depend on Linux sensors. NVIDIA GPU utilization needs the vendor utility on Linux or Windows. Missing readings show a dash.

Checks run every 15 or 30 seconds after the last read while the card or its details are active. Failures slow down retries. Each device can alert after two failed checks. Alerts use the device number to protect names. To pause, switch the device off and save. To remove its setup, select **Forget device** and save.

## Design a board

Open **Control center → Appearance**. The preview uses sample readings. Choose a board theme or scroll to **Individual widgets** to set a different material for each card. Save with Ctrl+S. Escape cancels.

Theme and layout controls appear as soon as you select a compatible option. Hidden controls keep their values.

* A Glass board shows its transparency slider. An individual Glass widget offers its own transparency settings on any board. Windows high contrast hides these controls.
* Onyx and Afterglow boards show one shared OLED switch. It affects all Onyx and Afterglow widgets.
* Grouped widgets have a layout picker. Spacing appears except in Focus. Bento adds a tile size for each widget. Turn on **Move widgets independently** for detached sizing.

* **Theme for all widgets** in the tray and **Board theme** in Appearance now bring every card back into the group. To keep custom materials during an Appearance change, select **Keep individual themes** first. **Match all themes** removes exceptions even if the current board theme is already selected. For just one widget, choose **Follow board** under Individual widgets. Graph and dial choices, size and opacity stay separate.
* **Glass transparency** goes from 0% (solid backing) to 100% (clear background with a thin rim). This slider leaves the readings intact. For a separate setting, select an individual widget, clear **Follow board transparency**, and adjust **Widget transparency**. Re-enable it to follow the group again. **Whole widget opacity** also fades the readings. Very clear panes can be difficult to read on bright desktops. An invisible input surface keeps the pane draggable when click-through is off. Windows high contrast uses a solid background.
* **Glass** uses a softened, locally decoded copy of the desktop wallpaper, a curved reflective rim and a pointer highlight. It never captures the screen or other applications. Wallpaper alignment assumes a centered Fill image. Slideshow, spanning and per-display images can differ from the desktop. A tinted surface replaces unsupported wallpaper. High contrast removes the glass treatment. To disable the moving highlight, turn off smooth chart updates.
* **Carbon** pairs a dark weave with amber instruments. **Minimal** removes outlines and uses a quiet monochrome accent. **Afterglow** adds a fading history trail below the live percentage meters.
* **Classic** stacks widgets. **Bento** balances two columns on a wide display. Large tiles span both columns when available. Small tiles show a compact reading. **Dock** wraps horizontal indicators to the screen. **Focus** displays CPU, memory, GPU and VRAM on one panel. Switching back restores the selected cards. Layout and gap choices wait while widgets are detached.
* **Alt + click** a grouped percentage meter to expand its recent history in place. Repeat to collapse. Ordinary click opens details. If click-through is on, use the tray to disable it before interacting.
* New themes use a compatible Frost base in saved layouts. Opening and saving them with older versions can lose the newer design options.

## Use it

Extract the portable ZIP to a folder you control and open `NyxPulse.exe`. The first run shows the desktop board and tray indicators. Windows may put indicators in the tray overflow. Right-click a card or an indicator to open the menu. The portable executable runs without installation. Preferences are per user, not beside the executable. Check the asset checksum before launching. If Windows blocks the file, respect your organization's policies.

* Right-click a **CPU, RAM, GPU or VRAM** card and open its design menu. Each card can show a graph, speedometer, ring, segments, a compact strip or a four-metric Core rings card. Choose Core rings on one card to show all four readings. You can also choose **Widget designs** from the tray menu and select a card or **All four**. Your choices persist across restarts and profiles, including when cards are detached. Click a card for its history and details.
* Choose **Onyx** from the tray menu or **Control Center → Appearance** for a near-black board with blue highlights, a static pixel wave on the clock, and outlined gauges. Older versions open this theme as Frost and may discard the Onyx choice when saving. Other themes and individual meter choices remain available.
* **Show desktop widgets** in Cards hides or restores the board while keeping its selected cards.
* **Edit widgets** chooses desktop and tray metrics, independent windows, themes, network adapter and units. Drag to move. Hold **Shift** and drag a grouped card onto another card to reorder it. A line marks the drop position. Release outside the cards to cancel. Reset positions also restores the original order. In independent mode use Ctrl + mouse wheel to scale each card.
* **Clock** in Edit widgets adds the local time, weekday and date above the other cards. The analog face moves once a second. Click the clock for system overview. Like other cards it can be detached and resized.
* **Control Center** controls lock, snapping, click-through, graph motion, sign-in startup, accents, per-card opacity, compact mode, hardware sensors and the top-process ranking. If click-through is on, open settings from the tray. Import and export transfer your layout. History and global preferences stay local.
* **Appearance** includes an optional OLED background with a one-pixel content shift in Onyx and Afterglow, heat outlines at 75% and 90%, and dimming after 45 seconds. Hover or an active alert restores brightness. Click-through prevents hover. Older builds use Graph for the two newest designs.
* **Alerts** offers two-minute CPU, memory and video memory thresholds, network and storage switches, minimum spacing and a one-hour snooze. The snooze delays notification delivery. It does not stop sensor sampling.
* **Power saver** slows selected device and process sampling and disables graph motion. A missing sample leaves a gap in the graph. Switching network adapters starts a new trace.
* **Drives** shows space used and a single capacity bar. The integer above it is the sampled percentage of time the logical volume was active, not capacity or maximum bandwidth. Click a row for the sortable activity table, or Next to page. Virtual volumes need not reflect physical disk activity and must not be summed with their member drives.
* **Network** separates upload and download on one adapter. Auto follows the Windows IPv4 route to an internet address using a local routing lookup. If that fails, it prefers a connected adapter with a gateway. A manually chosen adapter stays offline when disconnected. Hover for totals or click for details. Today and This month count transfers observed while Pulse runs across selected adapters, including local traffic. Gaps over six seconds are excluded. The calendar follows local time. Enable saving in Settings to retain totals between runs. The tooltip shows the saving status. These figures can differ from ISP usage. The optional connection test sends ICMP probes. Per-app estimates only cover measurable IPv4 TCP flows; if unavailable, use the Resource Monitor button. Process I/O includes non-disk traffic.
* **Internet quality** in Edit widgets sends a ping to 1.1.1.1 every five seconds while visible. The card shows the latest latency, average absolute difference between consecutive replies and packet loss for the last 24 probes. Click it for a separate comparison with the gateway. Filtered ICMP can cause missing replies even with a working connection.
* **Why is my PC slow?** in the right-click menu or System overview shows recent load, the busiest volume and the leading CPU and memory processes. Refresh during a slowdown to compare readings.
* Hover over CPU, memory, GPU or VRAM to see the average and peak for up to 60 recent samples. Hover over a drive for its read and write rates.
* **History & insights** has 1 min, 15 min, 1 h and 24 h views. History starts in memory. Optional persistence stores minute averages locally, not full-resolution samples. Peaks before a restart may be smoothed. Alerts are rule-based, not diagnoses. Alerts raised while a full-screen app, a presentation or the lock screen would hide them appear afterwards.
* **Disk health** and **AI workloads** are optional desktop cards in Edit widgets. Click either card or choose Live monitors for a detailed report. Closing the report and hiding its card stops scheduled reads unless disk alerts are enabled. A dash means no current reading.
* Disk health checks Windows status, SMART, wear and temperatures about every two minutes. Disk alerts are on by default, even with the card hidden. Alerts in Control Center can turn them off. Pulse alerts once per affected disk for a reported health issue or a reading of at least 60 °C. Heat alerts reset below 55 °C. The highest readings may come from different disks. Click for disk numbers, volume letters and sensor coverage. USB bridges and storage pools can hide device data. Wear describes estimated endurance used. It does not predict a failure date. Time until full estimates use net growth observed over up to 24 hours in this session, with at least five minutes and 64 MiB of net growth. A large copy can skew the result.
* The AI workloads card samples Windows GPU engines every eight seconds. It lists processes using CUDA or compute engines, with total VRAM in use and board power when available. Engine activity alone cannot identify a particular workload. Driver support varies.
* **Hardware** uses Windows and available optional providers. CPU temperature, fan and package power need compatible local sensor data. NVIDIA readings use the first accessible device. Otherwise the GPU chart attempts the busiest Windows engine. Missing values are shown as a dash. Some tools measure different engines or update intervals.

* **Open error log** in the menu shows recorded failures and recoveries. Times are UTC.

## Displays and settings

The board sizes itself to the usable area of its display. Detached cards remember their size and position relative to that screen. If a monitor is unplugged, Pulse brings its cards onto an available display. Reconnecting the monitor restores the previous placement unless you moved the cards yourself. Dialogs open on the display under the pointer.

Preferences are in settings.json and each saved layout has a profile-N.json file under %LOCALAPPDATA%\NyxPulseBeta. The first run migrates existing text profiles and leaves the originals for rollback. Saves keep a .bak copy. When sharing, use the .pulse file from Export. The importer reads new JSON exports and legacy layout versions 1 through 5.

## Updates and removal

### Check a downloaded release

1. Save an unmodified release checksum list named `SHA256SUMS` and the matching package in a local folder. Keep the original package name. Network drives, placeholder files and links are unsupported.
2. Open the tray menu and select **Check a downloaded release**. Select the list to compare the release version with the running version.
3. Choose **Yes** to verify the matching file. The check reads the local file and compares its name and SHA-256. A match alone cannot identify the publisher. Verify the source of the checksum list independently.
4. Exit Pulse. For an installed copy run the new Setup. For a portable copy keep a backup, extract the new version into a clean folder and update the shortcut or sign-in path if it moved.

A command-line check is also available through Windows PowerShell. Run `Get-FileHash -Algorithm SHA256 .\NyxPulse-0.9.0-rc.1-Setup.exe` in the folder containing the release file. Compare all 64 characters with the corresponding line in the trusted list.

### Upgrade, rollback and repair

Setup writes to `%LOCALAPPDATA%\Programs\NyxPulse`. Your profile stays in `%LOCALAPPDATA%\NyxPulseBeta`. Close Pulse before changing the installation. Setup keeps sign-in preferences for the installed path. If another copy runs on sign-in, turn that option off in the old copy and enable it in the new one.

When upgrading from a compatible build, Setup keeps a single previous executable and display settings. Open Setup and choose **Roll back** to restore them. Later layout changes can be lost. Current service consent and plan history remain in place. Back up your profile before upgrading from an older preview.

If setup records are damaged, run the same verified installer version. **Repair records** requires the exact application, setup, license and registration. Repair leaves retired records beside the installation and discards the rollback option. A collision with a different application, shortcut or registry entry requires manual review. Never delete unrelated files to force an installation.

### Uninstall

Exit Pulse. For an installed copy, open Windows **Settings → Apps**, find Nyx Pulse and select **Uninstall**. Confirm removal in the wizard. For a portable copy, turn off startup first and remove your extracted files. A maintenance copy may remain in the Windows temporary directory. User data is preserved. To remove preferences, saved connections, diagnostic logs and history, close every copy of Pulse and remove your profile folder at `%LOCALAPPDATA%\NyxPulseBeta`.

**After using Repair records**, check `%LOCALAPPDATA%\Programs\NyxPulse` separately. Uninstall can leave files ending in `.retired` there. These can include a protected copy of the previous app and layout settings. If you no longer need them, open that folder in File Explorer after uninstalling. Remove only the Pulse records you recognize. Their names start with `previous.dat.`, `setup.receipt.` or `setup.pending.`, followed by 32 hexadecimal characters and `.retired`. Leave other files in place.

### Troubleshooting

* **Setup says Pulse is running.** Use **Exit** from its tray menu. Hiding the board keeps the application open.
* **Setup refuses to continue.** Use a local folder, start as a standard Windows user, check write permissions and verify the file hash. Avoid redirected folders and junctions.
* **SSH shows a partial reading.** Verify the exact mount point, select the operating system explicitly and wait for two samples. A subfolder on the same disk may report its parent mount.
* **Usage is unavailable.** Check the local client's sign-in and choose **Test**. Run Pulse without administrator privileges. Tests can contact your provider.
* **Preparing a bug report.** Include the Pulse version, Windows version, steps, expected result and what happened. Use sample data and leave out logs, screenshots, settings and personal identifiers. See [Contributing](CONTRIBUTING.md).
