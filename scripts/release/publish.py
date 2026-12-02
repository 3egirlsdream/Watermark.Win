"""Upload sideload assets with file-scoped backend grants and upsert both update channels."""
import base64
import json
import os
import sys
import time
from pathlib import Path
from urllib.parse import urlsplit

import qiniu
import requests
from requests_toolbelt.multipart.encoder import MultipartEncoder

from version import numbers, release_notes

CDN = "https://cdn.thankful.top/"
API = "https://thankful.top/api/"
GRANTS = API + "Deploy/UploadToken"


def backend(action, payload=None):
    url = API + "CloudSync/" + action
    response = requests.get(url, timeout=60) if payload is None else requests.post(url, json=payload, timeout=60)
    response.raise_for_status()
    result = response.json()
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


def object_keys(version):
    numbers(version)
    win_zip = f"releases/windows/Litograph-Windows-{version}.zip"
    return {
        ("windows", "archive"): win_zip,
        ("windows", "checksum"): win_zip + ".sha256",
        ("windows", "installer"): f"releases/windows/{version}/Watermark.Win.Update.exe",
        ("macos", "archive"): f"releases/macos/Litograph-{version}.zip",
        ("macos", "installer"): f"releases/macos/Litograph-{version}.pkg",
        ("macos", "website"): "Litograph.pkg",
        ("windows", "website"): "Watermark.Win.Update.exe",
    }


def upload_grant(platform, artifact, version, size, key):
    # Request a fresh short-lived runner identity even after a long upload.
    identity = requests.get(os.environ["ACTIONS_ID_TOKEN_REQUEST_URL"], params={"audience": GRANTS},
                            headers={"Authorization": "Bearer " + os.environ["ACTIONS_ID_TOKEN_REQUEST_TOKEN"]},
                            timeout=30, allow_redirects=False)
    identity.raise_for_status()
    response = requests.post(GRANTS, params=dict(platform=platform, artifact=artifact, version=version, fileSize=size),
                             headers={"Authorization": "Bearer " + identity.json()["value"]},
                             timeout=60, allow_redirects=False)
    response.raise_for_status()
    result = response.json()
    grant = result.get("data") or {}
    if result.get("success") is not True or grant.get("key") != key or grant.get("downloadUrl") != CDN + key:
        raise ValueError(f"Backend returned a different release destination for {platform}/{artifact}")
    node = urlsplit(grant["uploadUrl"])
    if node.scheme != "https" or not (node.hostname or "").endswith(".qiniup.com") or node.username or node.password:
        raise ValueError("Backend returned an unexpected Qiniu upload node")
    # The legacy endpoint ignores unknown query parameters. Check the actual policy,
    # including for the two objects where its legacy key happens to match.
    encoded = grant["token"].rsplit(":", 1)[-1]
    policy = json.loads(base64.urlsafe_b64decode(encoded + "=" * (-len(encoded) % 4)))
    if (policy.get("scope") != "oomusic:" + key or policy.get("isPrefixalScope", 0) != 0
            or policy.get("fsizeLimit") != size or policy.get("insertOnly") != int(artifact != "website")
            or policy.get("deadline", 0) <= time.time()):
        raise ValueError(f"Backend returned an unexpected upload policy for {key}")
    return grant


def verify_download(url, expected):
    # Fixed installer URLs can still serve the last release until the CDN cache expires.
    for attempt in range(31):
        response = requests.head(url, timeout=30)
        if response.ok and response.headers.get("ETag", "").removeprefix("W/").strip('"') == expected:
            return
        if attempt < 30:
            time.sleep(10)
    raise ValueError(f"CDN content hash differs at {url}. Retry with the original build artifacts.")


def upload(platform, artifact, version, key, path, expected):
    grant = upload_grant(platform, artifact, version, path.stat().st_size, key)
    with path.open("rb") as stream:
        form = MultipartEncoder(fields={"token": grant["token"], "key": key,
                                        "file": (path.name, stream, "application/octet-stream")})
        response = requests.post(grant["uploadUrl"], data=form, headers={"Content-Type": form.content_type},
                                 timeout=(30, 600), allow_redirects=False)
    # A retried create-only PUT can return 614. Only accept it after verifying the actual file.
    if response.status_code != 614 or artifact == "website":
        response.raise_for_status()
        result = response.json()
        if result.get("key") != key or result.get("hash") != expected:
            raise ValueError(f"Qiniu upload confirmation differs for {key}")
    verify_download(grant["downloadUrl"], expected)
    return grant["downloadUrl"]


def publish(version, directory):
    keys = object_keys(version)
    memo = release_notes(version)
    channels = {"windows": "WatermarkV3", "macos": "WatermarkMac"}
    for client in channels.values():
        latest(client, version)

    paths = {asset: directory / Path(key).name for asset, key in keys.items() if asset[1] != "website"}
    if not all(path.is_file() and path.stat().st_size > 0 for path in paths.values()):
        raise FileNotFoundError(f"Expected all sideload artifacts for {version}")
    hashes = {asset: qiniu.etag(str(path)) for asset, path in paths.items()}
    urls = {}

    def publish_file(platform, artifact):
        asset = (platform, artifact)
        source = (platform, "installer") if artifact == "website" else asset
        urls[asset] = upload(platform, artifact, version, keys[asset], paths[source], hashes[source])

    for platform, artifact in paths:
        publish_file(platform, artifact)
    # Old Catalyst clients open the website's fixed PKG link.
    publish_file("macos", "website")

    for platform, client in channels.items():
        record = dict(Client=client, Version=version, Path=urls[platform, "archive"], Memo=memo)
        if not matches(latest(client, version), record):
            saved = backend("SaveVersion", record)
            if not matches(saved, record):
                raise RuntimeError(f"Backend did not save the complete {client} release")
        if not matches(latest(client, version), record):
            raise RuntimeError(f"GetVersion readback failed for {client}")
    # Promote the website bootstrapper after its initial ZIP is discoverable.
    publish_file("windows", "website")
    with open(os.environ["GITHUB_STEP_SUMMARY"], "a", encoding="utf-8") as summary:
        print(f"## Litograph {version}\n", file=summary)
        for (platform, artifact), url in urls.items():
            print(f"- {platform} {artifact} — {url}", file=summary)
        print(f"\n{memo}", file=summary)


if __name__ == "__main__":
    if sys.argv[1] == "--check-grants":
        for (platform, artifact), key in object_keys(sys.argv[2]).items():
            upload_grant(platform, artifact, sys.argv[2], 1, key)
            print(f"Verified backend grant for {key}")
    else:
        publish(sys.argv[1], Path(sys.argv[2]))
