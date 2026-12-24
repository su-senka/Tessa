# Packaging

Tessa ships for macOS, Linux and Windows, self-contained (no .NET installation needed).

## Linux and Windows

```bash
packaging/portable/package.sh [--smoke]
```

run on Linux, or on Windows in Git Bash, builds into `artifacts/package/<rid>/`
(`linux-x64`, `linux-arm64`, `win-x64`):

| Output | Content |
| --- | --- |
| `tessa-cli-<version>-<rid>.tar.gz` / `.zip` | The command-line tool (`tessa`, the native library next to it), `QUICKSTART.txt`, and the tiny example with its parameter files, ready to run. Uses invariant globalization, so it needs no ICU. |
| `Tessa-<version>-<rid>.tar.gz` / `.zip` | The desktop app: `bin/Tessa`, `Resources/Example` (copied to the data folder on first start) and `Resources/Docs`. Linux needs an X11 or XWayland desktop with fontconfig. |

The native library links the C++ runtime statically (`native/CMakeLists.txt`): on Windows
no Visual C++ Redistributable is needed, on Linux only glibc (the packages are built on
Ubuntu 22.04, so glibc 2.35 or newer; .NET also needs OpenSSL's libssl, present on any
standard installation). `--smoke` unpacks the CLI archive into a temporary
folder and runs, exports and checks its example.

The `Package` workflow (`.github/workflows/package.yml`) builds both on GitHub Actions for
pull requests that touch packaging or the native code, for `v*` tags and on demand, runs
the smoke test, runs the Linux CLI once more in a bare `debian:bookworm-slim` container,
and attaches the archives to the run.

On Windows and Linux the desktop app shows its menu inside the window, uses Ctrl where
macOS uses ⌘ (⌃⌘ shortcuts become Ctrl+Alt, full screen is F11), and says Explorer or the
file manager instead of Finder (`src/Tessa.Desktop/Services/PlatformUi.cs`).

## macOS

```bash
packaging/macos/package.sh
```

builds, into `artifacts/package/<rid>/` (`osx-arm64` on Apple silicon, `osx-x64` on Intel):

| Output | Content |
| --- | --- |
| `Tessa.app` | The desktop app, self-contained: no .NET installation needed. macOS 14 or later. |
| `Tessa-<version>-<rid>.dmg` | Disk image with `Tessa.app` and a link to Applications. |
| `tessa-cli-<version>-<rid>.tar.gz` | The command-line tool: a single-file `tessa` and `libtessa_voro.dylib`, which must stay next to it, with `QUICKSTART.txt` and the tiny example, as in the Linux and Windows archives. |

Requirements are those of the build (.NET 10 SDK, CMake, Xcode Command Line Tools). The
native library is built for the Mac you package on, so the package has that Mac's
architecture. `--smoke` then unpacks the CLI archive and runs, exports and checks its
example.

The packages carry no paths of the checkout: the script publishes with deterministic
source paths and without PDBs (rebuilding `src/*/obj/Release`), and stops if the
checkout's path still turns up in a packaged file.

## Signing and notarization

Without options, everything is signed ad hoc. The app runs on the Mac that built it. On
other Macs, Gatekeeper blocks a downloaded copy until it is opened with right-click → Open
(or `xattr -dr com.apple.quarantine /Applications/Tessa.app`).

To distribute it, sign with a Developer ID and notarize:

```bash
# once: store App Store Connect credentials in the keychain
xcrun notarytool store-credentials tessa-notary --apple-id <id> --team-id <team>

packaging/macos/package.sh --sign "Developer ID Application: <Name> (<team>)" --notarize tessa-notary
```

This signs every file of the bundle with the hardened runtime and
`packaging/macos/Tessa.entitlements`. .NET needs `allow-jit` and
`allow-unsigned-executable-memory`. `disable-library-validation` lets `TESSA_NATIVE_LIB`
load a locally built voro++ library. The script then submits the disk image for notarization
and staples the ticket. `--bundle-id` changes the bundle identifier
(default `org.tessa.desktop`).

`--default-language cs` (or `en`) builds a copy that starts in that language while
Settings ▸ General ▸ Language is *System*. It writes `TESSA_LANG` into the `LSEnvironment`
of `Info.plist` before signing. Without it the app follows macOS's preferred languages.
A language chosen in Settings still wins. On Windows and Linux, set `TESSA_LANG=cs` in the
environment for the same effect.

## What the app contains

- `Contents/MacOS`: the published app (`Tessa`, the .NET runtime, Avalonia, `libtessa_voro.dylib`).
- `Contents/Resources/Tessa.icns`: the icon.
- `Contents/Resources/Example`: the tiny example with `assets/NiTi`. On first launch, when
  the app isn't running from a checkout, it is copied to
  `~/Library/Application Support/Tessa/Example` and opened. Runs write their results next
  to the config, and the signed bundle must not change.
- `Contents/Resources/Docs`: `README.md` and `docs/`, opened by Help → Tessa Help.

Neper is not bundled. Install it (for example with Homebrew). Apps started from Finder don't
inherit the shell's `PATH`, so Tessa also looks in `/opt/homebrew/bin` and `/usr/local/bin`,
and Settings → Tools can point at any Neper executable.

## Icon

`packaging/macos/Tessa.icns` is generated by `packaging/macos/make-icon.sh` from
`packaging/macos/icon/render-icon.cs`. It draws a small Laguerre tessellation of grains with
the twinned grain and its lamellae in the accent colour. The artwork is a full-bleed square;
macOS applies the rounded mask. Re-run the script after changing the drawing.
