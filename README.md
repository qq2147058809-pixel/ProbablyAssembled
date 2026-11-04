# PC expansion — 1.2 Source

作者 / Author：阿铭  
游戏 / Game：Probably Stolen 正式版 · 官方 ModLoader · Mono

[本体 / Base mod](https://steamcommunity.com/sharedfiles/filedetails/?id=3829413447) · [英文补丁 / English patch](https://steamcommunity.com/sharedfiles/filedetails/?id=3830005837)

本仓库提供 **正式版 1.2（2026-11-04）** 的源码，供查阅与兼容适配参考。正式版 1.2 与历史 Demo 2.6 属于不同发布序列。

## 源码导航

| 路径 | 内容 |
|---|---|
| src/Logic/ | 纯业务规则与数据模型 |
| src/Presentation/ | 纯表现计算 |
| src/Mod/ | 游戏入口、生命周期、物品、库存、NPC、工作间、机房与收藏系统 |
| src/Infrastructure/ | 中文译表与手册 JSON |
| Stories/npc-stories.json | 剧情图和默认对白 |
| EnglishPatch/ | 独立英文源码、译表、手册与契约 |
| PCExpansion.csproj、PCExpansion.FormalSources.props | 工程描述与源码选择 |
| scripts/targets/FormalR04/manifest.xml | 正式版本及权限清单 |

本体与英文补丁程序集分别为 PCExpansion、PCExpansionEnglishPatch，目标框架 netstandard2.1。当前中英文各 1595 条文本，手册为 v33、22 页。

**这里只发布源码和必要声明，不是可安装 Mod，也不是完整可构建工程。** 美术、音效、游戏及第三方 DLL、本机配置、玩家数据、内部维护资料、测试及构建/部署/打包脚本不在公开范围。工程描述保留完整工程的资源引用与构建限制；本仓库不提供直接编译命令。玩家请使用上方工坊链接。

## 兼容与许可

**1.2 不保证旧存档正常运行，升级后需要新建存档。** 更新前请备份；Demo 存档不迁移。

适配以当前源码中的标识、方法签名和生命周期为准；内部方法不自动构成稳定公共 API。涉及库存、物品身份、现金和存档时，需核对当前所有权与事务流程。

中文译表原始字节参与英文补丁指纹校验；JSON 的换行保护见 .gitattributes。公开同步不代表所有组合 Mod 或游戏内显示均已验证。

使用、修改或改编代码前须取得作者书面许可。获准用于其他 Mod 时，须在玩家可见的说明或鸣谢中注明“阿铭”、“PC expansion”和本仓库链接。署名不代替许可；完整条款见 [LICENSE](LICENSE) 和 [COPYRIGHT.md](COPYRIGHT.md)。本项目未采用 MIT、GPL 等通用开源许可。

本项目使用过 AI 辅助开发；作者与维护者为阿铭。

## English

This is the **PC expansion 1.2 source snapshot (2026-11-04)** for the full release of Probably Stolen, using its official ModLoader, Mono and netstandard2.1. Full-release 1.2 and historical Demo 2.6 use separate version sequences.

The repository includes the base mod's Logic / Presentation / Mod layers, story and language data, the optional English patch, project metadata and version manifests. Both catalogs contain 1,595 entries; the manual has 22 pages with contract v33.

This is a compatibility development reference, **not an installable mod or a complete buildable distribution**. Media, compiled binaries, game dependencies, local settings, player data, internal documents, tests and build/deployment/packaging scripts are excluded. Project metadata retains resource references and build restrictions from the complete development project. Use the Workshop links above for installation.

**Version 1.2 does not guarantee trouble-free compatibility with older saves. Start a new save after updating, and back up existing saves first. Demo saves are not migrated.**

Check current identifiers, signatures, lifecycle and ownership rules before integrating. Internal methods are not automatically stable public APIs. Preserve the original JSON bytes for the English patch fingerprint. Source publication does not establish complete in-game or combined-mod validation.

Prior written permission from 阿铭 is required before reusing, modifying or adapting the code. Authorized use must credit 阿铭, PC expansion and this repository in player-visible materials. Attribution does not replace permission. See [LICENSE](LICENSE) and [COPYRIGHT.md](COPYRIGHT.md); this is not a general open-source grant.
