#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
if [[ "$(uname -s)" != Darwin ]]; then
  echo "The macOS desktop native library must be built on macOS with Xcode command-line tools." >&2
  exit 1
fi
REQUESTED_ARCH="${1:-all}"
case "$REQUESTED_ARCH" in all) ARCHITECTURES=(arm64 x64) ;; arm64|x64) ARCHITECTURES=("$REQUESTED_ARCH") ;; *) echo "Usage: $0 [all|arm64|x64]" >&2; exit 1 ;; esac
JOBS="${JOBS:-$(sysctl -n hw.logicalcpu)}"
SDKROOT="$(xcrun --sdk macosx --show-sdk-path)"
CLANG="$(xcrun --sdk macosx --find clang)"
CLANGXX="$(xcrun --sdk macosx --find clang++)"
HOST_ARCH="$(uname -m)"
BUILD_TESTS="${WMI_MACOS_BUILD_TESTS:-ON}"

build_dependencies() {
  local build="$ROOT/native/build/libraw/osx-$arch" tiff_build="$ROOT/native/build/libtiff/osx-$arch"
  source "$ROOT/native/scripts/lib/build-ocio-static.sh"
  wmi_remove_generated_tree "$stage"; wmi_remove_generated_tree "$build"
  wmi_remove_generated_tree "$tiff_build"
  mkdir -p "$stage" "$build"
  (
    cd "$build"
    CC="$CLANG" CXX="$CLANGXX" AR="$(xcrun --find ar)" RANLIB="$(xcrun --find ranlib)" \
      CPPFLAGS="-I$WMI_OCIO_STAGE/include" LDFLAGS="-target $target -isysroot $SDKROOT -L$WMI_OCIO_STAGE/lib" \
      PKG_CONFIG_LIBDIR="$WMI_OCIO_STAGE/lib/pkgconfig" \
      ZLIB_CFLAGS="-I$WMI_OCIO_STAGE/include" ZLIB_LIBS="-lz" \
      CFLAGS="-target $target -isysroot $SDKROOT -O3 -fPIC -DLIBRAW_CALLOC_RAWSTORE" \
      CXXFLAGS="-target $target -isysroot $SDKROOT -O3 -fPIC -DLIBRAW_CALLOC_RAWSTORE" \
      "$ROOT/native/third_party/LibRaw-0.22.1/configure" --host="$host" --prefix="$stage" \
        --disable-shared --enable-static --disable-openmp --disable-lcms --disable-jpeg --disable-examples
    make -j"$JOBS"; make install
  )
  cmake -S "$ROOT/native/third_party/tiff-4.7.2" -B "$tiff_build" "${WMI_CMAKE_PLATFORM_ARGS[@]}" \
    -DCMAKE_BUILD_TYPE=Release -DCMAKE_INSTALL_PREFIX="$stage" -DCMAKE_INSTALL_LIBDIR=lib \
    -DCMAKE_PREFIX_PATH="$WMI_OCIO_STAGE" -DZLIB_ROOT="$WMI_OCIO_STAGE" \
    -DZLIB_LIBRARY="$WMI_OCIO_STAGE/lib/libz.a" -DZLIB_INCLUDE_DIR="$WMI_OCIO_STAGE/include" \
    -DBUILD_SHARED_LIBS=OFF -Dtiff-static=ON -Dtiff-cxx=OFF -Dtiff-tools=OFF -Dtiff-tests=OFF \
    -Dtiff-contrib=OFF -Dtiff-docs=OFF -Djpeg=OFF -Djbig=OFF -Dlzma=OFF -Dzstd=OFF \
    -Dwebp=OFF -Dlerc=OFF -Dlibdeflate=OFF -Dzlib=ON
  cmake --build "$tiff_build" --parallel "$JOBS"; cmake --install "$tiff_build"
}

build_slice() (
  local arch="$1" apple_arch host target stage wrapper_build binary
  apple_arch="$arch"; [[ "$arch" == x64 ]] && apple_arch=x86_64
  host="$apple_arch-apple-darwin"; [[ "$arch" == arm64 ]] && host=aarch64-apple-darwin
  target="$apple_arch-apple-macos11.0"
  WMI_OCIO_PLATFORM="osx-$arch"
  WMI_CMAKE_PLATFORM_ARGS=(-DCMAKE_C_COMPILER="$CLANG" -DCMAKE_CXX_COMPILER="$CLANGXX"
    -DCMAKE_OSX_ARCHITECTURES="$apple_arch" -DCMAKE_OSX_SYSROOT="$SDKROOT"
    -DCMAKE_OSX_DEPLOYMENT_TARGET=11.0 -DCMAKE_POSITION_INDEPENDENT_CODE=ON
    -DCMAKE_CXX_FLAGS=-DOCIO_HEADLESS_ENABLED)
  WMI_OCIO_STAGE="$ROOT/native/stage/ocio/$WMI_OCIO_PLATFORM"
  stage="$ROOT/native/stage/libraw/osx-$arch"
  wrapper_build="$ROOT/native/build/wrapper/osx-$arch"
  if [[ "${WMI_MACOS_DEPENDENCIES_RESTORED:-false}" == true ]]; then
    echo "Using cached compiled dependencies for osx-$arch"
  else
    build_dependencies
  fi
  rm -rf "$wrapper_build"
  cmake -S "$ROOT/native/Watermark.Imaging.Native" -B "$wrapper_build" "${WMI_CMAKE_PLATFORM_ARGS[@]}" \
    -DCMAKE_BUILD_TYPE=Release -DWMI_LIBRARY_TYPE=SHARED -DBUILD_TESTING="$BUILD_TESTS" \
    -DWMI_ENABLE_LIBRAW=ON -DWMI_ENABLE_TIFF=ON -DWMI_ENABLE_OCIO=ON \
    -DWMI_LIBRAW_ROOT="$stage" -DWMI_OCIO_ROOT="$WMI_OCIO_STAGE" \
    -DCMAKE_PREFIX_PATH="$stage;$WMI_OCIO_STAGE" -DZLIB_ROOT="$WMI_OCIO_STAGE" \
    -DZLIB_LIBRARY="$WMI_OCIO_STAGE/lib/libz.a" -DZLIB_INCLUDE_DIR="$WMI_OCIO_STAGE/include" \
    -DCMAKE_INSTALL_NAME_DIR=@rpath -DCMAKE_BUILD_WITH_INSTALL_NAME_DIR=ON
  cmake --build "$wrapper_build" --parallel "$JOBS"
  if [[ "$BUILD_TESTS" == ON ]]; then
    if [[ "$apple_arch" == "$HOST_ARCH" ]]; then
      ctest --test-dir "$wrapper_build" --output-on-failure
    else
      echo "Cross-compiled $apple_arch; native execution tests must also run on a matching macOS process."
    fi
  fi
  binary="$wrapper_build/libWatermark.Imaging.Native.dylib"
  xcrun lipo "$binary" -verify_arch "$apple_arch"
  local dependencies exports symbol
  dependencies="$(otool -L "$binary" | tail -n +2 | awk '{print $1}')"
  while IFS= read -r dependency; do
    case "$dependency" in @rpath/libWatermark.Imaging.Native.dylib|/usr/lib/*|/System/Library/*) ;; *) echo "Unpackaged native dependency: $dependency" >&2; exit 1 ;; esac
  done <<< "$dependencies"
  exports="$(xcrun nm -gU "$binary" | awk '{print $NF}')"
  while IFS= read -r symbol; do
    grep -Fxq "_$symbol" <<< "$exports" || { echo "Missing native ABI export: $symbol" >&2; exit 1; }
  done < <(sed -nE 's/^WMI_API .* (wmi_[a-z0-9_]+)\(.*/\1/p' "$ROOT/native/Watermark.Imaging.Native/include/watermark_imaging.h")
  mkdir -p "$ROOT/native/artifacts/osx-$arch"
  cp "$binary" "$ROOT/native/artifacts/osx-$arch/libWatermark.Imaging.Native.dylib"
  if [[ "$arch" == arm64 ]]; then
    WMI_MACOS_ARM64_ARTIFACT_ABI=4 bash "$ROOT/native/scripts/update-native-manifest.sh"
  else
    WMI_MACOS_X64_ARTIFACT_ABI=4 bash "$ROOT/native/scripts/update-native-manifest.sh"
  fi
)

for architecture in "${ARCHITECTURES[@]}"; do build_slice "$architecture"; done
echo "macOS desktop dynamic libraries are ready under native/artifacts/osx-*."
