"""Publish verified sideload assets, then upsert the two legacy client channels."""
import json
import os
import sys
import time
from pathlib import Path
from urllib.request import Request, urlopen

import qiniu

from version import numbers, release_notes

BUCKET = "oomusic"
CDN = "https://cdn.thankful.top/"
BACKEND = "https://thankful.top/api/CloudSync/"


def backend(action, payload=None):
    data = json.dumps(payload, ensure_ascii=False).encode() if payload is not None else None
    request = Request(BACKEND + action, data=data, headers={"Content-Type": "application/json"})
    with urlopen(request, timeout=60) as response:
        result = json.load(response)
    if result.get("success") is not True:
        raise RuntimeError(f"Backend rejected {action}")
    return result["data"]


def latest(client, target):
    record = backend("GetVersion?Client=" + client)
    if record is None:
        return {}
    current = record["VERSION"]
    # Older channels sometimes stored a zero fourth component.
    if current.endswith(".0") and current.count(".") == 3:
        current = current[:-2]
    if numbers(current) > numbers(target):
        raise ValueError(f"{client} already publishes {current}, newer than {target}")
    return record


def matches(record, payload):
    return all(record.get(key.upper()) == value for key, value in payload.items())


def check_response(response, operation):
    data, info = response
    if info.status_code != 200:
        raise RuntimeError(f"{operation} failed (Qiniu HTTP {info.status_code})")
    return data


def object_hash(manager, key):
    data, info = manager.stat(BUCKET, key)
    if info.status_code == 612:  # no such object
        return None
    return check_response((data, info), f"Stat {key}")["hash"]


def upload(auth, manager, key, path):
    expected = qiniu.etag(str(path))
    current = object_hash(manager, key)
    if current is None:
        token = auth.upload_token(BUCKET, key, policy={"insertOnly": 1, "fsizeLimit": path.stat().st_size})
        result = check_response(qiniu.put_file_v2(token, key, str(path), bucket_name=BUCKET,
                                                  part_size=4 * 1024 * 1024), f"Upload {key}")
        if result.get("key") != key or result.get("hash") != expected:
            raise RuntimeError(f"Upload verification failed for {key}")
    elif current != expected:
        raise ValueError(f"{key} already holds a different build. Reuse the original Actions artifacts.")
    return expected


def check_download(url, expected):
    # Qiniu's CDN exposes the Kodo content hash in the HTTP ETag.
    with urlopen(Request(url, method="HEAD"), timeout=30) as response:
        if response.headers.get("ETag", "").removeprefix("W/").strip('"') != expected:
            raise ValueError(f"CDN still serves different bytes at {url}")


def promote_alias(auth, manager, key, alias, expected):
    if object_hash(manager, alias) != expected:
        check_response(manager.copy(BUCKET, key, BUCKET, alias, force="true"), "Promote legacy installer")
    try:
        check_download(CDN + alias, expected)
    except (ValueError, OSError):
        cdn = qiniu.CdnManager(auth)
        cdn.server = "https://fusion.qiniuapi.com"
        result = check_response(cdn.refresh_urls([CDN + alias]), "Refresh installer CDN")
        if result["code"] != 200:
            raise RuntimeError("Qiniu rejected the installer cache refresh")
        for attempt in range(30):
            time.sleep(10)
            try:
                check_download(CDN + alias, expected)
                break
            except (ValueError, OSError):
                if attempt == 29:
                    raise


def publish(version, directory):
    numbers(version)
    memo = release_notes(version)
    win = f"releases/windows/Litograph-Windows-{version}.zip"
    mac = f"releases/macos/Litograph-{version}.zip"
    pkg = f"releases/macos/Litograph-{version}.pkg"
    installer = f"releases/windows/{version}/Watermark.Win.Update.exe"
    records = [
        dict(Client=client, Version=version, Path=CDN + key, Memo=memo)
        for client, key in (("WatermarkV3", win), ("WatermarkMac", mac))
    ]
    for record in records:
        latest(record["Client"], version)
    paths = {key: directory / Path(key).name for key in (win, win + ".sha256", installer, mac, pkg)}
    if not all(path.is_file() and path.stat().st_size > 0 for path in paths.values()):
        raise FileNotFoundError(f"Expected all sideload artifacts for {version}")
    auth = qiniu.Auth(os.environ["QINIU_ACCESS_KEY"], os.environ["QINIU_SECRET_KEY"])
    qiniu.config.set_default(default_zone=qiniu.Zone(scheme="https"))
    manager = qiniu.BucketManager(auth, preferred_scheme="https")
    hashes = {}
    for key, path in paths.items():
        hashes[key] = upload(auth, manager, key, path)
        check_download(CDN + key, hashes[key])

    # Old Catalyst clients open the website's fixed PKG link.
    promote_alias(auth, manager, pkg, "Litograph.pkg", hashes[pkg])

    for record in records:
        client = record["Client"]
        if not matches(latest(client, version), record):
            saved = backend("SaveVersion", record)
            if not matches(saved, record):
                raise RuntimeError(f"Backend did not save the complete {client} release")
        if not matches(latest(client, version), record):
            raise RuntimeError(f"GetVersion readback failed for {client}")
    # Promote the website bootstrapper after its initial ZIP is discoverable.
    promote_alias(auth, manager, installer, "Watermark.Win.Update.exe", hashes[installer])
    with open(os.environ["GITHUB_STEP_SUMMARY"], "a", encoding="utf-8") as summary:
        print(f"## Litograph {version}\n", file=summary)
        for record in records:
            print(f"- {record['Client']} — {record['Path']}", file=summary)
        print(f"- Windows installer — {CDN + installer}", file=summary)
        print(f"- macOS PKG — {CDN + pkg}\n\n{memo}", file=summary)


if __name__ == "__main__":
    publish(sys.argv[1], Path(sys.argv[2]))
