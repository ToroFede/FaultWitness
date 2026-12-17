"""Run with python3 scripts/validation/portable-smoke.py on Linux or macOS.

Requires a native .NET 10 SDK, Python 3.9+ and a desktop session (or xvfb-run
and xauth on Linux). Use a disposable runner. No live scan, report upload,
system configuration, or installed copy of FaultWitness is needed.
"""

import json
import os
from pathlib import Path
import platform
import shutil
import signal
import subprocess
import tempfile
import xml.etree.ElementTree as ET


ROOT = Path(__file__).resolve().parents[2]


def native_rid():
    system = {"Linux": "linux", "Darwin": "osx"}.get(platform.system())
    cpu = {"x86_64": "x64", "arm64": "arm64", "aarch64": "arm64"}.get(platform.machine())
    if not system or not cpu:
        raise SystemExit("Expected Linux or macOS on x64 or arm64.")
    return f"{system}-{cpu}"


def synthetic_records():
    # NormalizedEvent wire values 0 = EventLog, 2 = Medium.
    common = dict(SourceType=0, Severity=2, ProcessId=403, EventVersion=None,
                  Module=None, Device=None, RawData=None)
    return [
        dict(common, Id="6819b097-af16-4187-a8c0-682113572303", Platform="Linux",
             TimestampUtc="2026-11-16T20:00:00Z", Channel="journal", Provider="systemd-coredump",
             EventId=11, Process="SyntheticQuarry", SourceReference="synthetic/journal",
             Fields={"ExceptionCode": "11", "MessageId": "fc2e22bc6ee647b6b90729ab34a250b1"}),
        dict(common, Id="811913c6-edf1-4486-bccc-c704a473e8c5", Platform="macOS",
             TimestampUtc="2026-11-16T20:02:00Z", Channel="DiagnosticReports",
             Provider="com.apple.DiagnosticReports", EventId=309, Process="SyntheticOrchard",
             SourceReference="synthetic/ips", Fields={"ExceptionCode": "EXC_BAD_ACCESS", "Format": "ips"}),
    ]


def build(work, rid):
    app = ROOT / "src/FaultWitness.App"
    if not any(b"--review-smoke" in source.read_bytes()
               for source in app.rglob("*.cs") if "obj" not in source.parts and "bin" not in source.parts):
        raise RuntimeError("This checkout lacks the isolated review entry point. Refusing normal startup.")
    artifacts = work / "artifacts"
    results = work / "tests"
    publish = work / "publish"
    targets = work / "IsolatedRestore.targets"
    targets.write_text(
        "<Project><PropertyGroup><NuGetLockFilePath>$(MSBuildProjectExtensionsPath)portable.lock.json"
        "</NuGetLockFilePath><RestorePackagesWithLockFile>true</RestorePackagesWithLockFile>"
        "</PropertyGroup></Project>", encoding="utf-8")
    options = ["-c", "Release", "--artifacts-path", str(artifacts),
               f"-p:CustomAfterMicrosoftCommonTargets={targets}"]
    subprocess.run(["dotnet", "test", "tests/FaultWitness.Rules.Tests", *options,
                    "--filter", "FullyQualifiedName~PortableCrashTests",
                    "--results-directory", str(results), "--logger", "trx;LogFileName=portable.trx"],
                   check=True, cwd=ROOT, timeout=600)
    counters = ET.parse(results / "portable.trx").find(".//{*}Counters")
    if counters is None or int(counters.get("passed", 0)) < 12 or counters.get("passed") != counters.get("total"):
        raise RuntimeError("The complete set of portable synthetic checks did not pass.")
    subprocess.run(["dotnet", "publish", "src/FaultWitness.App", *options, "-r", rid,
                    "--self-contained", "true", "-o", str(publish)], check=True, cwd=ROOT, timeout=600)
    if any((publish / entry).exists() for entry in ("helper", "FaultWitness.Platform.Windows.dll")):
        raise RuntimeError("Unexpected Windows payload.")
    runtime = "libcoreclr.dylib" if rid.startswith("osx-") else "libcoreclr.so"
    if not (publish / runtime).is_file() or not os.access(publish / "FaultWitness", os.X_OK):
        raise RuntimeError("Missing executable or self-contained runtime.")
    return publish / "FaultWitness"


def smoke(work, executable, rid):
    profile = work / "profile"
    home = work / "home"
    for folder in (profile, home, home / "config", home / "share", home / "cache", home / "tmp"):
        folder.mkdir(mode=0o700)
    fixture = work / "events.json"
    records = synthetic_records()
    fixture.write_text(json.dumps(records), encoding="utf-8")
    report = profile / "review.md"
    if any(profile.iterdir()):
        raise RuntimeError("Expected a fresh profile.")
    # Keep only GUI and locale variables. No inherited CI credentials or .NET startup hooks.
    env = {k: os.environ[k] for k in ("PATH", "LANG", "LC_ALL", "DISPLAY", "XAUTHORITY",
                                       "XDG_RUNTIME_DIR", "WAYLAND_DISPLAY") if k in os.environ}
    env.update(HOME=str(home), TMPDIR=str(home / "tmp"), XDG_CONFIG_HOME=str(home / "config"),
               XDG_DATA_HOME=str(home / "share"), XDG_CACHE_HOME=str(home / "cache"),
               FAULTWITNESS_DATA_DIRECTORY=str(profile), DOTNET_MULTILEVEL_LOOKUP="0")
    command = [str(executable), "--review-smoke", str(fixture), str(report)]
    backend = "macOS desktop"
    if rid.startswith("linux-"):
        if env.get("DISPLAY"):
            backend = "existing DISPLAY"
        elif shutil.which("xvfb-run") and shutil.which("xauth"):
            backend = "Xvfb"
            command = ["xvfb-run", "-a", "-s", "-screen 0 1440x900x24", *command]
        else:
            raise RuntimeError("Linux requires DISPLAY or xvfb-run with xauth.")
    with subprocess.Popen(command, cwd=home, env=env, start_new_session=True,
                          stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL) as child:
        try:
            status = child.wait(timeout=90)
        except subprocess.TimeoutExpired:
            os.killpg(child.pid, signal.SIGKILL)
            raise RuntimeError("The review application did not close in 90 seconds.") from None
    if status != 0 or report.is_symlink() or not report.is_file() or not 0 < report.stat().st_size <= 1024 * 1024:
        raise RuntimeError(f"Unexpected exit ({status}) or missing review report.")
    text = report.read_text(encoding="utf-8-sig")
    if any(f"#{item['EventId']}" not in text for item in records):
        raise RuntimeError("Missing synthetic event types in Markdown.")
    if any(item[field] in text for item in records for field in ("Process", "Id", "TimestampUtc", "SourceReference")):
        raise RuntimeError("Private record fields in the default summary.")
    print(f"{rid} ({backend}) passed startup, import of both sources, Markdown export and clean exit.")


if __name__ == "__main__":
    os.umask(0o077)
    target = native_rid()
    # Resolve /var and /tmp aliases before the application rejects symlinked input paths.
    with tempfile.TemporaryDirectory(prefix="fw-native-") as directory:
        root = Path(directory).resolve(strict=True)
        smoke(root, build(root, target), target)
