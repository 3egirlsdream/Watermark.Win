import base64
import hashlib
import json
import os
import sys
import time
import subprocess
import tempfile
import unittest
from contextlib import ExitStack, chdir
from pathlib import Path
from unittest.mock import Mock, patch

import publish
import publish_github
import version


class VersionTriggerTests(unittest.TestCase):
    def test_first_shared_version_compares_to_the_previous_desktop_manifest(self):
        with tempfile.TemporaryDirectory() as work, chdir(work):
            subprocess.run(["git", "init", "-q"], check=True)
            previous = Path(version.PREVIOUS_MANIFEST)
            previous.parent.mkdir()
            previous.write_text("<Project><PropertyGroup><Version>2.0.8</Version></PropertyGroup></Project>")
            subprocess.run(["git", "add", str(previous)], check=True)
            subprocess.run(["git", "-c", "user.name=Release test", "-c", "user.email=test@example.invalid",
                            "commit", "-qm", "desktop baseline"], check=True)
            Path(version.MANIFEST).write_text("<Project><PropertyGroup><Version>2.0.9</Version></PropertyGroup></Project>")
            self.assertEqual(version.detect("HEAD"), ("2.0.9", True))

    def test_compares_entire_push_against_shared_manifest(self):
        with tempfile.TemporaryDirectory() as work, chdir(work):
            def git(*args):
                return subprocess.check_output(["git", *args], text=True).strip()

            git("init", "-q")
            git("config", "user.name", "Release test")
            git("config", "user.email", "test@example.invalid")
            git("commit", "-qm", "base", "--allow-empty")
            base = git("rev-parse", "HEAD")
            manifest = Path(version.MANIFEST)
            manifest.parent.mkdir(exist_ok=True)

            def set_version(value):
                manifest.write_text(f"<Project><PropertyGroup><Version>{value}</Version></PropertyGroup></Project>")
            set_version("1.2.9")
            self.assertEqual(version.detect(base), ("1.2.9", False))
            git("add", ".")
            git("commit", "-qm", "add baseline")
            before = git("rev-parse", "HEAD")
            self.assertFalse(version.detect(before)[1])
            set_version("1.2.10")
            self.assertTrue(version.detect(before)[1])
            set_version("1.2.8")
            with self.assertRaises(ValueError):
                version.detect(before)

    def test_installer_manifest_can_increment_without_the_app(self):
        with tempfile.TemporaryDirectory() as work, chdir(work):
            def git(*args):
                return subprocess.check_output(["git", *args], text=True).strip()

            git("init", "-q")
            git("config", "user.name", "Release test")
            git("config", "user.email", "test@example.invalid")
            for name in (version.MANIFEST, version.INSTALLER_MANIFEST):
                manifest = Path(name)
                manifest.parent.mkdir(parents=True, exist_ok=True)
                manifest.write_text("<Project><PropertyGroup><Version>2.0.1</Version></PropertyGroup></Project>")
            git("add", ".")
            git("commit", "-qm", "baseline")
            before = git("rev-parse", "HEAD")
            installer = Path(version.INSTALLER_MANIFEST)
            installer.write_text(installer.read_text().replace("2.0.1", "2.0.2"))
            self.assertEqual(version.detect(before), ("2.0.1", False))
            self.assertEqual(version.detect(before, version.INSTALLER_MANIFEST), ("2.0.2", True))

    def test_explicit_push_scope_comes_from_a_git_trailer(self):
        with tempfile.TemporaryDirectory() as work, chdir(work):
            def git(*args):
                subprocess.run(["git", *args], check=True, capture_output=True)

            git("init", "-q")
            git("config", "user.name", "Release test")
            git("config", "user.email", "test@example.invalid")
            git("commit", "-qm", "Desktop-Release: app is mentioned in the subject", "--allow-empty")
            self.assertEqual(version.requested_scope(), "")
            git("commit", "-qm", "Publish the current version", "-m", "Desktop-Release: full", "--allow-empty")
            self.assertEqual(version.requested_scope(), "full")
            git("commit", "-qm", "Publish Android only", "-m", "Desktop-Release: android", "--allow-empty")
            self.assertEqual(version.requested_scope(), "android")


class PublicationTests(unittest.TestCase):
    target = "1.2.29"

    def setUp(self):
        scope = ExitStack()
        self.addCleanup(scope.close)
        self.root = Path(scope.enter_context(tempfile.TemporaryDirectory()))
        scope.enter_context(chdir(self.root))
        self.memo = '修复 "EXIF"\n\n- 新增模板 & 批量导出'
        Path("CHANGELOG.md").write_text(f"## [{self.target}] — today\n{self.memo}\n---\n## [1.2.28]\n旧版")
        self.files = [f"Litograph-Windows-{self.target}.zip",
                      f"Litograph-{self.target}-macos.zip",
                      f"Litograph-{self.target}-macos.dmg",
                      f"Litograph-{self.target}-macos-intel.zip",
                      f"Litograph-{self.target}-macos-intel.dmg",
                      f"Litograph-{self.target}.zip"]
        self.files.extend([self.files[0] + ".sha256", "Watermark.Win.Update.exe"])
        for name in self.files:
            Path(name).write_bytes(name.encode())
        self.records = {}
        self.writes = []
        scope.enter_context(patch.dict(os.environ, GITHUB_STEP_SUMMARY=str(self.root / "summary")))
        self.upload = scope.enter_context(patch.object(
            publish, "upload", side_effect=lambda platform, artifact, version, key, path, digest: publish.CDN + key))
        self.api = scope.enter_context(patch.object(publish, "backend", side_effect=self.backend))

    def backend(self, action, payload=None):
        if payload is None:
            return self.records.get(action.split("=")[1])
        self.writes.append(payload["Client"])
        stored = {key.upper(): value for key, value in payload.items()}
        self.records[payload["Client"]] = stored
        return stored

    def run_release(self):
        publish.publish(self.target, self.root, self.target)

    def test_app_only_publishes_the_windows_zip_and_checksum_without_installer(self):
        Path(self.files[-1]).unlink()
        publish.publish(self.target, self.root)
        windows = [call.args[1] for call in self.upload.call_args_list if call.args[0] == "windows"]
        self.assertEqual(windows, ["archive", "checksum"])
        self.assertEqual(self.writes, ["WatermarkV3", "WatermarkMac"])

    def test_installer_only_uploads_fixed_and_versioned_links_without_touching_feeds(self):
        for name in self.files[:-1]:
            Path(name).unlink()
        installer_version = "2.1.3"
        publish.publish(None, self.root, installer_version)
        uploads = [(call.args[0], call.args[1], call.args[2], call.args[3]) for call in self.upload.call_args_list]
        self.assertEqual(uploads, [
            ("windows", "installer", installer_version, "releases/windows/2.1.3/Watermark.Win.Update.exe"),
            ("windows", "website", installer_version, "Watermark.Win.Update.exe"),
        ])
        self.api.assert_not_called()

    def test_macos_website_downloads_the_dmg_while_the_zip_updates_the_feed(self):
        keys = publish.object_keys(self.target)
        self.assertEqual(keys["macos", "website"], "Litograph.dmg")
        self.assertEqual(keys["macos", "website-intel"], "Litograph-intel.dmg")
        self.assertEqual(keys["macos", "dmg"], f"releases/macos/Litograph-{self.target}-macos.dmg")
        self.assertEqual(keys["macos", "dmg-intel"], f"releases/macos/Litograph-{self.target}-macos-intel.dmg")
        self.assertEqual(keys["macos", "archive"], f"releases/macos/Litograph-{self.target}-macos.zip")
        self.assertEqual(keys["macos", "archive-intel"], f"releases/macos/Litograph-{self.target}-macos-intel.zip")
        self.assertEqual(keys["macos", "legacy-archive"], f"releases/macos/Litograph-{self.target}.zip")
        self.assertNotIn(("macos", "installer"), keys)

    def test_macos_feed_keeps_the_legacy_universal_zip_for_older_clients(self):
        self.run_release()
        self.assertTrue(self.records["WatermarkMac"]["PATH"].endswith("/macos/" + self.files[5]))

    def test_retry_after_one_backend_write_reuses_exact_records(self):
        def disconnect(action, payload=None):
            if payload and payload["Client"] == "WatermarkMac":
                raise OSError("connection interrupted")
            return self.backend(action, payload)
        self.api.side_effect = disconnect
        with self.assertRaises(OSError):
            self.run_release()
        self.assertEqual(self.writes, ["WatermarkV3"])
        self.api.side_effect = self.backend
        self.run_release()
        self.run_release()
        self.assertEqual(self.writes, ["WatermarkV3", "WatermarkMac"])
        self.assertTrue(self.records["WatermarkV3"]["PATH"].endswith("/windows/" + self.files[0]))
        self.assertTrue(self.records["WatermarkMac"]["PATH"].endswith("/macos/" + self.files[5]))
        for record in self.records.values():
            self.assertEqual(record["MEMO"], self.memo)

    def test_newer_backend_stops_before_touching_objects(self):
        self.records["WatermarkMac"] = {"VERSION": "1.3.0"}
        with self.assertRaises(ValueError):
            self.run_release()
        self.upload.assert_not_called()
        self.assertFalse(self.writes)

    def test_missing_or_failed_upload_never_announces_either_platform(self):
        self.upload.side_effect = ["hash", "hash", RuntimeError("dmg upload")]
        with self.assertRaises(RuntimeError):
            self.run_release()
        self.assertFalse(self.writes)
        Path(self.files[-1]).unlink()
        self.upload.reset_mock()
        with self.assertRaises(FileNotFoundError):
            self.run_release()
        self.upload.assert_not_called()

    def test_android_channel_can_start_empty_and_does_not_change_the_legacy_feed(self):
        self.records["WatermarkAndroid"] = {"VERSION": "1.2.24"}
        channel = "WatermarkAndroidArm64"
        url = f"https://github.com/owner/repo/releases/download/v{self.target}/Litograph-Android-{self.target}.apk"
        publish.sync_update_channel(channel, self.target, url, self.memo)
        publish.sync_update_channel(channel, self.target, url, self.memo)
        self.assertEqual(self.writes, [channel])
        self.assertEqual(self.records[channel]["PATH"], url)
        self.assertEqual(self.records["WatermarkAndroid"], {"VERSION": "1.2.24"})

    def test_version_requires_its_own_changelog(self):
        with self.assertRaises(ValueError):
            version.release_notes("2.0.0")


class BackendUploadTests(unittest.TestCase):
    def setUp(self):
        self.version = "1.2.29"
        self.key = publish.object_keys(self.version)["windows", "archive"]
        self.policy = {"scope": "oomusic:" + self.key, "insertOnly": 1, "fsizeLimit": 8, "deadline": time.time() + 300}
        self.grant = {"key": self.key, "uploadUrl": "https://upload-z2.qiniup.com", "downloadUrl": publish.CDN + self.key}

    def grant_response(self):
        encoded = base64.urlsafe_b64encode(json.dumps(self.policy).encode()).decode()
        self.grant["token"] = "temporary:signature:" + encoded
        return Mock(json=lambda: {"success": True, "data": self.grant})

    def test_runner_identity_exchanged_for_an_exact_scoped_grant(self):
        with patch.dict(os.environ, ACTIONS_ID_TOKEN_REQUEST_URL="https://runner/id", ACTIONS_ID_TOKEN_REQUEST_TOKEN="runner"), \
                patch.object(publish.requests, "get", return_value=Mock(json=lambda: {"value": "oidc"})) as oidc, \
                patch.object(publish.requests, "post", return_value=self.grant_response()) as post:
            def issue():
                return publish.upload_grant("windows", "archive", self.version, 8, self.key)

            self.assertEqual(issue(), self.grant)
            self.assertEqual(oidc.call_args.kwargs["params"]["audience"], publish.GRANTS)
            self.assertEqual(post.call_args.kwargs["headers"]["Authorization"], "Bearer oidc")
            self.assertEqual(post.call_args.kwargs["params"]["fileSize"], 8)
            self.policy["insertOnly"] = 0
            post.return_value = self.grant_response()
            with self.assertRaisesRegex(ValueError, "policy"):
                issue()
            self.grant["key"] = "Litograph.dmg"
            with self.assertRaisesRegex(ValueError, "destination"):
                issue()
            self.grant["key"] = "Litograph-intel.dmg"
            self.grant["downloadUrl"] = publish.CDN + "Litograph-intel.dmg"
            self.policy["scope"] = "oomusic:Litograph-intel.dmg"
            post.return_value = self.grant_response()
            self.assertEqual(
                publish.upload_grant("macos", "website-intel", self.version, 8, "Litograph-intel.dmg"), self.grant)

    def test_large_uploads_use_resumable_v2_parts_and_retry_gateway_timeouts(self):
        with tempfile.TemporaryDirectory() as work:
            payload = Path(work) / "bundle.dmg"
            payload.write_bytes(b"a" * 5 + b"b" * 3)
            self.policy["fsizeLimit"] = 8
            self.grant_response()
            calls = []

            def fake_request(method, url, **kwargs):
                calls.append((method, url, kwargs))
                if method == "POST" and url.endswith("/uploads"):
                    return Mock(status_code=200, raise_for_status=lambda: None, json=lambda: {"uploadId": "up-1"})
                if method == "PUT" and url.endswith("/up-1/1"):
                    if sum(1 for m, u, _ in calls if m == "PUT" and u.endswith("/up-1/1")) == 1:
                        return Mock(status_code=504)
                    return Mock(status_code=200, raise_for_status=lambda: None, json=lambda: {"etag": "etag-1"})
                if method == "PUT" and url.endswith("/up-1/2"):
                    return Mock(status_code=200, raise_for_status=lambda: None, json=lambda: {"etag": "etag-2"})
                if method == "POST" and url.endswith("/up-1"):
                    return Mock(status_code=200, raise_for_status=lambda: None,
                                json=lambda: {"key": self.key, "hash": "expected-etag"})
                raise AssertionError(f"Unexpected request: {method} {url}")

            with patch.object(publish, "PART_SIZE", 5), \
                    patch.object(publish.time, "sleep"), \
                    patch.object(publish.requests, "head", return_value=Mock(ok=False)), \
                    patch.object(publish, "upload_grant", return_value=self.grant), \
                    patch.object(publish.requests, "request", side_effect=fake_request), \
                    patch.object(publish, "verify_download") as verify:
                url = publish.upload("windows", "archive", self.version, self.key, payload, "expected-etag")

            self.assertEqual(url, publish.CDN + self.key)
            verify.assert_called_once_with(publish.CDN + self.key, "expected-etag")
            put_calls = [(u, kw) for m, u, kw in calls if m == "PUT"]
            self.assertEqual(len(put_calls), 3)
            self.assertEqual(put_calls[0][1]["headers"]["Content-MD5"], hashlib.md5(b"a" * 5).hexdigest())
            self.assertEqual(put_calls[2][1]["headers"]["Content-MD5"], hashlib.md5(b"b" * 3).hexdigest())
            complete_payload = calls[-1][2]["json"]
            self.assertEqual(complete_payload["parts"], [
                {"partNumber": 1, "etag": "etag-1"},
                {"partNumber": 2, "etag": "etag-2"},
            ])

    def test_existing_immutable_object_with_matching_etag_skips_reupload(self):
        with tempfile.TemporaryDirectory() as work:
            payload = Path(work) / "bundle.dmg"
            payload.write_bytes(b"1234")
            head_resp = Mock(ok=True, headers={"ETag": '"same-etag"'})
            with patch.object(publish.requests, "head", return_value=head_resp), \
                    patch.object(publish, "upload_grant") as grant_mock:
                url = publish.upload("windows", "archive", self.version, self.key, payload, "same-etag")
            self.assertEqual(url, publish.CDN + self.key)
            grant_mock.assert_not_called()

class GitHubPublicationTests(unittest.TestCase):
    def test_release_requires_the_android_package_before_publishing(self):
        with tempfile.TemporaryDirectory() as directory, chdir(directory):
            release = "2.0.9"
            Path("CHANGELOG.md").write_text(f"## [{release}]\n更新说明\n", encoding="utf-8")
            zip_name = f"Litograph-Windows-{release}.zip"
            android = f"Litograph-Android-{release}.apk"
            files = [zip_name,
                     f"Litograph-{release}-macos.dmg", f"Litograph-{release}-macos-intel.dmg",
                     f"Litograph-{release}-macos.zip", f"Litograph-{release}-macos-intel.zip"]
            for name in files:
                Path(name).write_bytes(name.encode())
            checksum = zip_name + ".sha256"
            Path(checksum).write_text(hashlib.sha256(Path(zip_name).read_bytes()).hexdigest(), encoding="ascii")
            args = ["publish_github.py", "--repo", "owner/repo", "--target", "a" * 40, "--app-version", release, "."]
            with patch.object(sys, "argv", args), patch.object(publish_github, "publish") as publish_release, \
                    patch.object(publish_github, "sync_update_channel") as sync:
                with self.assertRaisesRegex(FileNotFoundError, android):
                    publish_github.main()
                publish_release.assert_not_called()
                sync.assert_not_called()
                Path(android).write_bytes(b"apk")
                publish_release.side_effect = RuntimeError("draft not published")
                with self.assertRaisesRegex(RuntimeError, "draft not published"):
                    publish_github.main()
                sync.assert_not_called()
                publish_release.side_effect = None
                sync.side_effect = lambda *args: self.assertEqual(publish_release.call_count, 2)
                publish_github.main()
                sync.assert_called_once_with("WatermarkAndroidArm64", release,
                                             f"https://github.com/owner/repo/releases/download/v{release}/{android}",
                                             "更新说明")
                self.assertEqual({path.name for path in publish_release.call_args.args[5]},
                                 {*files, android, checksum})

    def test_android_only_release_publishes_apk_without_desktop_packages(self):
        with tempfile.TemporaryDirectory() as directory, chdir(directory):
            release = "2.0.31"
            Path("CHANGELOG.md").write_text(f"## [{release}]\n仅安卓更新\n", encoding="utf-8")
            android = f"Litograph-Android-{release}.apk"
            Path(android).write_bytes(b"apk-bytes")
            args = ["publish_github.py", "--repo", "owner/repo", "--target", "b" * 40,
                    "--android-version", release, "."]
            with patch.object(sys, "argv", args), patch.object(publish_github, "publish") as publish_release, \
                    patch.object(publish_github, "sync_update_channel") as sync:
                publish_github.main()
                publish_release.assert_called_once()
                call_args = publish_release.call_args
                self.assertEqual(call_args.args[2], f"android-v{release}")
                self.assertEqual(call_args.args[3], f"Litograph Android {release}")
                self.assertFalse(call_args.kwargs["latest"])
                self.assertEqual([path.name for path in call_args.args[5]], [android])
                sync.assert_called_once_with(
                    "WatermarkAndroidArm64",
                    release,
                    f"https://github.com/owner/repo/releases/download/android-v{release}/{android}",
                    "仅安卓更新",
                )


if __name__ == "__main__":
    unittest.main()
