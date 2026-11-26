#!/bin/bash
set -euo pipefail

rid="${1:-osx-$(uname -m | sed 's/aarch64/arm64/;s/x86_64/x64/')}"
case "$rid:$(uname -m)" in
    osx-arm64:arm64|osx-x64:x86_64) ;;
    *) printf 'Build on a Mac matching the requested architecture: %s\n' "$rid" >&2; exit 1 ;;
esac

root="$(cd "$(dirname "$0")/.." && pwd)"
work="$(mktemp -d "${TMPDIR:-/tmp}/disc-studio-mac.XXXXXXXX")"
trap 'rm -rf "$work"' EXIT
output="$root/artifacts/avalonia/$rid"
app="$work/DiscImageStudio.app"
contents="$app/Contents"
mkdir -p "$contents/MacOS/tools" "$contents/Resources" "$output"

HOMEBREW_NO_AUTO_UPDATE=1 brew fetch --force-bottle cdrtools
HOMEBREW_NO_AUTO_UPDATE=1 brew fetch --build-from-source cdrtools
bottle="$(brew --cache cdrtools)"
source_archive="$(brew --cache --build-from-source cdrtools)"
mkdir "$work/bottle"
tar -xzf "$bottle" -C "$work/bottle"
package_dir="$(find "$work/bottle/cdrtools" -mindepth 1 -maxdepth 1 -type d -print -quit)"
test -n "$package_dir"
case "$rid" in osx-arm64) arch=arm64 ;; osx-x64) arch=x86_64 ;; esac
lipo -verify_arch "$arch" "$package_dir/bin/cdrecord"
if otool -L "$package_dir/bin/cdrecord" | tail -n +2 | grep -Ev '^[[:space:]]*(/usr/lib/|/System/Library/)' ; then
    printf 'cdrecord has non-system dynamic dependencies.\n' >&2
    exit 1
fi

dotnet publish "$root/src/DiscImageStudio.Avalonia/DiscImageStudio.Avalonia.csproj" \
    -c Release -r "$rid" --self-contained true -o "$contents/MacOS"
install -m 755 "$package_dir/bin/cdrecord" "$contents/MacOS/tools/cdrecord"
cp "$package_dir/COPYING" "$contents/Resources/cdrtools-COPYING"
cp "$source_archive" "$contents/Resources/cdrtools-source.tar.gz"
cp "$root/LICENSE" "$contents/Resources/LICENSE"
cp "$root/THIRD-PARTY-NOTICES.txt" "$contents/Resources/THIRD-PARTY-NOTICES.txt"

cat > "$contents/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
<key>CFBundleExecutable</key><string>DiscImageStudio.Avalonia</string>
<key>CFBundleIdentifier</key><string>org.discimagestudio.avalonia</string>
<key>CFBundleName</key><string>Disc Image Studio</string>
<key>CFBundlePackageType</key><string>APPL</string>
<key>CFBundleVersion</key><string>1</string>
<key>NSHighResolutionCapable</key><true/>
</dict></plist>
PLIST

codesign --force --sign - "$contents/MacOS/tools/cdrecord"
codesign --force --deep --sign - "$app"
archive="$output/DiscImageStudio-Avalonia-$rid.zip"
ditto -c -k --keepParent "$app" "$archive"
printf '%s\n' "$archive"
