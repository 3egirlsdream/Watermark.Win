"""Compare each release manifest across a master push, or select a manual run."""
import os
import re
import subprocess
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

MANIFEST = "Watermark.Avalonia/DesktopVersion.props"
INSTALLER_MANIFEST = "scripts/release/WindowsInstallerVersion.props"


def numbers(value):
    if not re.fullmatch(r"(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2}", value):
        raise ValueError(f"Expected a three-part desktop version, got {value!r}")
    return tuple(map(int, value.split(".")))


def read_version(xml):
    value = ET.fromstring(xml).findtext("PropertyGroup/Version", "").strip()
    numbers(value)
    return value


def release_notes(version):
    sections = re.split(r"^##\s+", Path("CHANGELOG.md").read_text(encoding="utf-8"), flags=re.M)
    for section in sections[1:]:
        heading, _, body = section.partition("\n")
        if re.match(rf"^\[{re.escape(version)}\](?:\s|$)", heading):
            memo = re.sub(r"\n---\s*$", "", body).strip()
            if memo:
                return memo
    raise ValueError(f"Missing CHANGELOG.md entry for {version}")


def detect(before, manifest=MANIFEST):
    version = read_version(Path(manifest).read_bytes())
    if before == "0" * 40:
        return version, False
    listing = subprocess.check_output(["git", "ls-tree", before, "--", manifest])
    if not listing:
        return version, False
    previous = read_version(subprocess.check_output(["git", "show", f"{before}:{manifest}"]))
    if numbers(version) < numbers(previous):
        raise ValueError(f"{manifest} decreased from {previous} to {version}")
    return version, numbers(version) > numbers(previous)


if __name__ == "__main__":
    version, release = detect(sys.argv[1])
    installer_version, installer_release = detect(sys.argv[1], INSTALLER_MANIFEST)
    mode = sys.argv[2]
    publish_app = release if mode == "push" else mode in ("app", "full")
    publish_installer = installer_release if mode == "push" else mode in ("installer", "full")
    if publish_app:
        release_notes(version)
    with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
        print(f"version={version}\ninstaller_version={installer_version}", file=output)
        for key, value in {
            "app": publish_app or mode == "validate",
            "installer": publish_installer or mode == "validate",
            "publish_app": publish_app,
            "publish_installer": publish_installer,
        }.items():
            print(f"{key}={str(value).lower()}", file=output)
