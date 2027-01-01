#!/bin/zsh
# Engine checks, plus the real app code driven against offscreen text boxes. Never types on your screen.
set -e
cd "${0:a:h}"
t=build/Tests.app/Contents
mkdir -p $t/{MacOS,Resources} && cp Resources/model.bin $t/Resources/
print '<?xml version="1.0" encoding="UTF-8"?><plist version="1.0"><dict><key>CFBundleIdentifier</key><string>local.hafuch.tests</string><key>CFBundleExecutable</key><string>Tests</string><key>LSUIElement</key><true/></dict></plist>' > $t/Info.plist
swiftc -O -parse-as-library Core/*.swift Tests/engine.swift -o build/engine-tests & a=$!
swiftc -parse-as-library Core/*.swift App/{Keyboard,Field,Settings,Window,Hafuch}.swift Tests/app.swift -o $t/MacOS/Tests & b=$!
wait $a; wait $b
build/engine-tests Resources/model.bin
$t/MacOS/Tests
