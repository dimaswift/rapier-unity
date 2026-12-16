#!/bin/sh
set -eu
cd "$(dirname "$0")"
cargo build --release --locked
case "$(uname -s)" in
 Darwin)
    mkdir -p ../Plugins/macOS
    cp target/release/librapier_unity.dylib target/librapier_unity.dylib
    codesign --force --sign - target/librapier_unity.dylib
    mv target/librapier_unity.dylib ../Plugins/macOS/librapier_unity.dylib ;;
 Linux)
    mkdir -p ../Plugins/Linux
    cp target/release/librapier_unity.so ../Plugins/Linux/ ;;
 *) echo 'Copy the built cdylib into the target plugin folder.' ;;
esac
