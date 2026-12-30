# Component notes

The Nyx Pulse application, setup code, example renderer and generated samples in this distribution use the [MIT license](LICENSE).

The application uses Windows and .NET Framework components provided by the operating system. Fonts are selected from those already installed. No font files are bundled. Optional GPU driver libraries, OpenSSH, Ollama, Codex, Claude Code and other service clients are provided by the user. The sample gallery build uses a local copy of FFmpeg. No FFmpeg executable is bundled.

Weather data comes from Open-Meteo. Automatic city detection uses ipwho.is. Public address lookup uses ipify. These integrations are optional. The [privacy guide](PRIVACY.md) describes their data flow.
