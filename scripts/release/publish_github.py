"""Publish verified desktop and mobile packages from a single build to GitHub Releases."""

import argparse
import hashlib
import json
import re
import subprocess
from pathlib import Path

from publish import sync_update_channel
from version import numbers, release_notes

ANDROID_CHANNEL = "WatermarkAndroidArm64"


def gh(*args, notes=None, allow_missing=False):
    result = subprocess.run(["gh", *args], input=notes, text=True, stdout=subprocess.PIPE,
                            stderr=subprocess.PIPE if allow_missing else None, check=not allow_missing)
    if result.returncode:
        if result.stderr.strip() == "release not found":
            return None
        raise RuntimeError(result.stderr.strip())
    return result.stdout.strip()


def tag_commit(repo, tag):
    ref = f"refs/tags/{tag}"
    refs = subprocess.check_output(
        ["git", "ls-remote", "--tags", f"https://github.com/{repo}.git", ref, ref + "^{}"], text=True
    )
    commits = {name: sha for sha, name in (line.split() for line in refs.splitlines())}
    return commits.get(ref + "^{}", commits.get(ref))


def asset_digests(files):
    digests = {}
    for path in files:
        if not path.is_file() or path.stat().st_size == 0:
            raise FileNotFoundError(f"Missing release asset {path}")
        with path.open("rb") as stream:
            digests[path.name] = "sha256:" + hashlib.file_digest(stream, "sha256").hexdigest()
    return digests


def missing_assets(repo, release, digests):
    pages = json.loads(gh("api", "--paginate", "--slurp",
                         f"repos/{repo}/releases/{release['databaseId']}/assets?per_page=100"))
    assets = {asset["name"]: asset for page in pages for asset in page}
    missing = set()
    for name, digest in digests.items():
        asset = assets.get(name)
        if asset is None:
            missing.add(name)
        elif asset["state"] == "starter" and release["isDraft"]:
            gh("api", "--method", "DELETE", f"repos/{repo}/releases/assets/{asset['id']}")
            missing.add(name)
        elif asset["state"] != "uploaded" or asset.get("digest") != digest:
            raise ValueError(f"GitHub already has a different asset named {name}")
    return missing


def publish(repo, target, tag, title, notes, files, digests, latest):
    ref = tag_commit(repo, tag)
    if ref not in (None, target):
        raise ValueError(f"Tag {tag} already points to {ref}, expected {target}")

    view = ("release", "view", tag, "--repo", repo, "--json", "databaseId,isDraft,targetCommitish,url")
    existing = gh(*view, allow_missing=True)
    if existing is None:
        gh("release", "create", tag, "--repo", repo, "--draft", "--target", target,
           "--title", title, "--notes-file", "-", notes=notes)
        release = json.loads(gh(*view))
    else:
        release = json.loads(existing)
    if ref is None and (not release["isDraft"] or release["targetCommitish"] != target):
        raise ValueError(f"Release {tag} is not associated with build commit {target}")

    missing = missing_assets(repo, release, digests)
    if release["isDraft"]:
        if missing:
            gh("release", "upload", tag, "--repo", repo, *(str(path) for path in files if path.name in missing))
        if missing_assets(repo, release, digests):
            raise RuntimeError(f"GitHub is missing uploaded assets for {tag}")
        gh("release", "edit", tag, "--repo", repo, "--draft=false", f"--latest={str(latest).lower()}")
        release = json.loads(gh(*view))
    elif missing:
        raise RuntimeError(f"Published release {tag} is missing assets: {', '.join(sorted(missing))}")

    if release["isDraft"] or tag_commit(repo, tag) != target:
        raise RuntimeError(f"Could not verify published release {tag} at {target}")
    print(release["url"])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--repo", required=True)
    parser.add_argument("--target", required=True)
    parser.add_argument("--app-version")
    parser.add_argument("--android-version")
    parser.add_argument("--installer-version")
    parser.add_argument("directory", type=Path)
    args = parser.parse_args()
    if not (args.app_version or args.android_version or args.installer_version):
        parser.error("Select an app, Android, or Windows installer version to publish")
    if not re.fullmatch(r"[0-9a-f]{40}", args.target):
        parser.error("Provide the full build commit SHA")

    if args.app_version:
        version = args.app_version
        numbers(version)
        win_zip = f"Litograph-Windows-{version}.zip"
        checksum = win_zip + ".sha256"
        files = [args.directory / name for name in (
            win_zip, checksum,
            f"Litograph-{version}-macos.dmg",
            f"Litograph-{version}-macos-intel.dmg",
            f"Litograph-{version}-macos.zip",
            f"Litograph-{version}-macos-intel.zip",
            f"Litograph-Android-{version}.apk",
        )]
        digests = asset_digests(files)
        expected = (args.directory / checksum).read_text(encoding="ascii").strip()
        if digests[win_zip] != "sha256:" + expected:
            raise ValueError(f"Checksum mismatch for {win_zip}")
        notes = release_notes(version)
        tag = f"v{version}"
        publish(args.repo, args.target, tag, f"Litograph {version}", notes, files, digests, latest=True)
        # Only advertise the APK once its digest and public release have been verified.
        # The old feed is shared with devices that cannot run this ARM64 APK.
        apk_url = f"https://github.com/{args.repo}/releases/download/{tag}/Litograph-Android-{version}.apk"
        sync_update_channel(ANDROID_CHANNEL, version, apk_url, notes)

    if args.android_version and not args.app_version:
        version = args.android_version
        numbers(version)
        apk_name = f"Litograph-Android-{version}.apk"
        files = [args.directory / apk_name]
        digests = asset_digests(files)
        notes = release_notes(version)
        tag = f"android-v{version}"
        publish(args.repo, args.target, tag, f"Litograph Android {version}", notes, files, digests, latest=False)
        apk_url = f"https://github.com/{args.repo}/releases/download/{tag}/{apk_name}"
        sync_update_channel(ANDROID_CHANNEL, version, apk_url, notes)

    if args.installer_version:
        version = args.installer_version
        numbers(version)
        files = [args.directory / "Watermark.Win.Update.exe"]
        publish(args.repo, args.target, f"windows-installer-v{version}", f"Litograph Windows 安装器 {version}",
                f"轻影 Windows 安装器 {version}。", files, asset_digests(files), latest=False)


if __name__ == "__main__":
    main()
