"""Select app packages, the Windows installer, and web deployment for a release run."""
import os
import re
import subprocess
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

MANIFEST = "ReleaseVersion.props"
PREVIOUS_MANIFEST = "Watermark.Avalonia/DesktopVersion.props"
INSTALLER_MANIFEST = "scripts/release/WindowsInstallerVersion.props"


def numbers(value):
    if not re.fullmatch(r"(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2}", value):
        raise ValueError(f"Expected a three-part release version, got {value!r}")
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
    previous_path = manifest
    listing = subprocess.check_output(["git", "ls-tree", before, "--", previous_path])
    if not listing and manifest == MANIFEST:
        previous_path = PREVIOUS_MANIFEST
        listing = subprocess.check_output(["git", "ls-tree", before, "--", previous_path])
    if not listing:
        return version, False
    previous = read_version(subprocess.check_output(["git", "show", f"{before}:{previous_path}"]))
    if numbers(version) < numbers(previous):
        raise ValueError(f"{manifest} decreased from {previous} to {version}")
    return version, numbers(version) > numbers(previous)


def requested_scope():
    scope = subprocess.check_output(
        ["git", "log", "-1", "--format=%(trailers:key=Desktop-Release,valueonly,unfold)"], text=True
    ).strip()
    if scope not in ("", "app", "installer", "full"):
        raise ValueError("Desktop-Release must be app, installer, or full")
    return scope


if __name__ == "__main__":
    version, release = detect(sys.argv[1])
    installer_version, installer_release = detect(sys.argv[1], INSTALLER_MANIFEST)
    validate = sys.argv[2] == "workflow_dispatch"
    scope = "" if validate else requested_scope()
    publish_app = os.environ.get("PUBLISH_REQUESTED") == "true" if validate else release or scope in ("app", "full")
    publish_installer = not validate and (installer_release or scope in ("installer", "full"))
    web_changed = False
    if not validate and sys.argv[1] != "0" * 40:
        web_changed = bool(subprocess.check_output([
            "git", "diff", "--name-only", sys.argv[1], "HEAD", "--", "Watermark.Web", "Watermark.Workspace",
            "Watermark.Shared", ".github/workflows/deploy-markweb.yml",
        ]))
    if publish_app:
        release_notes(version)
    with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
        print(f"version={version}\ninstaller_version={installer_version}", file=output)
        for key, value in {
            "app": publish_app or validate,
            "installer": publish_installer or validate,
            "publish_app": publish_app,
            "publish_installer": publish_installer,
            "web": publish_app or web_changed or validate,
            # App releases reuse the same CDN and backend links, so the site is only rebuilt
            # and redeployed when its own sources changed.
            "deploy_web": web_changed,
        }.items():
            print(f"{key}={str(value).lower()}", file=output)
