"""Verify and launch a trusted preview archive on a disposable native runner.

Run with Python 3.12+ after checking the archive against the official SHA256SUMS.
Requires a macOS GUI session or xvfb-run with Xvfb and xauth on Linux.
"""

import argparse
import hashlib
import json
import os
from pathlib import Path
import platform
import plistlib
import re
import shutil
import signal
import stat
import subprocess
import tarfile
import tempfile


VERSION = "1.0.0-public-preview.1"
BUNDLE = "FaultWitness.app"
RIDS = ("linux-x64", "linux-arm64", "osx-x64", "osx-arm64")


def check(condition, message):
    if not condition:
        raise ValueError(message)


def check_runner(rid):
    system = {"Linux": "linux", "Darwin": "osx"}.get(platform.system())
    arch = {"x86_64": "x64", "arm64": "arm64", "aarch64": "arm64"}.get(platform.machine())
    check(f"{system}-{arch}" == rid, f"Expected native {rid}, got {platform.uname().system} {platform.machine()}")
    if system == "osx":
        translated = subprocess.check_output(
            ["/usr/sbin/sysctl", "-in", "sysctl.proc_translated"], timeout=10, text=True)
        check(translated.strip() != "1", "Run on native hardware without Rosetta translation")
    else:
        check(os.environ.get("DISPLAY") and os.environ.get("XAUTHORITY"),
              "Start the test with xvfb-run on a disposable Linux runner")
        check(Path(os.environ["XAUTHORITY"]).is_file(), "Missing X11 authority file")
        import ctypes
        x11 = ctypes.CDLL("libX11.so.6")
        x11.XOpenDisplay.argtypes = [ctypes.c_char_p]
        x11.XOpenDisplay.restype = ctypes.c_void_p
        x11.XCloseDisplay.argtypes = [ctypes.c_void_p]
        display = x11.XOpenDisplay(None)
        check(display, "The runner could not connect to its Xvfb server")
        x11.XCloseDisplay(display)
        print("X11 display connection verified", flush=True)


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def extract(archive, work, rid, revision):
    name = f"FaultWitness-{VERSION}-{rid}"
    check(archive.is_absolute() and archive.name == name + ".tar.gz" and archive.is_file(),
          "Expected an absolute path to the release archive for this RID")
    root = work / name
    entry = f"{BUNDLE}/Contents/MacOS/FaultWitness" if rid.startswith("osx-") else "FaultWitness"
    executables = {entry, Path(entry).with_name("createdump").as_posix()}
    seen = set()
    total = 0
    hashes = {}
    with tarfile.open(archive, "r|gz") as source:
        for member in source:
            parts = member.name.split("/")
            check(len(parts) >= 2 and parts[0] == name and not {"", ".", ".."}.intersection(parts)
                  and "\\" not in member.name and ":" not in member.name, "Unsafe archive path")
            check(member.type in (tarfile.REGTYPE, tarfile.AREGTYPE) and not member.issparse()
                  and member.size >= 0, "Only regular files are expected")
            rel = "/".join(parts[1:])
            key = rel.casefold()
            check(key not in seen, "Duplicate archive path")
            seen.add(key)
            total += member.size
            check(len(seen) <= 4096 and total <= 1024**3, "Unexpected archive size")
            # .NET includes WindowsBase and other managed facades even on Unix.
            check("helper" not in key.split("/") and "elevatedhelper" not in key and
                  "faultwitness.platform.windows" not in key and not key.endswith(".exe"),
                  "Unexpected helper or Windows payload")
            mode = 0o755 if rel in executables else 0o644
            check(member.mode == mode, f"Wrong permissions for {rel}")
            target = root / rel
            target.parent.mkdir(parents=True, exist_ok=True)
            with source.extractfile(member) as data, target.open("xb") as output:
                shutil.copyfileobj(data, output)
            target.chmod(mode)
            info = target.stat()
            check(info.st_size == member.size and stat.S_IMODE(info.st_mode) == mode,
                  f"Extracted size or mode mismatch for {rel}")
            if rel != "manifest.json":
                with target.open("rb") as data:
                    hashes[rel] = hashlib.file_digest(data, "sha256").hexdigest()

    manifest = read_json(root / "manifest.json")
    check(manifest["version"] == VERSION and manifest["revision"] == revision and
          manifest["rid"] == rid and manifest["dirty"] is False and manifest["entryPoint"] == entry,
          "Manifest does not describe the expected clean revision and entry point")
    check(hashes == manifest["files"], "Manifest file list or SHA-256 mismatch")
    print(f"{rid} verified {len(seen)} files and modes at {revision}", flush=True)
    return root / entry


def check_host(executable, rid, revision):
    mac = rid.startswith("osx-")
    arm = rid.endswith("-arm64")
    app = executable.parent
    check(os.access(executable, os.X_OK), "The extracted apphost cannot execute")
    with executable.open("rb") as stream:
        header = stream.read(32)
    if mac:
        check(header[:4] == b"\xcf\xfa\xed\xfe" and
              int.from_bytes(header[4:8], "little") == (0x100000C if arm else 0x1000007),
              "Incorrect Mach-O apphost architecture")
        info = plistlib.loads((app.parent / "Info.plist").read_bytes())
        expected = {"CFBundleExecutable": "FaultWitness", "CFBundlePackageType": "APPL",
                    "CFBundleIdentifier": "io.github.torofede.FaultWitness",
                    "CFBundleVersion": VERSION.split("-")[0], "CFBundleShortVersionString": VERSION.split("-")[0],
                    "CFBundleIconFile": "FaultWitness.icns", "FaultWitnessVersion": f"{VERSION}+{revision}"}
        check(all(info.get(k) == v for k, v in expected.items()), "Unexpected macOS bundle metadata")
        check((app.parent / "Resources/FaultWitness.icns").read_bytes()[:4] == b"icns", "Invalid bundle icon")
    else:
        check(header[:6] == b"\x7fELF\x02\x01" and
              int.from_bytes(header[18:20], "little") == (183 if arm else 62),
              "Incorrect ELF apphost architecture")
    config = read_json(app / "FaultWitness.runtimeconfig.json")["runtimeOptions"]
    framework = config["includedFrameworks"][0]
    deps = read_json(app / "FaultWitness.deps.json")
    target = deps["runtimeTarget"]["name"]
    libraries = deps["targets"][target]
    check(target.endswith("/" + rid) and f"FaultWitness/{VERSION}" in libraries and
          framework["name"] == "Microsoft.NETCore.App" and
          f"runtimepack.Microsoft.NETCore.App.Runtime.{rid}/{framework['version']}" in libraries,
          "Inconsistent self-contained runtime")
    suffix = ".dylib" if mac else ".so"
    for library in ("libhostfxr", "libhostpolicy", "libcoreclr"):
        check((app / (library + suffix)).is_file(), f"Missing {library}")


def synthetic_records():
    # EventLog and Medium are represented as 0 and 2 in normalized JSON.
    common = dict(SourceType=0, Severity=2, ProcessId=403, EventVersion=None, Module=None, Device=None, RawData=None)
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


def launch(executable, sample, output, home, env, expected, bundle=False):
    args = ["--review-smoke", str(sample), str(output)]
    if bundle:
        # LaunchServices starts an independent process. Validate its fresh report too.
        command = ["/usr/bin/open", "-n", "-W", "-g", "--env", f"HOME={home}",
                   "--env", f"FAULTWITNESS_DATA_DIRECTORY={output.parent}",
                   str(executable.parents[2]), "--args", *args]
    else:
        command = [str(executable), *args]
        if platform.system() == "Linux":
            # Use the authenticated server started by CI. Keep the application profile
            # (including paths with spaces) separate from Xvfb's own temporary files.
            env.update(DISPLAY=os.environ["DISPLAY"], XAUTHORITY=os.environ["XAUTHORITY"])
    with subprocess.Popen(command, cwd=home, env=env, start_new_session=True, stdin=subprocess.DEVNULL) as child:
        try:
            status = child.wait(timeout=90)
        except subprocess.TimeoutExpired:
            try:
                os.killpg(child.pid, signal.SIGKILL)
            except ProcessLookupError:
                pass
            raise RuntimeError(f"Timeout opening {sample.name} for {output.name}") from None
    check(status == expected, f"{sample.name} -> {output.name}: exit {status}, expected {expected}")
    check(not output.is_symlink() and output.is_file() and 0 < output.stat().st_size <= 32768,
          f"Missing or invalid summary for {sample.name}")
    return output.read_bytes()


def smoke(work, executable, sample, required, use_bundle):
    home = work / ("Home " + sample.stem)
    profile = home / "profile"
    home.mkdir()
    for folder in (profile, home / "tmp", home / "config", home / "cache", home / "data"):
        folder.mkdir()
    # Never inherit runner secrets, alternate .NET installations or startup hooks.
    env = {k: os.environ[k] for k in ("PATH", "LANG", "LC_ALL") if k in os.environ}
    env.update(HOME=str(home), TMPDIR=str(home / "tmp"), XDG_CONFIG_HOME=str(home / "config"),
               XDG_CACHE_HOME=str(home / "cache"), XDG_DATA_HOME=str(home / "data"),
               FAULTWITNESS_DATA_DIRECTORY=str(profile), DOTNET_MULTILEVEL_LOOKUP="0")
    first = launch(executable, sample, profile / "first.md", home, env, 0)
    text = first.decode("utf-8-sig")
    check(len(text) <= 7000 and VERSION in text and all(marker in text for marker in required),
          f"Missing evidence or unexpected length for {sample.name}")
    check(not re.search(r"RenderBench|Setup(?:%20| )Canvas|CanvasRuntime|synthetic-record|2026-1[12]-|[a-f0-9]{40}",
                        text, re.IGNORECASE), "Unexpected identifying detail in summary")
    for record in read_json(sample):
        for key in ("Process", "Module", "SourceReference", "TimestampUtc", "Id"):
            check(not record.get(key) or record[key] not in text, f"Leaked {key} in summary")
    second = profile / "reopen.md"
    check(launch(executable, sample, second, home, env, 0) == first, "Summary changed after reopening")
    before = second.stat()
    check(launch(executable, sample, second, home, env, 8) == first and
          second.stat().st_ino == before.st_ino and second.stat().st_mtime_ns == before.st_mtime_ns,
          "Existing report was modified")
    if use_bundle:
        check(launch(executable, sample, profile / "bundle.md", home, env, 0, bundle=True) == first,
              "LaunchServices summary mismatch")
        print("LaunchServices verified the extracted .app", flush=True)
    print(f"{sample.name} passed import, minimal summary, reopen and overwrite refusal", flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--archive", required=True, type=Path)
    parser.add_argument("--rid", required=True, choices=RIDS)
    parser.add_argument("--revision", required=True)
    parser.add_argument("--examples", required=True, type=Path)
    args = parser.parse_args()
    check(re.fullmatch(r"[a-f0-9]{40}", args.revision), "Expected a full Git revision")
    check_runner(args.rid)
    os.umask(0o077)
    with tempfile.TemporaryDirectory(prefix="fw-native-") as directory:
        # Resolve macOS /var and /tmp aliases before the importer's path checks.
        work = Path(directory).resolve(strict=True)
        executable = extract(args.archive, work, args.rid, args.revision)
        check_host(executable, args.rid, args.revision)
        native = work / "native.json"
        native.write_text(json.dumps(synthetic_records()), encoding="utf-8")
        smoke(work, executable, native, ("#11", "#309"), args.rid.startswith("osx-"))
        for name, code in (("01-renderbench.json", "0xC0000005"), ("02-callback.json", "0xC000041D")):
            sample = args.examples / name
            check(sample.is_file() and not sample.is_symlink(), f"Missing regular example {name}")
            shutil.copyfile(sample, work / name)
            smoke(work, executable, work / name, (code,), False)
    print(f"Native preview checks passed for {args.rid}")


if __name__ == "__main__":
    main()
