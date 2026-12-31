"""Build local candidates only. Requires a clean public Git checkout and Python 3.11+."""
import argparse
import hashlib
import os
from pathlib import Path
import re
import subprocess
import sys
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / "build" / "release"
DOCS = set("README.md GUIDE.md LICENSE CHANGELOG.md PRIVACY.md TESTING.md ROADMAP.md NOTICES.md SECURITY.md CONTRIBUTING.md".split())
MEDIA = {"media/" + n for n in "afterglow.png carbon.png hero.png integrations.png onyx.png pulse.gif masthead.png tray.gif tray.png".split()}
SRC = {"src/" + n + ".cs" for n in """
Backdrop BoardOrder Connections ControlCenter DiskHealth DisplayLayout Edition Gauge Health Insights
IntegrationPage IntegrationSettings InternetQuality Layouts LimitAlerts Links LocalAI Log Materials
MonitorCards Nas OfflineRelease Onyx PercentDial PlanUsage Preferences Probes PublicIp Pulse Reliability
RemoteDevices Rules Sensors Settings Storage Studio Traffic Trends UsageHistory UsageReader VisualModes Weather
""".split()}
PUBLIC = DOCS | MEDIA | SRC | set("""
.github/workflows/windows.yml .gitignore .gitattributes app.manifest build.cmd core.rsp Pulse.ico
setup/build.ps1 setup/Engine.cs setup/Setup.cs tools/Gallery.cs tools/gallery.ps1 tools/release.py
tools/verify.ps1 tools/media.sha256
.github/ISSUE_TEMPLATE/bug.yml .github/ISSUE_TEMPLATE/feature.yml .github/ISSUE_TEMPLATE/config.yml
""".split())


def require(condition, label):
    if not condition:
        raise ValueError(label)


def run(*args):
    # Let Windows PowerShell locate its own modules when launched from PowerShell 7.
    env = os.environ.copy()
    env.pop("PSMODULEPATH", None)
    return subprocess.run(args, cwd=ROOT, env=env, check=True)


def git(*args):
    return subprocess.check_output(["git", *args], cwd=ROOT).decode("utf-8")


def digest(data):
    return hashlib.sha256(data).hexdigest()


def inspect_sources():
    names = set(git("ls-files", "--cached", "--others", "--exclude-standard").splitlines())
    require(names == PUBLIC, "Public source list differs from approved manifest")
    require(not git("status", "--porcelain"), "Commit or isolate pending changes before building")
    for name in sorted(PUBLIC):
        p = ROOT / name
        require(p.is_file() and not p.is_symlink() and p.resolve() == p.absolute(), "Unexpected file type")
        require(p.read_bytes() == subprocess.check_output(["git", "show", "HEAD:" + name], cwd=ROOT),
                "Working bytes differ from the committed source for " + name)
        if name.endswith(".md"):
            for link in re.findall(r"\]\(([^)]+)\)", p.read_text(encoding="utf-8-sig")):
                if not link.startswith(("https://", "#")):
                    require(link.split("#")[0] in PUBLIC, "Broken local link in " + name)
    expected = MEDIA | {"tools/Gallery.cs", "tools/gallery.ps1"}
    for line in (ROOT / "tools/media.sha256").read_text().splitlines():
        sha, name = line.split("  ", 1)
        require(name in expected and digest((ROOT / name).read_bytes()) == sha, "Gallery hash mismatch")
        expected.remove(name)
    require(not expected, "Incomplete gallery manifest")
    entries = [s.replace("\\", "/") for s in (ROOT / "core.rsp").read_text().splitlines() if s.endswith(".cs")]
    require(set(entries) == SRC - {"src/Edition.cs"} and len(entries) == len(SRC)-1, "Unexpected compiler inputs")
    print("PASS clean source, documentation, media and compiler inputs", len(PUBLIC))


def archive(path, files):
    with ZipFile(path, "x", compression=ZIP_DEFLATED) as z:
        for name in sorted(files):
            info = ZipInfo(name, (2026, 1, 1, 0, 0, 0))
            info.create_system = 3
            info.external_attr = 0o100644 << 16
            z.writestr(info, files[name], compress_type=ZIP_DEFLATED, compresslevel=9)
    with ZipFile(path) as z:
        require(z.namelist() == sorted(files) and z.testzip() is None, "Unexpected archive entries")
        for name, data in files.items():
            require(data == z.read(name), "Archive byte mismatch")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--desktop", action="store_true", help="Include the interactive desktop regression suite")
    args = parser.parse_args()
    require(sys.version_info >= (3, 11), "Python 3.11 or newer is required")
    inspect_sources()
    require(not OUT.exists(), "Use a fresh checkout or move the previous release folder first")
    run("cmd.exe", "/d", "/c", "build.cmd")
    app = ROOT / "build/NyxPulse.exe"
    installer = ROOT / "build/NyxPulseSetup.exe"
    ps = ["powershell.exe", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File"]
    run(*ps, "setup/build.ps1", "-ExpectedHash", digest(app.read_bytes()))
    for binary in (app, installer):
        image = binary.read_bytes().lower()
        for marker in ("\\users\\", ".pdb", str(ROOT).lower()):
            for encoding in ("utf-8", "utf-16-le"):
                require(marker.encode(encoding) not in image, "Unexpected build path or debug marker")
    run(*ps, "tools/verify.ps1", *(["-Desktop"] if args.desktop else []))
    inspect_sources()
    version = re.search(r'AssemblyInformationalVersion\("([0-9a-z.-]+)"',
                        (ROOT / "src/Settings.cs").read_text(encoding="utf-8-sig")).group(1)
    prefix = "NyxPulse-" + version + "-"
    OUT.mkdir()
    sources = {name: (ROOT / name).read_bytes() for name in PUBLIC}
    portable = {name: sources[name] for name in DOCS | MEDIA}
    portable["NyxPulse.exe"] = app.read_bytes()
    archive(OUT / (prefix + "Source.zip"), sources)
    archive(OUT / (prefix + "Portable.zip"), portable)
    (OUT / (prefix + "Setup.exe")).write_bytes(installer.read_bytes())
    packages = sorted(OUT.iterdir())
    require(len(packages) == 3, "Unexpected output")
    listing = "".join(digest(p.read_bytes()) + "  " + p.name + "\n" for p in packages)
    (OUT / "SHA256SUMS").write_bytes(listing.encode("ascii"))
    print(listing)


if __name__ == "__main__":
    main()
