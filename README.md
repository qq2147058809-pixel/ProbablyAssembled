# PC expansion · 1.6.0

作者 / Author: 阿铭  
游戏 / Game: Probably Stolen

[Steam 工坊 / Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3829413447)

这里提供深空装机正式版 **1.6.0** 的源码，供阅读和兼容适配参考。本版仅支持 Probably Stolen 1.0.1.5（正式版和公开测试版），可继续使用深空装机 1.4.1.2 的存档。本体内置中文、英文和俄文。切换游戏语言后，请完全退出并重启游戏。

| 路径 | 内容 |
| --- | --- |
| src/Logic/ | 业务规则和数据模型 |
| src/Presentation/ | 界面表现计算 |
| src/Mod/ | 游戏入口、物品、NPC、工作间和机房等模块 |
| src/Infrastructure/ | 官方本地化键及中英俄译表 |
| Stories/npc-story-structure.json | NPC 剧情结构 |
| PCExpansion.csproj、PCExpansion.FormalSources.props | 工程描述和源码清单 |
| scripts/targets/FormalR04/manifest.xml | 版本、游戏兼容性和加载清单 |

此源码快照供开发参考。玩家请通过工坊安装。图像、音频、DLL、游戏依赖、本机配置、玩家数据、内部资料和构建、部署、打包及测试工具均未随源码公开。

使用、修改或改编代码前须取得作者书面许可。获准使用后，须在玩家可见的说明或鸣谢中注明阿铭、PC expansion 和本仓库链接。完整条款见 [LICENSE](LICENSE) 和 [COPYRIGHT.md](COPYRIGHT.md)。

## English

This repository contains the **PC expansion 1.6.0** source for reference and compatibility work. This release supports only Probably Stolen 1.0.1.5 on the public and open_beta branches. You can continue playing saves from PC expansion 1.4.1.2. Chinese, English, and Russian are built in. Fully exit and restart the game after switching languages.

The snapshot includes the Logic, Presentation, and Mod source layers, localization keys and catalogs, the NPC story structure, project metadata, and the FormalR04 manifest. Install the mod through the Steam Workshop. This snapshot excludes media, binaries, game dependencies, local settings, player data, internal documents, and build, deployment, packaging, and test tools.

Prior written permission from 阿铭 is required to reuse, modify, or adapt this code. Authorized use must credit 阿铭, PC expansion, and this repository in player-visible materials. See [LICENSE](LICENSE) and [COPYRIGHT.md](COPYRIGHT.md) for the full terms.

## Русский

Репозиторий содержит исходный код PC expansion **1.6.0** для ознакомления и работы над совместимостью. Поддерживается только Probably Stolen 1.0.1.5 в основной ветке и в ветке открытого тестирования. Можно продолжить игру с сохранениями PC expansion 1.4.1.2. В мод встроены китайский, английский и русский языки. После смены языка полностью закройте и перезапустите игру.

Установить мод можно через мастерскую Steam. Для использования, изменения или адаптации кода требуется предварительное письменное разрешение автора 阿铭. При разрешённом использовании укажите автора, проект PC expansion и ссылку на репозиторий в материалах, доступных игрокам. Полные условия приведены в [LICENSE](LICENSE) и [COPYRIGHT.md](COPYRIGHT.md).
