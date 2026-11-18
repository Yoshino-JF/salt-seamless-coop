# Salt and Sanctuary Seamless Co-op

Online co-op for Salt and Sanctuary. 2 to 4 players over Steam, each on their own PC, through the whole game.

《盐与避难所》的联机 MOD。2 到 4 人通过 Steam 联机，各用各的电脑，从开场船一路打到结局。

It does not touch the game's files or your original saves.
不改游戏文件，不动原版存档。

**Status: beta.** Two players is what has been tested most.
**目前是测试版**，两人联机测得最多。

## Install / 安装

1. Download the zip from [Releases](../../releases) and extract it anywhere (not into the game folder).
2. Run `SaltCoop.exe`. Steam must be running.
3. Press Start in the game and pick **Solo**, **Host** or **Join**.

Everyone needs their own copy of the game (Steam, latest version) and the same version of the mod.

1. 在 [Releases](../../releases) 下载压缩包，解压到任意位置（不要放进游戏目录）。
2. 先开 Steam，再双击 `SaltCoop.exe`。
3. 进游戏按下开始，选 **单人游戏**、**主持房间** 或 **加入房间**。

每个人都要有自己的 Steam 版游戏（最新版本），并且用同一个版本的 MOD。

## How it works / 玩法

- The host's world is the shared one: map progress, doors and bosses are saved there.
- Your character, level, gear and salt stay yours.
- Friends who are hosting show up in the Join list. Otherwise type the host's 6-digit room number.
- Bosses get more health per extra player (default 70%, see `coop.ini`).

- 世界是房主的：地图进度、门、Boss 都记在房主那边。
- 角色、等级、装备、盐是各人自己的。
- 正在主持的 Steam 好友会出现在加入列表里；不是好友就输入房主的 6 位房间号。
- 每多一名玩家 Boss 血量增加一些（默认 70%，可在 `coop.ini` 里改）。

More details, settings and known limitations: [docs/release-notes.md](docs/release-notes.md) (Chinese).
更多说明、设置项和已知限制见 [docs/release-notes.md](docs/release-notes.md)。

## Bugs / 反馈问题

Open an issue and attach `saltcoop.jsonl` from both the host and the guest:
提 issue 时请附上房主和客机两边的日志：

`Documents\Salt and Sanctuary Seamless\profiles\main\logs\saltcoop.jsonl`

## Build / 构建

Needs the .NET SDK and an installed copy of the game (the project references the game's own assemblies; none of them are in this repo).

需要 .NET SDK 和已安装的游戏（工程引用游戏自带的程序集，仓库里不包含它们）。

```
dotnet build -p:SaltGameDir="C:\path\to\Salt and Sanctuary"
dotnet test
```

## License / 许可

[PolyForm Noncommercial 1.0.0](LICENSE.md). Free to use, modify and share. Not for sale, no commercial use.
免费使用、修改、转载，禁止出售和商用。

Harmony is MIT, see [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

Fan-made. Not affiliated with Ska Studios.
玩家自制，与 Ska Studios 无关。

Thanks to Ska Studios for the game, to LukeYui for the Seamless Co-op mods that gave the idea, and to Andreas Pardeike for Harmony.
