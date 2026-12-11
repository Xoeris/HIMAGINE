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

mkdir -p "$HOME/.local/bin" "$data/applications" "$data/icons/hicolor/192x192/apps"
ln -sf "$app/HIMAGINEHub" "$HOME/.local/bin/himagine"
cp "$here/Android/app/src/main/res/mipmap-xxxhdpi/ic_launcher.png" "$data/icons/hicolor/192x192/apps/himagine.png"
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
command -v update-desktop-database >/dev/null && update-desktop-database "$data/applications" || true
echo "Installed HIMAGINE to $app"
