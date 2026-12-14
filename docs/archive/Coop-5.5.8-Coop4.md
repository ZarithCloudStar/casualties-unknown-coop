# Casualties Unknown Coop 5.5.8-Coop4

游戏版本为 1.0.2。联机协议为 V1.0.2_MPv5.5.8-Coop4，更新标识为 5.5.8-Coop4。主机和客户端均需更新，Coop3 与 Coop4 不能混连。
Coop 保持 CasualtiesMP 这个 BepInEx GUID。CuSave 及 CuSave.Contracts 均为 1.0.0。两种发行包内的同名存档组件相同。

## 安装

1. 退出游戏和专服，备份原版、单人、多人及专服各配置档案。保留旧包供回退。
2. 将集成包合并到游戏目录，替换原位置的 BepInEx/plugins/Together/CasualtiesMP.dll。移除其他目录中的重复插件。不得将原版 Steamworks.NET.dll 补入 Together。
3. 保留 BepInEx/plugins/CuSave.Contracts.dll 和 BepInEx/plugins/CuSave/CuSave.dll 各一份。请勿同时运行其他接管存档的模组。
4. 检查日志。正常共存会记录 Coop API v1，CuSave 不另行注册入口补丁。旧接口或插件停用时 Coop4 使用内置服务。集成更新通过 Coop 既有更新渠道处理。

## 存档行为

单人使用 sp_save，多人使用 mp_save，专服沿用 mp_dedicated/profile-<名称>/mp_save。专服按操作员所选槽位读写，不打开图形界面。
多人读档沿用角色就绪、旧连接排空、读档票据和世界恢复的顺序。玩家状态、医疗、装备、配方、建筑和物品仍由 Coop 恢复。
保留当前槽位 schema 1 与既有 CTWO 数据。首次导入旧 mp_save 时只在副本中执行原有的检查和兼容处理，根目录保留。
回退至 Coop3 前先另存新进度，再恢复原始备份和完整旧包。首次运行前请阅读同包 CuSave-1.0.0.md。
