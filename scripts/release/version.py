"""Compare both ends of a master push. Adding the manifest establishes its baseline."""
import os
import re
import subprocess
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

MANIFEST = "Watermark.Avalonia/DesktopVersion.props"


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


def detect(before):
    version = read_version(Path(MANIFEST).read_bytes())
    if before == "0" * 40:
        return version, False
    listing = subprocess.check_output(["git", "ls-tree", before, "--", MANIFEST])
    if not listing:
        return version, False
    previous = read_version(subprocess.check_output(["git", "show", f"{before}:{MANIFEST}"]))
    if numbers(version) < numbers(previous):
        raise ValueError(f"Desktop version decreased from {previous} to {version}")
    return version, numbers(version) > numbers(previous)


if __name__ == "__main__":
    version, release = detect(sys.argv[1])
    if release:
        release_notes(version)
    with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
        print(f"version={version}\nrelease={str(release).lower()}", file=output)
