#!/usr/bin/env python3
"""make-package.py FOLDER TILES_EXE: the tile test's package folder: tiles.exe, its manifest (a tile colour, logos)
and pictures, all drawn here."""
import os, shutil, struct, sys, zlib


def png(w, h, pixel):
    rows = b"".join(b"\0" + b"".join(bytes(pixel(x, y)) for x in range(w)) for y in range(h))
    chunk = lambda t, d: struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d) & 0xffffffff)
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(rows)) + chunk(b"IEND", b""))


def logo(x, y, s):
    # a white square ring on transparency
    d = max(abs(x - s / 2), abs(y - s / 2))
    return (255, 255, 255, 255) if s * 0.22 < d < s * 0.34 else (0, 0, 0, 0)


folder, exe = sys.argv[1], sys.argv[2]
assets = os.path.join(folder, "Assets")
os.makedirs(assets, exist_ok=True)
shutil.copy(exe, folder)
pictures = {
    "Square150x150Logo.scale-100.png": png(150, 150, lambda x, y: logo(x, y, 150)),
    "Square44x44Logo.scale-100.png": png(44, 44, lambda x, y: logo(x, y, 44)),
    "Wide310x150Logo.scale-100.png": png(310, 150, lambda x, y: logo(x - 80, y, 150)),
    "sky.png": png(150, 150, lambda x, y: (60 + y // 2, 120 + y // 3, 220 - y // 3, 255)),
    "face.png": png(64, 64, lambda x, y: (230, 160 + x, 120 + y, 255)),
    "photo.png": png(150, 150, lambda x, y: (200 - y // 2, 120 + x // 3, 60 + (x * y) % 90, 255)),
}
for name, data in pictures.items():
    with open(os.path.join(assets, name), "wb") as f:
        f.write(data)
with open(os.path.join(folder, "AppxManifest.xml"), "w") as f:
    f.write("""<?xml version="1.0" encoding="utf-8"?>
<Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"
         xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10">
  <Identity Name="WinePogue.TileTest" Publisher="CN=wine-pogue" Version="1.0.0.0" ProcessorArchitecture="x64"/>
  <Properties><DisplayName>Tile test</DisplayName><PublisherDisplayName>wine-pogue</PublisherDisplayName>
    <Logo>Assets\\Square150x150Logo.png</Logo></Properties>
  <Dependencies><TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.10240.0" MaxVersionTested="10.0.19041.0"/></Dependencies>
  <Resources><Resource Language="en-us"/></Resources>
  <Applications><Application Id="App" Executable="tiles.exe" EntryPoint="Tiles.App">
    <uap:VisualElements DisplayName="Tile test" Description="Live tiles and badges" BackgroundColor="#2d7d9a"
        Square150x150Logo="Assets\\Square150x150Logo.png" Square44x44Logo="Assets\\Square44x44Logo.png">
      <uap:DefaultTile Wide310x150Logo="Assets\\Wide310x150Logo.png" ShortName="Tile test"/>
    </uap:VisualElements></Application></Applications>
</Package>
""")
