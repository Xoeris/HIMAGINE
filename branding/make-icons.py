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
DEFS = """<defs>
  <filter id="blur" x="-40%" y="-40%" width="180%" height="180%"><feGaussianBlur stdDeviation="8"/></filter>
  <linearGradient id="bg" x1="0" y1="0" x2="0" y2="1">
    <stop offset="0" stop-color="#2A2208"/><stop offset="0.6" stop-color="#141005"/><stop offset="1" stop-color="#070501"/>
  </linearGradient>
  <radialGradient id="ambient" cx="0.5" cy="0.46" r="0.54">
    <stop offset="0" stop-color="#FFDE00" stop-opacity="0.30"/><stop offset="0.6" stop-color="#D9A300" stop-opacity="0.09"/>
    <stop offset="1" stop-color="#141005" stop-opacity="0"/>
  </radialGradient>
  <radialGradient id="vignette" cx="0.5" cy="0.45" r="0.75">
    <stop offset="0.55" stop-color="#000" stop-opacity="0"/><stop offset="1" stop-color="#000" stop-opacity="0.65"/>
  </radialGradient>
  <linearGradient id="gold" gradientUnits="userSpaceOnUse" x1="60" y1="50" x2="205" y2="200">
    <stop offset="0" stop-color="#FFF59A"/><stop offset="0.42" stop-color="#FFDE00"/><stop offset="1" stop-color="#E89E00"/>
  </linearGradient>
  <linearGradient id="green" gradientUnits="userSpaceOnUse" x1="130" y1="120" x2="225" y2="215">
    <stop offset="0" stop-color="#8EFFBF"/><stop offset="0.42" stop-color="#32F18A"/><stop offset="1" stop-color="#12B864"/>
  </linearGradient>
</defs>"""


def glyph(scale, centre=(128, 128)):
    place = f'transform="translate(128 128) scale({scale}) translate({-centre[0]} {-centre[1]})"'
    return (f'<g {place}><g opacity="0.30" filter="url(#blur)"><g fill="#FFDE00">{GOLD}</g><g fill="#32F18A">{GREEN}</g></g>'
            f'<g fill="url(#gold)">{GOLD}</g><g fill="url(#green)">{GREEN}</g></g>')


def svg(body, size=256):
    return f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {size} {size}">{DEFS}{body}</svg>\n'


def backdrop(shape):
    return (f'<clipPath id="tile">{shape}</clipPath><g clip-path="url(#tile)"><rect width="256" height="256" fill="url(#bg)"/>'
            f'<circle cx="128" cy="128" r="108" fill="url(#ambient)"/>{{}}<rect width="256" height="256" fill="url(#vignette)"/></g>')


ROUNDED = '<rect x="8" y="8" width="240" height="240" rx="58"/>'
EDGE = 'fill="none" stroke="#FFDE00" stroke-opacity="0.38" stroke-width="2.2"'
tile = svg(backdrop(ROUNDED).format(glyph(0.92)) + f'<rect x="9.5" y="9.5" width="237" height="237" rx="56.5" {EDGE}/>')
round_tile = svg(backdrop('<circle cx="128" cy="128" r="120"/>').format(glyph(0.82)) + f'<circle cx="128" cy="128" r="118.5" {EDGE}/>')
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
