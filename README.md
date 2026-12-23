# Guard Everything (GuardEverything) 1.0.0

With the Guard Up skill, you can guard the attacks of every monster that cannot be guarded in the game: novas, beams, big slams and even pins.

## What it does

- Needs the skill Guard Up (Shield Jewel). Without the skill, nothing changes.
- It works against all monsters, for example Fatalis's nova, Safi'jiiva's ultimate blast, Shara Ishvalda's nova and Zinogre's pin.
- These attacks can be guarded in any direction.
- Guarding a nova also stops the forced faint that follows, and a mantle you are wearing stays on.
- Guarding costs stamina as in the game, but many hits of one attack in a row no longer empty it at once.

## Requirements

- Monster Hunter: World: Iceborne (PC / Steam), game version 15.23 (build 421810).
- SharpPluginLoader 2.0.0 (https://github.com/Fexty12573/SharpPluginLoader) and the .NET 8 runtime. With another version of SharpPluginLoader some features may switch themselves off.

## Installation

1. Install SharpPluginLoader 2.0.0 first.
2. Extract the zip into the game folder (the folder that contains `MonsterHunterWorld.exe`), so that `nativePC\plugins\CSharp\GuardEverything\GuardEverything.dll` exists.
3. The config file `nativePC\plugins\CSharp\GuardEverything\GuardEverything.json` is created on the first start. Edit it while the game is closed.

## Usage

- Equip Guard Up and guard as usual with any weapon that can guard.
- `F5`: opens the settings menu. Most settings below can be changed there while you play.

## Settings

| Setting | Default | Description |
|---|---|---|
| `Name` | `"GuardEverything"` | Config name used by SharpPluginLoader. Do not change. |
| `Version` | `"1"` | Config format field of SharpPluginLoader, not the mod version. Leave it as it is. |
| `Enabled` | `true` | Switches the mod on or off. |
| `KeepMantle` | `true` | A mantle stays on when you guard an attack that always ends it. |
| `GuardPins` | `true` | Pins and grabs can be guarded too. |
| `Language` | `"en"` | Language of the mod's texts, `"en"` or `"ja"`. Follows the language of the F5 menu. |
| `WriteLog` | `false` | `true` writes a log to `nativePC\plugins\CSharp\GuardEverything\logs\`. `false`: no log file or folder is created. |

## Settings menu (F5)

- Press `F5` in the game to open the settings menu. It is built into this mod, so there is nothing else to download.
- The menu lists all SharpPluginLoader mods you have installed. Most mods by LoneWolfYamamoto can be switched on and off and set up there while you play.
- With several of these mods installed, there is still only one menu.
- The menu starts in English and can be switched to Japanese. The language also applies to the settings screens of the mods. Its key (`MenuKey`), its language and the values you change are kept in `nativePC\plugins\CSharp\ModMenuSettings\ModMenuSettings.json`. Mods with a settings screen of their own keep their settings in their own json file.
- A value you changed in the menu is used again at the next start, even if you edit the mod's config file. To change it, use the menu again, or delete `ModMenuSettings.json` while the game is closed.

## Multiplayer

- It works in multiplayer too and gives you an advantage. Only your own guard changes.

## Known issues

- With too little stamina, the guard still breaks, as in the game.
- Fire on the ground, poison and other effects without a hit cannot be guarded.
- An attack that pulls you in can be guarded, but it may still move you.

## Uninstallation

Close the game and delete the folder `nativePC\plugins\CSharp\GuardEverything`. When you have removed all mods by LoneWolfYamamoto, you can delete the folder `ModMenuSettings` too.

## Disclaimer

- This is an unofficial mod. It is not affiliated with Capcom or Nexus Mods. Monster Hunter is a trademark of Capcom Co., Ltd.
- The mod reads and writes values in the game's memory while the game runs. Back up your save data and use it at your own risk.
- The software is provided "as is", without warranty of any kind (see `LICENSE`). The author is not responsible for any damage resulting from its use.

## Credits

- SharpPluginLoader by Fexty (MIT License): https://github.com/Fexty12573/SharpPluginLoader

## Building from source

1. Install the .NET 8 SDK.
2. Copy `SharpPluginLoader.Core.dll` from `<game>\nativePC\plugins\CSharp\Loader\` into a folder named `ref` next to `GuardEverything.csproj` (or pass the folder with `-p:SplRefDir=<folder>/`).
3. Run `dotnet build -c Release`. The plugin is written to `bin\Release\net8.0\GuardEverything.dll`.

## License

MIT License, Copyright (c) 2026 LoneWolfYamamoto. See `LICENSE` (`LICENSE.txt` in the zip).

Source: https://github.com/LoneWolfYamamoto/GuardEverything

## 日本語

**何でもガード**

スキルのガード強化を付けていると、大技、ビーム、叩きつけ、掴みなど、ゲームではガードできないモンスターの攻撃もガードできます。

### 概要

- スキルのガード強化が必要です。付けていないときは何も変わりません。
- すべてのモンスターが対象です。たとえば、ミラボレアスの劫火、ムフェト・ジーヴァの必殺ブレス、アン・イシュワルダの大技、ジンオウガの掴みもガードできます。
- これらの攻撃は、どの向きでもガードできます。
- 大技をガードすれば、そのあとの強制的な力尽きも起きません。着ている装衣も脱げません。
- ガードするとゲームと同じくスタミナが減りますが、1 つの攻撃が続けて何度も当たっても、一気になくなることはありません。

### 使い方

- ガード強化を付けて、ガードのできる武器でふだんどおりガードします。
- `F5`：設定メニューを開きます。下の設定のほとんどを、ゲーム中に変えられます。

### 主な設定

- `GuardPins`（初期値 `true`）：押さえ込みと掴みもガードできます。
- `KeepMantle`（初期値 `true`）：必ず装衣が脱げる攻撃でも、ガードすれば脱げません。

全設定は上の英語の Settings の表にあります。

### マルチプレイ

- マルチプレイでも動き、有利になります。変わるのは自分のガードだけです。

### 注意点

- スタミナが足りないと、ゲームと同じくガードは崩れます。
- 地面の火や毒のような、攻撃の当たらないダメージはガードできません。
- 引き寄せる攻撃は、ガードしても体が引っ張られることがあります。

### クレジット

- SharpPluginLoader（Fexty、MIT License）：https://github.com/Fexty12573/SharpPluginLoader

### 必要なもの

- Monster Hunter: World: Iceborne（PC / Steam）ver. 15.23（build 421810）
- SharpPluginLoader 2.0.0（https://github.com/Fexty12573/SharpPluginLoader）と .NET 8 ランタイム。ほかの版では一部の機能が止まることがあります。

### 導入

- SharpPluginLoader 2.0.0 を先に導入します。
- zip をゲームフォルダ（`MonsterHunterWorld.exe` のある場所）に展開し、`nativePC\plugins\CSharp\GuardEverything\GuardEverything.dll` の位置に置かれるようにします。
- 設定ファイル `nativePC\plugins\CSharp\GuardEverything\GuardEverything.json` は初回起動時に作られます。編集はゲームを閉じてから行ってください。

### 設定メニュー（F5）

- ゲーム中に `F5` を押すと、設定メニューが開きます。この MOD に入っているので、ほかに導入するものはありません。
- メニューには、導入している SharpPluginLoader の MOD がすべて並びます。LoneWolfYamamoto の MOD は、ほとんどがゲーム中にオン/オフと設定を変えられます。
- この作者の MOD を複数入れていても、メニューは 1 つだけです。
- 初めは英語で、画面の上で日本語に切り替えられます。各 MOD の設定画面も同じ言語になります。メニューのキー（`MenuKey`）、言語、変えた値は `nativePC\plugins\CSharp\ModMenuSettings\ModMenuSettings.json` に残ります。自分の設定画面を持つ MOD の設定は、その MOD の json に残ります。
- メニューで変えた値は、MOD の設定ファイルを書き換えても、次の起動でまた使われます。変えるときはメニューで変え直すか、ゲームを閉じて `ModMenuSettings.json` を削除してください。

### 削除

- ゲームを閉じて `nativePC\plugins\CSharp\GuardEverything` フォルダを削除します。
- この作者の MOD をすべて削除したら、`ModMenuSettings` フォルダも削除できます。

### 注意

- 非公式の MOD です。Capcom および Nexus Mods とは関係ありません。Monster Hunter は株式会社カプコンの商標です。
- ゲームの実行中にメモリ上の値を読み書きします。セーブデータのバックアップを取り、自己責任でお使いください。
- 無保証です。使用によって生じた損害について、作者は責任を負いません。

### ライセンス

- MIT License（Copyright (c) 2026 LoneWolfYamamoto）。ソース：https://github.com/LoneWolfYamamoto/GuardEverything
