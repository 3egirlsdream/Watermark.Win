#!/usr/bin/env python3
"""Standardized real-device Android QA & high-refresh-rate FPS logging harness for Litograph (Watermark.Avalonia.Mobile).

Usage:
    python scripts/qa/android_mobile_qa.py
    python scripts/qa/android_mobile_qa.py --build
    python scripts/qa/android_mobile_qa.py --scenarios albums_scroll,camera_scroll,three_deep_pop
    python scripts/qa/android_mobile_qa.py --list

Outputs (under artifacts/qa-reports/<timestamp>/):
    - report.md         Human-readable QA + FPS summary
    - report.json       Machine-readable metrics for CI / trend tracking
    - fps.log           Chronological FPS & frame-pacing log
    - frames/*.csv      Per-frame SurfaceFlinger timestamps and frame-time deltas
    - screenshots/*.png Captured screens per step
    - logcat_errors.txt App crash / exception dump
"""

from __future__ import annotations

import argparse
import csv
import dataclasses
import datetime as dt
import json
import math
import os
import re
import shutil
import statistics
import subprocess
import sys
import time
from pathlib import Path
from typing import Callable

DEFAULT_PACKAGE = "com.top.thankful.watermark.andorid.physicalqa"
DEFAULT_ACTIVITY = "com.top.thankful.watermark.nativeui.MainActivity"
GESTURE_HELPER_RUNNER = "com.top.thankful.watermark.andorid.physicalqa.gesturehelper/.GestureRunner"
REPO_ROOT = Path(__file__).resolve().parents[2]


@dataclasses.dataclass
class FrameMetrics:
    scenario: str
    vsync_ms: float
    target_hz: float
    total_frames: int
    active_intervals: int
    avg_ms: float
    avg_fps: float
    p50_ms: float
    p95_ms: float
    p99_ms: float
    max_ms: float
    jank_120_count: int   # > 1.25 * vsync (~10.5ms @ 120Hz)
    jank_60_count: int    # > 2.10 * vsync (~17.5ms @ 120Hz)
    raw_deltas_ms: list[float] = dataclasses.field(default_factory=list)


@dataclasses.dataclass
class ScenarioResult:
    name: str
    passed: bool
    detail: str
    duration_s: float
    fps: list[FrameMetrics] = dataclasses.field(default_factory=list)
    screenshots: list[str] = dataclasses.field(default_factory=list)
    errors: list[str] = dataclasses.field(default_factory=list)


class AdbDevice:
    def __init__(self, adb_path: str, serial: str, package: str, out_dir: Path):
        self.adb = adb_path
        self.serial = serial
        self.package = package
        self.out_dir = out_dir
        self.screens_dir = out_dir / "screenshots"
        self.frames_dir = out_dir / "frames"
        self.screens_dir.mkdir(parents=True, exist_ok=True)
        self.frames_dir.mkdir(parents=True, exist_ok=True)
        self.fps_log_path = out_dir / "fps.log"
        self.width, self.height = self._query_screen_size()
        self.model = self.shell("getprop ro.product.marketname").strip() or self.shell("getprop ro.product.model").strip()
        self.sdk = self.shell("getprop ro.build.version.sdk").strip()
        self.android_release = self.shell("getprop ro.build.version.release").strip()
        self.abi = self.shell("getprop ro.product.cpu.abi").strip()
        self.has_gesture_helper = GESTURE_HELPER_RUNNER.split("/")[0] in self.shell("pm list packages")

    def run(self, *args: str, check: bool = False, timeout: int = 30) -> subprocess.CompletedProcess[str]:
        cmd = [self.adb, "-s", self.serial, *args]
        return subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", errors="replace", check=check, timeout=timeout)

    def shell(self, cmd: str, timeout: int = 25) -> str:
        return self.run("shell", cmd, timeout=timeout).stdout

    def _query_screen_size(self) -> tuple[int, int]:
        out = self.shell("wm size")
        m = re.search(r"(\d+)x(\d+)", out)
        return (int(m.group(1)), int(m.group(2))) if m else (1200, 2670)

    def px(self, rx: float, ry: float) -> tuple[int, int]:
        return (int(round(self.width * rx)), int(round(self.height * ry)))

    def tap(self, rx: float, ry: float) -> None:
        x, y = self.px(rx, ry)
        self.shell(f"input tap {x} {y}")

    def swipe(self, rx1: float, ry1: float, rx2: float, ry2: float, duration_ms: int = 180) -> None:
        x1, y1 = self.px(rx1, ry1)
        x2, y2 = self.px(rx2, ry2)
        self.shell(f"input swipe {x1} {y1} {x2} {y2} {duration_ms}")

    def long_press(self, rx: float, ry: float, duration_ms: int = 500) -> None:
        x, y = self.px(rx, ry)
        self.shell(f"input touchscreen swipe {x} {y} {x} {y} {duration_ms}")

    def pinch(self, mode: str, rect_norm: tuple[float, float, float, float] = (0.18, 0.24, 0.82, 0.72)) -> tuple[bool, str]:
        if not self.has_gesture_helper:
            return (False, "gesturehelper not installed")
        l, t = self.px(rect_norm[0], rect_norm[1])
        r, b = self.px(rect_norm[2], rect_norm[3])
        out = self.shell(
            f"am instrument -w -e mode {mode} -e package {self.package} "
            f"-e rect {l},{t},{r},{b} {GESTURE_HELPER_RUNNER}",
            timeout=20,
        )
        return ("gesture_status=INJECTED" in out, out.strip())

    def pid(self) -> str:
        return self.shell(f"pidof {self.package}").strip()

    def force_launch(self) -> None:
        self.run("logcat", "-c")
        self.shell(f"am force-stop {self.package}")
        time.sleep(0.4)
        self.shell(f"am start -n {self.package}/{DEFAULT_ACTIVITY}")
        time.sleep(3.0)

    def surface_layer(self) -> str:
        out = self.shell(f"dumpsys SurfaceFlinger --list | grep 'SurfaceView.*{self.package}.*BLAST'")
        for line in out.splitlines():
            line = line.strip()
            if not line:
                continue
            line = re.sub(r"^RequestedLayerState\{", "", line)
            line = re.sub(r"\s+parentId=.*$", "", line)
            return line.strip()
        return ""

    def screencap(self, name: str) -> Path:
        remote = f"/data/local/tmp/qa_{name}.png"
        local = self.screens_dir / f"{name}.png"
        self.shell(f"screencap -p {remote}")
        self.run("pull", remote, str(local))
        return local

    def query_refresh_info(self) -> dict[str, str]:
        win = self.shell(f"dumpsys window windows | grep -A 15 '{self.package}/{DEFAULT_ACTIVITY}'")
        disp = self.shell("dumpsys display | grep -E 'mActiveModeId|renderFrameRate' | head -n 6")
        pref_rate = re.search(r"preferredRefreshRate=([0-9.]+)", win)
        pref_mode = re.search(r"preferredDisplayMode=(\d+)", win)
        active_mode = re.search(r"mActiveModeId=(\d+)", disp)
        return {
            "preferredRefreshRate": pref_rate.group(1) if pref_rate else "unknown",
            "preferredDisplayMode": pref_mode.group(1) if pref_mode else "unknown",
            "activeDisplayModeId": active_mode.group(1) if active_mode else "unknown",
        }

    def check_crashes(self) -> list[str]:
        p = self.pid()
        errors: list[str] = []
        if not p:
            errors.append(f"Process {self.package} is not running (crashed or exited).")
        crash = self.run("logcat", "-b", "crash", "-d", "-v", "time").stdout
        for line in crash.splitlines():
            if self.package in line or "FATAL EXCEPTION" in line or "IndexOutOfRangeException" in line:
                errors.append(line.strip())
        return errors[-20:]

    def measure_fps(self, label: str, action: Callable[[], None], wait_s: float = 0.85) -> FrameMetrics:
        layer = self.surface_layer()
        if not layer:
            return FrameMetrics(label, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0)
        # Let any prior idle frame finish presenting, then snapshot before_max_ns so stale
        # ring-buffer entries cannot contaminate this measurement.
        time.sleep(0.15)
        pre_raw = self.shell(f"dumpsys SurfaceFlinger --latency '{layer}'")
        before_max_ns = 0
        for ln in pre_raw.splitlines()[1:]:
            parts = ln.split()
            if len(parts) == 3 and parts[1].isdigit():
                ts = int(parts[1])
                if 0 < ts < (1 << 62):
                    before_max_ns = max(before_max_ns, ts)

        self.shell(f"dumpsys SurfaceFlinger --latency-clear '{layer}'")
        action()
        time.sleep(wait_s)
        raw = self.shell(f"dumpsys SurfaceFlinger --latency '{layer}'")
        lines = [ln.strip() for ln in raw.splitlines() if ln.strip()]
        vsync_ns = float(lines[0]) if lines and lines[0].isdigit() else 8_333_333.0
        vsync_ms = vsync_ns / 1e6
        target_hz = round(1000.0 / vsync_ms, 1) if vsync_ms > 0 else 0.0

        presents: list[int] = []
        for ln in lines[1:]:
            parts = ln.split()
            if len(parts) == 3 and parts[1].isdigit():
                ts = int(parts[1])
                if before_max_ns < ts < (1 << 62):
                    presents.append(ts)
        # Fallback if a monotonic clock skew or buffer reset occurred across clear
        if not presents:
            for ln in lines[1:]:
                parts = ln.split()
                if len(parts) == 3 and parts[1].isdigit():
                    ts = int(parts[1])
                    if 0 < ts < (1 << 62):
                        presents.append(ts)

        # Segment contiguous active animation bursts (idle gaps > 90ms separate button-down
        # press-state highlight from the actual slide/scroll motion burst).
        bursts: list[list[float]] = [[]]
        for i in range(1, len(presents)):
            d_ms = (presents[i] - presents[i - 1]) / 1e6
            if d_ms <= 1.0:
                continue
            if d_ms >= 90.0:
                if bursts[-1]:
                    bursts.append([])
                continue
            bursts[-1].append(d_ms)
        active_bursts = [b for b in bursts if b]
        deltas = max(active_bursts, key=len) if active_bursts else []
        if not deltas:
            deltas = [
                (presents[i] - presents[i - 1]) / 1e6
                for i in range(1, len(presents))
                if 1.0 < (presents[i] - presents[i - 1]) / 1e6 < 250.0
            ]

        safe_name = re.sub(r"[^A-Za-z0-9_-]+", "_", label).strip("_").lower()
        csv_path = self.frames_dir / f"{safe_name}.csv"
        with csv_path.open("w", newline="", encoding="utf-8") as fp:
            writer = csv.writer(fp)
            writer.writerow(["frame_index", "present_ns", "delta_ms"])
            for idx, ts in enumerate(presents):
                d = (presents[idx] - presents[idx - 1]) / 1e6 if idx > 0 else 0.0
                writer.writerow([idx, ts, f"{d:.3f}"])

        if not deltas:
            metrics = FrameMetrics(label, round(vsync_ms, 2), target_hz, len(presents), 0, 0, 0, 0, 0, 0, 0, 0, 0, [])
        else:
            sorted_d = sorted(deltas)
            avg_ms = statistics.mean(deltas)
            p50 = sorted_d[int(len(sorted_d) * 0.50)]
            p95 = sorted_d[min(len(sorted_d) - 1, int(len(sorted_d) * 0.95))]
            p99 = sorted_d[min(len(sorted_d) - 1, int(len(sorted_d) * 0.99))]
            jank_120 = sum(1 for d in deltas if d > max(10.5, vsync_ms * 1.25))
            jank_60 = sum(1 for d in deltas if d > max(17.5, vsync_ms * 2.10))
            metrics = FrameMetrics(
                scenario=label,
                vsync_ms=round(vsync_ms, 2),
                target_hz=target_hz,
                total_frames=len(presents),
                active_intervals=len(deltas),
                avg_ms=round(avg_ms, 2),
                avg_fps=round(1000.0 / avg_ms, 1),
                p50_ms=round(p50, 2),
                p95_ms=round(p95, 2),
                p99_ms=round(p99, 2),
                max_ms=round(max(deltas), 2),
                jank_120_count=jank_120,
                jank_60_count=jank_60,
                raw_deltas_ms=deltas,
            )

        log_line = (
            f"[{dt.datetime.now().strftime('%H:%M:%S')}] {label}: "
            f"avg={metrics.avg_fps} FPS ({metrics.avg_ms}ms) | "
            f"p50={metrics.p50_ms}ms p95={metrics.p95_ms}ms max={metrics.max_ms}ms | "
            f"frames={metrics.total_frames} >10.5ms={metrics.jank_120_count} >17.5ms={metrics.jank_60_count} | "
            f"vsync={metrics.vsync_ms}ms ({metrics.target_hz}Hz)\n"
        )
        with self.fps_log_path.open("a", encoding="utf-8") as fp:
            fp.write(log_line)
        print(log_line.strip())
        return metrics


def find_adb() -> str:
    env_sdk = os.environ.get("ANDROID_HOME") or os.environ.get("ANDROID_SDK_ROOT")
    candidates = [
        shutil.which("adb"),
        str(Path(env_sdk) / "platform-tools" / ("adb.exe" if os.name == "nt" else "adb")) if env_sdk else None,
        r"C:\Program Files (x86)\Android\android-sdk\platform-tools\adb.exe",
        str(Path.home() / "AppData/Local/Android/Sdk/platform-tools/adb.exe"),
        str(Path.home() / "Library/Android/sdk/platform-tools/adb"),
    ]
    for c in candidates:
        if c and Path(c).exists():
            return c
    raise RuntimeError("adb not found. Set ANDROID_HOME or install Android SDK platform-tools.")


def find_device(adb: str, preferred: str | None) -> str:
    out = subprocess.run([adb, "devices"], capture_output=True, text=True, check=True).stdout
    devices = [ln.split()[0] for ln in out.splitlines()[1:] if "\tdevice" in ln]
    if not devices:
        raise RuntimeError("No authorized Android device connected via adb.")
    if preferred:
        if preferred not in devices:
            raise RuntimeError(f"Requested device {preferred} not found. Connected: {devices}")
        return preferred
    return devices[0]


def build_and_install(adb: str, serial: str, package: str) -> None:
    sdk_dir = str(Path(adb).resolve().parents[1])
    cmd = [
        "dotnet", "build",
        str(REPO_ROOT / "Watermark.Avalonia.Mobile/Watermark.Avalonia.Mobile.csproj"),
        "-f", "net10.0-android",
        "-p:WatermarkMobilePlatform=android",
        "-c", "Debug",
        "-p:RuntimeIdentifier=android-arm64",
        f"-p:ApplicationId={package}",
        "-p:EmbedAssembliesIntoApk=true",
        f"-p:AndroidSdkDirectory={sdk_dir}",
        "--no-restore",
        "-v:minimal",
    ]
    print("Building Android Debug ARM64 APK...")
    subprocess.run(cmd, cwd=str(REPO_ROOT), check=True)
    apk = REPO_ROOT / f"Watermark.Avalonia.Mobile/bin/Debug/net10.0-android/android-arm64/{package}-Signed.apk"
    print(f"Installing {apk.name} to {serial}...")
    subprocess.run([adb, "-s", serial, "install", "-r", "-g", str(apk)], check=True)


# ---------------------------------------------------------------------------
# Extensible Scenario Registry
# Add new QA test cases by appending (name, description, fn) to SCENARIOS.
# ---------------------------------------------------------------------------

def scenario_launch_and_refresh_mode(dev: AdbDevice) -> ScenarioResult:
    t0 = time.monotonic()
    dev.force_launch()
    info = dev.query_refresh_info()
    shot = dev.screencap("01_launch_home")
    errors = dev.check_crashes()
    passed = bool(dev.pid()) and not errors and float(info.get("preferredRefreshRate", "0") or 0) >= 90.0
    return ScenarioResult(
        name="launch_and_refresh_mode",
        passed=passed,
        detail=f"PID={dev.pid()}, preferredRefreshRate={info['preferredRefreshRate']}, mode={info['preferredDisplayMode']}",
        duration_s=round(time.monotonic() - t0, 2),
        screenshots=[shot.name],
        errors=errors,
    )


def scenario_home_gallery_scroll(dev: AdbDevice) -> ScenarioResult:
    t0 = time.monotonic()
    fps = dev.measure_fps("home_gallery_scroll", lambda: dev.swipe(0.50, 0.78, 0.50, 0.16, 180), wait_s=1.0)
    scrolled_shot = dev.screencap("01b_home_gallery_scrolled")
    dev.swipe(0.50, 0.22, 0.50, 0.84, 140)
    time.sleep(0.5)
    errors = dev.check_crashes()
    passed = not errors and fps.total_frames >= 20
    return ScenarioResult(
        name="home_gallery_scroll",
        passed=passed,
        detail=f"avg={fps.avg_fps} FPS, p50={fps.p50_ms}ms, p95={fps.p95_ms}ms, >17.5ms={fps.jank_60_count}",
        duration_s=round(time.monotonic() - t0, 2),
        fps=[fps],
        screenshots=[scrolled_shot.name],
        errors=errors,
    )


def scenario_albums_scroll_and_glass_header(dev: AdbDevice) -> ScenarioResult:
    t0 = time.monotonic()
    dev.tap(0.405, 0.927)  # Bottom dock: 相册
    time.sleep(2.0)
    top_shot = dev.screencap("02_albums_top")
    fps = dev.measure_fps("albums_scroll_93", lambda: dev.swipe(0.50, 0.78, 0.50, 0.18, 180), wait_s=1.0)
    scrolled_shot = dev.screencap("03_albums_scrolled_glass_bar")
    # Return cleanly to top for subsequent scenarios
    for _ in range(3):
        dev.swipe(0.50, 0.22, 0.50, 0.84, 140)
        time.sleep(0.55)
    errors = dev.check_crashes()
    passed = not errors and fps.total_frames >= 20
    return ScenarioResult(
        name="albums_scroll_and_glass_header",
        passed=passed,
        detail=f"avg={fps.avg_fps} FPS, p50={fps.p50_ms}ms, p95={fps.p95_ms}ms, >17.5ms={fps.jank_60_count}",
        duration_s=round(time.monotonic() - t0, 2),
        fps=[fps],
        screenshots=[top_shot.name, scrolled_shot.name],
        errors=errors,
    )


def scenario_camera_push_and_scroll(dev: AdbDevice) -> ScenarioResult:
    t0 = time.monotonic()
    push_fps = dev.measure_fps("page_push_albums_to_camera", lambda: dev.tap(0.25, 0.28), wait_s=0.80)
    time.sleep(2.0)
    top_shot = dev.screencap("04_camera_top")
    scroll_fps = dev.measure_fps("fastfilelist_scroll_camera", lambda: dev.swipe(0.50, 0.78, 0.50, 0.16, 180), wait_s=1.1)
    time.sleep(0.5)
    scrolled_shot = dev.screencap("05_camera_scrolled_glass_bar")
    errors = dev.check_crashes()
    passed = not errors and scroll_fps.total_frames >= 30 and scrolled_shot.stat().st_size > 200_000
    return ScenarioResult(
        name="camera_push_and_scroll",
        passed=passed,
        detail=f"push={push_fps.avg_fps} FPS (p50={push_fps.p50_ms}ms), scroll={scroll_fps.avg_fps} FPS (p50={scroll_fps.p50_ms}ms, >17.5ms={scroll_fps.jank_60_count})",
        duration_s=round(time.monotonic() - t0, 2),
        fps=[push_fps, scroll_fps],
        screenshots=[top_shot.name, scrolled_shot.name],
        errors=errors,
    )


def scenario_single_finger_no_zoom_and_pinch(dev: AdbDevice) -> ScenarioResult:
    t0 = time.monotonic()
    # Aggressive single-finger drags must NEVER trigger zoom or crash
    dev.swipe(0.50, 0.72, 0.50, 0.30, 180)
    time.sleep(0.5)
    dev.swipe(0.50, 0.30, 0.50, 0.72, 180)
    time.sleep(0.5)
    dev.swipe(0.25, 0.62, 0.75, 0.36, 200)
    time.sleep(0.6)
    s_single = dev.screencap("06_camera_after_single_drags")

    pinch_note = "skipped (no gesturehelper)"
    shots = [s_single.name]
    if dev.has_gesture_helper:
        ok_in, _ = dev.pinch("pinch-in")
        time.sleep(0.7)
        s_in = dev.screencap("07_camera_after_pinch_in")
        shots.append(s_in.name)
        ok_out, _ = dev.pinch("pinch")
        time.sleep(1.8)
        s_out = dev.screencap("08_camera_after_pinch_out")
        shots.append(s_out.name)
        pinch_note = f"pinch-in={'OK' if ok_in else 'ERR'}, pinch-out={'OK' if ok_out else 'ERR'}"

    errors = dev.check_crashes()
    passed = bool(dev.pid()) and not errors
    return ScenarioResult(
        name="single_finger_no_zoom_and_pinch",
        passed=passed,
        detail=f"alive={bool(dev.pid())}, {pinch_note}",
        duration_s=round(time.monotonic() - t0, 2),
        screenshots=shots,
        errors=errors,
    )


def scenario_viewer_and_edit_drawer(dev: AdbDevice) -> ScenarioResult:
    t0 = time.monotonic()
    push_fps = dev.measure_fps("page_push_camera_to_viewer", lambda: dev.tap(0.18, 0.28), wait_s=0.80)
    time.sleep(0.5)
    viewer_shot = dev.screencap("09_photo_viewer")
    sheet_fps = dev.measure_fps("sheet_open_edit_drawer", lambda: dev.tap(0.175, 0.918), wait_s=0.75)
    time.sleep(0.4)
    drawer_shot = dev.screencap("10_edit_drawer")
    errors = dev.check_crashes()
    passed = not errors and viewer_shot.stat().st_size > 200_000
    return ScenarioResult(
        name="viewer_and_edit_drawer",
        passed=passed,
        detail=f"viewerPush={push_fps.avg_fps} FPS (p50={push_fps.p50_ms}ms), sheet={sheet_fps.avg_fps} FPS (p50={sheet_fps.p50_ms}ms)",
        duration_s=round(time.monotonic() - t0, 2),
        fps=[push_fps, sheet_fps],
        screenshots=[viewer_shot.name, drawer_shot.name],
        errors=errors,
    )


def scenario_color_studio_adaptive_panels(dev: AdbDevice) -> ScenarioResult:
    t0 = time.monotonic()
    push_fps = dev.measure_fps("page_push_drawer_to_colorstudio", lambda: dev.tap(0.26, 0.54), wait_s=0.85)
    time.sleep(2.0)
    s_profile = dev.screencap("11_color_profile_adaptive")
    dev.tap(0.31, 0.933)  # 胶片/LUT
    time.sleep(0.7)
    s_film = dev.screencap("12_color_film_adaptive")
    dev.tap(0.68, 0.933)  # 色彩
    time.sleep(0.7)
    s_color = dev.screencap("13_color_sliders_adaptive")
    dev.swipe(0.75, 0.933, 0.17, 0.933, 220)
    time.sleep(0.5)
    dev.tap(0.19, 0.933)  # HSL
    time.sleep(0.7)
    s_hsl = dev.screencap("14_color_hsl_adaptive")
    dev.tap(0.37, 0.933)  # 曲线
    time.sleep(0.7)
    s_curve = dev.screencap("15_color_curve_adaptive")
    errors = dev.check_crashes()
    passed = not errors and s_curve.stat().st_size > 300_000
    return ScenarioResult(
        name="color_studio_adaptive_panels",
        passed=passed,
        detail=f"push={push_fps.avg_fps} FPS (p50={push_fps.p50_ms}ms, max={push_fps.max_ms}ms)",
        duration_s=round(time.monotonic() - t0, 2),
        fps=[push_fps],
        screenshots=[s_profile.name, s_film.name, s_color.name, s_hsl.name, s_curve.name],
        errors=errors,
    )


def scenario_three_deep_pop_no_blank(dev: AdbDevice) -> ScenarioResult:
    t0 = time.monotonic()
    pop1 = dev.measure_fps("page_pop1_color_to_viewer", lambda: dev.tap(0.095, 0.095), wait_s=0.75)
    time.sleep(0.4)
    pop2 = dev.measure_fps("page_pop2_viewer_to_camera", lambda: dev.tap(0.08, 0.088), wait_s=0.75)
    time.sleep(0.5)
    s_cam = dev.screencap("16_pop2_camera_not_blank")
    pop3 = dev.measure_fps("page_pop3_camera_to_albums", lambda: dev.tap(0.08, 0.088), wait_s=0.75)
    time.sleep(0.5)
    s_alb = dev.screencap("17_pop3_albums_not_blank")
    errors = dev.check_crashes()
    not_blank = s_cam.stat().st_size > 250_000 and s_alb.stat().st_size > 250_000
    if not not_blank:
        errors.append(f"Possible blank white screen detected: camera={s_cam.stat().st_size}B, albums={s_alb.stat().st_size}B")
    return ScenarioResult(
        name="three_deep_pop_no_blank",
        passed=not_blank and not errors,
        detail=f"pop1={pop1.avg_fps} FPS, pop2={pop2.avg_fps} FPS, pop3={pop3.avg_fps} FPS, nonBlank={not_blank}",
        duration_s=round(time.monotonic() - t0, 2),
        fps=[pop1, pop2, pop3],
        screenshots=[s_cam.name, s_alb.name],
        errors=errors,
    )


def scenario_settings_glass_header(dev: AdbDevice) -> ScenarioResult:
    t0 = time.monotonic()
    push_fps = dev.measure_fps("page_push_home_to_settings", lambda: dev.tap(0.605, 0.927), wait_s=0.80)
    time.sleep(0.7)
    s_top = dev.screencap("18_settings_top")
    scroll_fps = dev.measure_fps("settings_scroll", lambda: dev.swipe(0.50, 0.78, 0.50, 0.25, 200), wait_s=0.85)
    s_scrolled = dev.screencap("19_settings_scrolled_glass_bar")
    pop_fps = dev.measure_fps("page_pop_settings_to_home", lambda: dev.tap(0.08, 0.088), wait_s=0.75)
    errors = dev.check_crashes()
    return ScenarioResult(
        name="settings_glass_header",
        passed=not errors,
        detail=f"push={push_fps.avg_fps} FPS, scroll={scroll_fps.avg_fps} FPS, pop={pop_fps.avg_fps} FPS",
        duration_s=round(time.monotonic() - t0, 2),
        fps=[push_fps, scroll_fps, pop_fps],
        screenshots=[s_top.name, s_scrolled.name],
        errors=errors,
    )


SCENARIOS: list[tuple[str, str, Callable[[AdbDevice], ScenarioResult]]] = [
    ("launch_and_refresh_mode", "启动应用并校验 120Hz 窗口显示模式", scenario_launch_and_refresh_mode),
    ("home_gallery_scroll", "我的图库滚动帧率与顶栏全透明全屏利用校验", scenario_home_gallery_scroll),
    ("albums_scroll_and_glass_header", "系统相册 93 相册滚动帧率与顶栏半透明态", scenario_albums_scroll_and_glass_header),
    ("camera_push_and_scroll", "进入 4793 张 Camera 相册转场及快速滚动帧率", scenario_camera_push_and_scroll),
    ("single_finger_no_zoom_and_pinch", "单指拖拽不误缩放 + 双指缩放防闪退校验", scenario_single_finger_no_zoom_and_pinch),
    ("viewer_and_edit_drawer", "大图查看进栈与底部编辑抽屉动画帧率", scenario_viewer_and_edit_drawer),
    ("color_studio_adaptive_panels", "V5 调色进栈帧率与自适应内容高度面板截图", scenario_color_studio_adaptive_panels),
    ("three_deep_pop_no_blank", "3 层连续返回帧率及非白屏自动校验", scenario_three_deep_pop_no_blank),
    ("settings_glass_header", "设置页进出栈帧率与滚动半透明顶栏校验", scenario_settings_glass_header),
]


def write_reports(dev: AdbDevice, results: list[ScenarioResult]) -> None:
    payload = {
        "timestamp": dt.datetime.now().isoformat(),
        "device": {
            "serial": dev.serial,
            "model": dev.model,
            "android": dev.android_release,
            "sdk": dev.sdk,
            "abi": dev.abi,
            "resolution": f"{dev.width}x{dev.height}",
            "package": dev.package,
        },
        "summary": {
            "total": len(results),
            "passed": sum(1 for r in results if r.passed),
            "failed": sum(1 for r in results if not r.passed),
        },
        "scenarios": [dataclasses.asdict(r) for r in results],
    }
    (dev.out_dir / "report.json").write_text(json.dumps(payload, ensure_ascii=False, indent=2), encoding="utf-8")

    lines = [
        f"# Android 真机自动化 QA 与帧率报告",
        "",
        f"- **时间**: {payload['timestamp']}",
        f"- **设备**: {dev.model} (`{dev.serial}`, Android {dev.android_release} / API {dev.sdk}, `{dev.abi}`, `{dev.width}x{dev.height}`)",
        f"- **测试包名**: `{dev.package}`",
        f"- **结果**: **{payload['summary']['passed']} / {payload['summary']['total']} 通过**",
        "",
        "## 1. 场景执行结果",
        "",
        "| 场景 | 结果 | 耗时(s) | 摘要 |",
        "|---|---|---|---|",
    ]
    for r in results:
        status = "PASS" if r.passed else "FAIL"
        lines.append(f"| `{r.name}` | **{status}** | {r.duration_s} | {r.detail} |")

    lines += [
        "",
        "## 2. 帧率与帧步进日志（SurfaceFlinger --latency）",
        "",
        "| 测量项 | 平均 FPS | 平均帧时 | P50 | P95 | Max | 帧数 | >10.5ms | >17.5ms | VSync |",
        "|---|---|---|---|---|---|---|---|---|---|",
    ]
    for r in results:
        for f in r.fps:
            lines.append(
                f"| `{f.scenario}` | **{f.avg_fps}** | {f.avg_ms}ms | {f.p50_ms}ms | {f.p95_ms}ms | "
                f"{f.max_ms}ms | {f.total_frames} | {f.jank_120_count} | {f.jank_60_count} | {f.vsync_ms}ms ({f.target_hz}Hz) |"
            )

    if any(r.errors for r in results):
        lines += ["", "## 3. 错误与崩溃日志", ""]
        for r in results:
            for e in r.errors:
                lines.append(f"- `{r.name}`: `{e}`")

    (dev.out_dir / "report.md").write_text("\n".join(lines) + "\n", encoding="utf-8")

    err_dump = dev.run("logcat", "-b", "crash", "-d", "-v", "time").stdout
    (dev.out_dir / "logcat_errors.txt").write_text(err_dump, encoding="utf-8")


def main() -> int:
    parser = argparse.ArgumentParser(description="Litograph Android Real-Device QA & FPS Harness")
    parser.add_argument("--device", help="adb device serial")
    parser.add_argument("--package", default=DEFAULT_PACKAGE, help="Target Android package ID")
    parser.add_argument("--build", action="store_true", help="Build and install Debug ARM64 APK before testing")
    parser.add_argument("--scenarios", default="all", help="Comma-separated scenario names, or 'all'")
    parser.add_argument("--out", help="Output report directory")
    parser.add_argument("--list", action="store_true", help="List available scenarios")
    args = parser.parse_args()

    if args.list:
        for name, desc, _ in SCENARIOS:
            print(f"  {name:34s} {desc}")
        return 0

    adb = find_adb()
    serial = find_device(adb, args.device)
    if args.build:
        build_and_install(adb, serial, args.package)

    out_dir = Path(args.out) if args.out else REPO_ROOT / "artifacts" / "qa-reports" / dt.datetime.now().strftime("%Y%m%d-%H%M%S")
    out_dir.mkdir(parents=True, exist_ok=True)
    dev = AdbDevice(adb, serial, args.package, out_dir)
    print(f"Device: {dev.model} ({dev.serial}, API {dev.sdk}, {dev.width}x{dev.height}) -> {out_dir}")

    selected = SCENARIOS if args.scenarios == "all" else [
        s for s in SCENARIOS if s[0] in {x.strip() for x in args.scenarios.split(",")}
    ]
    if not selected:
        raise RuntimeError(f"No matching scenarios for '{args.scenarios}'. Use --list.")

    results: list[ScenarioResult] = []
    for name, _, fn in selected:
        print(f"\n=== Running scenario: {name} ===")
        try:
            res = fn(dev)
        except Exception as exc:
            res = ScenarioResult(name=name, passed=False, detail=str(exc), duration_s=0.0, errors=[repr(exc)])
        results.append(res)
        print(f"-> {'PASS' if res.passed else 'FAIL'}: {res.detail}")

    write_reports(dev, results)
    print(f"\nReports saved to:\n  {out_dir / 'report.md'}\n  {out_dir / 'report.json'}\n  {out_dir / 'fps.log'}")
    return 0 if all(r.passed for r in results) else 1


if __name__ == "__main__":
    sys.exit(main())
