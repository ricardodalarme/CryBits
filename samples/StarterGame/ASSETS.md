# Demo game art and sound

Every image and sound comes from the **Ninja Adventure Asset Pack** by Pixel-boy and AAA.

- Source: https://pixel-boy.itch.io/ninja-adventure-asset-pack
- Licence: Creative Commons Zero (CC0 1.0); the pack's licence text is in `LICENSE-NinjaAdventure.txt`.
  It is free for any use, including commercial, and needs no credit.
- Archive used: `Ninja Adventure - Asset Pack.zip`, SHA-256
  `ef3c0abcac9f3e124476a8d5ab0a525d69e59f6d2fdef5c621e8260f5c62d1eb`

Only what the demo uses is copied, converted by `tools/convert_assets.py`. The tile sheets hold just
the cells the maps place, over their ground colour. Character sheets are rearranged into the engine
layout. Sounds are mono 22 kHz; the music is ADPCM.

To rebuild the files from the unpacked download:

```bash
python3 -I samples/StarterGame/tools/convert_assets.py "<unpacked pack folder>"
```

## Files

| File | Made from |
|---|---|
| `assets/textures/tiles-nature.png` | cells of `Backgrounds/Tilesets/TilesetFloor.png`, `Backgrounds/Tilesets/TilesetNature.png` |
| `assets/textures/tiles-buildings.png` | cells of `Backgrounds/Tilesets/TilesetHouse.png` |
| `assets/textures/tiles-cave.png` | cells of `Backgrounds/Tilesets/TilesetDungeon.png`, `Backgrounds/Tilesets/TilesetFloor.png`, `Backgrounds/Tilesets/TilesetHouse.png`, `Backgrounds/Tilesets/TilesetNature.png`, `Backgrounds/Tilesets/TilesetRelief.png` |
| `assets/sprites/knight.png` | `Actor/Character/Knight/SpriteSheet.png` |
| `assets/sprites/ninja.png` | `Actor/Character/NinjaBlue/SpriteSheet.png` |
| `assets/sprites/hunter.png` | `Actor/Character/Hunter/SpriteSheet.png` |
| `assets/sprites/shopkeeper.png` | `Actor/Character/OldMan/SpriteSheet.png` |
| `assets/sprites/villager.png` | `Actor/Character/Villager2/SpriteSheet.png` |
| `assets/sprites/woman.png` | `Actor/Character/Woman/SpriteSheet.png` |
| `assets/sprites/slime.png` | `Actor/Monster/Slime/Slime.png` |
| `assets/sprites/spider.png` | `Actor/Monster/SpiderRed/SpriteSheet.png` |
| `assets/sprites/bat.png` | `Actor/Monster/BlueBat/SpriteSheet.png` |
| `assets/sprites/mushroom.png` | `Actor/Monster/Mushroom/mushroom.png` |
| `assets/sprites/skull.png` | `Actor/Monster/Skull/SpriteSheet.png` |
| `assets/sprites/snake.png` | `Actor/Monster/Snake/Snake.png` |
| `assets/sprites/cyclops.png` | `Actor/Boss/DemonCyclop/Walk.png` |
| `assets/icons/gold.png` | `Items/Object/MoneyBag.png` |
| `assets/icons/health-potion.png` | `Items/Potion/LifePot.png` |
| `assets/icons/greater-health-potion.png` | `Items/Potion/Medipack.png` |
| `assets/icons/short-sword.png` | `Items/WeaponCharacter/Sword/Sprite.png` |
| `assets/icons/katana.png` | `Items/WeaponCharacter/Katana/Sprite.png` |
| `assets/icons/staff.png` | `Items/WeaponCharacter/Stick/Sprite.png` |
| `assets/icons/woodsman-axe.png` | `Items/WeaponCharacter/Axe/Sprite.png` |
| `assets/icons/lance.png` | `Items/WeaponCharacter/Lance2/Sprite.png` |
| `assets/icons/demon-blade.png` | `Items/WeaponCharacter/BigSword/Sprite.png` |
| `assets/icons/leather-armor.png` | `Items/Equipment/Armor/ArmorCopper.png` |
| `assets/icons/iron-armor.png` | `Items/Equipment/Armor/ArmorIron.png` |
| `assets/icons/iron-helmet.png` | `Items/Equipment/Helmet/HelmetKnightIron.png` |
| `assets/icons/iron-gauntlet.png` | `Items/Equipment/Hand/GauntletKnightIron.png` |
| `assets/icons/swift-boots.png` | `Items/Equipment/Shoes/BootsLeather.png` |
| `assets/icons/demon-eye.png` | `Items/Equipment/Jewelry/PendantJewelGold.png` |
| `assets/icons/spider-fang.png` | `Items/Resource/feather.png` |
| `assets/icons/slime-jelly.png` | `Items/Resource/GemGreen.png` |
| `assets/icons/bat-wing.png` | `Items/Resource/GemPurple.png` |
| `assets/icons/bone.png` | `Items/WeaponCharacter/Bone/Sprite.png` |
| `audio/click.wav` | `Audio/Sounds/Menu/Accept.wav` |
| `audio/swing.wav` | `Audio/Sounds/Whoosh & Slash/Slash.wav` |
| `audio/hit.wav` | `Audio/Sounds/Hit & Impact/Hit1.wav` |
| `audio/hurt.wav` | `Audio/Sounds/Hit & Impact/Impact.wav` |
| `audio/kill.wav` | `Audio/Sounds/Hit & Impact/Hit5.wav` |
| `audio/pickup.wav` | `Audio/Sounds/Bonus/Bonus.wav` |
| `audio/coin.wav` | `Audio/Sounds/Bonus/Coin.wav` |
| `audio/levelup.wav` | `Audio/Jingles/LevelUp1.wav` |
| `audio/death.wav` | `Audio/Jingles/GameOver.wav` |
| `audio/music.wav` | the first 40 seconds of `Audio/Musics/4 - Village.ogg` |

The interface in `ui/` is not from this pack.
