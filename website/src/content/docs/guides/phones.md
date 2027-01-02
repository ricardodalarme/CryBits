---
title: "Android and iOS"
---

A game is a desktop game unless you say otherwise. Phones are something you ask for, and only then do you need their tools.

## Choose the platforms

Put a `project.json` in your game folder:

```json
{
  "platforms": ["windows", "macos", "linux", "android", "ios"],
  "app": { "id": "com.example.mygame", "name": "My Game", "version": "1.0" },
  "server": { "host": "play.example.com", "port": 7777, "loginPort": 7778, "pin": "<fingerprint your server prints>" }
}
```

- `platforms`: any of `windows`, `macos`, `linux`, `android`, `ios`. List only `android` or `ios` for a phone-only game.
  Without the file, or without this key, the game is for the three desktop systems.
- `app`: the id and name of the phone app. Phones need both.
- `server`: where the app plays. With a certificate from a public authority, use `"certificateAuthority": true` instead of
  `pin`. Set `loginHost` when the certificate names another host than `host`.
- `androidApp.minimumVersion` (29 or higher) and `iosApp.minimumVersion` (`"15.0"` or higher) raise the oldest phone.

`crybits validate` reports a mistake in this file.

## Install the tools

Only for the platforms you listed. For now apps are built from the engine's source.

| Platform | Needs |
|---|---|
| Android | `dotnet workload install android`, the Android SDK and JDK 21 or newer. Set `AndroidSdkDirectory` and `JavaSdkDirectory` when they are not found |
| iOS | A Mac, Xcode and `dotnet workload install ios` |

## Build the app

The app carries your built content, and the server refuses an app with another revision. So build once and give the same
folder to both:

```bash
crybits build mygame --output built/game
crybits app mygame --platform android --content built/game --output built/apps
crybits app mygame --platform ios --content built/game --output built/apps
```

`--release` builds for players. An iOS build is for the simulator; `--device` builds for an iPhone and needs your signing
setup.

A Debug build can log in without typing, for trying it out:

```bash
adb shell am start -n com.example.mygame/net.crybits.client.MainActivity --es user NAME --es password SECRET --es character HERO
SIMCTL_CHILD_CRYBITS_USER=NAME SIMCTL_CHILD_CRYBITS_PASSWORD=SECRET SIMCTL_CHILD_CRYBITS_CHARACTER=HERO \
  xcrun simctl launch booted com.example.mygame
```

## Not there yet

- Touch controls, and screens sized for a phone.
- Your own icon, and signed packages for the stores.
- Games with C# modules.
- Rejoining after switching to another app.
- The editor has no check boxes for platforms; edit the file.
