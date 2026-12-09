# Stream Deck

The **Deck** page shows up to 10 buttons, in rows of 5. Edit them in the **DexPanel** app (Start menu →
DexPanel, or click the icon next to the clock) → **Stream Deck** tab: add, remove and reorder
buttons, pick an icon, colour and action (Browse… for programs, Record for key combinations).
Changes are saved automatically and the phone updates within a second or two.

They are stored in `%LOCALAPPDATA%\DexPanel\deck.json`, which you can also edit by hand (format
below). Mistakes don't break anything: a wrong button is skipped, marked ⚠ in the app, and the
reason is written to `companion.log` in the same folder (Panel tab → **Open log folder**).

The phone only sends "button *id* was pressed". What a button does exists only in this file, on the
PC, in your own profile, so a phone (or anyone with the pairing code) can do nothing that isn't
written here.

## Button

```jsonc
{ "id": "discord",                       // a-z, 0-9, - or _; unique
  "label": "Discord",                    // shown under the icon
  "icon": "%LOCALAPPDATA%\\Discord\\app.ico",  // picture (.exe .ico .png) or a built-in icon name
  "color": "#5865F2",                    // optional accent
  "action": { "type": "open", "target": "%LOCALAPPDATA%\\Discord\\Update.exe", "args": "--processStart Discord.exe" } }
```

In JSON a backslash is written twice (`C:\\Games\\game.exe`). `%VARIABLES%` work in paths.
If the picture file doesn't exist (e.g. Spotify from the Microsoft Store lives elsewhere), the
companion takes the icon from the program the button opens or from the running program with the
button's id or label as its name, and remembers it (`icons` folder) for next time. Otherwise a
built-in icon is used. Without a `"color"`, the tile glows in the icon's own colour.

Built-in icons: `app mic camera monitor folder gamepad music globe terminal settings activity
message keyboard play next previous volume volume-mute scissors`.

## Actions

| Action | Example | Does |
|---|---|---|
| `open` | `{ "type": "open", "target": "steam://open/main" }` | Opens a program, file, folder, web address or app link (`spotify:`, `steam://…`, `discord://`), like double-clicking it. Optional `"args"`. |
| `keys` | `{ "type": "keys", "keys": "Ctrl+Shift+M" }` | Presses a key combination in the window that's in front. Ctrl, Shift, Alt, Win, A–Z, 0–9, F1–F24, Space, Enter, Esc, Tab, arrows, Home, End, PageUp/Down, Delete, PrintScreen, VolumeUp/Down/Mute, MediaNext/Previous/PlayPause/Stop. |
| `media` | `{ "type": "media", "key": "playPause" }` | Media keys: `playPause`, `next`, `previous`, `volumeUp`, `volumeDown`, `mute`. |
| `micMute` | `{ "type": "micMute" }` | Mutes/unmutes the default microphone for every app. The button turns red while muted, also when you mute elsewhere. |
| `display` | `{ "type": "display", "key": "external" }` | Switches the screens like Win+P: `external` (second screen only), `extend`, `clone` (duplicate), `internal` (PC screen only). |

Tips:
- Discord's own mute hotkey: set one in Discord (Settings → Keybinds, e.g. `Ctrl+Shift+M`) and use a `keys` button; `micMute` works for all apps at once.
- Key presses don't reach windows running as administrator (Windows blocks that).

## Default buttons

Explorer, Task Manager, Microphone (mute), Screenshot (`Win+Shift+S`).
Delete `deck.json` to get the defaults back.
