#!/usr/bin/env python3
"""Builds every app icon from the HIMAGINE logo, in the same tile design as HENGINE's. Needs rsvg-convert and magick."""
import pathlib, subprocess, tempfile
import xml.etree.ElementTree as ET

here = pathlib.Path(__file__).resolve().parent
root = here.parent
ns = "{http://www.w3.org/2000/svg}"


def shapes(colour):
    """The logo's shapes of one colour: the H is gold, the camera is green."""
    out = []
    for e in ET.parse(here / "himagine_logo.svg").getroot().iter():
        if e.get("fill", "").lower() != colour:
            continue
        rule = f' fill-rule="{e.get("fill-rule")}"' if e.get("fill-rule") else ""
        tag = e.tag.replace(ns, "")
        if tag == "path":
            out.append(f'<path{rule} d="{e.get("d")}"/>')
        elif tag == "polygon":
            out.append(f'<polygon{rule} points="{e.get("points")}"/>')
    return "".join(out)


GOLD = shapes("#ffde00")
GREEN = shapes("#32f18a")
# Flat style: solid colours only. No glow, gradients or edge line.
TILE = "#1C1706"


def glyph(scale, centre=(128, 128)):
    return (f'<g transform="translate(128 128) scale({scale}) translate({-centre[0]} {-centre[1]})"><g fill="#FFDE00">{GOLD}</g>'
            f'<g fill="#32F18A">{GREEN}</g></g>')


def svg(body, size=256):
    return f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {size} {size}">{body}</svg>\n'


def backdrop(shape):
    return f'<g fill="{TILE}">{shape}</g>{{}}'


ROUNDED = '<rect x="8" y="8" width="240" height="240" rx="58"/>'
tile = svg(backdrop(ROUNDED).format(glyph(0.92)))
round_tile = svg(backdrop('<circle cx="128" cy="128" r="120"/>').format(glyph(0.82)))
# Android's adaptive icon: the launcher cuts the shape out of the middle two thirds and may zoom it while animating, so the
# logo is centred on its own outline and kept well inside the 66dp safe circle.
ADAPTIVE, MIDDLE = 0.54, (124, 122)
background = svg(backdrop('<rect width="256" height="256"/>').format(""))
foreground = svg(glyph(ADAPTIVE, MIDDLE))
monochrome = svg(f'<g transform="translate(128 128) scale({ADAPTIVE}) translate({-MIDDLE[0]} {-MIDDLE[1]})" fill="#fff">{GOLD}{GREEN}</g>')


def png(source, size, target):
    target.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.NamedTemporaryFile("w", suffix=".svg") as f:
        f.write(source)
        f.flush()
        subprocess.run(["rsvg-convert", "-w", str(size), "-h", str(size), f.name, "-o", str(target)], check=True)


(here / "himagine_app_icon.svg").write_text(tile)
for app in ("Editor", "Hub"):
    png(tile, 256, root / app / "app/Assets/app-icon.png")
subprocess.run(["magick", str(root / "Hub/app/Assets/app-icon.png"), "-define", "icon:auto-resize=256,128,64,48,32,16",
                str(here / "himagine.ico")], check=True)
for density, factor in {"mdpi": 1, "hdpi": 1.5, "xhdpi": 2, "xxhdpi": 3, "xxxhdpi": 4}.items():
    folder = root / f"Android/app/src/main/res/mipmap-{density}"
    png(tile, int(48 * factor), folder / "ic_launcher.png")
    png(round_tile, int(48 * factor), folder / "ic_launcher_round.png")
    png(background, int(108 * factor), folder / "ic_launcher_background.png")
    png(foreground, int(108 * factor), folder / "ic_launcher_foreground.png")
    png(monochrome, int(108 * factor), folder / "ic_launcher_monochrome.png")
# The wordmark for the title bar and the home screen.
for app in ("Editor", "Hub"):
    subprocess.run(["rsvg-convert", "-h", "96", str(here / "himagine_wordmark.svg"), "-o", str(root / app / "app/Assets/wordmark.png")],
                   check=True)
print("icons written")
