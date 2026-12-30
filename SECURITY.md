# Security policy

A suspected leak of saved settings, an unexpected connection while a service is off, or a way to run code through an imported layout belongs in a private report.

## Report a vulnerability

On the GitHub repository, open **Security → Report a vulnerability** if private reporting is enabled. Check that the report is private before entering details.

If the button is missing, this project has no alternate reporting address listed. Use the **Feature request** form to ask only “Please enable private vulnerability reporting.” Repeat that request in required text fields and wait for a private channel. Keep the affected feature, impact and reproduction steps out of public issues, discussions and pull requests.

## What to include privately

- The Pulse version, Windows version and whether you used Setup or Portable.
- The permission or data boundary involved and what happened.
- Minimal steps using invented data in an isolated environment you control.

Keep passwords, keys, tokens, personal identifiers, real service replies and files from your Pulse data folder out of the report. If you believe a credential was exposed, revoke or rotate it through the provider.

## Scope

The current candidate is **0.9.0-rc.1** for Windows x64. Identify the exact affected version even if you found the issue in an older preview. There is no promised response time or support window for preview builds.

The installer and portable executable are unsigned. A [checksum comparison](GUIDE.md#check-a-downloaded-release) can detect a file that differs from a trusted list. It cannot establish the publisher's identity. Do not run a file if its origin or checksum is in doubt.
