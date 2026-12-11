"""Upload sideload assets with file-scoped grants and synchronize official update records."""
import argparse
import base64
import hashlib
import json
import os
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
PART_SIZE = 4 * 1024 * 1024
RETRYABLE_STATUSES = frozenset({408, 429, 500, 502, 503, 504})
UPLOAD_ATTEMPTS = 5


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


def sync_update_channel(client, version, url, memo):
    record = dict(Client=client, Version=version, Path=url, Memo=memo)
    if not matches(latest(client, version), record):
        if not matches(backend("SaveVersion", record), record):
            raise RuntimeError(f"Backend did not save the complete {client} release")
    if not matches(latest(client, version), record):
        raise RuntimeError(f"GetVersion readback failed for {client}")


def object_keys(version, installer_version=None):
    keys = {}
    if version:
        numbers(version)
        win_zip = f"releases/windows/Litograph-Windows-{version}.zip"
        keys.update({
            ("windows", "archive"): win_zip,
            ("windows", "checksum"): win_zip + ".sha256",
            ("macos", "dmg"): f"releases/macos/Litograph-{version}-macos.dmg",
            ("macos", "dmg-intel"): f"releases/macos/Litograph-{version}-macos-intel.dmg",
            ("macos", "archive"): f"releases/macos/Litograph-{version}-macos.zip",
            ("macos", "archive-intel"): f"releases/macos/Litograph-{version}-macos-intel.zip",
            # Universal ZIP for clients up to 2.0.15, which only accept the old feed URL.
            ("macos", "legacy-archive"): f"releases/macos/Litograph-{version}.zip",
            ("macos", "website"): "Litograph.dmg",
            ("macos", "website-intel"): "Litograph-intel.dmg",
        })
    if installer_version:
        numbers(installer_version)
        keys.update({
            ("windows", "installer"): f"releases/windows/{installer_version}/Watermark.Win.Update.exe",
            ("windows", "website"): "Watermark.Win.Update.exe",
        })
    return keys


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
            or policy.get("fsizeLimit") != size or policy.get("insertOnly") != int(not artifact.startswith("website"))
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


def _request_with_retry(method, url, *, attempts=UPLOAD_ATTEMPTS, **kwargs):
    last_error = None
    for attempt in range(attempts):
        try:
            response = requests.request(method, url, allow_redirects=False, **kwargs)
        except requests.RequestException as error:
            last_error = error
        else:
            if response.status_code not in RETRYABLE_STATUSES or attempt == attempts - 1:
                return response
            last_error = None
        if attempt < attempts - 1:
            time.sleep(min(2 ** attempt, 16))
    raise last_error


def _bucket_from_token(token):
    encoded = token.rsplit(":", 1)[-1]
    policy = json.loads(base64.urlsafe_b64decode(encoded + "=" * (-len(encoded) % 4)))
    return policy["scope"].split(":", 1)[0]


def _upload_multipart_v2(grant, key, path):
    host = grant["uploadUrl"].rstrip("/")
    bucket = _bucket_from_token(grant["token"])
    encoded_key = base64.urlsafe_b64encode(key.encode("utf-8")).decode("ascii")
    base_url = f"{host}/buckets/{bucket}/objects/{encoded_key}/uploads"
    auth_header = {"Authorization": "UpToken " + grant["token"]}

    init_resp = _request_with_retry("POST", base_url, headers=auth_header, timeout=(30, 60))
    init_resp.raise_for_status()
    upload_id = init_resp.json()["uploadId"]

    parts = []
    with path.open("rb") as stream:
        part_number = 1
        while True:
            chunk = stream.read(PART_SIZE)
            if not chunk:
                break
            part_headers = {
                **auth_header,
                "Content-Type": "application/octet-stream",
                "Content-MD5": hashlib.md5(chunk).hexdigest(),
            }
            part_resp = _request_with_retry(
                "PUT",
                f"{base_url}/{upload_id}/{part_number}",
                data=chunk,
                headers=part_headers,
                timeout=(30, 120),
            )
            part_resp.raise_for_status()
            parts.append({"partNumber": part_number, "etag": part_resp.json()["etag"]})
            part_number += 1

    payload = {"parts": parts, "fname": path.name, "mimeType": "application/octet-stream"}
    return _request_with_retry(
        "POST",
        f"{base_url}/{upload_id}",
        json=payload,
        headers=auth_header,
        timeout=(30, 120),
    )


def _upload_form(grant, key, path):
    last_error = None
    for attempt in range(UPLOAD_ATTEMPTS):
        try:
            with path.open("rb") as stream:
                form = MultipartEncoder(fields={"token": grant["token"], "key": key,
                                                "file": (path.name, stream, "application/octet-stream")})
                response = requests.post(grant["uploadUrl"], data=form, headers={"Content-Type": form.content_type},
                                         timeout=(30, 180), allow_redirects=False)
        except requests.RequestException as error:
            last_error = error
        else:
            if response.status_code not in RETRYABLE_STATUSES or attempt == UPLOAD_ATTEMPTS - 1:
                return response
            last_error = None
        if attempt < UPLOAD_ATTEMPTS - 1:
            time.sleep(min(2 ** attempt, 16))
    raise last_error


def upload(platform, artifact, version, key, path, expected):
    size = path.stat().st_size
    if not artifact.startswith("website"):
        try:
            existing = requests.head(CDN + key, timeout=30)
            if existing.ok and existing.headers.get("ETag", "").removeprefix("W/").strip('"') == expected:
                return CDN + key
        except requests.RequestException:
            pass
    grant = upload_grant(platform, artifact, version, size, key)
    if size > PART_SIZE:
        response = _upload_multipart_v2(grant, key, path)
    else:
        response = _upload_form(grant, key, path)
    # A retried create-only PUT can return 614. Only accept it after verifying the actual file.
    if response.status_code != 614 or artifact.startswith("website"):
        response.raise_for_status()
        result = response.json()
        if result.get("key") != key or result.get("hash") != expected:
            raise ValueError(f"Qiniu upload confirmation differs for {key}")
    verify_download(grant["downloadUrl"], expected)
    return grant["downloadUrl"]


def publish(version, directory, installer_version=None):
    keys = object_keys(version, installer_version)
    if not keys:
        raise ValueError("Select an app or Windows installer version to publish")
    memo = release_notes(version) if version else ""
    channels = {"windows": "WatermarkV3", "macos": "WatermarkMac"} if version else {}
    for client in channels.values():
        latest(client, version)

    paths = {asset: directory / Path(key).name for asset, key in keys.items()
             if not asset[1].startswith("website")}
    if not all(path.is_file() and path.stat().st_size > 0 for path in paths.values()):
        raise FileNotFoundError("Expected every selected sideload artifact")
    hashes = {asset: qiniu.etag(str(path)) for asset, path in paths.items()}
    urls = {}

    def publish_file(platform, artifact):
        asset = (platform, artifact)
        # The fixed website downloads reuse the matching versioned artifacts.
        source = {("windows", "website"): ("windows", "installer"),
                  ("macos", "website"): ("macos", "dmg"),
                  ("macos", "website-intel"): ("macos", "dmg-intel")}.get(asset, asset)
        file_version = installer_version if source == ("windows", "installer") else version
        urls[asset] = upload(platform, artifact, file_version, keys[asset], paths[source], hashes[source])

    for platform, artifact in paths:
        publish_file(platform, artifact)
    # Make the download links available before announcing the app. The Windows
    # bootstrapper can also install the app currently advertised by the feed.
    for platform, artifact in (("macos", "website"), ("macos", "website-intel"), ("windows", "website")):
        if (platform, artifact) in keys:
            publish_file(platform, artifact)

    for platform, client in channels.items():
        # Older macOS clients only understand the original universal ZIP name.
        feed = urls[("macos", "legacy-archive")] if platform == "macos" else urls[platform, "archive"]
        sync_update_channel(client, version, feed, memo)
    with open(os.environ["GITHUB_STEP_SUMMARY"], "a", encoding="utf-8") as summary:
        if version:
            print(f"## Litograph {version}\n", file=summary)
        if installer_version:
            print(f"## Windows installer {installer_version}\n", file=summary)
        for (platform, artifact), url in urls.items():
            print(f"- {platform} {artifact} — {url}", file=summary)
        print(f"\n{memo}", file=summary)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--app-version")
    parser.add_argument("--installer-version")
    parser.add_argument("--check-grants", action="store_true")
    parser.add_argument("directory", nargs="?", type=Path, default=Path("packages"))
    args = parser.parse_args()
    if args.check_grants:
        for (platform, artifact), key in object_keys(args.app_version, args.installer_version).items():
            file_version = (args.installer_version if platform == "windows" and artifact in ("installer", "website")
                            else args.app_version)
            upload_grant(platform, artifact, file_version, 1, key)
            print(f"Verified backend grant for {key}")
    else:
        publish(args.app_version, args.directory, args.installer_version)
