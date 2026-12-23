# Tessa for Mac

The desktop app runs simulations, browses their results and hosts the analysis tools. It is
built with Avalonia and follows the macOS Human Interface Guidelines: menu bar commands with
standard shortcuts, a hideable sidebar and inspector, a settings window, a blue accent, a
dark charcoal appearance by default (light or the system's as a setting), and Increase
Contrast. Live numbers use tabular figures, so they don't jitter as they change. Text is set in Inter, bundled with
the app: the system font as the renderer draws it keeps its large-size spacing at small
sizes, which runs letters together.

```bash
dotnet run --project src/Tessa.Desktop
```

## Layout

- **Sidebar** — tools only: New Run, Grain Structure, Orientation Sampling, Regression,
  Compare. *History* (with the number of runs) and *Settings* sit at the bottom.
- **History** (⌘Y) — every run in your results folders and in your studies, newest first:
  κ, ε, grains, lamellae, time, when it finished and its status (*Done*; *Modified* for runs
  that used non-reference model options; the solver's status if it wasn't ok). Search by
  name, study or parameter value in the toolbar; the chips show all runs, only runs of their
  own, only study runs, today's, or those with warnings. Double-click a run (or press Return)
  to open it in Analyze; select two and click *Compare*. The inspector (⌥⌘I) lists the
  studies, with their progress, and the tessellation files you opened; click one to open it.
  On a narrow window the inspector closes and the table keeps the run names readable.
  Right-click a run, study or tessellation to *Remove from History*. Removing never deletes
  files: a run is hidden (*Simulation ▸ Show Hidden Runs* lists them again), a study or
  tessellation is taken off the list. A run's right-click menu also has *Move to Trash…*,
  which asks first and moves the run's folder to the Trash (the Recycle Bin on Windows),
  where it can be put back from.
- **Toolbar** — the page or run title with its key numbers; for a run, the *Setup | Run |
  Analyze* modes (⌃⌘1 … ⌃⌘3): *Setup* is New Run with that run's configuration, *Run* its
  progress and log, *Analyze* its results. Then run progress (stage and grain count; visible
  on every page while a run is going), Run (in Setup) or *Run Again…* (for a finished run)
  in the accent colour, Stop, and the inspector toggle.
- **Inspector** — details of the current page: a run's manifest (version, seed, parameters,
  model options, input checksums, platform), the configuration status, or the equivalent
  `tessa` command for the tools.

## Pages

- **New Run** — edit a configuration as a grouped form. Problems are shown next to the field
  they concern as you type; Run is enabled when the configuration is valid. Running moves to
  the Run mode (progress and each stage as it starts) and, when it's done, opens the new run
  in Analyze. *Run Again…* on a run loads that run's exact configuration (including its
  seed) here, as its Setup.
- **Analyze** — *Overview* (the section picture first, with the twinned volume fraction, grains,
  twinned grains and lamellae beside it; model, placement and seed; time per stage), *Grains* (sortable table: click a column header, again to reverse — the accessible view of everything charted), *Section*
  (see below), *Charts*
  (propensity and volume-fraction distributions, propensity against threshold, lamella
  position and width density; hover for values). *Details* opens a popover with the run's
  *Files* (open or show outputs) and *Log* (⌘5, ⌘6). *Export Tables…* and *Show in Finder*
  are in the *More* (…) menu next to it and in the File menu.
- **Section** — an exact planar cut through the run's nested tessellation
  (`artifacts/geometry/nested.tess`): every grain, matrix layer and twin lamella the plane
  crosses, as polygons computed from the geometry (no mesh, no voxels), next to the 3D block
  it cuts (below). One of the two fills the view, the 3D block by default, and the other is a
  thumbnail in the top right corner: click it (or *Section* | *3D*) to swap them. The plane is perpendicular to x, y or
  z, or oblique (azimuth and elevation of its normal); the sliders move it through the cube,
  or drag it in the 3D view. Colour by:
  - *Orientation* — cubic inverse pole figure colours (red [001], green [101], blue [111]) of
    the section normal or of x, y or z, with the colour key;
  - *Phase* — matrix or lamella;
  - *Grain* — one colour per grain, lamellae darker;
  - *Twinning propensity* — viridis, or cividis (*Colour map*, for red–green colour vision
    deficiency; it applies everywhere, charts included, and is saved in the settings);
  - *Twin fraction error* — the grain's twin fraction inside the cube against the solver's
    target (`fraction_check.csv`), blue below, red above; untwinned grains grey.

  The legend floats in the bottom left corner of the view, a few numbers in the bottom right
  (grains, the share twinned, how many grains the section cuts and the lamellae's share of
  its area). *Twinned grains only* and *Propensity at least* fade the other grains. Clicking a polygon
  selects its grain (outlined, with its details beside the map) and selects it in the Grains
  table; selecting a row in the table outlines the grain in the section. Runs made before
  Tessa wrote the geometry offer *Build Geometry*, which derives it from the run's
  configuration and results.

  The share menu (top left of the view) also has **Export EBSD Map…**: the plane on screen
  as a virtual EBSD map, EDAX `.ang` or Oxford `.ctf` (from the file name's extension), on a
  square grid with step 0.0025 of the cube's edge, with the ground truth of every point
  (grain, lamella, phase, variant, exact orientation) in `<name>-truth.csv` beside it. The
  geometry is rebuilt from the run's configuration, so the run's inputs must still be in place.
  `tessa ebsd` has the other options (step, hexagonal grid, noise, non-indexed points); see
  [ebsd.md](07-ebsd.md) for the formats and the Euler conventions.

  **3D** is the block: the plane cuts it (the part with n · p ≤ offset stays,
  capped by the exact section; *Cut at the plane* off shows the whole cube), with the same
  colours. The plane is drawn in the accent colour with a round handle: drag the handle to
  move the plane along its normal, drag the plane's edge to tilt it (it becomes oblique); the
  section follows as you drag. With the view focused the arrow keys move the plane (Shift:
  bigger steps, Alt: tilt, Home/End: the ends, Escape cancels a drag). Elsewhere, drag to
  rotate, scroll to zoom, double-click to reset the view; clicking selects a grain as in the
  section. In 3D the highlight filters hide the other grains. *Explode* moves
  grains away from the cube's centre and spreads each grain's layers along its twin normal;
  *Only the selected grain* shows one grain and its lamellae. *Show the mesh* (after
  `tessa mesh`) draws the elements of `artifacts/mesh/2scale.inp` — the mesh Marc gets, after
  Tessa's sliver removal — instead: every element whose centroid is on the near side of the
  plane, with its edges. Hovering names the element (its number in the .inp file) and its
  smallest dihedral angle. With the mesh shown, *Element quality* colours elements by their
  smallest dihedral angle (dark red at 0°, orange at 5–10°, yellow at 20°, pale from 40°), and
  *Only elements below …°* shows just those elements, anywhere in the cube, each marked with a
  ring when there are at most 300 of them (they are often too small to see otherwise).
  Shift-drag or right-drag pans; scrolling zooms towards the pointer. The view is rendered on the CPU (no GPU needed); a
  200-grain specimen with its 386k-element mesh renders in a few milliseconds per frame.
- **Tessellation** — *File → Open Tessellation…* shows any Neper `.tess` file with the
  same section and 3D views, without a run: 3D or 2D (a 2D tessellation is shown as it is),
  any domain (the plane moves through the domain's extent and the outline is the domain's
  section, e.g. a cylinder's), periodic or multiscale. Colour by *Orientation* (the file's
  `*ori`, in any Neper descriptor — Euler angles in the Bunge, Kocks or Roe convention,
  rotation matrix, axis–angle, Rodrigues vector or quaternion, passive or active), *Cell*, or
  for a multiscale tessellation *Cell at the first scale*. The orientation colours are the
  cubic ones; for a file of another crystal symmetry (Neper writes triclinic unless told
  `-oricrysym cubic`) the page says so. Clicking a cell shows its id, volume (area in 2D),
  seed, Laguerre weight w (with the radius √w), Bunge angles and multiscale ids; the
  inspector describes the file, including its format version: from 3.6 (Neper 7) the file
  stores seed weights as w, before as radii √w, and the page converts them. Opened
  files are listed in History under *Tessellations* (*Remove Tessellation from History* drops
  one).
- **Study** — `tessa study` (see [studies.md](06-studies.md)). *File → New Study…* creates
  `study.json` in a folder of your choice (based on the New Run configuration, if saved);
  *Open Study…* opens an existing one. Three tabs:
  - *Definition* — the base configuration, realizations, seed (empty: random, then
    recorded), fixed or regenerated geometry, Neper, and the parameter grid: a config key
    (suggestions from the base configuration and the `model.` options) and its values,
    comma-separated (numbers, `true`/`false`, `[0,0,1]` vectors or words). Problems show as you
    type; *Save* writes study.json, and running saves first. *Revert to Saved…* (at the other
    end of the row) asks, then discards the changes.
  - *Runs* — one square per run, grid points down and realizations across: done (click to
    open the run), running, failed (with its error below) or still to run. *Run Study* /
    *Continue* runs what isn't done, *Runs at a time* in parallel; *Stop* stops the runs in
    progress at their next step, and they run again when you continue. A running study keeps
    going when you switch pages.
  - *Results* — per quantity, the table in the paper's layout (the other parameters down, the
    last one across; mean (SD) above the 95% t interval) and a chart of the means with their
    intervals (up to six table rows), and below it the distribution over the realizations:
    every run as a dot over a box plot (quartiles, median, whiskers to Tukey's fences), with
    outliers as rings (the rule is in [studies.md](06-studies.md#outliers)). *Update Tables*
    rereads the runs and writes study.csv, summary.csv and summary.md. The *More* (…) menu
    next to it has *Open summary.md*, *Fit in Regression* (opens study.csv in Regression) and
    *Package for FEM…*, which writes one zip with the meshed runs (`tessa study --package`;
    runs not yet meshed are listed in its README as missing).
    Below, *Paper Figures* draws the article's Figs 5–8 from the finished runs with the same
    code as `tessa plot`: propensity and lamella-volume-fraction histograms (one panel per grid
    point), the share of grains with 1, 2, 3 lamellae against a numeric grid key with 95%
    intervals, and the positions of two lamellae (one figure per grid point).
- **Grain Structure** — `tessa generate-inputs`: *Generate* (in the toolbar, where *Run* is
  on New Run) writes a tessellation, inner cells, neighbour matrix and orientations from the
  thesis model and shows the grain-size distribution; then **Use in New Run** points the
  configuration at the new files. Replacing existing inputs asks first.
- **Orientation Sampling** — `tessa sample-orientations` (*Generate* in the toolbar) with a
  preview of the sample.
- **Compare** — two runs side by side (pick them on the page, or select two in History): their results (twinned volume fraction and
  share, lamellae per grain, mean thickness, fraction error, thinnest layer, mismatch) with the
  difference, the settings that differ (config and model options), and both runs' sections or
  3D views. The right view follows the left one's controls (plane, mode, colouring).
- **Regression** — `tessa fit`: R-style formulas, the summary and F-test, and diagnostics
  (*Fit* in the toolbar).

## Saving images

Charts, the section and 3D views, and the paper figures have a *Save Image* button (the
share icon): PNG at 1×, 2× or 3× the size on screen, with the same layout. The 3D view
renders itself again at that scale; figures are redrawn at it. `tessa plot --scale 2` does the
same for the command-line figures.

## Keyboard shortcuts

| Command | Shortcut |
| --- | --- |
| New Run | ⌘N |
| Open Configuration… | ⌘O |
| Save Configuration / Save As… | ⌘S / ⇧⌘S |
| Add Results Folder… | ⇧⌘O |
| Export Tables… | ⇧⌘E |
| Show in Finder | ⇧⌘R |
| Run / Stop | ⌘R / ⌘. |
| Run Again with These Settings | ⌥⌘R |
| Refresh Runs | ⇧⌘L |
| Toggle Sidebar / Inspector | ⌃⌘S / ⌥⌘I |
| History | ⌘Y |
| Setup, Run, Analyze | ⌃⌘1 … ⌃⌘3 |
| Overview, Grains, Section, Charts | ⌘1 … ⌘4 |
| Files, Log (Details) | ⌘5, ⌘6 |
| Study: Definition, Runs, Results | ⌘1 … ⌘3 |
| Open Study… | ⌥⌘O |
| Settings… | ⌘, |
| Bigger / Smaller / Actual Size (text) | ⌘+ / ⌘− / ⌘0 |
| Enter Full Screen | ⌃⌘F |

## Settings

*General*: the interface language; the appearance (*Dark*, the default, *Light* or *System*,
applied at once); the text size (100 % to 200 %, applied at once, also *View ▸ Bigger*,
*Smaller* and *Actual Size*: every font of the interface, the charts and the labels in the views
grows, and the sidebar and inspector widen with it); and the folders searched for runs (folders you run into are added automatically). *Tools*: status of the voro++ library and Neper (with its version, and whether its inputs are written for Neper 7 or for Neper 6 and older), and an optional
path to the Neper executable. Settings are stored in
`~/Library/Application Support/Tessa/settings.json`.

## Logo

Tessa's logo and app icon is the *Mirror* mark: lattice lines reflected across a twin boundary,
white on a navy gradient with the twin plane in light blue. `assets/logo/make-logos.py` writes
it (`mirror.svg`) with two companion marks, *Twinned grain* and *Laguerre cells*, in the
"midnight" scheme or the others it lists; `packaging/macos/icon/render-icon.cs` draws the same
mark at every icon size (`packaging/macos/make-icon.sh` builds `Tessa.icns`).

## Language

The interface is in English or Czech. *System* (the default) follows the first of macOS's
preferred languages, or the language chosen for Tessa alone under System Settings ▸ General ▸
Language & Region ▸ Applications, unless the package sets a default language (the
`TESSA_LANG` environment variable, `cs` or `en`; see [packaging](08-packaging.md));
Settings ▸ General can also fix it to English or Czech. The
language is applied at start, so a change takes effect after restarting Tessa. Numbers keep the
decimal point in both languages, as in configs, CSV files and the command line. Messages
from the command-line tool, config validation errors and the items macOS adds to the app menu
stay in English.

Translations are in `src/Tessa.Desktop/Localization/cs.json`, keyed by the English text
(`L.T` in code, `{l:T '…'}` in XAML; plurals list the Czech forms for 1, 2–4 and 5+ separated
by `|`). `LocalizationTests` fails when an interface string has no translation, when an entry
is no longer used, or when a translation changes a placeholder.
`TESSA_SCREENSHOTS=<dir> TESSA_SCREENSHOT_LANGUAGE=cs dotnet test tests/Tessa.Desktop.Tests`
renders every page in Czech for review.

## Tests

`tests/Tessa.Desktop.Tests` renders every page in light and dark appearance on Avalonia's
headless platform (real Skia rendering). To review the frames:

```bash
TESSA_SCREENSHOTS=/tmp/tessa-shots dotnet test tests/Tessa.Desktop.Tests
```
