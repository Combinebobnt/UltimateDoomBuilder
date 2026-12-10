# UI census

A test-only plugin and harness that start a built editor once per interface theme, open a fixed
list of editor states (main window with a map, a docker, Edit Linedef, Preferences, Find and
Replace, the texture and flat browsers, Map Analysis, Game Configurations) and screenshot each one.
The plugin does nothing unless `UDB_UI_CENSUS` is set, and it is never copied into `Build`.

## Install

Nothing to install beyond a build of the editor (`Build/Builder.exe`), Python 3, MSBuild (or
Mono's `msbuild` on Linux) and a Doom 2 format IWAD such as Freedoom's `freedoom2.wad`. Linux runs
also need `mono` and `Xvfb`.

## Usage

```
python3 Source/Tests/UICensus/run_census.py --build Build --wad freedoom2.wad --out census
```

It builds the plugin against `--build`, copies the build to a temp work directory, adds the
plugin (and `--gl-dir` files, such as Mesa's software `opengl32.dll` on a machine without a GPU),
and runs each start with freshly seeded settings. Output: `census/<start>/NN-<state>.png` (Windows
`PrintWindow` of the whole window), `NN-<state>-screen.png` (a screen copy of its rectangle), the
start's `UDBuilder.log` and `states.txt`, plus `census/census.txt`.

The exit code is 1 when any start fails its start-up checks: no `Startup done`, a crash report,
an `Unable to apply` or `Program configuration is outdated` line, the wrong `Interface theme:`
lines for its theme, or no `census: done` before `--timeout`. A state that fails to open or
capture is only a `census.txt` line.

## Starts

| start | theme setting | states |
|---|---|---|
| `dark`, `light` | `dark`, `light` | all |
| `system-dark`, `system-light` (Windows only) | `system`, with the app mode set to dark or light for the start and restored after | main window |
| `graphite`, `slate` | that palette | main window, docker, Edit Linedef, Preferences |

On Windows the real settings folder (`%LOCALAPPDATA%\Doom Builder`) is renamed aside for each start
and put back afterwards. States that need real mouse input (wheel scrolling in the browsers, a text
box context menu) run only when the two Windows captures agree, that is when the desktop is
actually drawn; otherwise they are logged `skipped`.
