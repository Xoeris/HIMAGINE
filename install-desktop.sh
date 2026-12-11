#!/bin/sh
# Builds the desktop apps and installs them for the current user: the programs in ~/.local/opt/himagine, a menu entry
# and a `himagine` command. Needs the .NET SDK and a C compiler, XIME checked out beside HLIB, and ffmpeg to run.
set -e
here=$(dirname "$(readlink -f "$0")")
app="$HOME/.local/opt/himagine"
data="${XDG_DATA_HOME:-$HOME/.local/share}"

rm -rf "$app"
dotnet publish "$here/Editor/app/HIMAGINE.csproj" -c Release -o "$app" --nologo -v q
dotnet publish "$here/Hub/app/HIMAGINEHub.csproj" -c Release -o "$app" --nologo -v q
[ -f "$app/libxime_motion.so" ] || echo "warning: XIME was not found, so slow motion will not be smoothed" >&2

mkdir -p "$HOME/.local/bin" "$data/applications" "$data/icons/hicolor/256x256/apps" "$data/icons/hicolor/scalable/apps"
ln -sf "$app/HIMAGINEHub" "$HOME/.local/bin/himagine"
rm -f "$data/icons/hicolor/192x192/apps/himagine.png"
cp "$here/Hub/app/Assets/app-icon.png" "$data/icons/hicolor/256x256/apps/himagine.png"
cp "$here/branding/himagine_app_icon.svg" "$data/icons/hicolor/scalable/apps/himagine.svg"
cat > "$data/applications/himagine.desktop" <<ENTRY
[Desktop Entry]
Type=Application
Name=HIMAGINE
Comment=Video editor
Exec=$app/HIMAGINEHub
Icon=himagine
Terminal=false
Categories=AudioVideo;Video;AudioVideoEditing;
StartupWMClass=HIMAGINEHub
ENTRY
# The editor has its own window class; this hidden entry gives its taskbar button the same icon.
cat > "$data/applications/himagine-editor.desktop" <<ENTRY
[Desktop Entry]
Type=Application
Name=HIMAGINE Editor
Exec=$app/HIMAGINE
Icon=himagine
Terminal=false
NoDisplay=true
StartupWMClass=HIMAGINE
ENTRY
command -v gtk-update-icon-cache >/dev/null && gtk-update-icon-cache -q -t -f "$data/icons/hicolor" || true
command -v update-desktop-database >/dev/null && update-desktop-database "$data/applications" || true
echo "Installed HIMAGINE to $app"
