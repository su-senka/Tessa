# Tessa documentation

In the order you'd use them: start the app, make inputs, choose the model, then run, mesh and
analyse.

| Page | What it covers |
| --- | --- |
| [01 Desktop app](01-desktop.md) | Tessa for Mac: layout, pages, shortcuts, settings, language |
| [02 Generating inputs](02-generating-inputs.md) | `tessa generate-inputs`: tessellation, inner cells, neighbours, orientations, morphological texture, the interaction model |
| [03 Model options](03-model-options.md) | The config's `model` section: corrections of the original code, the min-TSED search, neighbour coupling, the lamella model options |
| [04 Exact nested geometry](04-geometry.md) | The exact geometry every run builds: files, numbering, checks |
| [05 Meshing](05-meshing.md) | `tessa mesh`: Gmsh, C3D10 `2scale.inp`, sliver removal, quality report |
| [06 Studies](06-studies.md) | `tessa study` and `tessa plot`: grids of runs, seeds, tables, figures, sections |
| [07 Virtual EBSD](07-ebsd.md) | `tessa ebsd`: `.ang`/`.ctf` maps with ground truth, for MTEX and orix |
| [08 Packaging](08-packaging.md) | Self-contained builds for macOS, Linux and Windows |

The command-line overview is in the [README](../README.md).
