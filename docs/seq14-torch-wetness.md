# seq14 背包内的火把受潮

反馈来自丷Phoenix_乄，未附存档、日志或视频。可以复现一条 Coop 新增受潮路径。无法据此判断反馈中的火把在收起前是否已经受潮。

## 原版判定

用 Mono.Cecil 只读检查工作区 `build/feedback-refs/CasualtiesUnknown_Data/Managed/Assembly-CSharp.dll`。该副本的 MVID 为 `1de1ef9f-129f-431d-804c-ab476ddc1def`，以下偏移仅适用于该副本。

| 方法与 IL 偏移 | 观察 |
| --- | --- |
| `Item.SetupItems` BD2C–BDA0、`Item.Start` 0016–0032 | torch 带 cangetwet 标签，初始 wetTime 为 -1000。 |
| `Container.LoadItem` 00A8–00DB | 将物品挂到容器、移动至容器位置，SpriteRenderer.enabled 取决于 itemsVisible。打开容器菜单的 `PlayerCamera.OpenContainer` 没有切换该字段。 |
| `Item.OnWillRenderObject` 0000–007F | 可受潮、坐标在界内且 HasWetLiquid 为真时，写入当前时间。隐藏物品关闭渲染器后不会靠这个渲染回调持续沾水。 |
| `FluidManager.HasWetLiquid` 0000–0033 | 液体编号大于 0 且不等于 6。HasLiquid 仅检查大于 0。 |
| `Item.get_isWet` 0000–0013 | 当前时间减 wetTime 小于 120 秒。 |
| `CustomItemBehaviour.Update` 0301–030B、124B–12F8 | 火把已湿时每帧按 deltaTime 扣 condition，最低为 0。该扣减没有容器豁免。后面的 ParentContainer 检查仅控制火焰子对象是否显示。 |

所以入包前已湿的火把在脚本继续运行时可以耗尽。只看到背包中火焰消失，也不能证明 condition 已归零。没有发现单独把雨直接写入 Item.wetTime 的路径，降雨是否在所在格形成液体不在这次验证范围内。

## Coop 的差异和修复范围

- `ItemSynchronizer.cs` 的 OnWillRenderObject 前缀对已跟踪物品跳过原版回调。旧 Update 后缀按 tracker.isVisible 和 HasLiquid 刷新 wetTime。`ObjectSync.cs` 的可见性按玩家距离计算，包内隐藏的物品也能满足。
- `BagSleep.cs` 的 HeldOpen、KeepLit 等条件会唤醒或保持物品更新。只要包内火把处于更新中、跟踪器判为可见且背包位置有液体，旧逻辑就能让干火把新增受潮。无需网络丢包即可触发。
- `ScavLiteEntitySystem.cs` 保存距受潮的时间，经 0–125 秒的字节量化后在客机还原。`WorldObjectSnapshot.cs` 也按 wetAge 还原。这里没有新增液体接触判断。保留现有精度、协议和旧湿度，避免把已湿的火把直接烘干。
- 火把按直接父容器的 itemsVisible 判断是否隐藏，隐藏时拒绝新增受潮，包括迟到的 torch_wet 命令。当前源码没有发现主动调用 TorchWet.Report 的位置。暴露火把在 Update 中使用 HasWetLiquid，其他物品保留 HasLiquid。背包是否隐藏内容由容器配置决定，未检查每个预制体。

## 验证

执行 `pwsh -NoProfile -File scripts/Test-TorchWet.ps1`。测试从源码编译实际 Update 后缀和命令处理函数，以替身提供容器、液体和时间。修复前第一项失败，修复后 8 项通过。未运行游戏或真实联机。实机复核时应分别用收起前干燥和已经沾水的火把，经过液体后取出对比湿度与耐久，并用手持火把做对照。
