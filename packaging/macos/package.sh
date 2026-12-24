#!/usr/bin/env bash
# Builds the macOS distribution of Tessa into artifacts/package/<rid>/:
#
#   Tessa.app                          the desktop app (self-contained, no .NET install needed)
#   Tessa-<version>-<rid>.dmg          disk image with Tessa.app and an Applications link
#   tessa-cli-<version>-<rid>.tar.gz   the command-line tool (tessa + libtessa_voro.dylib)
#                                      with the tiny example and QUICKSTART.txt, ready to run
#
# Usage: packaging/macos/package.sh [--sign <identity>] [--notarize <keychain profile>]
#                                   [--bundle-id <id>] [--default-language cs|en] [--no-dmg]
#                                   [--smoke]
#
# --smoke: afterwards, unpack the CLI archive into a temporary folder and run its example.
#
# --default-language sets the language the app uses when Settings says "System" (it
# writes TESSA_LANG into Info.plist's LSEnvironment); without it the app follows macOS.
#
# Without --sign the app is signed ad hoc: it runs on this Mac, and elsewhere after
# right-click → Open. With a "Developer ID Application" identity it is signed with the
# hardened runtime; --notarize then submits the disk image with notarytool and staples it
# (create the profile once with `xcrun notarytool store-credentials`).
#
# The native library is built for this Mac's architecture, so the package is too.
set -euo pipefail

root="$(cd "$(dirname "$0")/../.." && pwd)"
here="$root/packaging/macos"
identity=""
notary_profile=""
bundle_id="org.tessa.desktop"
make_dmg=1
smoke=0
default_language=""

while [[ $# -gt 0 ]]; do
  case "$1" in
    --sign) identity="$2"; shift 2 ;;
    --notarize) notary_profile="$2"; shift 2 ;;
    --bundle-id) bundle_id="$2"; shift 2 ;;
    --default-language) default_language="$2"; shift 2 ;;
    --no-dmg) make_dmg=0; shift ;;
    --smoke) smoke=1; shift ;;
    -h|--help) sed -n '2,23p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;;
    *) echo "Unknown option: $1" >&2; exit 2 ;;
  esac
done
if [[ -n "$default_language" && "$default_language" != "cs" && "$default_language" != "en" ]]; then
  echo "--default-language takes cs or en." >&2
  exit 2
fi
if [[ -n "$notary_profile" && -z "$identity" ]]; then
  echo "--notarize needs --sign with a Developer ID identity." >&2
  exit 2
fi

case "$(uname -m)" in
  arm64) rid="osx-arm64" ;;
  x86_64) rid="osx-x64" ;;
  *) echo "Unsupported architecture: $(uname -m)" >&2; exit 1 ;;
esac

version="$(sed -n 's:.*<VersionPrefix>\(.*\)</VersionPrefix>.*:\1:p' "$root/Directory.Build.props")"
build="$(git -C "$root" rev-list --count HEAD 2>/dev/null || echo 0)"
commit="$(git -C "$root" rev-parse --short HEAD 2>/dev/null || echo unknown)"
out="$root/artifacts/package/$rid"
app="$out/Tessa.app"

echo "==> Tessa $version ($commit), $rid"
rm -rf "$out"
mkdir -p "$out"

echo "==> Publishing"
# The packages are published for others: no paths of this checkout in them. Deterministic
# source paths map it to /_/, and without PDBs no PDB path is written (Avalonia's XAML
# compiler rewrites the assemblies and would put the local one back). Release obj/ and
# bin/ are rebuilt so nothing compiled without these settings is reused.
rm -rf "$root"/src/*/obj/Release "$root"/src/*/bin/Release
publish=(-c Release -r "$rid" --self-contained -p:ContinuousIntegrationBuild=true -p:DebugType=none -v quiet -nologo)
dotnet publish "$root/src/Tessa.Desktop" "${publish[@]}" -o "$out/desktop"
dotnet publish "$root/src/Tessa.Cli" "${publish[@]}" -p:PublishSingleFile=true -o "$out/cli"
for dir in "$out/desktop" "$out/cli"; do
  [[ -f "$dir/libtessa_voro.dylib" ]] || { echo "libtessa_voro.dylib missing from $dir" >&2; exit 1; }
done

echo "==> Assembling Tessa.app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
cp -R "$out/desktop/." "$app/Contents/MacOS/"
rm -f "$app/Contents/MacOS/"*.pdb
sed -e "s/@VERSION@/$version/g" -e "s/@BUILD@/$build/g" -e "s/@COMMIT@/$commit/g" \
    -e "s/@BUNDLE_ID@/$bundle_id/g" "$here/Info.plist.in" > "$app/Contents/Info.plist"
if [[ -n "$default_language" ]]; then
  # Before signing: the signature covers Info.plist.
  plutil -insert LSEnvironment -json "{\"TESSA_LANG\":\"$default_language\"}" "$app/Contents/Info.plist"
fi
plutil -lint "$app/Contents/Info.plist" > /dev/null
[[ -f "$here/Tessa.icns" ]] || "$here/make-icon.sh"
cp "$here/Tessa.icns" "$app/Contents/Resources/Tessa.icns"

# The example run (copied to Application Support on first launch) and the documentation.
example="$app/Contents/Resources/Example"
mkdir -p "$example/examples" "$example/assets" "$app/Contents/Resources/Docs"
rsync -a --exclude result --exclude .DS_Store "$root/examples/tiny" "$example/examples/"
rsync -a --exclude .DS_Store "$root/assets/NiTi" "$example/assets/"
cp "$root/README.md" "$app/Contents/Resources/Docs/"
rsync -a --exclude .DS_Store "$root/docs" "$app/Contents/Resources/Docs/"

echo "==> Signing"
sign() {
  if [[ -n "$identity" ]]; then
    codesign --force --timestamp --options runtime --entitlements "$here/Tessa.entitlements" \
      --sign "$identity" "$@"
  else
    codesign --force --sign - "$@"
  fi
}
# Signatures can't cover extended attributes (Finder info, provenance), so drop them first.
xattr -cr "$app"
# Inside out: every file in Contents/MacOS (.NET keeps its managed assemblies next to the
# executable, and codesign only seals the bundle when they are signed too), then the app.
while IFS= read -r -d '' file; do
  sign "$file"
done < <(find "$app/Contents/MacOS" -type f ! -name Tessa -print0)
sign "$app/Contents/MacOS/Tessa"
sign "$app"
codesign --verify --strict --deep "$app"

# The CLI with the same example, README and QUICKSTART.txt as the Linux and Windows ones.
cli="$out/tessa-cli-$version-$rid"
mkdir -p "$cli/examples" "$cli/assets"
cp "$out/cli/tessa" "$out/cli/libtessa_voro.dylib" "$cli/"
rsync -a --exclude result --exclude .DS_Store "$root/examples/tiny" "$cli/examples/"
rsync -a --exclude .DS_Store "$root/assets/NiTi" "$cli/assets/"
cp "$root/README.md" "$cli/"
requirements="macOS 14 or later. If macOS refuses to run a downloaded tessa, run xattr -dr com.apple.quarantine . in this folder."
sed -e "s/@VERSION@/$version/g" -e "s/@COMMIT@/$commit/g" -e "s/@RID@/$rid/g" -e "s/@EXE@//g" \
    -e "s/@LIB@/libtessa_voro.dylib/g" -e "s/@REQUIREMENTS@/$requirements/g" \
  "$root/packaging/portable/QUICKSTART.txt.in" > "$cli/QUICKSTART.txt"
for file in "$cli/tessa" "$cli/libtessa_voro.dylib"; do sign "$file"; done
xattr -cr "$cli"
tar -czf "$cli.tar.gz" -C "$out" "$(basename "$cli")"

echo "==> Checking for local paths"
if grep -rlas -- "$root" "$app" "$cli"; then
  echo "The files above contain this checkout's path ($root)." >&2
  exit 1
fi

if [[ $make_dmg -eq 1 ]]; then
  echo "==> Disk image"
  dmg="$out/Tessa-$version-$rid.dmg"
  staging="$out/dmg"
  mkdir -p "$staging"
  cp -R "$app" "$staging/"
  ln -s /Applications "$staging/Applications"
  hdiutil create -quiet -volname "Tessa $version" -srcfolder "$staging" -fs HFS+ -format UDZO -ov "$dmg"
  rm -rf "$staging"
  if [[ -n "$identity" ]]; then codesign --force --timestamp --sign "$identity" "$dmg"; fi

  if [[ -n "$notary_profile" ]]; then
    echo "==> Notarizing"
    xcrun notarytool submit "$dmg" --keychain-profile "$notary_profile" --wait
    xcrun stapler staple "$dmg"
  fi
fi

if [[ $smoke -eq 1 ]]; then
  echo "==> Smoke test: the CLI archive on its own example"
  tmp="$(mktemp -d)"
  tar -xzf "$cli.tar.gz" -C "$tmp"
  (
    cd "$tmp/$(basename "$cli")"
    ./tessa doctor || true
    ./tessa run --config examples/tiny/config.json --run-id smoke --no-neper
    test -f examples/tiny/result/runs/smoke/run.json
    test -f examples/tiny/result/runs/smoke/artifacts/geometry/nested.tess
    ./tessa export examples/tiny/result --out tables
    test -f tables/runs.csv
  )
  rm -rf "$tmp"
  echo "==> Smoke test passed"
fi

rm -rf "$out/desktop" "$out/cli" "$cli"
echo "==> Done: $out"
ls -1 "$out"
