# Changelog

Changes this fork makes on top of upstream [UltimateDoomBuilder/UltimateDoomBuilder](https://github.com/UltimateDoomBuilder/UltimateDoomBuilder) `master`, which it tracks. The license is unchanged (GPL-3, see `LICENSE.txt`). Most features have a page in the help manual with the details.

## Differences from upstream

### Editing tools

- **Geometry dragging:** Releasing a drag that joins many vertices on a large map is faster.
- **Selection:** Cancelling an effect, edit or draw in classic modes keeps the selection, as does rolling back a failed edit.
- **Edit Vertex:** closing the dialog without accepting it rolls back the edit, including when a field still has focus.
- **View bookmarks:** View > Bookmarks saves named 2D views and Visual mode cameras per map, with ten bindable slots and a manager. Kept in the map's .dbs, outside undo.
- **Map format conversion:** Edit > Convert Map Format converts between Doom, Hexen and UDMF in any direction, translating specials, flags and tags the way the engine reads them, with a report of anything the target format can't keep.
- **Place Things mode:** a classic mode that places things by click, brush, line, shape outline or fill, from a template plus an optional type mix, with a live preview that marks stuck spots in red.
- **Measure mode:** pins rulers on the map labelled with length, angle and floor height difference. They snap to the grid and geometry, never change the map, and are saved in the .dbs (View > Rulers).
- **Macros:** Tools > Macros records editor actions and replays them on the selection, from a menu, toolbar or ten bindable slots. Each run is one undo step and rolls back fully if a step fails.
- **Comments in every map format:** comments on vertices, linedefs, sectors and things work on Doom and Hexen maps too (stored in the .dbs), with labels on the map, a type filter and recovery of comments whose element changed outside the editor.
- **Portals panel:** lists the map's portals as linked pairs under ZDoom-family configurations, flags what the engine would demote or ignore, and adds Create Portal and Align Portal actions plus a "Check portals" Map Analysis check.
- **Map Statistics window:** View > Map Statistics shows element counts against format limits, per-skill kill, item and secret tallies, thing types, textures and tags.
- **Things filter rules:** a Rules tab in Things Filters matches numbers, ranges, names with wildcards, flags and UDMF fields, plus View menu actions to cycle filters and make one from the selection.
- **Grid:** separate horizontal and vertical grid sizes, and a polar grid of rings and spokes around the 2D cursor (Edit > Grid), saved per map.
- **2D cursor:** a placeable point used as the pivot for Edit Selection rotations and flips, and for Draw Lines' mirror and radial symmetry options. Scripts read it as `UDB.Map.cursor2D`.
- **Edit Selection:** 90 degree rotate buttons and actions, and the 5 degree rotate actions now turn the way their names say.
- **Extrude Linedefs:** pulls selected linedef chains out along their normals into new sectors, live or by a typed distance.
- **Roughen Linedefs:** splits selected lines into short segments and jitters them by a seeded amount, for rock walls and shorelines, with a live preview.
- **Inset Outline:** Sectors > Inset Outline draws the selection's outline again inside or outside as up to 32 rings, each able to step floor, ceiling and light.
- **Draw Grid:** the post-draw sector dialog edits every split cell, triangulated grids included.
- **Tag ranges:** row and column ordering, start corners, strides, orientation filters and argument targets, with a preview.
- **Terrain scripts:** UDBScript examples Fan Sectors and Subdivide Quad Sectors turn existing sectors into triangles or quads for vertex-height terrain.
- **Find and Replace:** a Query tab combines rules on one element kind (types, tags, actions, flags, textures, heights, fields, references) and sets a value on every result in one undo step, retargeting what points at a changed tag. Reopening the window after closing it from the title bar no longer crashes the editor.
- **Generated textures:** Bake Aligned Flat writes shifted or rotated flat copies into a per-map texture pack for Doom and Hexen maps. Bake Light into Textures bakes ZDRay light into texture copies for Zandronum UDMF and Hexen-format maps, with a Lighting tab for the sun, sky and bounce settings; on Hexen-format maps it raises sector light levels so the baked light shows, and Restore puts them back (such a pack is written as UDBGEN version 9, which older builds open read-only); a 3D floor's side texture gets a darkened copy so its sides keep their look beside a raised sector. Tools > Generated Textures manages the pack.
- **Classic composite textures:** Tools > New Composite Texture flattens layers into palette-matched wall patches and flats for Vanilla and Boom ports.
- **TEXTURES Graphic layers in composites:** Edit Copy as Composite keeps a texture's `Graphic` layers (a Kind row picks Patch or Graphic), and Bake Light into Textures accepts recolour-style textures built from top-level `graphic` definitions. A pack that stores such a layer is written as UDBGEN version 8, which older builds open read-only.
- **Array Duplicate:** Edit > Array Duplicate copies the selection up to 128 times in a row or around the 2D cursor, with height steps for stairs and tag renumbering, in one undo step.
- **Simplify Geometry:** Edit > Simplify Geometry removes vertices in the middle of straight walls and joins identical adjacent sectors, leaving anything with behaviour alone.
- **Split Linedefs in Middle:** splits the selected or highlighted linedefs at their halfway points, in Linedefs and Visual mode.
- **Clipboard history:** a side panel keeps recently copied geometry for reuse across maps without touching the system clipboard.
- **Texture history:** a recent-textures panel and a bindable texture palette (opens at the pointer with Visual mode's cursor unlocked; panel picks keep the cursor unlocked), and Edit > Paste Textures pastes only a copied line's or sector's textures.
- **Radial menu:** Tools > Radial Menu (default key R) opens a ring of up to 12 actions at the pointer or crosshair, with separate rings for walls, floors, things and empty space. Thing Type Palette and Insert Recent Prefab rings come with it. In Visual mode it can open with Unlock Cursor and stay up while the free cursor clicks the view (Preferences > Radial Menu). Opacity settings there let the map show through the ring, its centre and the texture palette's background.
- **Texture selection:** fuzzy and regex search, size and colour sorting, colour and transparency filters, and per-configuration pinned favourites.
- **Editing:** a discarded redo branch stays restorable, failed or cancelled edits leave an unchanged map unchanged, and pasting from another program no longer hangs.
- **Paste and drag in large maps:** pasting or dragging geometry commits faster (a paste into a large map in about 60% of the time). Merging leaves crossings between stationary lines alone, even when the moved geometry splits one of those lines elsewhere.
- **Door and lift check:** a Map Analysis check for textures that go missing only while a door or lift moves, and for door track and face pegging, with quick fixes.

### Visual mode

- **Lighting and fog:** UZDoom light modes per pixel, distance darkening, coloured fog with the engine's density rules, and floor glow on things.
- **Classic rendering:** sectors show their light colour, fade and desaturation as the software renderer draws them.
- **Quick menu:** an optional strip with pinned and recent textures, drawn over the 3D view just under the radial ring, on its bottom edge or wherever its grip drags it (or docked below it, Preferences > Radial Menu), its background fading with Gadget opacity, clickable with the cursor unlocked, which stays unlocked for further picks. Unlock Cursor can show it too, until the cursor is locked again (Preferences > Radial Menu).
- **Materials:** GLDEFS brightmaps, hardware shaders and, in GZDoom-family configurations, normal, specular and PBR layers lit by dynamic lights.
- **Material editing:** Tools > Edit Material of Target opens a surface's GLDEFS block and shader in the script editor with live preview, error marks at your lines and crash-safe drafts.
- **Animation:** ANIMDEFS and ANIMATED textures and flats cycle, including warp and swirl effects.
- **Models:** OBJ winding matches UZDoom, so translucent models show the right faces.
- **Texture variants:** N and Shift+N step a surface to the texture whose name differs only in its last character.
- **Placeholders:** missing, unknown and loading textures show labelled 64x64 grids.
- **Smoother movement:** key movement steps no longer vary by up to a millisecond's worth per frame, and the info panel waits until the camera stops moving or turning instead of stalling frames while flying past targets.
- **Fixes:** falls are frame-rate independent, things follow floors that undo or a slope thing reshapes, and on Mono the camera no longer turns when the mouse is recaptured.
- **Culling:** walls and flats are gathered only from the drawn view, and occlusion culling skips surfaces hidden behind solid walls and closed doors on dense maps.
- **Visual grid:** the snap grid drawn on floors and ceilings, following grid size, rotation, the polar grid and slopes.
- **Minimap:** a small map in the corner of the 3D view with the camera's position and facing (View > Visual Mode Rendering).
- **Medium Move Speed:** View > Medium Move Speed sets a flying speed between normal and Shift. Adjust it in Preferences > Advanced.
- **Terrain sculpting:** Visual > Sculpt Terrain raises, lowers, smooths or flattens triangle terrain with a brush, writing UDMF vertex heights or Hexen vertex height things, one undo step per stroke.
- **Drawing lines:** Visual > Draw > Draw Lines draws lines and sectors on the floor or ceiling aimed at, slopes and 3D floor tops included, with the grid and geometry snapping, sector splitting and single undo step of 2D Draw Lines.
- **Drawing on walls:** a vertex aimed at a wall in Visual mode drawing lands on its linedef and splits it, the joined vertex or linedef is marked, and a grid patch shows around the cursor.
- **Drawing shapes and symmetry:** Visual > Draw > Draw Rectangle, Draw Ellipse and Draw Grid draw the 2D modes' shapes with two corners and their stored options, and every Visual mode draw tool follows Draw Lines' mirror and radial symmetry around the 2D cursor (Visual > Draw > Place 2D Cursor at Aim), with a preview of the copies.
- **Moving geometry:** Visual > Move Geometry grabs the vertex, wall or sector aimed at (or the selected walls and sectors) and moves it in the map plane with a preview, dropping it with the snapping, merging, thing movement and single undo step of a 2D drag.

### Lightmaps

- **Baked lightmaps:** in the UZDoom UDMF configurations, Tools > Bake Lightmaps runs ZDRay with sun, sky, bounce, ambient occlusion and quality settings, keeps the bake through edits that don't affect it, and previews it in Visual mode. Surface lights and EMITDEFS glowing textures need a ZDRay build that supports them.
- **Baker list:** Bake Lightmaps and Bake Light into Textures share a list of ZDRay executables. Choose a build to see which lighting features it ignores on the open map. If no surface receives baked light, no texture pack is written. Pending Lighting edits still apply.

### Interface

- **Command palette:** search by partial name, alias or shortcut. Results show menu paths and explain why a command is unavailable.
- **Map Analysis:** the window remembers its position between checks and closes with the map.
- **Docker focus:** Moving the pointer across the map while typing in a docker keeps the field focused. Click the map to use map shortcuts again.
- **Menu bar coverage:** toolbar-only and key-only actions have menu entries, Visual mode has a Visual menu, and Unlock Cursor (Z) frees the mouse in Visual mode. Switching to Things mode on Windows no longer leaves stale entries in the old menu that could crash the editor.
- **Menus that fit the screen:** long menus are grouped into submenus, and on Linux a menu taller than the screen folds its tail into More.
- **Movable toolbars:** the toolbar splits into strips that dock along any window edge, with lock and reset.
- **Rendering toolbar:** toggle lightmap preview and occlusion culling, or cycle the Visual grid and minimap modes.
- **Mode option strips:** a mode's options strip wraps under the menu in a narrow window instead of vanishing, keeping Apply and Cancel visible.
- **Key bindings:** a primary and an alternate shortcut per action, Reset and Reset All to defaults, Undo for key edits, changed bindings shown in bold, and scroll bindings set by turning the mouse wheel over the key box.
- **Help panel modifier reminders:** holding Ctrl, Alt or Shift shows what that chord does in the current mode (`hintsmodifieroverlay = false;` in `UDBuilder.cfg` turns it off).
- **More settings in Preferences:** a Compilers tab, a 2D View tab (line thickness, vertex scale, label fonts and colours) and controls for options that were config-file only.
- **Add script compilers without editing files:** Preferences > Compilers adds, edits and removes compilers, stored in your settings folder, including GDCC's ACS compiler (gdcc-acc).
- **Dark interface theme:** Dark, Graphite and Slate themes, or System to follow the desktop (Preferences > Interface), on Linux and Windows 10 1809 or later.
- **Settings export and import:** copy settings, macros included, between installs, by group and game configuration.
- **Long script names fit:** the linedef and thing info panels widen to show a long script name or argument value, and the Arguments script name and number boxes grow into free space, with the full name as a tooltip when it still doesn't fit.

### Files, resources and game configurations

- **Maps inside PK3 and ZIP archives:** open and save a map directly inside an archive, with a backup of the entry.
- **Map file path:** File > Copy Map File Path and Open Containing Folder.
- **Map save safety:** saves go to a sibling file and are swapped in, with atomic backups.
- **UDMF saves:** large maps save faster by writing elements directly into the TEXTMAP text buffer.
- **Saving and reloading:** saving no longer copies the entire map. Reloads reuse unchanged compiled ACS libraries, and textures can share decoded layers to reduce memory use.
- **Script compilation:** ACS recompiles on Save Map after a script edit, a failed compile keeps the map unsaved, and BCS compiles with zt-bcc.
- **External BEHAVIOR lock:** a map whose BEHAVIOR was compiled outside the editor (its SCRIPTS declares no scripts: absent, blank, or only includes and comments) opens with its SCRIPTS tab read-only, and nothing compiles over that BEHAVIOR until you click "Write SCRIPTS here..." and confirm.
- **Script names from compiled BEHAVIOR:** a map with no SCRIPTS source (its BEHAVIOR compiled outside the editor) takes its script names and numbers from BEHAVIOR, so the Arguments script lists, the info panels and Map Analysis' unknown-script check know them. Argument names still need SCRIPTS.
- **Script names from ACS libraries:** scripts in compiled ACS libraries the map loads (through `LOADACS`, or the compiled `#import`s of a map with no SCRIPTS source, found in `acs/` or between `A_START`/`A_END`) are listed after the map's own scripts in the Arguments script lists and are known to the info panels and Map Analysis.
- **Parsers:** DECORATE, TEXTURES, SNDINFO, TERRAIN and DEHACKED fixes, including things moved to another editor number and `replaces` actors keeping their lights and models.
- **TEXTURES layers:** top-level `graphic` definitions and `Graphic`/`Sprite` layers draw, with blending that matches the engines exactly, and a layer that can't be found is left out with a warning instead of failing the whole texture. Existing blended textures may shift by one colour level (classic generated composites using them show Stale once), and the composite editor now writes tint amounts the engines read back unchanged.
- **Game configurations:** Zandronum 3.3 and Death and Decay configurations, `requiredarchives` checks, `filter/` folders and `forceheight`/`forcewidth` thing properties.
- **Map opening:** maps open faster because the editor parses built-in shader definitions only once per session.
- **Sectors with many holes:** a sector with thousands of holes or islands (detail grids, imported maps) triangulates in a fraction of the time, so such maps open seconds faster.
- **Sectors with long outlines:** tracing a sector outline no longer takes a stack frame per line, so an outline of many thousands of lines can't overflow the stack on Windows, where the stack is smaller than under Mono.
- **Resource loading and reload:** faster PK3 lookups and reloads, and a broken image no longer stops the background loader.

### Linux and Mono

- **Linux build and launch:** `make linux` builds everything, and `builder.sh` runs it.
- **Linux node builder:** the bundled zdbsp runs on glibc 2.34.
- **Camera textures:** the editor draws camera labels on the UI thread to avoid crashes in Mono's text rendering during map loading.
- **Native file dialogs:** GTK file pickers through `zenity` when installed.
- **Mouse wheel:** scrolling follows the control under the pointer, including in a window with several panels.
- **Help on Linux:** F1 and the Help menu open the HTML manual in the browser, served locally from the AppImage (`UDB_HELP_SERVER=1` or `0` forces that). `MONO_HELP_VIEWER` keeps a CHM viewer.
- **Mono UI fixes:** many fixes to buttons, panels, dialogs, checkboxes and doubled 2D-mode actions under Mono. Clicking an open menu's name closes it, and menus stop opening on hover once closed. Shortcuts work right after pinning or unpinning the docker panel or closing a toolbar or status bar drop-down, such as the things filter, with Escape, also one opened from a narrow toolbar's overflow menu, picking an entry from that overflow menu, clicking outside it or switching to another window closes the menu, an angle control's tooltip no longer pops up over the map after its dialog closes, and a quick script no longer leaves the next Execute Script stuck on a stale "Script finished" window. Escape or Enter in a text field's right-click edit menu now acts only on the menu, without also cancelling or accepting the dialog. Switching to another window and back keeps typing in a docker's text box, and clicking into one to bring the editor back focuses it. Cancelling a dialog such as Preferences, or closing it with Escape, while a docker's text box has the keyboard gives it back to that box, where keys used to go nowhere until a click. A script's option dialog (`UDB.QueryOptions`) is now built on the UI thread, removing a possible source of memory corruption in Mono's text drawing. A status bar message too long for its space ends in "..." with the whole line as its tooltip, instead of being drawn over the labels beside it. The game configuration's name in the status bar no longer loses its last character, the bake dialogs' log no longer ends up scrolled sideways with line starts cut off, and their option rows grey out fully during a bake.
- **Memory on Mono:** windows closed during a session (dialogs, mode panels, toolbar buttons) no longer leave their records in memory for the rest of the session.
- **Script editor on Linux:** Find and Replace, error jumps, undo, selection and scrolling work.
- **Responsiveness on Mono:** no UI deadlocks, faster Map Analysis on large maps, and no busy CPU core from a warning beep without an audio device.
- **Frozen Visual mode on Linux:** if the editor hangs while Visual mode holds the mouse, the cursor and mouse button are released after two seconds.
- **Crash handling:** working crash dialogs on Mono, a map backup first, and background exceptions reported instead of killing the editor.
- **Dialog loading:** Preferences and Game Configurations open faster.

### Builds and diagnostics

- **Perf Trace:** records why actions ended, pairs texture copies with pastes and samples the UI thread during hangs.
- **Fork builds:** every push builds Windows x64 and x86 and runs the x64 tests. Releases (`R<upstream>-fork.<commits>`) ship Windows zips and a Linux AppImage, and check this fork's releases for updates.
- **Diagnostics:** `UDB_GEOMETRY_LOG=1` logs texture browser window geometry, `UDB_UI_TIMING=1` dialog-open phases, `UDB_DOCKER_TRACE=1` side panel state, `UDB_INTERACTION_LOG=1` interaction timings (also Tools > Perf Trace), and `UDB_GL_CHECK_DRAWS=1` GL errors after every draw.

## Experimental

Still being tested: map format conversion, maps inside archives, settings export and import, movable toolbars, alternate shortcuts, menu entries for key-only actions, modifier reminders, the undo branch, clipboard history, the texture palette on Windows, Visual mode lighting, classic rendering and culling, incremental reload, fork update checks, AppImage help in snap and flatpak browsers, the crash handler, the Mono UI action queue and the zenity file chooser.

## Linux requirements beyond upstream's

- BCS scripts need zt-bcc, run as `/usr/bin/bcc` by default (Preferences > Compilers can change it).
- The bundled zdbsp node builder needs glibc 2.34 or newer.
