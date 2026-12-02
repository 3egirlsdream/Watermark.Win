import os
import subprocess
import tempfile
import unittest
from contextlib import ExitStack, chdir
from pathlib import Path
from unittest.mock import patch

import publish
import version


class VersionTriggerTests(unittest.TestCase):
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
            manifest.parent.mkdir()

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


class PublicationTests(unittest.TestCase):
    target = "1.2.29"

    def setUp(self):
        scope = ExitStack()
        self.addCleanup(scope.close)
        self.root = Path(scope.enter_context(tempfile.TemporaryDirectory()))
        scope.enter_context(chdir(self.root))
        self.memo = '修复 "EXIF"\n\n- 新增模板 & 批量导出'
        Path("CHANGELOG.md").write_text(f"## [{self.target}] — today\n{self.memo}\n---\n## [1.2.28]\n旧版")
        self.files = [f"Litograph-Windows-{self.target}.zip", f"Litograph-{self.target}.zip", f"Litograph-{self.target}.pkg"]
        self.files.extend([self.files[0] + ".sha256", "Watermark.Win.Update.exe"])
        for name in self.files:
            Path(name).write_bytes(name.encode())
        self.records = {}
        self.writes = []
        scope.enter_context(patch.dict(os.environ, QINIU_ACCESS_KEY="test", QINIU_SECRET_KEY="test",
                                      GITHUB_STEP_SUMMARY=str(self.root / "summary")))
        self.upload = scope.enter_context(patch.object(publish, "upload", return_value="hash"))
        scope.enter_context(patch.object(publish, "check_download"))
        scope.enter_context(patch.object(publish, "object_hash", return_value="hash"))
        self.api = scope.enter_context(patch.object(publish, "backend", side_effect=self.backend))

    def backend(self, action, payload=None):
        if payload is None:
            return self.records.get(action.split("=")[1])
        self.writes.append(payload["Client"])
        stored = {key.upper(): value for key, value in payload.items()}
        self.records[payload["Client"]] = stored
        return stored

    def run_release(self):
        publish.publish(self.target, self.root)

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
        self.assertTrue(self.records["WatermarkMac"]["PATH"].endswith("/macos/" + self.files[1]))
        for record in self.records.values():
            self.assertEqual(record["MEMO"], self.memo)

    def test_newer_backend_stops_before_touching_objects(self):
        self.records["WatermarkMac"] = {"VERSION": "1.3.0"}
        with self.assertRaises(ValueError):
            self.run_release()
        self.upload.assert_not_called()
        self.assertFalse(self.writes)

    def test_missing_or_failed_upload_never_announces_either_platform(self):
        self.upload.side_effect = ["hash", "hash", RuntimeError("pkg upload")]
        with self.assertRaises(RuntimeError):
            self.run_release()
        self.assertFalse(self.writes)
        Path(self.files[-1]).unlink()
        self.upload.reset_mock()
        with self.assertRaises(FileNotFoundError):
            self.run_release()
        self.upload.assert_not_called()

    def test_version_requires_its_own_changelog(self):
        with self.assertRaises(ValueError):
            version.release_notes("2.0.0")


class ImmutableUploadTests(unittest.TestCase):
    def test_different_bytes_at_same_key_are_rejected(self):
        with tempfile.NamedTemporaryFile() as source, patch.object(publish, "object_hash", return_value="other"), \
                patch.object(publish.qiniu, "put_file_v2") as put:
            with self.assertRaises(ValueError):
                publish.upload(None, None, "releases/windows/sample.zip", Path(source.name))
            put.assert_not_called()


if __name__ == "__main__":
    unittest.main()
