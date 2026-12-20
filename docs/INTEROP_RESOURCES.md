# OFCM 互操作资源

OFCM Client 需要与游戏版本匹配的 BepInEx 互操作程序集。互操作资源和 OFCM 代码版本分开治理，避免每次框架修复都重新生成一份内容相同的 DLL。

当前固定资源是 `ofcm-interop-win-x64-4.0.25034.zip`，适用于 RF4 `4.0.25034`。它有独立的稳定资源 Release `interop-4.0.25034`，并在每个 OFCM 正式版和预览版中以相同文件名和 SHA-256 摘要提供。

发布脚本会检查资源清单 `scripts/interop-resources.json`、稳定资源 Release、附件大小和 SHA-256。任何一项不匹配都会阻止发布。RF4HUB 和 RF4SS 的 Mod 整合包只能使用这份固定资源，不能从开发机临时读取 DLL。

玩家应选择与游戏版本一致的资源。资源包只提供互操作程序集和运行所需的框架依赖，不包含游戏文件。
