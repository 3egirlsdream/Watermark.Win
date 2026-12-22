#!/bin/bash
set -euo pipefail
export PATH="$HOME/.cargo/bin:$HOME/.dotnet:$PATH"
dir=$(cd "$(dirname "$0")" && pwd)
out_dir="$dir/dist"
art_dir="$dir/artifacts"
mkdir -p "$out_dir" "$art_dir"

cargo build --manifest-path "$dir/Cargo.toml" --target wasm32-wasip1 --release
cp "$dir/target/wasm32-wasip1/release/watermark_plugin.wasm" "$out_dir/watermark_plugin.wasm"
cp "$dir/plugin.json" "$out_dir/plugin.json"
if [ -f "$dir/icon.png" ]; then
    cp "$dir/icon.png" "$out_dir/icon.png"
fi

ver=$(python3 -c 'import json,sys; print(json.load(open(sys.argv[1]))["version"])' "$dir/plugin.json")
pkg="$art_dir/Watermark.WasmPlugin-$ver.mexplug"
rm -f "$pkg"
pack_bin="/Users/jiangxinji/Documents/FKFinder/Plugins/PackTool/bin/Release/net10.0/osx-arm64/publish/mexplug-pack"
sdk_pack_bin="/Users/jiangxinji/Documents/Mac-Explorer-Plugins/vendor/sdk/tools/mexplug-pack"
if [ -x "$sdk_pack_bin" ]; then
    "$sdk_pack_bin" "$out_dir" "$pkg"
elif [ -x "$pack_bin" ]; then
    "$pack_bin" "$out_dir" "$pkg"
else
    dotnet run --project /Users/jiangxinji/Documents/FKFinder/Plugins/PackTool/MacExplorer.PluginPack.csproj -c Release -- "$out_dir" "$pkg"
fi
ls -lh "$out_dir/watermark_plugin.wasm" "$pkg" 2>/dev/null || true
