![Nyx Pulse banner](media/masthead.png)

# Nyx Pulse

Created and maintained by [@nawaf-ao](https://github.com/nawaf-ao).

Nyx Pulse is an open-source desktop monitor for Windows 10 and 11 x64. Mix CPU dials, memory graphs and GPU readings on one board, or move individual widgets across displays. Local monitoring works without a Pulse account.

- **[System tray](#system-tray-monitoring)** · Keep live readings next to the Windows clock, even with the desktop widgets hidden.
- **[AI usage](#ai-widgets)** · Track ChatGPT and Claude plan limits and reset times through your signed-in Codex and Claude Code clients.
- **[NAS and remote PCs](#connect-your-tools)** · Monitor up to four compatible computers or NAS devices over SSH.

<p align="center">
  <a href="#quick-start"><strong>Get started</strong></a> &nbsp; · &nbsp;
  <a href="#common-questions">FAQ</a> &nbsp; · &nbsp;
  <a href="#widget-gallery">Themes</a> &nbsp; · &nbsp;
  <a href="GUIDE.md">Guide</a> &nbsp; · &nbsp;
  <a href="CHANGELOG.md">Changes</a>
</p>

![Onyx dashboard with a CPU dial, memory and network charts, ChatGPT and Claude plan gauges and local AI workloads using simulated data](media/pulse.gif)

<p align="center">
  <sub>Six seconds of simulated activity in Onyx &nbsp; · &nbsp; <a href="media/integrations.png">View a still with AI widgets</a></sub>
</p>

## Quick start

**0.9.0-rc.1** · Windows 10 or 11 x64 · .NET Framework 4.8 · [MIT](LICENSE)

Download **Setup** or **Portable** and the matching `SHA256SUMS` from the same Nyx Pulse release. Both use the same settings for your Windows account. Exit any earlier copy from the tray before switching.

| Choose | What you get |
| --- | --- |
| **Setup** | Run the installer as your usual Windows user. You'll get a Start menu shortcut and an entry in Installed Apps. |
| **Portable** | Extract the entire ZIP to a local folder and open `NyxPulse.exe`. Keep the folder in place if you enable startup. |

> **Unsigned preview.** Windows SmartScreen may warn you or block the file. [Verify the download](GUIDE.md#check-a-downloaded-release) before opening it. A matching hash checks the file against the list. If you can't confirm the release source or the hash differs, stop.

Right-click any widget and open **Control Center → Cards**. Choose your readings, then press <kbd>Ctrl</kbd> + <kbd>S</kbd>. To launch Pulse when you sign in, turn on **Startup → Start at Windows sign-in**.

## AI widgets

**Plan usage** shows how much of each allowance you've used and when it resets. Sign in to Codex for ChatGPT or Claude Code for Claude. You can enable either provider independently and set alerts as you approach a limit.

![Four gauges for ChatGPT and Claude usage, plus local model, GPU, NAS and disk readings. All data is simulated.](media/integrations.png)

**AI workloads** shows GPU memory and board power where supported. Connect a local Ollama server to see which models are loaded. A loaded model can be idle.

Choose a provider in **Control Center → Integrations**. Pulse uses your existing sign-in. Available usage windows vary by plan and client. [Review the setup steps](GUIDE.md#connect-your-own-services) before choosing **Test**. A test can contact a service even when monitoring is off, and an incompatible Claude Code client could consume a model turn.

## Make your own board

**Mix meters.** Right-click CPU, RAM, GPU or VRAM to pick a dial, graph, ring, segments or compact strip. Choose **Core rings** to fit all four readings into one card.

**Arrange the desktop.** Hold <kbd>Shift</kbd> and drag a card to reorder it. Turn on **Move widgets independently** to place one on another display. Hold <kbd>Ctrl</kbd> and scroll over a detached widget to resize it.

**Investigate a spike.** <kbd>Alt</kbd> + click a grouped meter to expand its recent history. Click normally for details. Drive cards can show temperature and wear when your hardware reports them.

## System tray monitoring

Keep CPU, memory, network, GPU, VRAM and drive indicators next to the Windows clock. Hover over **↕** to see download and upload speeds. Click any icon for details.

![Simulated Windows taskbar showing six Pulse icons. The pointer reveals network speeds, CPU usage and GPU usage.](media/tray.gif)

<sub>Simulated readings · <a href="media/tray.png">View a still image</a></sub>

In **Control Center → Cards**, use the **Tray** column to choose your icons.

- **Tray only** · Turn off **Show desktop widgets** to clear your desktop.
- **One icon** · Turn on **Combine tray indicators in one icon**. Click the **N** to open the overview.

Select **Save changes**. If an icon is missing, check the **⌃** menu beside the clock.

## Widget gallery

| Glass | Onyx |
| :---: | :---: |
| [![Glass board with the CPU dial, network graphs, drives, NAS and local model usage](media/hero.png)](media/hero.png) | [![Onyx board with cool blue dials and graphs against near-black cards](media/onyx.png)](media/onyx.png) |
| Adjust how much of your wallpaper shows through. | Pair blue highlights with a near-black board. |

| Carbon | Afterglow |
| :---: | :---: |
| [![Amber instruments on Carbon's dark textured background](media/carbon.png)](media/carbon.png) | [![Afterglow rings and meter trails showing recent activity](media/afterglow.png)](media/afterglow.png) |
| Set amber gauges against a dark weave. | Follow a fading trail of recent activity. |

Open **Appearance → Individual widgets** to give one card its own material. Choose **Follow board** to bring it back into the group. Your meter designs stay independent. [Explore layouts and themes](GUIDE.md#design-a-board).

## Connect your tools

Local monitoring works without a Pulse account. Optional connections start off. Showing a widget doesn't give it permission to contact a service.

- **Computers and NAS** · [Connect up to four devices over SSH](GUIDE.md#monitor-a-computer-or-nas) and track storage, CPU, memory and uptime. No Pulse agent is needed on the remote machine.
- **Clock and network** · Add a forecast to the time and date, display your public IP, or enable periodic latency and packet loss checks.

See the [connection guide](GUIDE.md#connect-your-own-services) and [privacy notes](PRIVACY.md) before enabling a service.

## Common questions

<details>
<summary><strong>Do I need an account to monitor my PC?</strong></summary>

No. CPU, memory, GPU and disk widgets work without a Pulse account. Optional connections start off. You choose which services to enable in **Control Center → Integrations**.

</details>

<details>
<summary><strong>Can I see ChatGPT and Claude usage side by side?</strong></summary>

Yes. Sign in to Codex and Claude Code, then [set up both providers](GUIDE.md#connect-your-own-services). The gauges show plan usage and reset times when the clients report them. A missing reading means the data is unavailable, even if you are signed in.

</details>

<details>
<summary><strong>Will Pulse work with my NAS or another computer?</strong></summary>

Compatibility depends on SSH access and the system tools available on the device. Pulse supports Linux systems including compatible NAS devices, macOS and Windows. You need key-based SSH access from the PC running Pulse. Check the [device requirements and setup steps](GUIDE.md#monitor-a-computer-or-nas) before connecting.

</details>

<details>
<summary><strong>Why does a sensor show a dash?</strong></summary>

The reading is unavailable. Check the selected adapter, driver support and permissions. USB enclosures can hide disk health information.

</details>

<details>
<summary><strong>How do I get a hidden board back?</strong></summary>

Open the tray overflow, right-click Pulse and turn off click-through. Check **Cards → Show desktop widgets**. If a display was disconnected, reset the widget positions.

</details>

<details>
<summary><strong>How do I update or remove Pulse?</strong></summary>

Pulse checks release files you select locally. It never downloads a replacement on its own. See [updates, rollback and removal](GUIDE.md#updates-and-removal).

</details>

## Build and contribute

From a Windows x64 checkout with the .NET Framework 4.8 compiler and WPF assemblies, run these commands in PowerShell. Setup uses the same compiler and requires permission to run local PowerShell scripts. No NuGet restore is required.

```powershell
.\build.cmd
powershell.exe -NoProfile -File .\setup\build.ps1
```

Open `build\NyxPulse.exe` to run the application. See [Testing](TESTING.md) for the offline checks.

[Suggest a feature or report a bug](CONTRIBUTING.md) using sample data. Keep account details, logs and screenshots private. Follow the [security policy](SECURITY.md) for suspected vulnerabilities.

[Roadmap](ROADMAP.md) · [Privacy](PRIVACY.md) · [License](LICENSE) · [Back to quick start](#quick-start)
