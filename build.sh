#!/bin/zsh
# Builds build/Hafuch.app. With --install, also copies it to /Applications and opens it.
set -e
cd "${0:a:h}"
app=build/Hafuch.app version=1.0 macos=14.0
rm -rf $app && mkdir -p $app/Contents/{MacOS,Resources}
[[ -f Resources/Hafuch.icns ]] || { swift Tools/icon.swift build/Hafuch.iconset && iconutil -c icns build/Hafuch.iconset -o Resources/Hafuch.icns; }
# Without an explicit target, swiftc builds only for this Mac's own chip and macOS version.
swiftc -O -parse-as-library -target arm64-apple-macos$macos Core/*.swift App/*.swift -o build/Hafuch-arm64 & a=$!
swiftc -O -parse-as-library -target x86_64-apple-macos$macos Core/*.swift App/*.swift -o build/Hafuch-x86_64 & b=$!
wait $a; wait $b
lipo -create build/Hafuch-{arm64,x86_64} -output $app/Contents/MacOS/Hafuch
cp Resources/model.bin Resources/Hafuch.icns $app/Contents/Resources/
cat > $app/Contents/Info.plist <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
<key>CFBundleIdentifier</key><string>io.github.giladkingsley.hafuch</string>
<key>CFBundleName</key><string>Hafuch</string>
<key>CFBundleExecutable</key><string>Hafuch</string>
<key>CFBundleIconFile</key><string>Hafuch</string>
<key>CFBundlePackageType</key><string>APPL</string>
<key>CFBundleShortVersionString</key><string>$version</string>
<key>CFBundleVersion</key><string>1</string>
<key>LSMinimumSystemVersion</key><string>$macos</string>
<key>LSUIElement</key><true/>
</dict></plist>
PLIST
# The release certificate keeps the app's identity the same from build to build, so macOS can keep its permissions.
# Without it (on any Mac but the maintainer's) the build is signed for this Mac only.
identity=$(security find-identity -p codesigning | awk '/"Hafuch Release"/ { print $2; exit }')
codesign --force --sign ${identity:--} $app
echo "Built $app"
if [[ $1 == --install ]]; then
  pkill -x Hafuch || true
  rm -rf /Applications/Hafuch.app && cp -R $app /Applications/ && open /Applications/Hafuch.app
  echo "Installed and opened /Applications/Hafuch.app"
fi
