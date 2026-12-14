# CuSave 1.0.0

适用于 Casualties Unknown 正式版 1.0.2 与 BepInEx 5。安装前请退出游戏，另行备份原始 save.sv、sp_save 和 mp_save。
独立包要求已有可用的 BepInEx。将压缩包中的 BepInEx 文件夹合并到游戏根目录。插件位于 BepInEx/plugins/CuSave/CuSave.dll，共享接口位于 BepInEx/plugins/CuSave.Contracts.dll。
全局只留一份共享接口文件。已安装 Coop4 集成包时无需再装独立包。请勿在游戏运行中更换 DLL。

## 单人使用

- 从主菜单继续游戏时选择五个槽位之一。槽位详情会显示命名、时间、层数和版本。已占用的槽位须再次确认才能覆盖。
- 层末保存退出沿用原版下一层语义。控制台 saveandquit 保存当前层的单人进度，不包含多人地形快照。
- 没有任何槽位索引时，首次访问会尝试把旧 save.sv 复制到 1 号槽并校验。原文件保留，槽位存档不会回写它。
- 读取使用 sp_save/_session 工作副本。新开游戏不删除已发布的槽位。关闭游戏后可备份完整的 sp_save。
- 单人独立运行无需安装 Coop 或 CUCoreLib。来自其他模组的自定义存档内容仍需原提供方恢复。升级前先备份。
- BepInEx/config/cuport.save.cfg 中 General 下的 Enabled 控制外置插件，重启生效。与 Coop4 同装时，停用外置插件后 Coop4 使用随附的兼容实现。
- 检测到旧 Coop 或未完成能力协商时插件不接管已存在的 Coop 存档。不要把独立包当作 Coop3 的多人升级包。
- 请勿并用其他改写存档路径或拦截保存的插件。如启动时检测到不兼容的入口，先检查 BepInEx 日志。独立插件不自动下载更新。

## 恢复

请先退出游戏，复制整个槽位目录。正常覆盖后，current.previous.json 指向上一次保留的数据代。确认 generation 对应的目录完整后，在备份副本中用旧索引替换 current.json 再恢复该槽位。不要混拼不同数据代的文件。
卸载独立版时删除 CuSave.dll。只有在 Coop4 和其他引用方都已移除时才能删除 CuSave.Contracts.dll。卸载后原版只识别原版根目录存档。
