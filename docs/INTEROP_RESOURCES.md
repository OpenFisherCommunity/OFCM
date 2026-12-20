# OFCM 互操作资源

OFCM Client 需要与游戏版本匹配的 BepInEx 互操作程序集。互操作资源和 OFCM 代码版本分开治理，避免每次框架修复都重新生成一份内容相同的 DLL。

[固定资源 Release](https://github.com/OpenFisherCommunity/OFCM/releases/tag/interop-4.0.25034) 仅提供 `OFCM-Interop-4.0.25034-win-x64.zip`。为兼容已有 Hub，框架的正式版和预览版用旧文件名镜像同一份 ZIP，文件名为 `ofcm-interop-win-x64-4.0.25034.zip`，适用于 RF4 `4.0.25034`。三处文件的 SHA-256 相同，手动安装只需下载其中一份。

发布脚本会检查资源清单 `scripts/interop-resources.json`、稳定资源 Release、附件大小和 SHA-256。任何一项不匹配都会阻止发布。RF4HUB 和 RF4SS 的 Mod 整合包只能使用这份固定资源，不能从开发机临时读取 DLL。

玩家应选择与游戏版本一致的资源。资源包只提供互操作程序集和运行所需的框架依赖，不包含游戏文件。
