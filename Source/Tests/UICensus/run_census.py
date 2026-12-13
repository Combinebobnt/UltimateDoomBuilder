#!/usr/bin/env python3
"""Start a built editor once per interface theme with the UICensus plugin and collect its screenshots.

    python3 run_census.py --build Build --wad freedoom2.wad --out census [--starts dark,light]
        [--timeout 180] [--msbuild PATH] [--plugin UICensus.dll] [--gl-dir DIR]

Nothing is written into --build: the build is copied to a work directory under the temp folder
first (left there and printed), and the plugin (built here unless --plugin is given) and any
--gl-dir files are added to the copy. Settings are seeded fresh per start. Writes <out>/<start>/
(PNGs, states.txt, UDBuilder.log) and <out>/census.txt, and exits 1 when any start fails its
start-up checks. A state that fails to open or capture is only a census.txt line.
"""
import argparse
import os
import random
import shutil
import signal
import socket
import subprocess
import sys
import tempfile
import time
from pathlib import Path

HERE = Path(__file__).resolve().parent
WINDOWS = os.name == "nt"
FULL = "main,docker,linedef,preferences,preferences-radial,find-replace,browse-textures,browse-flats,map-analysis,game-configs,textbox-menu"
SHORT = "main,docker,linedef,preferences"
PERSONALIZE = r"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"

# name: (uitheme value, AppsUseLightTheme to set or None, states)
STARTS = {
    "dark": ("dark", None, FULL),
    "light": ("light", None, FULL),
    "system-dark": ("system", 0, "main"),
    "system-light": ("system", 1, "main"),
    "graphite": ("graphite", None, SHORT),
    "slate": ("slate", None, SHORT),
}


def theme_lines(log):
    return [line.split("Interface theme: ", 1)[1] for line in log.splitlines() if "Interface theme: " in line]


def expected_theme(start, lines, windows=WINDOWS):
    """None when the start's theme log lines are as expected, else the reason."""
    palette = "(Windows build" if windows else "("
    uitheme = STARTS[start][0]
    if start == "light":
        return f"unexpected theme lines {lines}" if lines else None
    if start.startswith("system-"):
        mode = start.split("-", 1)[1]
        if not any(line.startswith(f"system -> {mode}") for line in lines):
            return f"no 'system -> {mode}' line in {lines}"
        if mode == "dark" and not any(line.startswith(f"dark {palette}") for line in lines):
            return f"no dark palette line in {lines}"
        if mode == "light" and any(not line.startswith("system -> ") for line in lines):
            return f"palette line on a light system start: {lines}"
        return None
    if not any(line.startswith(f"{uitheme} {palette}") for line in lines):
        return f"no '{uitheme} {palette}' line in {lines}"
    return None


def startup_failure(start, log, crashed, finished, windows=WINDOWS):
    """None when a start passed the start-up gate, else the reason."""
    if crashed:
        return "UDBCrash.txt written"
    if "Startup done" not in log:
        return "no 'Startup done'"
    for bad in ("Unable to apply", "Program configuration is outdated"):
        if bad in log:
            return f"log has '{bad}'"
    reason = expected_theme(start, theme_lines(log), windows)
    if reason:
        return reason
    if not finished:
        return "no 'census: done' before the timeout"
    return None


def build_plugin(build, msbuild):
    project = HERE / "UICensus.csproj"
    cmd = [msbuild, str(project), "-p:Configuration=Release", f"-p:BuildDir={build}", "-nologo", "-v:minimal"]
    subprocess.run(cmd, check=True)
    dll = HERE / "bin" / "Release" / "UICensus.dll"
    if not dll.is_file():
        sys.exit(f"plugin build left no {dll}")
    return dll


def port_open(number):
    with socket.socket() as s:
        s.settimeout(0.2)
        return s.connect_ex(("127.0.0.1", 6000 + number)) == 0


def start_xvfb():
    """A private TCP display, so the census never draws on a real desktop."""
    start = random.randrange(400, 900)
    for number in range(start, start + 20):
        if Path(f"/tmp/.X{number}-lock").exists() or port_open(number):
            continue
        proc = subprocess.Popen(["Xvfb", f":{number}", "-listen", "tcp", "-nolisten", "unix", "-ac",
                                 "-screen", "0", "1600x1000x24"], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        deadline = time.monotonic() + 10
        while proc.poll() is None and time.monotonic() < deadline:
            if port_open(number):
                time.sleep(0.3)
                if proc.poll() is None:
                    return proc, f"127.0.0.1:{number}"
            time.sleep(0.1)
        stop(proc)
    sys.exit("no Xvfb display came up")


def stop(proc, group=False):
    if proc.poll() is None:
        if group:
            os.killpg(proc.pid, signal.SIGKILL)
        else:
            proc.kill()
    proc.wait()


class SettingsDir:
    """One start's settings folder, seeded fresh. On Windows the real folder is set aside and put back,
    and the census one moves into the work directory."""

    def __init__(self, work, start):
        self.kept = work / f"settings-{start}"
        if WINDOWS:
            self.path = Path(os.environ["LOCALAPPDATA"]) / "Doom Builder"
            self.env = {}
        else:
            self.path = self.kept / "Doom Builder"
            self.env = {"XDG_DATA_HOME": str(self.kept)}
        self.aside = self.path.with_name("Doom Builder.census-aside")

    def __enter__(self):
        if WINDOWS:
            if self.aside.exists():
                sys.exit(f"{self.aside} is left from an earlier run; rename it back to 'Doom Builder' first")
            if self.path.exists():
                self.path.rename(self.aside)
        self.path.mkdir(parents=True)
        return self

    def __exit__(self, *exc):
        if WINDOWS:
            shutil.move(str(self.path), str(self.kept))
            if self.aside.exists():
                self.aside.rename(self.path)


class AppMode:
    """Sets HKCU AppsUseLightTheme for a system start, then puts the old value back (1, Windows'
    light default, when there was none)."""

    def __init__(self, value):
        self.value = value

    def __enter__(self):
        if self.value is None:
            return self
        import winreg
        self.key = winreg.CreateKey(winreg.HKEY_CURRENT_USER, PERSONALIZE)
        try:
            self.old = winreg.QueryValueEx(self.key, "AppsUseLightTheme")
        except OSError:
            self.old = (1, winreg.REG_DWORD)
        winreg.SetValueEx(self.key, "AppsUseLightTheme", 0, winreg.REG_DWORD, self.value)
        return self

    def __exit__(self, *exc):
        if self.value is None:
            return
        import winreg
        winreg.SetValueEx(self.key, "AppsUseLightTheme", 0, self.old[1], self.old[0])
        winreg.CloseKey(self.key)


def run_start(start, work, wad, out, timeout, display):
    uitheme, appmode, states = STARTS[start]
    dest = out / start
    dest.mkdir(parents=True, exist_ok=True)
    mapdir = work / "maps" / start
    mapdir.mkdir(parents=True)
    mapfile = mapdir / wad.name
    shutil.copyfile(wad, mapfile)
    build = work / "Build"
    with SettingsDir(work, start) as settings, AppMode(appmode):
        (settings.path / "UDBuilder.cfg").write_text(
            f'currentversion = 1;\ncheckforupdates = false;\nuitheme = "{uitheme}";\n', encoding="utf-8")
        log_path = settings.path / "UDBuilder.log"
        env = dict(os.environ, UDB_UI_CENSUS=str(dest), UDB_UI_CENSUS_STATES=states, GALLIUM_DRIVER="llvmpipe",
                   **settings.env)
        args = [str(mapfile), "-map", "MAP01", "-cfg", "Doom_Doom2Doom.cfg", "-delaywindow"]
        if WINDOWS:
            cmd = [str(build / "Builder.exe")] + args
        else:
            cmd = ["mono", "Builder.exe"] + args
            env.update(DISPLAY=display, LD_LIBRARY_PATH=str(build))
        with open(dest / "stdout.txt", "wb") as stdout:
            proc = subprocess.Popen(cmd, cwd=build, env=env, stdout=stdout, stderr=subprocess.STDOUT,
                                    start_new_session=not WINDOWS)
            deadline = time.monotonic() + timeout
            finished = False
            while time.monotonic() < deadline:
                text = log_path.read_text(encoding="utf-8", errors="replace") if log_path.exists() else ""
                if "census: done" in text or "census: stopped" in text:
                    finished = "census: done" in text
                    break
                if proc.poll() is not None:
                    break
                time.sleep(1)
            try:
                proc.wait(timeout=10)
            except subprocess.TimeoutExpired:
                stop(proc, group=not WINDOWS)
        log = log_path.read_text(encoding="utf-8", errors="replace") if log_path.exists() else ""
        if log_path.exists():
            shutil.copyfile(log_path, dest / "UDBuilder.log")
        crash = settings.path / "UDBCrash.txt"
        crashed = crash.exists()
        if crashed:
            shutil.copyfile(crash, dest / "UDBCrash.txt")
    failure = startup_failure(start, log, crashed, finished)
    lines = [f"start {start} {'failed ' + failure if failure else 'ok'}"]
    lines += [f"  theme: {line}" for line in theme_lines(log)]
    lines += [f"  {line.split('census: ', 1)[1]}" for line in log.splitlines() if "census: desktop" in line]
    states_file = dest / "states.txt"
    if states_file.exists():
        lines += [f"state {start} {line}" for line in states_file.read_text(encoding="utf-8", errors="replace").splitlines() if line]
    return failure is None, lines


def main():
    ap = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    ap.add_argument("--build", required=True, type=Path)
    ap.add_argument("--wad", required=True, type=Path)
    ap.add_argument("--out", required=True, type=Path)
    ap.add_argument("--starts", help="comma list; default every start this platform runs")
    ap.add_argument("--timeout", type=float, default=180)
    ap.add_argument("--msbuild", default="msbuild")
    ap.add_argument("--plugin", type=Path)
    ap.add_argument("--gl-dir", type=Path, help="files copied beside Builder.exe (Mesa's opengl32.dll)")
    args = ap.parse_args()

    build = args.build.resolve()
    if not (build / "Builder.exe").is_file():
        sys.exit(f"no Builder.exe in {build}")
    wad = args.wad.resolve()
    if not wad.is_file():
        sys.exit(f"no WAD at {wad}")
    names = args.starts.split(",") if args.starts else [s for s in STARTS if WINDOWS or not s.startswith("system-")]
    for name in names:
        if name not in STARTS:
            sys.exit(f"unknown start {name}; known: {', '.join(STARTS)}")
        if name.startswith("system-") and not WINDOWS:
            sys.exit(f"{name} needs Windows (it sets the Windows app mode)")
    plugin = args.plugin.resolve() if args.plugin else build_plugin(build, args.msbuild)

    out = args.out.resolve()
    out.mkdir(parents=True, exist_ok=True)
    work = Path(tempfile.mkdtemp(prefix="udb-census-"))
    print(f"census work dir {work}", flush=True)
    shutil.copytree(build, work / "Build")
    shutil.copy2(plugin, work / "Build" / "Plugins" / plugin.name)
    if args.gl_dir:
        for item in args.gl_dir.iterdir():
            if item.is_file():
                shutil.copy2(item, work / "Build" / item.name)
    xvfb, display = (None, None) if WINDOWS else start_xvfb()
    results, lines = [], []
    try:
        for name in names:
            print(f"census start {name}", flush=True)
            ok, start_lines = run_start(name, work, wad, out, args.timeout, display)
            results.append(ok)
            lines += start_lines
            print("\n".join(start_lines), flush=True)
    finally:
        if xvfb:
            stop(xvfb)
        (out / "census.txt").write_text("\n".join(lines) + "\n", encoding="utf-8")
    failed = results.count(False)
    print(f"census: {len(results) - failed} starts ok, {failed} failed; {out / 'census.txt'}")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
