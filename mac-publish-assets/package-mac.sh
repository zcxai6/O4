#!/bin/bash
# 此脚本中签名和hdiutil的部分只能在Mac上运行！

INFO_PLIST="Info.plist"
ICON_FILE="PCL.Neo.icns"
ENTITLEMENTS="PCLNeoEntitlements.entitlements"
# SIGNING_IDENTITY="Developer ID: PCLCommunity"

ASSETS_DIR="$(cd "$(dirname "$0")" && pwd)"
CLI_SRC_ARM64="$ASSETS_DIR/../../pclcpp/build/cli/pclcli"
CLI_SRC_X64="$ASSETS_DIR/../../pclcpp/build-x64/cli/pclcli"
MCP_SRC_ARM64="$ASSETS_DIR/../../pclcpp/build/mcp/pclmcp"
MCP_SRC_X64="$ASSETS_DIR/../../pclcpp/build-x64/mcp/pclmcp"
TAOWA_ZIP_ARM64="$ASSETS_DIR/taowa/arm64.zip"
TAOWA_ZIP_X64="$ASSETS_DIR/taowa/x64.zip"
# pclcpp 的 C ABI（v1），universal 双架构：PclNativeBridge 会在启动时做能力协商
PCL_ABI_LIB="$ASSETS_DIR/pcl/libpcl.dylib"

cd "$ASSETS_DIR/../PCL.Neo"
dotnet publish -r osx-arm64 --configuration Release -p:UseAppHost=true
dotnet publish -r osx-x64 --configuration Release -p:UseAppHost=true

cd "$ASSETS_DIR"

# 创建输出目录
mkdir -p arm64
mkdir -p x64

# 打包单个架构
# 参数: $1 = arch (arm64|x64), $2 = publish 目录
package_arch() {
    local ARCH="$1"
    local PUBLISH_DIR="$2"
    local APP_NAME="$ARCH/PCL.Neo.app"
    local RES_DIR="$APP_NAME/Contents/Resources"

    if [ -d "$APP_NAME" ]; then
        rm -rf "$APP_NAME"
    fi

    mkdir -p "$APP_NAME/Contents/MacOS"
    mkdir -p "$RES_DIR"

    cp "$INFO_PLIST" "$APP_NAME/Contents/Info.plist"
    cp "$ICON_FILE" "$RES_DIR/PCL.Neo.icns"
    cp -a "$PUBLISH_DIR/"* "$APP_NAME/Contents/MacOS/"

    # 自动更新替换脚本：APP 下载更新包后拉起它，自己退出，由它替换 APP 再重启
    if [ -f "$ASSETS_DIR/apply-update.sh" ]; then
        cp "$ASSETS_DIR/apply-update.sh" "$RES_DIR/apply-update.sh"
        chmod +x "$RES_DIR/apply-update.sh"
        echo "[OK] 已内置自动更新替换脚本 -> $RES_DIR/apply-update.sh"
    fi

    # 开源协议随包分发：应用内「设置 → 开源协议」展示的是同一份原文
    for LIC in LICENSE LICENSE.Core; do
        if [ -f "$ASSETS_DIR/../$LIC" ]; then
            cp "$ASSETS_DIR/../$LIC" "$RES_DIR/$LIC"
        else
            echo "[WARN] 缺少 $ASSETS_DIR/../$LIC，包内不含该协议文件"
        fi
    done

    # 功能说明与功能/服务协议随包分发（第 11 项）
    for DOC in FEATURES.md SERVICE_AGREEMENT.md; do
        if [ -f "$ASSETS_DIR/../docs/$DOC" ]; then
            cp "$ASSETS_DIR/../docs/$DOC" "$RES_DIR/$DOC"
        else
            echo "[WARN] 缺少 docs/$DOC，包内不含该文档"
        fi
    done

    # C ABI 动态库（pclcpp）：主启动器进程内调用，与 pclcli 子进程路径并存
    if [ -f "$PCL_ABI_LIB" ]; then
        cp "$PCL_ABI_LIB" "$RES_DIR/libpcl.dylib"
        echo "[OK] 已内置 pclcpp C ABI -> $RES_DIR/libpcl.dylib"
    else
        echo "[WARN] 没找到 $PCL_ABI_LIB，C ABI 能力探测会降级为「不可用」"
    fi

    # C++ 核心（pclcli）按架构装，别把 arm64 的二进制塞进 x64 包
    local CLI_BIN="$CLI_SRC_ARM64"
    if [ "$ARCH" = "x64" ]; then CLI_BIN="$CLI_SRC_X64"; fi
    if [ -f "$CLI_BIN" ]; then
        cp "$CLI_BIN" "$RES_DIR/pclcli"
        chmod +x "$RES_DIR/pclcli"
    else
        echo "[WARN] 没找到 $CLI_BIN，打包出来的 app 无法下载/启动游戏"
    fi

    # 网络调试桥（pclmcp，JSON-RPC-over-HTTP，仅监听 127.0.0.1:7322）
    # 与 pclcli 一样必须按架构装：以前固定用 arm64 的 pclmcp，
    # 导致 x64 包在纯 x86_64 Mac 上调试桥根本起不来。
    local MCP_BIN="$MCP_SRC_ARM64"
    if [ "$ARCH" = "x64" ]; then MCP_BIN="$MCP_SRC_X64"; fi
    if [ -f "$MCP_BIN" ]; then
        cp "$MCP_BIN" "$RES_DIR/pclmcp"
        chmod +x "$RES_DIR/pclmcp"
    else
        echo "[WARN] 没找到 $MCP_BIN，打包出来的 app 没有网络调试桥"
    fi

    # 内置陶瓦联机核心（基于开源 EasyTier 的 easytier-core）
    local TAOWA_ZIP="$ASSETS_DIR/taowa/$ARCH.zip"
    if [ -f "$TAOWA_ZIP" ]; then
        mkdir -p "$RES_DIR/taowa"
        # 解压 zip 并取出 easytier-core（不同版本可能放在子目录里）
        local TMP_DIR
        TMP_DIR="$(mktemp -d)"
        unzip -o -q "$TAOWA_ZIP" -d "$TMP_DIR"
        local CORE_BIN
        CORE_BIN="$(find "$TMP_DIR" -type f -name 'easytier-core' | head -n 1)"
        if [ -n "$CORE_BIN" ]; then
            cp "$CORE_BIN" "$RES_DIR/taowa/taowa"
            chmod +x "$RES_DIR/taowa/taowa"
            echo "[OK] 已内置陶瓦联机核心 -> $RES_DIR/taowa/taowa"
        else
            echo "[WARN] 在 $TAOWA_ZIP 里没找到 easytier-core"
        fi
        rm -rf "$TMP_DIR"
    else
        echo "[WARN] 没找到 $TAOWA_ZIP，打包出来的 app 没有内置陶瓦联机核心"
    fi

    # 本地运行用 ad-hoc 签名即可（正式分发请解开上面的 Developer ID 签名）
    codesign --force --deep -s - "$APP_NAME" 2>/dev/null
    echo "[DONE] $APP_NAME"
}

# 打包 arm64 版本
package_arch arm64 "../PCL.Neo/bin/Release/net10.0/osx-arm64/publish"

# 打包 x64 版本
package_arch x64 "../PCL.Neo/bin/Release/net10.0/osx-x64/publish"

echo "ALL PACKAGED"
