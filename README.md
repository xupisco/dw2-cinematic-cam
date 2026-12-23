# Distant Worlds 2: Cinematic Cam

A code mod for Distant Worlds 2 that films your game: it follows ships, orbits planets and bases, and can change scenes
by itself, going first to where the battles are. Requires the
[DW2 Mod Launcher](https://github.com/lucky-wolf/DW2-Mod-Launcher/releases). Tested with Distant Worlds 2 version 1.3.8.8.

Get it on the [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3861406637).

| Key | |
|---|---|
| Ctrl+Alt+C | Starts the camera on what is selected, or on a place it picks; again, or Esc: back to where you were |
| Left / Right | Previous or next place of interest |
| Up | Another angle of the same object |
| Down | Automatic scene changes on or off |
| Mouse wheel | Closer or farther |
| Dragging the map, camera keys | Stops there |

## How it works

- **Following** is the game's own: with the view locked on the selected object, the game calls
  `CameraInfo.SetView(item, ...)` every frame. `src\OrbitCam.cs` runs right after it and places the camera where the shot
  wants it, so hyperjumps and scene changes keep working. The lock normally needs the object selected; a postfix on
  `ScaledRenderer.LockedOnItem` lifts that, so its circles and ranges stay out of the picture.
- **Shots** (`src\Shots.cs`): orbit, still and fly-by, as functions of time. `src\Style.cs` draws what changes from one
  shot to the next.
- **Places** (`src\Places.cs`): battles, invasions, recent messages, busy spaceports, fleets, working ships, colonies.
  Only what belongs to the player or a message already told.
- **Director** (`src\Director.cs`): when to cut, and to which place.

- **Settings** (`settings.schema.json`, `src\Options.cs`): read from the launcher.

No game data or saves are changed.

## Build and install

```powershell
.\install.ps1                 # builds, copies to <game>\mods\DW2CinematicCam and lists it in mods.json
.\tools\build-thumbnail.ps1   # renders tools\thumbnail.html to preview.jpg, the Workshop image
```

Use `-GameDir "..."` if the game is in another folder.

## Credits

Made by Leandro with the help of Claude, Anthropic's AI assistant, which wrote much of the code and the documentation.

## License

MIT, see [LICENSE](LICENSE).
