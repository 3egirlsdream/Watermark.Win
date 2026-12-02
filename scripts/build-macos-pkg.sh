#!/usr/bin/env bash
# 构建 macOS（Mac Catalyst）侧载分发包：
#   .app 使用 Developer ID Application 证书签名（自带完整 .NET 运行时与原生库，自包含）；
#   .pkg 不做 Installer 签名，安装后由 postinstall 清除 quarantine，实现免公证侧载。
#
# 用法：scripts/build-macos-pkg.sh
#
# 环境变量：
#   MACOS_CODESIGN_IDENTITY  签名身份；默认自动探测第一个 Developer ID Application。
#                            传 "-" 可用 ad-hoc 签名做本机冒烟测试（产物仅限本机运行）。
#   MACOS_CODESIGN_PROVISION 可选 provisioning profile 名称（App Store 提审场景才需要）。
#   MACOS_RIDS               目标架构，默认 "maccatalyst-x64;maccatalyst-arm64"（通用二进制）；
#                            传 maccatalyst-arm64 可只构建 Apple Silicon。
#   MACOS_VERSION            覆盖版本号；默认读取 csproj 的 ApplicationDisplayVersion。
#   MACOS_OUTPUT_DIR         产物目录；默认 deliverables/litograph-$MACOS_VERSION。
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PROJECT="$REPO_ROOT/Watermark.Andorid/Watermark.Andorid.csproj"
FRAMEWORK="net8.0-maccatalyst"
APP_NAME="Litograph"
ENTITLEMENTS="Platforms/MacCatalyst/Entitlements.plist"
PKG_SCRIPTS="$REPO_ROOT/scripts/macos-pkg"
PKG_IDENTIFIER="com.top.thankful.watermark.andorid.pkg"
CONFIGURATION="${MACOS_CONFIGURATION:-Release}"
RIDS="${MACOS_RIDS:-maccatalyst-x64;maccatalyst-arm64}"

log() { printf '\n==> %s\n' "$*"; }
die() { printf 'ERROR: %s\n' "$*" >&2; exit 1; }

[[ "$(uname -s)" == "Darwin" ]] || die "只能在 macOS 上构建。"
command -v dotnet >/dev/null || die "未安装 dotnet。"
command -v pkgbuild >/dev/null || die "未找到 pkgbuild，需要完整 Xcode 命令行工具。"

if [[ -z "${MACOS_VERSION:-}" ]]; then
    MACOS_VERSION="$(sed -n 's:.*<ApplicationDisplayVersion>\(.*\)</ApplicationDisplayVersion>.*:\1:p' "$PROJECT" | head -n1)"
fi
[[ -n "$MACOS_VERSION" ]] || die "无法从 csproj 读取 ApplicationDisplayVersion，可用 MACOS_VERSION 指定。"

if [[ -z "${MACOS_CODESIGN_IDENTITY:-}" ]]; then
    MACOS_CODESIGN_IDENTITY="$(security find-identity -v -p codesigning 2>/dev/null | awk -F'"' '/Developer ID Application/{print $2; exit}')"
fi
[[ -n "$MACOS_CODESIGN_IDENTITY" ]] || die "未找到 Developer ID Application 证书；可用 MACOS_CODESIGN_IDENTITY=- 做 ad-hoc 冒烟测试。"

OUT_DIR="${MACOS_OUTPUT_DIR:-$REPO_ROOT/deliverables/litograph-$MACOS_VERSION}"
BIN_ROOT="$REPO_ROOT/Watermark.Andorid/bin/$CONFIGURATION/$FRAMEWORK"

log "dotnet publish（$CONFIGURATION，$RIDS，自包含）"
# 单/双 RID 切换过的本机中间产物可能残留错误架构的原生库（lipo 合并会失败），打包前强制清理。
rm -rf "$REPO_ROOT/Watermark.Andorid/bin/$CONFIGURATION/$FRAMEWORK" \
       "$REPO_ROOT/Watermark.Andorid/obj/$CONFIGURATION/$FRAMEWORK"
PUBLISH_ARGS=(
    publish "$PROJECT"
    --framework "$FRAMEWORK"
    --configuration "$CONFIGURATION"
    -p:MacDistributionChannel=Direct
    -p:RuntimeIdentifiers=\"$RIDS\"
    # Mac Catalyst 默认 EnableCodeSigning=false，签名检测任务会忽略 CodesignKey 回落到 ad-hoc。
    -p:EnableCodeSigning=true
    -p:CodesignEntitlements="$ENTITLEMENTS"
    -m:1
)
if [[ -n "${MACOS_CODESIGN_PROVISION:-}" ]]; then
    PUBLISH_ARGS+=(-p:CodesignProvision="$MACOS_CODESIGN_PROVISION")
else
    PUBLISH_ARGS+=(-p:CodesignRequireProvisioningProfile=false)
fi
if [[ "$MACOS_CODESIGN_IDENTITY" == "-" ]]; then
    PUBLISH_ARGS+=(-p:CodesignKey=-)
else
    PUBLISH_ARGS+=("-p:CodesignKey=$MACOS_CODESIGN_IDENTITY")
fi
(cd "$REPO_ROOT" && dotnet "${PUBLISH_ARGS[@]}")

log "定位发布产物"
CANDIDATES="$(find "$BIN_ROOT" -maxdepth 5 -name "$APP_NAME.app" -type d -prune -print 2>/dev/null || true)"
[[ -n "$CANDIDATES" ]] || die "发布目录中未找到 $APP_NAME.app。"
PUBLISH_MATCH="$(printf '%s\n' "$CANDIDATES" | grep '/publish/' | head -n1 || true)"
if [[ -n "$PUBLISH_MATCH" ]]; then
    APP_PATH="$PUBLISH_MATCH"
else
    APP_PATH="$(printf '%s\n' "$CANDIDATES" | while IFS= read -r p; do stat -f '%m %N' "$p"; done | sort -rn | head -n1 | cut -d' ' -f2-)"
fi
echo "使用: $APP_PATH"

EXECUTABLE="$APP_PATH/Contents/MacOS/$APP_NAME"
[[ -x "$EXECUTABLE" ]] || die "应用包缺少主执行文件 $EXECUTABLE。"
if [[ "$RIDS" == *';'* ]]; then
    ARCHS="$(lipo -archs "$EXECUTABLE")"
    [[ "$ARCHS" == *x86_64* && "$ARCHS" == *arm64* ]] || die "期望通用二进制，实际架构: $ARCHS（产物路径: $APP_PATH）"
fi

log "校验代码签名"
codesign --verify --deep --strict --verbose=2 "$APP_PATH"
codesign -dv --verbose=2 "$APP_PATH" 2>&1 | sed -n '1,12p'
if [[ "$MACOS_CODESIGN_IDENTITY" != "-" ]]; then
    # 未公证的 Developer ID 应用会被 Gatekeeper 拒绝，属预期；侧载流程靠 postinstall 清除 quarantine。
    spctl -a -vv -t exec "$APP_PATH" 2>&1 | sed 's/^/    /' || true
fi

log "打包未签名 .pkg（侧载模式）"
WORK_DIR="$(mktemp -d)"
trap 'rm -rf "$WORK_DIR"' EXIT
STAGE="$WORK_DIR/Applications"
mkdir -p "$STAGE"
/usr/bin/ditto --noextattr "$APP_PATH" "$STAGE/$APP_NAME.app"

PKG_PATH="$WORK_DIR/$APP_NAME-$MACOS_VERSION.pkg"
pkgbuild \
    --root "$STAGE" \
    --identifier "$PKG_IDENTIFIER" \
    --version "$MACOS_VERSION" \
    --install-location "/Applications" \
    --scripts "$PKG_SCRIPTS" \
    "$PKG_PATH"

mkdir -p "$OUT_DIR"
mv "$PKG_PATH" "$OUT_DIR/"
(cd "$OUT_DIR" && shasum -a 256 "$APP_NAME-$MACOS_VERSION.pkg" > SHA256SUMS.txt)

log "完成"
ls -lh "$OUT_DIR/$APP_NAME-$MACOS_VERSION.pkg"
cat <<EOF

侧载安装说明：
  1. 双击 .pkg 若被 Gatekeeper 拦截，任选其一：
     - 右键 .pkg -> 打开 -> 再点「打开」；
     - 终端执行: xattr -d com.apple.quarantine $OUT_DIR/$APP_NAME-$MACOS_VERSION.pkg
     - 终端执行: sudo installer -pkg $OUT_DIR/$APP_NAME-$MACOS_VERSION.pkg -target /
  2. 安装到 /Applications/$APP_NAME.app，postinstall 已清除 quarantine，可直接启动。
EOF
