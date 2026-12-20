#!/usr/bin/env bash
# 在 debian-13 (aarch64) 上构建 O4 的 linux-arm64 .deb。不安装、不启动软件。
set -euo pipefail

ASSETS="$(cd "$(dirname "$0")" && pwd)"
BUILD_ROOT="$(cd "$ASSETS/../.." && pwd)"
PCLNEO="$BUILD_ROOT/pclneo"
PCLCPP="$BUILD_ROOT/pclcpp"
OUT="$ASSETS/out"
PKG_NAME="o4"
PKG_VER="1.0.0"
PKG_ARCH="arm64"
DEB="$OUT/${PKG_NAME}_${PKG_VER}_${PKG_ARCH}.deb"
STAGE="$OUT/${PKG_NAME}_${PKG_VER}_${PKG_ARCH}"
DOTNET="$HOME/.dotnet/dotnet"
TAOWA_ZIP="$ASSETS/taowa/easytier-linux-aarch64-v2.6.4.zip"
TAOWA_URL="https://github.com/EasyTier/EasyTier/releases/download/v2.6.4/easytier-linux-aarch64-v2.6.4.zip"

mkdir -p "$OUT" "$ASSETS/taowa"

echo "[1/5] C++ 核心"
cmake -S "$PCLCPP" -B "$PCLCPP/build-linux" \
    -DCMAKE_BUILD_TYPE=Release -DPCL_BUILD_ABI_SMOKE=OFF
cmake --build "$PCLCPP/build-linux" --target pclcli pclmcp pclabi -j"$(nproc)"

echo "[2/5] .NET 单文件发布"
"$DOTNET" publish "$PCLNEO/PCL.Neo/PCL.Neo.csproj" \
    -c Release -r linux-arm64 --self-contained true -p:UseAppHost=true \
    -o "$OUT/publish"

echo "[3/5] 陶瓦联机核心"
if [ ! -s "$TAOWA_ZIP" ]; then
    curl -fL --retry 3 -o "$TAOWA_ZIP" "$TAOWA_URL"
fi
rm -rf "$OUT/taowa-extract"
mkdir -p "$OUT/taowa-extract"
unzip -o -q "$TAOWA_ZIP" -d "$OUT/taowa-extract"
CORE="$(find "$OUT/taowa-extract" -type f -name easytier-core | head -n 1)"
if [ -z "$CORE" ]; then echo "[ERR] 压缩包里没有 easytier-core" >&2; exit 1; fi

echo "[4/5] 组装目录"
rm -rf "$STAGE"
mkdir -p "$STAGE/DEBIAN" "$STAGE/opt/o4/taowa" \
    "$STAGE/usr/bin" "$STAGE/usr/share/applications" \
    "$STAGE/usr/share/icons/hicolor/1024x1024/apps" \
    "$STAGE/usr/share/icons/hicolor/scalable/apps"

cp -a "$OUT/publish/." "$STAGE/opt/o4/"
cp "$PCLCPP/build-linux/cli/pclcli" "$STAGE/opt/o4/pclcli"
cp "$PCLCPP/build-linux/mcp/pclmcp" "$STAGE/opt/o4/pclmcp"
cp "$PCLCPP/build-linux/core/libpcl.so" "$STAGE/opt/o4/libpcl.so"
cp "$CORE" "$STAGE/opt/o4/taowa/taowa"
chmod 755 "$STAGE/opt/o4/PCL.Neo" "$STAGE/opt/o4/pclcli" \
    "$STAGE/opt/o4/pclmcp" "$STAGE/opt/o4/taowa/taowa"

for F in LICENSE LICENSE.Core; do cp "$PCLNEO/$F" "$STAGE/opt/o4/$F"; done
for F in FEATURES.md SERVICE_AGREEMENT.md; do cp "$PCLNEO/docs/$F" "$STAGE/opt/o4/$F"; done

cp "$PCLNEO/PCL.Neo/Assets/Icon.png" "$STAGE/usr/share/icons/hicolor/1024x1024/apps/o4.png"
cp "$PCLNEO/PCL.Neo/Assets/PCL-O4.svg" "$STAGE/usr/share/icons/hicolor/scalable/apps/o4.svg"
ln -s /opt/o4/PCL.Neo "$STAGE/usr/bin/o4"
cat > "$STAGE/usr/share/applications/o4.desktop" <<'EOF'
[Desktop Entry]
Type=Application
Name=O4
GenericName=Minecraft Launcher
Comment=O4 Minecraft 启动器
Exec=/opt/o4/PCL.Neo
Icon=o4
Terminal=false
Categories=Game;
EOF

DEPS=""
for p in libc6 libstdc++6 libgcc-s1 libfontconfig1 libfreetype6 libx11-6 \
         libice6 libsm6 libgl1 libegl1 libgbm1 libasound2t64 libcurl4t64 \
         libicu76 libssl3t64 zlib1g; do
    if apt-cache show "$p" >/dev/null 2>&1; then DEPS="${DEPS:+$DEPS, }$p"; fi
done

cat > "$STAGE/DEBIAN/control" <<EOF
Package: $PKG_NAME
Version: $PKG_VER
Section: games
Priority: optional
Architecture: $PKG_ARCH
Maintainer: O4 <o4@localhost>
Depends: $DEPS
Description: O4 - 第三方 Minecraft 启动器
 内置陶瓦联机、Mod 管理、后台下载，兼容多实例与版本隔离目录。
 .
 单文件自包含发布，运行时需要 X11/Wayland 图形环境。
EOF

echo "[5/5] 生成 deb"
dpkg-deb --build --root-owner-group "$STAGE" "$DEB"
echo "=== control ==="
dpkg-deb -I "$DEB"
echo "=== 关键文件 ==="
dpkg-deb -c "$DEB" | grep -E 'opt/o4/(PCL.Neo|pclcli|pclmcp|libpcl.so|taowa/taowa|LICENSE)|usr/bin/o4|o4.desktop|o4.png' | head -20
echo "=== 二进制架构 ==="
file "$STAGE/opt/o4/PCL.Neo" "$STAGE/opt/o4/pclcli" "$STAGE/opt/o4/libpcl.so" "$STAGE/opt/o4/taowa/taowa"
echo "=== 校验和 ==="
sha256sum "$DEB"
echo "LINUX_PACKAGED: $DEB"
