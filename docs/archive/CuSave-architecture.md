# 存档接口与发布

## 依赖和所有权

CuSave.Contracts 1.x 只有接口、枚举和 DTO。两个运行程序集都直接引用这一个共享程序集，彼此没有程序集引用。Contracts 是必装运行库。ApiMajor 和能力位只能协商已成功加载的 ABI，破坏性升级时需要同步换包。
CuSave 的 GUID 和 Harmony ID 均为 cuport.save。Coop 继续使用 CasualtiesMP。独立版在 Start 再确认无 Coop 后注册自己的补丁。共存时 CuSave 在 Awake 通过 BepInEx 实例查询 ICoopSaveHost，协商主版本 1 和所需能力，仅提供 ICuSaveService。
Coop 使用同一组 Shared 源文件构建备用服务，首次使用或首次 Update 即冻结选择。只有选中方创建存储和界面实例。旧 Coop、不兼容接口或迟到的插件不能切换所有者。CuSave 不经过 ModSync 热加载。
外置插件使用自己的配置项。它不修改 Coop 的配置、联机握手算法或自动更新设置。CUCoreLib 1.2 的附加存档提供方通过运行时适配进入同一暂存路径，未触发实际序列化时不追加数据。

## 调用关系

- 单人 SaveAndExit → ISinglePlayerSlots.BeforeExit → ISlotPicker → 再入 SaveAndExit → BeforeSaveGame → ISlotStore.Publish → 原版 SaveGame 写临时目录 → 预检和投票 → 原子发布 → 返回菜单。
- 单人 LoadRun → PrepareLoad 校验并替换 _session → 选择角色 → 重新调用 LoadRun → TryLoadGame。路径替换仅作用于存档相关方法，读档时不删除原件。
- 多人写入由 SaveSlots、SaveCurrentLayerExit、PlayerCheckpoint 驱动。SaveContext 标识角色、会话、世界、保留标记和根目录。SaveRequest 同时携带槽号、唯一操作 ID、类别和元数据。写入者只能在事务回调内提交一次。异常、拒绝、会话变化或校验失败均不切换索引。
- 多人读取保留 LoadReconnect、CharacterReadyGate、WorldMP.LoadVanillaGeneratedWorld、DeferredPlayerSaveRestore 和快照恢复。接收方成为新主机后才能发布迁移槽位。失败回滚需核对代号，避免恢复覆盖后续成功保存。
- 预览、工作目录、索引、事务、文件锁和复制导入属于存储层。mp_rules.json、CTWO、玩家目录、票据、服务端缓存及角色恢复语义只在 Coop 中解释。
- 槽位索引为 slots/slot1 至 slot5 下的 current.json。generation 对应同目录的不可变数据代。current.previous.json 和上一代数据用于恢复。active_slot.json 仅表示偏好，偏好写入失败不撤销已完成的提交。

## 本地发行

在基线完整的审查机上，运行 python -B -X utf8 scripts/Release-CuSave.py --release。使用现有 PowerShell 7、Roslyn、.NET 8 运行时、本机 1.0.2 引用、仓库已有的 publicized 输出和预存样本，全程无需下载依赖。只读引用 CU_102_B 与 CU_102_C。独立 DLL 和 Contracts 先于 Coop 编译，ShipFullgame 用于发行，PlaytestFullgame 用于编译回归。
脚本先校验 Coop3 原包 SHA-256，再进行静态检查、存档样本检查、编译、DLL 引用检查、离线测试和发行文件白名单校验。已有目标文件会导致发布停止。发行目录为 F:/cu-port/dist，原包不会被写入。
发行物为 CasualtiesUnknownCuSave-1.0.0.zip、CasualtiesUnknownCoop-5.5.8-Coop4.zip 及 CuSave-1.0.0-Coop4.sha256.txt。清单包含两个 ZIP 和每个 DLL 的真实摘要。独立版依赖已有 BepInEx 5。集成版沿用经校验的加载器和运行依赖，重新编译更新补丁器。

## 验收范围

离线测试可验证存储、版本能力、事务、故障回滚和样本解码。仍需在获准的独立环境验证 Unity 生命周期、第三方 Harmony 顺序、中文界面输入、地图编辑器隔离、断线重连、主机迁移、专服停服、旧档和真实多人世界恢复。5.5.8test 样本不能代表所有 5.5.6 存档。
