#!/bin/bash
set -u

APP_BUNDLE="$1"
ARCHIVE="$2"
PID="$3"

RUNNER="/tmp/o4-apply-update-runner.sh"
cp "$0" "$RUNNER" 2>/dev/null || RUNNER="$0"
chmod +x "$RUNNER" 2>/dev/null
if [ "$RUNNER" != "$0" ]; then
    exec "$RUNNER" "$APP_BUNDLE" "$ARCHIVE" "$PID"
fi

echo "[O4 更新] 等待启动器退出 (PID $PID)"
i=0
while kill -0 "$PID" 2>/dev/null; do
    i=$((i + 1))
    if [ "$i" -gt 150 ]; then
        echo "[O4 更新] 等待超时，强制继续"
        break
    fi
    sleep 0.2
done
sleep 0.5

echo "[O4 更新] 解压更新包"
TMP="$(mktemp -d)"
unzip -o -q "$ARCHIVE" -d "$TMP"
NEW_APP="$(find "$TMP" -maxdepth 4 -type d -name '*.app' | head -n 1)"
if [ -z "$NEW_APP" ]; then
    echo "[O4 更新] 更新包内没有 .app，放弃"
    rm -rf "$TMP"
    exit 1
fi

if [ ! -d "$APP_BUNDLE" ]; then
    echo "[O4 更新] 找不到目标 APP：$APP_BUNDLE"
    rm -rf "$TMP"
    exit 1
fi

echo "[O4 更新] 备份并替换 APP"
BACKUP="${APP_BUNDLE}.o4bak"
rm -rf "$BACKUP"
mv "$APP_BUNDLE" "$BACKUP"
if cp -a "$NEW_APP" "$APP_BUNDLE"; then
    codesign --force --deep -s - "$APP_BUNDLE" 2>/dev/null
    rm -rf "$BACKUP"
    echo "[O4 更新] 替换完成，重新启动"
else
    echo "[O4 更新] 替换失败，回滚"
    rm -rf "$APP_BUNDLE"
    mv "$BACKUP" "$APP_BUNDLE"
    rm -rf "$TMP"
    exit 1
fi

rm -rf "$TMP"
open "$APP_BUNDLE"
exit 0
