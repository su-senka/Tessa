#!/usr/bin/env bash
# Builds the Linux or Windows distribution of Tessa into artifacts/package/<rid>/:
#
#   tessa-cli-<version>-<rid>.tar.gz | .zip   the command-line tool (tessa + the native library)
#                                          with the tiny example, ready to run
#   Tessa-<version>-<rid>.tar.gz | .zip   the desktop app (bin/Tessa), its example and docs
#
# Both are self-contained: no .NET install is needed. Run on the target platform (the
# native library is built there): Linux, or Windows with Git Bash (as on GitHub Actions).
#
# Usage: packaging/portable/package.sh [--smoke]
#   --smoke   afterwards, unpack the CLI archive into a temporary folder and run its example
set -euo pipefail

root="$(cd "$(dirname "$0")/../.." && pwd)"
smoke=0
while [[ $# -gt 0 ]]; do
  case "$1" in
    --smoke) smoke=1; shift ;;
    -h|--help) sed -n '2,13p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;;
    *) echo "Unknown option: $1" >&2; exit 2 ;;
  esac
done

case "$(uname -s)-$(uname -m)" in
  Linux-x86_64) rid="linux-x64"; lib="libtessa_voro.so"; exe="" ;;
  Linux-aarch64) rid="linux-arm64"; lib="libtessa_voro.so"; exe="" ;;
  MINGW*-x86_64|MSYS*-x86_64|CYGWIN*-x86_64) rid="win-x64"; lib="tessa_voro.dll"; exe=".exe" ;;
  *) echo "Unsupported platform $(uname -s) $(uname -m); on macOS use packaging/macos/package.sh." >&2; exit 1 ;;
esac

version="$(sed -n 's:.*<VersionPrefix>\(.*\)</VersionPrefix>.*:\1:p' "$root/Directory.Build.props")"
commit="$(git -C "$root" rev-parse --short HEAD 2>/dev/null || echo unknown)"
out="$root/artifacts/package/$rid"
cli="tessa-cli-$version-$rid"
app="Tessa-$version-$rid"

echo "==> Tessa $version ($commit), $rid"
rm -rf "$out"
mkdir -p "$out/$cli" "$out/$app/bin"

echo "==> Publishing"
# The CLI uses invariant globalization: it formats everything with the invariant culture
# anyway, and then it doesn't need ICU (minimal servers and containers lack it).
dotnet publish "$root/src/Tessa.Cli" -c Release -r "$rid" --self-contained -p:PublishSingleFile=true \
  -p:InvariantGlobalization=true -o "$out/cli" -v quiet -nologo
dotnet publish "$root/src/Tessa.Desktop" -c Release -r "$rid" --self-contained -o "$out/$app/bin" -v quiet -nologo
for file in "$out/cli/$lib" "$out/$app/bin/$lib"; do
  [[ -f "$file" ]] || { echo "$file is missing" >&2; exit 1; }
done
rm -f "$out/$app/bin/"*.pdb

echo "==> Assembling"
cp "$out/cli/tessa$exe" "$out/cli/$lib" "$out/$cli/"
for target in "$out/$cli" "$out/$app/Resources/Example"; do
  mkdir -p "$target/examples" "$target/assets"
  cp -R "$root/examples/tiny" "$target/examples/"
  rm -rf "$target/examples/tiny/result"
  cp -R "$root/assets/NiTi" "$target/assets/"
done
mkdir -p "$out/$app/Resources/Docs"
cp "$root/README.md" "$out/$app/Resources/Docs/"
cp -R "$root/docs" "$out/$app/Resources/Docs/"
cp "$root/README.md" "$out/$cli/"
if [[ "$rid" == win-* ]]; then
  requirements="Windows 10 or 11, 64-bit."
else
  requirements="Linux: glibc 2.35 or newer (Ubuntu 22.04, Debian 12, RHEL 9 and later) and OpenSSL (libssl), as on any standard installation."
fi
sed -e "s/@VERSION@/$version/g" -e "s/@COMMIT@/$commit/g" -e "s/@RID@/$rid/g" -e "s/@EXE@/$exe/g" \
    -e "s/@LIB@/$lib/g" -e "s/@REQUIREMENTS@/$requirements/g" \
  "$root/packaging/portable/QUICKSTART.txt.in" > "$out/$cli/QUICKSTART.txt"
sed -e "s/@VERSION@/$version/g" -e "s/@COMMIT@/$commit/g" -e "s/@RID@/$rid/g" -e "s/@EXE@/$exe/g" \
  "$root/packaging/portable/README-desktop.txt.in" > "$out/$app/README.txt"

echo "==> Archives"
archive() {
  local name="$1"
  if [[ "$rid" == win-* ]]; then
    (cd "$out" && powershell.exe -NoProfile -Command "Compress-Archive -Path '$name' -DestinationPath '$name.zip' -Force")
  else
    tar -czf "$out/$name.tar.gz" -C "$out" "$name"
  fi
}
archive "$cli"
archive "$app"

if [[ $smoke -eq 1 ]]; then
  echo "==> Smoke test: the CLI archive on its own example"
  tmp="$(mktemp -d)"
  if [[ "$rid" == win-* ]]; then
    (cd "$tmp" && powershell.exe -NoProfile -Command "Expand-Archive -Path '$(cygpath -w "$out/$cli.zip")' -DestinationPath .")
  else
    tar -xzf "$out/$cli.tar.gz" -C "$tmp"
  fi
  (
    cd "$tmp/$cli"
    ./tessa$exe doctor || true
    ./tessa$exe run --config examples/tiny/config.json --run-id smoke --no-neper
    test -f examples/tiny/result/runs/smoke/run.json
    test -f examples/tiny/result/runs/smoke/artifacts/geometry/nested.tess
    ./tessa$exe export examples/tiny/result --out tables
    test -f tables/runs.csv
  )
  rm -rf "$tmp"
  echo "==> Smoke test passed"
fi

rm -rf "$out/cli" "$out/$cli" "$out/$app"
echo "==> Done: $out"
ls -1 "$out"
