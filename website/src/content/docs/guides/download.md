---
title: "Download and first start"
---

An engine for making your own 2D online RPG. Nothing else needs to be installed.

| To | Run |
|---|---|
| Play the sample game alone | `CryBits.Client.Desktop` |
| Make a game | `CryBits.Editor`, then open the `StarterGame` folder and press **Play** |
| Host a game | `CryBits.Server --game game` |
| Join a server | `CryBits.Client.Desktop --game game --server <host:port> --pin <fingerprint>` |
| Build a game folder | `crybits build StarterGame --output game` |

On Windows the programs end in `.exe`.

## Check the download

With the [GitHub command line](https://cli.github.com), this proves the file was built from this
repository:

```bash
gh attestation verify CryBits-<version>-<platform>.tar.gz -R ricardodalarme/CryBits
```

## The first start

The programs are not signed yet, so the system warns about them.

- **macOS:** in a terminal, in this folder, run `xattr -dr com.apple.quarantine .`, then start a program
  with `./CryBits.Editor`. This removes the mark macOS puts on downloaded files. Without it, allow each
  blocked program in **System Settings > Privacy & Security > Open Anyway**.
- **Windows:** if SmartScreen appears, choose **More info**, then **Run anyway**.
- **Linux:** the game needs a desktop with OpenGL.

The documentation is at <https://github.com/ricardodalarme/CryBits/tree/main/website/src/content/docs>.
