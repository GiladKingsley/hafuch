#!/bin/zsh
# Tests, builds and packs build/Hafuch-<version>.zip, ready to attach to a GitHub release. Publishes nothing.
set -e
cd "${0:a:h}"
./test.sh
./build.sh
codesign -dvv build/Hafuch.app 2>&1 | grep -q "Authority=Hafuch Release" || { echo "Not signed with the Hafuch Release certificate"; exit 1; }
version=$(plutil -extract CFBundleShortVersionString raw build/Hafuch.app/Contents/Info.plist)
zip=build/Hafuch-$version.zip
rm -f $zip && ditto -c -k --norsrc --noextattr --noqtn --keepParent build/Hafuch.app $zip
shasum -a 256 $zip
