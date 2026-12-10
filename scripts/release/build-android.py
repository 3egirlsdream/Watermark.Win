#!/usr/bin/env python3
import argparse
import base64
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET


ROOT = Path(__file__).resolve().parents[2]
PACKAGE_ID = "com.top.thankful.watermark.andorid"
APK = f"{PACKAGE_ID}-Signed.apk"
REPORT = "android-16kb-apk.json"
# Public fingerprint of the APK distributed through the official update endpoint.
RELEASE_CERT_SHA256 = "2b1f9dec180e972d6c3736c5efd52ee7952ede4155eeecdbbc23ea331ffa076e"


def signing_credentials(work):
    encoded_keystore = os.environ.get("WATERMARK_ANDROID_KEYSTORE_BASE64")
    if encoded_keystore:
        keystore = work / "release.keystore"
        keystore.write_bytes(base64.b64decode(encoded_keystore, validate=True))
        keystore.chmod(0o600)
        alias, store_pass, key_pass = [os.environ.get(f"WATERMARK_ANDROID_{key}")
                                      for key in ("KEY_ALIAS", "STORE_PASS", "KEY_PASS")]
    else:
        config = ROOT / "Watermark.Andorid/Signing/AndroidSigning.props"
        if not config.is_file():
            raise RuntimeError("未找到旧版 Android 发布签名配置或流水线签名密钥。")
        properties = ET.parse(config).getroot()
        keystore = (properties.findtext(".//AndroidSigningKeyStore") or "").strip()
        keystore = Path(keystore.replace("$(MSBuildThisFileDirectory)", f"{config.parent}/"))
        if not keystore.is_absolute():
            keystore = config.parent / keystore
        alias, store_pass, key_pass = [properties.findtext(f".//AndroidSigning{key}")
                                      for key in ("KeyAlias", "StorePass", "KeyPass")]
    if not keystore.is_file() or not all((alias, store_pass, key_pass)):
        raise RuntimeError("Android 发布签名缺少密钥库、别名或口令。")
    return keystore, alias, store_pass, key_pass


def output(*command):
    return subprocess.check_output(command, text=True, encoding="utf-8")


def verify(apk, tools, report):
    badging = output(tools / "aapt", "dump", "badging", apk)
    release = ET.parse(ROOT / "ReleaseVersion.props").getroot()
    version = release.findtext("PropertyGroup/Version")
    build_number = release.findtext("PropertyGroup/MobileBuildNumber")
    package = re.match(r"package: name='([^']+)' versionCode='(\d+)' versionName='([^']+)'", badging)
    if not package or package.groups() != (PACKAGE_ID, build_number, version):
        raise RuntimeError("APK 的包名、版本号或构建号与发布配置不一致。")
    expected_badging = (
        "application-label:'水印相框软件'",
        "sdkVersion:'29'",
        "targetSdkVersion:'36'",
        "maxSdkVersion:'37'",
        "native-code: 'arm64-v8a'",
    )
    badging_lines = badging.splitlines()
    for expected in expected_badging:
        if expected not in badging_lines:
            raise RuntimeError(f"APK 标识或平台配置不符合预期：{expected}")
    permissions = output(tools / "aapt", "dump", "permissions", apk)
    # The album browser reads system photos, so the image permissions stay. Broad file access
    # (all-files, write, video, audio) is still rejected.
    declared = set(re.findall(r"android\.permission\.([A-Z0-9_]+)'", permissions))
    forbidden = declared & {"WRITE_EXTERNAL_STORAGE", "MANAGE_EXTERNAL_STORAGE",
                            "READ_MEDIA_VIDEO", "READ_MEDIA_AUDIO"}
    if forbidden:
        raise RuntimeError("APK 不应声明广泛的照片或文件读取权限：" + "、".join(sorted(forbidden)))
    signatures = output(tools / "apksigner", "verify", "--print-certs", apk)
    fingerprints = re.findall(r"^Signer #\d+ certificate SHA-256 digest: ([0-9a-f]+)$", signatures, re.MULTILINE)
    if fingerprints != [RELEASE_CERT_SHA256]:
        raise RuntimeError("APK 证书与旧版发布证书不一致。")
    subprocess.run([tools / "zipalign", "-c", "-P", "16", "4", apk], check=True)
    subprocess.run([sys.executable, ROOT / "native/scripts/verify-android-page-sizes.py",
                    "--apk", apk, "--abi", "arm64-v8a", "--report", report], check=True)
    evidence = json.loads(report.read_text(encoding="utf-8"))
    evidence["apk"] = apk.name
    report.write_text(json.dumps(evidence, indent=2) + "\n", encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description="构建并核验一个沿用旧版签名的 ARM64 APK。")
    parser.add_argument("--output", type=Path, default=ROOT / "artifacts/android")
    args = parser.parse_args()
    sdk = Path(os.environ.get("ANDROID_HOME") or os.environ.get("ANDROID_SDK_ROOT")
               or Path.home() / "Library/Android/sdk")
    tools = sdk / "build-tools/36.0.0"
    if not all((tools / name).is_file() for name in ("aapt", "apksigner", "zipalign")):
        raise RuntimeError("需要 Android SDK Build-Tools 36.0.0。")

    with tempfile.TemporaryDirectory(prefix="watermark-android-") as work_dir:
        work = Path(work_dir)
        keystore, alias, store_pass, key_pass = signing_credentials(work)
        build_environment = dict(os.environ, WATERMARK_ANDROID_STORE_PASS=store_pass,
                                 WATERMARK_ANDROID_KEY_PASS=key_pass)
        build_environment.pop("WATERMARK_ANDROID_KEYSTORE_BASE64", None)
        subprocess.run([
            "dotnet", "publish", "Watermark.Avalonia.Mobile/Watermark.Avalonia.Mobile.csproj",
            "-f", "net10.0-android", "-p:WatermarkMobilePlatform=android", "-c", "Release",
            "-r", "android-arm64", "-m:1", "-o", work / "publish", "-p:AndroidKeyStore=true",
            f"-p:AndroidSdkDirectory={sdk}", f"-p:AndroidSigningKeyStore={keystore}",
            f"-p:AndroidSigningKeyAlias={alias}", "-p:AndroidSigningStorePass=env:WATERMARK_ANDROID_STORE_PASS",
            "-p:AndroidSigningKeyPass=env:WATERMARK_ANDROID_KEY_PASS",
        ], cwd=ROOT, env=build_environment, check=True)
        apk = work / "publish" / APK
        verify(apk, tools, work / REPORT)
        args.output.mkdir(parents=True, exist_ok=True)
        shutil.copy2(apk, args.output / APK)
        shutil.copy2(work / REPORT, args.output / REPORT)
        print(f"APK: {args.output / APK}")


if __name__ == "__main__":
    try:
        main()
    except (RuntimeError, subprocess.CalledProcessError) as error:
        sys.exit(str(error))
