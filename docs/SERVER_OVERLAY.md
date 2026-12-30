# 服务端 Overlay

服主在新版 RF4 Hub 选择增强版即可。`OFCM-Server-win-x64.zip` 只含四个服务端程序、两份许可证和 `ofcm-compatibility.json`。Hub 从匹配的 RF4SS 包准备配置和静态资源。请勿把增强包直接解压到正在使用的存档目录。

`OFCM-ServerOverlay.zip` 保留给源码构建者，包含补丁、独立 Go 源文件及校验脚本。以下流程均面向开发者。

## 版本锁定

[upstream.lock.json](../server/overlay/upstream.lock.json) 记录正式构建和源码回退基线。当前主线按 `internal/buildinfo/host.json` 校验，允许上游增加能力或更新提交。仅完全缺少该文件的旧版可按精确基线验证。已有清单损坏时拒绝应用。

[compatibility.json](../server/overlay/compatibility.json) 是对 RF4-HUB 和其他宿主的稳定兼容性入口。它声明 OFCM API、游戏版本、所需的 RF4SS Host API 范围和能力集。Hub 按这些字段选择可用组合，精确的上游与 OFCM SHA 仍只用于源码复现、审计和回滚。

发布增强版时，四个程序共用同一组 `rf4server/internal/buildinfo` 链接参数。`Version` 和 `GitCommit` 对应 RF4SS 基线版本与实际模拟器提交，`OverlayCommit` 和 `OverlayAPI` 对应 OFCM 提交与客户端 API。网关和主服的启动日志分别记录这两组信息。三个常驻服务通过已有观测端口的 `GET /buildinfo` 报告进程名、PID 和构建信息。未注入的增强层字段会省略，不能从启动器版本推断。就绪状态仍由 `/readyz` 提供。

## 登录与实时会话

网关在 RF4SS 的登录 HTTPS 端口处理内容协商，`ofcmgateway.Admission` 通过 `SetAdmissionHook` 校验已认证玩家的内容绑定。启用强制协商时，未完成协商的连接会在宽限期结束后被拒绝。可选模式仍允许没有 Mod 的玩家进入。

RF4SS 负责签发同一批次的两枚凭据，在停服时取消并等待准入策略退出，通过原有内部隧道的 `OPEN` 向主服传递会话信息。OFCM 使用该登录批次关联物品目录，保留自己的内容校验和数据库迁移。无需单独开放端口。

## 请求预检与会话事件

只有运行了服务端 Mod 进程时，OFCM 才通过 `Server.SetRequestHook` 和 `Server.SetSessionObserver` 订阅事件。预检仅转发地图命令 `1/12`、`1/13`、`1/14`，且进程声明与清单授权都必须包含 `map.preflight`。预检可能随重试再次执行，须避免写操作，替换请求体必须是一个完整的协议值。

`request` 携带实际执行的命令和请求体。拒绝、业务失败、处理器异常和回执重放都不发成功事件。`session.opened` 与 `session.closed` 按主服已接入的会话配对，重连时使用本次 OPEN 的内容哈希。事件不包含登录凭据。

## 向玩家发送事件

Mod 返回 `publishEvent` 动作后，OFCM 检查 `events.publish`、对应内容能力、事件名和 64 KiB 正文上限。宿主通过 RF4SS 的 `Server.PublishServerEventContext` 发送，等待共享隧道写入时可随运行时取消。网关按玩家分发，同一玩家在同一网关有多个会话时只收到一条记录。目标离线时返回错误，多网关部分投递失败时不能假定所有网关都未收到。

物品、聊天和状态动作的执行器也由 OFCM 运行时持有。主服不再保存专用动作执行器，overlay 无需操作会话的发送锁或连接。

## 服务端 Mod 进程

每个 sidecar 使用一条标准输入写入队列。请求的超时范围包括等待写入和等待回复。Mod 停止读取时，其他调用仍可按各自的截止时间返回，游戏服不会为每次写操作创建额外的后台任务。已经交给进程的请求仍可能执行，超时不代表操作已回滚。

输出流损坏或关闭后，宿主结束该进程的待处理调用并拒绝新调用。停服时宿主最多等待 2 秒接收 `shutdown` 回复，然后回收进程并等待读写任务退出。

事件、预检、动作和定时器都跟随主服运行上下文。关服时先停止接收任务，取消长定时器和在途调用，等待动作退出后再清理进程句柄和数据库。定时器只在本次运行中有效。普通事件等待 Mod 回复的时限为 2 秒，地图预检为 1.5 秒，每个获准的服务端动作单独计时，最多 5 秒。RPC 动作还受所属隧道的取消信号约束。

## 物品扩展接口

后台商品目录保留 RF4SS 的物品编号、目录名称和翻译搜索，并按相同的匹配规则搜索 Mod 展示名。支持字面搜索的 RF4SS 会按原字符匹配 `%`、`_` 和反斜杠。旧版仍沿用其原有的通配符规则。没有 OFCM 物品表时，目录只读取原版物品。

`gameserver.NewServer` 在启动时注入 [OfcmItemCatalog](../server/overlay/files/internal/store/ofcm_item_catalog.go)。接口只在本地 Go 进程内调用，Mod 包不能注册回调或取得数据库连接。原版服务端不注入目录，无需 OFCM 配置或运行表。

| 操作 | RF4SS 负责 | OFCM 负责 |
| --- | --- | --- |
| 按编号或系统 ID 查询 | 先查静态定义，只有查无记录才调用 `ItemCatalog.ByNumericID` 或 `ByItemID` | 查询当前玩家已接受且未过期的内容绑定 |
| 批量品类与同类列表 | `Categories` 每批最多传入 500 个缺项，`ListByCategory` 在静态列表后追加定义 | 仅返回当前绑定中的扩展物品，安装和绑定时排除与静态定义的冲突 |
| 读取已有实例 | `ForItem` 提供实例及所有者，跨玩家时将活动目录所有者设为 0 | 按 GUID 读取创建时的内容哈希，只在品类和配置类型兼容时换算显示编号 |
| 发放、拆分与自动补饵 | 保存物品行后在同一事务调用 `ItemOrigin.Record`，拆出的子件继承来源 | 将新 GUID 关联到原内容哈希，写入失败时将错误交还上游回滚 |
| 发放合堆与拆件退回 | 校验玩家、容器、原料和数量，按原顺序选择候选 | `ItemOrigin.CanMerge` 比较候选定义，缺失来源或定义不兼容时拒绝合并 |

事务内的查询复用传入的 `ItemQuery`。适配器不再开连接或自行提交。自动补饵对扩展饵料记录稳定的系统 ID，避免重绑后误用分配到旧编号的另一种饵。原版和旧补充记录仍按数字编号查找。

登录协商、背包可见性、商店投放、地图和鱼群规则仍由 Overlay 管理。这些规则依赖内容包、会话或授权状态，不能由通用物品目录替代。配置校验和 OFCM 运行表清单分别维护在 `files/internal/config` 和 `files/internal/store`。内部隧道消息使用 RF4SS 提供的 `internal/tunnel`。

## 表归属检查

首次初始化时，`seed.Ensure` 可以先于 OFCM 迁移运行。再次打开已迁移的数据库时，表归属检查按名称识别 OFCM 创建的 20 张运行表，包括迁移记录表 `ofcm_schema_migrations` 和车船票账本 `ofcm_water_ticket`。未登记的表仍会报错，即使表名以 `ofcm_` 开头。

## 应用流程

```powershell
git clone https://github.com/OpenFisherCommunity/rf4_server_simulator.git D:\Code\rf4_server_simulator
$pin = (Get-Content -Raw .\server\overlay\upstream.lock.json | ConvertFrom-Json).commit
git -C D:\Code\rf4_server_simulator checkout --detach $pin
.\server\overlay\apply.ps1 -Target D:\Code\rf4_server_simulator
```

脚本会：

1. 检查目标存在 `.git`。
2. 校验游戏、Host API 范围和所需能力，允许兼容的其他提交。
3. 拒绝有本地改动或存在同名模块的工作区。
4. 先执行 `git apply --check`。
5. 用 `git apply` 直接应用 `patches/core.patch`。
6. 将 `files/` 下的独立模块复制到上游根目录。

不会自动覆盖冲突，也不会在版本不匹配时强行应用。

只检查兼容性时可使用相对于 PowerShell 当前目录的路径。例如，两个仓库位于同一父目录时，在 OFCM 根目录运行以下命令。

```powershell
.\server\overlay\apply.ps1 -Target ..\rf4_server_simulator -CheckOnly
```

## 策略与包扫描缓存

网关的策略、包内容（`LoadContent`）和 RPC 服务端对象包集合在首次请求时一次扫描并缓存，不再每条 RPC 请求重扫与哈希 Mod 文件。管理端安装、卸载、启停或恢复 Mod（`markModsChanged`）会使缓存失效，下一次策略、握手或 RPC 请求使用新结果；主服 sidecar 的重启要求仍由管理端原提示说明。

## 双端内容包的版本检查

服务端部分启用时，握手策略会识别顶层 `contentFiles` 和已启用的 `client.contentFiles`。省略 `client.enabled` 时按启用处理。两处同时声明时，同一个 Mod 只列一次。

`server.required: false` 允许客户端省略该 Mod；如果客户端装了它，仍会核对版本、客户端侧声明和已配置的哈希。只声明 `server.contentFiles` 的纯服务端包无需玩家安装。

## 安装与握手的事务边界

安装同一 Mod 的新版本时，安装记录、物品、地图、旅行点、商店、鱼种及鱼群索引在同一事务内提交。索引写入失败会保留原版本。登录握手同样在物品和内容索引全部写入后才提交；失败的首次写入可以重试，已成功保存的哈希仍沿用原定义。

## 物品模板

网关按[物品属性规则](CONTENT_API.md#声明式内容文件)合并模板。已找到的模板若带有无效的属性对象，网关会在写入前报错。相同内容哈希保留首次写入的物品定义；修订旧物品时请发布带新内容哈希的包。

## 钓组与拆分

切换设备或调整 Mod 组合后，物品在客户端的数字编号可能变化。服务端按实例来源判断物品品类、可堆叠性和竿型，仍按原有规则检查归属和钓组兼容性。挂饵或装填时，拆出的子物品有自己的 GUID，并沿用来源堆创建时的内容定义。

## 背包物品编号

服务端安装器与客户端使用同一套[内容 ID 生成规则](CONTENT_API.md#自动分配内容-id)。共享文件中省略 ID 的装备会同时导入内嵌物品。跨端依赖和数据库记录沿用稳定标识，客户端加载后的临时顺序号不参与握手和库存绑定。

同一账号在两台设备上安装相同的 Mod，物品的 `numericId` 可能不同。服务端按实例 GUID 找到创建时的定义，再用玩家[当前提交的编号](CONTENT_NEGOTIATION.md)生成背包物品。只有绑定有效、`systemId`、品类和配置类型都一致时才使用新编号。拟饵的钩位和鱼竿的出厂配置仍取自原定义。

迁移 `0013` 添加 `ofcm_login_catalog`。同时升级 gateway 和 gameserver。有扩展库存的玩家首次请求背包时，服务端最多等待 4 秒让本次登录提交完整目录；重连沿用同一登录标记。纯原版库存直接读取静态目录。过期、缺包或类型不匹配的扩展物品暂时隐藏，存档中的编号、属性和数量保持原值。重新绑定兼容内容后可再次读取。

出厂线杯等嵌入零件按父物品的原始配置和槽位识别，显示时换算为当前目录编号。食品和制作材料按稳定的系统 ID 查找用途，核对购买时的模板和当前模板后才会扣减。

## 可堆叠物品

同一玩家在同一容器中再次取得同一 `systemId` 的物品时，商店购买和直接发放都会检查旧堆的定义。启用或停用其他 Mod、换设备后重新分配编号，都可以继续使用定义相同的旧堆。增加数量时，旧堆保留首次创建的来源。

品类、配置类型、种类、品牌、属性、配置或资源列表不同的物品分开存放。JSON 字段按已保存的文本比较。缺少来源记录的旧堆保留原样，新物品另建一堆。

## 内容绑定滑动续期

`gw_ofcm_binding` 默认有效期 24h，此前只在握手写入，连续在线超过 TTL 会让 Mod 物品可见性与商店货架判定失效。网关现在通过限流的前置检查后的 RPC 和 SSE 心跳尝试滑动续期：内存中按用户每分钟最多一次节流，数据库只在剩余有效期不足一半且绑定仍有效时原子顺延 `expires_at`。已过期绑定不会被复活（须重新握手），也不修改 `content_hash`、`mods_json` 或登录批次。滑动续期不复核当前策略（含 `required_content_hash`），策略变更在下次连接准入时生效。

## 独立验证

```powershell
.\server\overlay\verify.ps1
```

默认校验 RF4SS 当前主线。使用 `-Commit $pin` 验证基线，或指定发布清单中的实际上游提交。脚本在临时目录应用补丁后执行下列测试。

```powershell
go test -count=1 -p 2 -parallel 2 ./...
```

保留临时目录：

```powershell
.\server\overlay\verify.ps1 -Keep
```

## 主要改动

- `config.example.yaml` 和 `internal/config` 增加 OFCM 配置。
- gateway 构建 OFCM handler、realtime admission、RPC forwarder 和 SSE 事件转发。
- tunnel 增加 sidecar/RPC 元数据和事件通道。RPC 帧头中的 64 位编号区分每次发送，客户端的 `requestId`（隧道消息中的 `id`）仍标识同一次业务请求。重复发送、取消或迟到的响应只影响各自那次调用。
- 升级时先更新游戏服，再更新网关。旧网关的零编号可原样往返；旧游戏服始终回复零编号，新网关只能在该请求编号仅有一个待处理调用时匹配。并发重试需要两端都更新。
- 游戏服启动时注册内置 RPC。仅安装声明式内容包时也能调用 `ofcm.shop.buy` 和 `ofcm.map.teleport`，玩家绑定和内容归属校验照常执行。仅在有 sidecar 时转发外部事件。
- gameserver 增加玩家级内容解析、物品、商店、地图、水体边界和动作执行接入点。
- 扩展鱼的重量模型与结算使用同一组达标、奖杯和蓝冠线。关闭档位比例抽样（`grade_ratio_enabled=0`）或回退到对数正态模型时，省略的档位仍按结算规则补齐。
- store/admin 增加 `ofcm_` 迁移、内容、绑定和 Web Manager。上传[单个 MOD ZIP](MOD_MANAGER.md) 时直接写入暂存区并计算摘要；上限为 1 GiB，解压后 2 GiB，最多 8192 个条目。
- 独立模块位于 `files/internal/ofcm*`、`files/cmd/ofcm-*`。

## 商店购买行

地图兴趣点关联的商店必须提供小写的 `data.items` 数组。SDK 和安装器会逐行按购买接口的字段类型检查整张货架，报错下标从 0 开始。购买行的标识、币种和价格字段名须与客户端大小写一致。例如使用 `silver`，写成 `Silver` 会使打包失败并指出对应的商品行。允许空数组和自定义展示字段。价格与购买资格仍由服务端在交易时判断。

`ofcm.shop.buy` 在玩家绑定的整张货架上按购买行 ID 查找，跨页也使用同一规则。每行依次取 `id`、`itemId`、`systemId` 中首个非空值，比较时去除首尾空白并忽略大小写。只有找不到购买行时，才按 `itemId` 或 `systemId` 兼容旧请求。

购买行 ID 重复，或回退时同一别名指向多行，服务端会在扣款和发货前返回 `shop_item_ambiguous`。请为各行设置独立的 `id`，并用该编号购买。

迁移 `0011` 新增 `ofcm_shop_receipt`。带请求编号的购买通过原有商店和物品校验后，在一次事务中扣款、发货并记录回执。相同玩家在 24 小时内重试原单时，服务端返回原结果，跳过扣款、发货和背包推送。回执写入失败会撤销整笔交易。后续带编号的成功购买会清理过期记录。

安装器读完本包所有服务端内容文件后，按 `itemId`、`systemId`、`id` 的顺序确定发货目标。若目标是本包声明的 `@局部名`，原生商店和 `ofcm.shop.buy` 共用展开后的物品编号，原购买行 ID 保持不变。

## 水域车船票账本

迁移 0014_ofcm_water_ticket.sql 以物品 GUID 记录购买人、原管理处、票种和有效期。进入水域时核对票品分类、两处地点和 1 到 10080 游戏分钟的租期。原版商店和 RPC 购买路径均在原有交易中复核物品来源定义并写入凭据，物品删除或转让时由触发器清理凭据，提交后才刷新背包和钱包。客户端用 drive 申请登乘，renew 保持已获准的同一驾驶位，park 离开。租约上限受票据到期时间约束。

## 物品属性继承

服主安装和玩家握手在首次写入内容哈希时使用相同的模板解析规则。服务端在同一事务中展开包内父物品及其静态模板，再写入物品属性。已保存的哈希继续沿用原定义；发布修正后的内容时应更新对应的内容哈希。

## 地图鱼种条目

SDK 和服务端加载内容文件时逐项检查 `data.fishRoster` 数组。空键、缺少鱼种键的对象及其他无效条目会报告地图内容 ID 和下标。旧版逗号列表保留原有读取方式。

## 独立水域和投放

独立水域声明 `data.travel.mode = "independent"`，保留自己的 `serverLocationKey`，`mapKey` 和 `sceneName` 使用同一个专属 `level_…` 键。移除旧模板和宿主字段，票价设为 0，提供 `data.waterRuntime`、出生点和钓区。安装时登记目的地；握手用于确认玩家可用的已安装内容。旅行直接从当前水域到目标水域。场景、出生点、天气与名册按目的地选择。旧包仍可使用原有的 `templateLevelKey` 路径。

服务端从已启用的文件核对 `requiresRuntime.client` 和 `requiresRuntime.server`。0.9.0 独立水域需要双端 `map.primary@1` 和服务端 `water.habitat@1`；含服务或载具时分别增加双端 `water.services@1`、`vehicle.seat@1`。导出鱼和商品对应 `placement.fish@1`、`placement.item@1`。已有 0.8 鱼种引用继续沿用原契约。

迁移 `0012` 添加 `ofcm_placement`。服主可以在[投放管理中心](PLACEMENTS.md)把提供方的鱼或物品连接到一个钓区或一家商店。原版目录标识为 `@ofcm/native`。管理 API 使用原有管理页鉴权和 `/ofcm/v1/admin/placements` 路径。规则只作用于所在世界；服务端在玩家使用时重查双方可用性。

## 地图落点

主动切换水域时，旅费、位置和单人等待赛退款在同一次事务中结算。提交后再通知比赛状态，扣费或退款都会刷新余额。登录恢复和 OFCM 传送接口不会触发主动切图的退赛逻辑。

`data.travel` 的 `templateLevelKey`、`defaultSpot` 以及 `data.spotSpawns` 每行的 `spot`、`poiId` 区分大小写。省略 `defaultSpot` 时取 0；显式填写时必须是无符号 32 位整数。SDK 和服务端在安装前按[客户端落点约定](CONTENT_API.md#绑定独立地图的出生点)检查这些字段。

## 地图鱼种名册

安装和握手建立鱼种索引时，按所属 Mod 将 `mapKeys` 中的本地地图别名归到旅行地点键。未匹配的值原样保留。地图显式声明的 `fishRoster` 权重优先，声明顺序不影响结果。已有包重新安装或重新建立握手索引后生效。

## 独立地图水域边界

抛竿时按玩家当前可用的地图查找 `waterRects` 或旧版 `waterBounds`。查询可使用内容 ID、服务端地点键、地图键或场景名。`properties` 和 `data` 里的 `server_location_key`、`map_key`、`scene_name` 与对应的驼峰写法都能匹配。按地点键分组的矩形使用地图的正式地点键读取，例如通过场景名进入 `harbor` 后仍读取 `waterRects.harbor`。未配置矩形时沿用原版水域判定。

SDK 的 `check`、`pack` 和服务端安装器使用相同的规则检查完整包中声明的 `data.waterRects` 和 `data.waterBounds`。分组时必须有且仅有一组匹配正式地点键（忽略大小写）。每个矩形都要提供有限数值 `x`、`z`、`sx`、`sz`，且 `sx`、`sz` 大于零。

## 与 SDK 共用的校验

SDK 和安装器调用 `ofcmmod.LoadContent` 读完同一 Mod 的全部服务端内容文件，再检查地图服务点的 ID、旅行配置和商店引用。登录握手可以只携带部分定义。依赖服务端目录的地点模板、鱼种提供方等检查仍在安装时执行。

地点的 `position`、`rotation` 使用数值数组，`interaction` 使用字符串，`properties` 使用对象。完整包与部分握手按同一结构解析 `pointsOfInterest`。地点字段类型错误时拒绝写入整张地图；短向量仍按原有坐标与旋转默认值补齐。部分握手无需同时附带服务点引用的商店。

`files/internal/ofcmwire` 校验单个配置资源目录并计算指纹。gameserver 保留全局选择、冲突检测和回退逻辑。SDK 的 `check` 与 `pack` 使用相同的解析器，对声明无效的包直接报错。作者可以在发布前修复资源，避免部署后才发现服务器回退到内置配置。

修改 `ofcmwire`、`ofcmmod` 或 `ofcmcontent` 时，同时运行 [SDK 打包验证](BUILD.md#打包) 和本页的 Overlay 全量验证。

## 升级上游

1. 更新自己的工作区到目标提交。
2. 重新生成 `patches/core.patch`，不要手改锁文件逃避测试。
3. 解决上游行为变化，保留上游新逻辑。
4. 在干净 checkout 中运行 `verify.ps1`。
5. 更新 `upstream.lock.json`、文档兼容表和发布说明。

## 独立水域后台

请从同一份已应用 Overlay 的源码构建后台和游戏服务端，确保二者连接同一世界。后台从启用记录和当前合同摘要读取水域定义，不读取客户端握手历史和 Unity 文件。水域列表沿用 `GET /api/fish/areas`，提供格网的水域可通过返回的 `texture` 读取生态底图。详见[地图安装与联动验收](INDEPENDENT_WATERS.md#地图安装与联动验收)。

## 升级已有独立水域的鱼种配置

首次同步地理权重时，已执行 OFCM 迁移且有自定义覆盖记录的存档只补完成标记，保留原有水域范围和手调权重。仅含 RF4SS 内置初始行的存档仍按上游流程补全默认权重。未安装 OFCM 的数据库继续使用原版判断。
