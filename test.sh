#!/bin/zsh
# Engine checks, plus the real app code driven against offscreen text boxes. Never types on your screen.
set -e
cd "${0:a:h}"
mkdir -p build
swiftc -O -parse-as-library Core/*.swift Tests/engine.swift -o build/engine-tests & a=$!
swiftc -parse-as-library Core/*.swift App/{Keyboard,Field,Settings,Window,Hafuch}.swift Tests/app.swift -o build/app-tests & b=$!
wait $a; wait $b
build/engine-tests Resources/model.bin
# The groups run side by side, each as an app of its own so that they do not share settings.
groups=(basics automatic nonstop held own box) running=() failed=()
for group in $groups; do
  t=build/Tests/$group.app/Contents
  mkdir -p $t/{MacOS,Resources} && cp Resources/model.bin $t/Resources/ && cp build/app-tests $t/MacOS/Tests
  print '<?xml version="1.0" encoding="UTF-8"?><plist version="1.0"><dict><key>CFBundleIdentifier</key><string>local.hafuch.tests.'$group'</string><key>CFBundleExecutable</key><string>Tests</string><key>LSUIElement</key><true/></dict></plist>' > $t/Info.plist
  GROUP=$group $t/MacOS/Tests > build/Tests/$group.log 2>&1 &
  running+=($!)
done
for i in {1..$#groups}; do wait $running[i] || failed+=($groups[i]); done
cat build/Tests/*.log
[[ -z $failed ]] || { echo "Failed: $failed"; exit 1; }
