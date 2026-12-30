# Contributing to Nyx Pulse

## Report a bug or suggest a feature

Search existing issues first. For a new report, open **Issues → New issue** on GitHub and choose **Bug report** or **Feature request**. If the problem could expose private data or let someone bypass a permission, use [private reporting](SECURITY.md).

A useful bug report describes one change you made, what you expected and what you saw. For example, a report with sample data might read like this.

> **RAM changes design after a restart**
>
> Pulse 0.9.0-rc.1 portable on Windows 11, 150% scaling.
>
> I chose a dial for CPU and a graph for RAM, saved, exited from the tray and reopened Pulse. I expected RAM to keep its graph. Both cards showed dials on two attempts.

For a feature request, describe the task you want to complete and what a successful result would look like. Mock readings such as “CPU 37%” are enough.

Keep public reports text-only. Leave out screenshots, logs, settings, exported layouts, service replies and all personal identifiers. See [Privacy](PRIVACY.md) for what each card can display or store.

## Propose a change

1. Keep each pull request focused. For a larger feature, discuss the use case in an issue first.
2. Use a disposable Windows x64 profile and synthetic readings. Keep optional services off. Never include local configuration, secrets or compiled files in a patch.
3. Build with `build.cmd` from the repository root using the .NET Framework 4.8 compiler. Run the [offline and desktop checks](TESTING.md#desktop-checks) and add a regression check for fixes. Exercise a nearby working case too.
4. Review the entire diff. Explain the behavior change, the checks you ran, any skipped checks and any effect on saved settings, startup or network activity.

The release scripts use explicit file lists. If a change requires another source file, include its exact path in the relevant lists and explain why it belongs in the package.
