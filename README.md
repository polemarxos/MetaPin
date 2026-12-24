<p align="center"><img src="docs/icon.png" width="128" alt="MetaPin icon"></p>

# MetaPin

**See and change where and when your photos and videos were taken.** For Windows 10/11 (64-bit). Greek and English. There is also [MetaPin for Android](https://github.com/polemarxos/Android-MetaPin).

**[Download](https://github.com/polemarxos/MetaPin/releases/latest)**: `MetaPin-Setup-x.y.z.exe` (installer) or `MetaPin-win-x64.zip` (portable: unzip and run `MetaPin.exe`). Nothing else to install.

| | |
|---|---|
| ![New location with the pin](docs/screenshots/1-pin.png) | ![Photos on the map](docs/screenshots/2-photos-on-the-map.png) |
| ![Many files at once](docs/screenshots/3-many-files.png) | ![Locations from a GPX track](docs/screenshots/4-gpx.png) |
| ![All tags](docs/screenshots/5-tags.png) | ![Shift the dates](docs/screenshots/6-date.png) |

## Location

- Click the map to put the pin, or drag photos and videos straight onto the spot.
- Search a place, or paste coordinates in any form (`37.9715, 23.7257`, `37°58'17"N 23°43'32"E`) or a map link, short ones too.
- Copy the location from another file, for one file or hundreds.
- Load a GPX track from a watch or phone: each photo gets the place where you were at that time. The camera's time zone and a wrong clock can be corrected.
- Altitude (looked up by itself, if you want) and direction.
- Street map, satellite and terrain.

## Everything else

- Set the date taken, or shift the dates of many files by the same amount.
- Author, copyright, title, description, camera make and model.
- All tags, with search. Edit, add, delete or export any of them.
- Remove the location or all metadata, or make clean copies for sharing.
- Every change can be undone: the original is kept before it is replaced, and the new file is checked first.

## Formats

| | |
|---|---|
| Read and change | JPEG, PNG, WebP, HEIC/HEIF, AVIF, TIFF, PSD, GIF, DNG and most camera RAW files, MP4, MOV, M4V, 3GP |
| Read only | JPEG XL, BMP, ICO, X3F, CRW, MKV, WebM, AVI, WMV, MTS, MPG and others |

The picture or video itself is never compressed again, only the information around it changes.

## Keys

| | |
|---|---|
| Ctrl+O, Ctrl+Shift+O | open files, folder |
| Ctrl+A, Ctrl+C, Ctrl+V | select all, copy location, paste location |
| Ctrl+S, Ctrl+Z | save the location, undo the last change |
| Ctrl+F | search a place |
| Delete | close the selected files (they stay on the disk) |

## Updates

MetaPin looks for a new version when it starts and asks before installing it. The download is checked against its SHA-256. You can turn this off in Settings, or press **Check now** there.

## Portable

Everything is in the folder of `MetaPin.exe`: `tools`, `backups`, `map-cache` and `settings.json`.

Your files stay on your computer. The maps, place search, addresses and altitude come from the internet, so those services see which part of the map you look at.

## Build

.NET 10 SDK. Run `build/get-exiftool.ps1` once, then `dotnet build MetaPin/MetaPin.vbproj`. Tests: `dotnet test tests/MetaPin.Tests`.

## Thanks

[ExifTool](https://exiftool.org) by Phil Harvey reads and writes the metadata (GPL/Artistic licence, run as a separate program). Maps © [OpenStreetMap](https://www.openstreetmap.org/copyright) contributors, [OpenTopoMap](https://opentopomap.org) (CC-BY-SA) and Esri. Search by [Nominatim](https://nominatim.org), altitude by [Open-Meteo](https://open-meteo.com).

MetaPin is MIT.
