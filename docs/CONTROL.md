# Control interface

Everything in the window can also be done by sending commands. The app listens on a named pipe on this PC that only your Windows account can open. Nothing is reachable from the network.

## Claude Code
Add GTC-Next to Claude Code once. Change the path if you installed it somewhere else:

```powershell
claude mcp add --scope user gtc-next -- "$env:LOCALAPPDATA\Programs\GTC-Next\GTC-Next.exe" --mcp
```

This gives Claude a `studio` tool, which opens the app when needed. Then ask, for example: *"Create a theme for Burning Striker using the pictures in D:\Art\Burning Striker."*

## Scripts
Send one JSON object, get one back:

```powershell
'{"cmd":"state"}' | & "$env:LOCALAPPDATA\Programs\GTC-Next\GTC-Next.exe" --call - | Out-String
```

Keep the `| Out-String`: without it PowerShell does not wait for the answer.

Add `launch` after `-` to open the app when it is not running. Answers are `{"ok":true,"result":…}` or `{"ok":false,"error":"…"}`. Misspelt settings, unknown animation names and missing files are errors.

## Typical order
1. `options` – every animation, filter, preset and setting.
2. `media` with a folder – size, visible area and main colour of each picture; length of each video.
3. `new_theme`, `open` or `clone_theme`, then `import` files into it. `rename_theme` renames the folder too.
4. `add`, `update`, `replace_image`, `key`, `add_sound`, `theme_settings`.
5. `inspect` with `times` – for each element: visible or not, phase, opacity, box in output pixels, share on screen. For particles: how many are on screen and how large.
6. `save`, then `queue` and `queue_status`.

X and Y are the element's centre in HyperSpin's 1024 × 768 space, stretched to the output. Elements are listed bottom first.

`help` lists all commands with their fields. `snapshot` renders one frame to a PNG and `window` pictures the app itself.

```json
{"cmd":"add","kind":"Video","set":{"Source":"D:/x/game.mp4","X":512,"Y":400,"W":480,"H":360,"Delay":1,"FadeIn":1.5}}
{"cmd":"add","kind":"Particles","preset":"Embers"}
{"cmd":"key","element":"Title","property":"Scale","time":4,"value":1.2,"ease":"Power2.Out"}
{"cmd":"inspect","times":[0.5,2,10]}
{"cmd":"queue","themes":["Fuuki","Smashing Drive"]}
```
