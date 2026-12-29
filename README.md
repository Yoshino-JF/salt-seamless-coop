# Salt and Sanctuary Seamless Co-op · 盐与避难所无缝联机

[**参与 0.8.5 Alpha 1 测试 / Try the Alpha**](https://github.com/Yoshino-JF/salt-seamless-coop/releases/tag/v0.8.5-alpha.1) · **P20** · 愤怒之卵 PvP、法术特效同步、多人 Boss 战修复 / Egg of Wrath PvP, spell visuals and multiplayer boss fixes

> Alpha 请先备份 MOD 存档，全队使用同一测试包。不能与下方 0.8.4 Beta 联机。
> Back up your mod saves first. Everyone needs the same Alpha build. It cannot join 0.8.4 Beta rooms.

[**下载 0.8.4 测试版 · Download beta**](https://github.com/Yoshino-JF/salt-seamless-coop/releases/download/v0.8.4/SaltCoop-v0.8.4.zip) · [更新记录 / Release notes](https://github.com/Yoshino-JF/salt-seamless-coop/releases/tag/v0.8.4) · [反馈问题 / Report a bug](https://github.com/Yoshino-JF/salt-seamless-coop/issues)

从开场船到最终 Boss，2–4 名玩家可以通过 Steam 一起探索《盐与避难所》。大家共享房主的世界进度，各自保留角色、装备和盐。MOD 单独存档，不改原版存档和游戏文件。

Play Salt and Sanctuary online with 2–4 players over Steam, from the opening ship to the final boss. Explore the host’s world together and keep your own character, gear and salt. The mod uses separate saves and leaves the original game files untouched.

> **Windows · Steam · Beta 0.8.4 / P18**
> 所有人请使用同一版本。双人测试覆盖最充分，三至四人实机验证仍有限。
> Everyone needs the same build. Two-player sessions have the most test coverage.

## 0.8.4 更新 / What's new

| 中文 | English |
| --- | --- |
| 九种支援祷文惠及附近队友。Boss 战中可用复活祷文救起一名观战队友。 | Nine support prayers reach nearby allies. The revival prayer brings one spectator back into a boss fight. |
| 修正新角色上岸和传送落点，减少网络抖动时队友上下闪动。 | Improved spawn and teleport placement, with smoother teammate movement on uneven connections. |
| 掉线后重新查找房间，加入时检查 MOD 版本和协议号。 | Reconnection now checks for reopened rooms. Joining checks both mod and protocol versions. |

## Install / 安装

1. For the beta, download `SaltCoop-v0.8.4.zip` from [Releases](https://github.com/Yoshino-JF/salt-seamless-coop/releases/latest) and extract it to a new folder outside the game directory.
2. Run `SaltCoop.exe`. Steam must be running.
3. Press Start in the game and pick **Solo**, **Host** or **Join**.

Everyone needs their own copy of the game (Steam, latest version) and the same version of the mod.

1. 使用 Beta 版时，在 [Releases](https://github.com/Yoshino-JF/salt-seamless-coop/releases/latest) 下载 `SaltCoop-v0.8.4.zip`，解压到游戏目录以外的新文件夹。升级可沿用已有 MOD 存档。
2. 先开 Steam，再双击 `SaltCoop.exe`。
3. 进游戏按下开始，选 **单人游戏**、**主持房间** 或 **加入房间**。

每个人都要有自己的 Steam 版游戏（最新版本），并且用同一个版本的 MOD。

## How it works / 玩法

- The host's world is the shared one: map progress, doors and bosses are saved there.
- Your character, level, gear and salt stay yours.
- Friends who are hosting show up in the Join list. Otherwise type the host's 6-digit room number.
- Bosses get more health per extra player (default 70%, see `coop.ini`).
- Support prayers reach nearby teammates. A revival prayer can bring one spectator back during a boss fight.

- 世界是房主的：地图进度、门、Boss 都记在房主那边。
- 角色、等级、装备、盐是各人自己的。
- 正在主持的 Steam 好友会出现在加入列表里；不是好友就输入房主的 6 位房间号。
- 每多一名玩家 Boss 血量增加一些（默认 70%，可在 `coop.ini` 里改）。
- 支援祷文惠及附近队友，Boss 战中的复活祷文一次可以救起一名观战队友。

More details, settings and known limitations: [docs/release-notes.md](docs/release-notes.md) (Chinese).
更多说明、设置项和已知限制见 [docs/release-notes.md](docs/release-notes.md)。

## Bugs / 反馈问题

Please include both players’ build numbers, where it happened and the steps to reproduce. Review the relevant log excerpts for personal information before posting.

反馈时请写明双方版本、出问题的区域和触发步骤。可附上房主和客机在出错前后的日志片段，公开前请遮盖个人信息。

`Documents\Salt and Sanctuary Seamless\profiles\main\logs\saltcoop.jsonl`

## Build / 构建

Needs the .NET SDK and an installed copy of the game (the project references the game's own assemblies; none of them are in this repo).

需要 .NET SDK 和已安装的游戏（工程引用游戏自带的程序集，仓库里不包含它们）。

```
dotnet build -p:SaltGameDir="C:\path\to\Salt and Sanctuary"
dotnet test
```

## Authors / 作者

- [Yoshino-JF](https://github.com/Yoshino-JF) — 项目作者与维护者 / Creator and maintainer
- Claude `已开除` — AI 协作开发，联机系统与早期版本 / AI development assistance on the original co-op systems
- GPT 大小姐（OpenAI Codex）— AI 协作开发，祷文共享、Boss 救援、同步与重连修复、回归测试 / AI assistance with shared prayers, boss revivals, synchronization, reconnects and regression testing

## License / 许可

[PolyForm Noncommercial 1.0.0](LICENSE.md). Free to use, modify and share. Not for sale, no commercial use.
免费使用、修改、转载，禁止出售和商用。

Harmony is MIT, see [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

Fan-made. Not affiliated with Ska Studios.
玩家自制，与 Ska Studios 无关。

Thanks to Ska Studios for the game, to LukeYui for the Seamless Co-op mods that gave the idea, and to Andreas Pardeike for Harmony.
