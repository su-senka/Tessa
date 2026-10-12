# Tessa for Mac

The desktop app runs simulations, browses their results and hosts the analysis tools. It is
built with Avalonia and follows the macOS Human Interface Guidelines: menu bar commands with
standard shortcuts, a hideable sidebar and inspector, a settings window, the system font and
accent colour, light and dark appearance, and Increase Contrast.

```bash
dotnet run --project src/Tessa.Desktop
```

## Layout

- **Sidebar** — *Simulation*: New Run · *Runs*: every run found in your results folders,
  newest first (a "Modified" badge marks runs that used non-reference model options) ·
  *Tools*: Grain Structure, Orientation Sampling, Regression.
- **Toolbar** — the page title, run progress (stage and grain count; visible on every page
  while a run is going), Run / Stop, Show in Finder, inspector toggle.
- **Inspector** — details of the current page: a run's manifest (version, seed, parameters,
  model options, input checksums, platform), the configuration status, or the equivalent
  `tessa` command for the tools.

## Pages

- **New Run** — edit a configuration as a grouped form. Problems are shown next to the field
  they concern as you type; Run is enabled when the configuration is valid. *Run Again* on a
  run loads that run's exact configuration (including its seed) here.
- **Run** — *Overview* (grains, twinned grains, lamellae, twinned volume fraction, time per
  stage), *Grains* (sortable table — the accessible view of everything charted), *Charts*
  (propensity and volume-fraction distributions, propensity against threshold, lamella
  position and width density; hover for values), *Files* (open or show outputs), *Log*.
- **Grain Structure** — `tessa generate-inputs`: generates a tessellation, inner cells,
  neighbour matrix and orientations from the thesis model, shows the grain-size distribution,
  and **Use in New Run** points the configuration at the new files. Replacing existing inputs
  asks first.
- **Orientation Sampling** — `tessa sample-orientations` with a preview of the sample.
- **Regression** — `tessa fit`: R-style formulas, the summary and F-test, and diagnostics.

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
| Overview, Grains, Charts, Files, Log | ⌘1 … ⌘5 |
| Settings… | ⌘, |
| Enter Full Screen | ⌃⌘F |

## Settings

*General*: the folders searched for runs (folders you run into are added automatically).
*Tools*: status of the voro++ library and Neper, and an optional path to the Neper
executable. Settings are stored in `~/Library/Application Support/Tessa/settings.json`.

## Tests

`tests/Tessa.Desktop.Tests` renders every page in light and dark appearance on Avalonia's
headless platform (real Skia rendering). To review the frames:

```bash
TESSA_SCREENSHOTS=/tmp/tessa-shots dotnet test tests/Tessa.Desktop.Tests
```
