# 独立水域：场景验收与贴图构建

把 [WaterSurvey.cs](Editor/WaterSurvey.cs)、[WaterTextures.cs](Editor/WaterTextures.cs)、[WaterLanding.cs](Shared/WaterLanding.cs) 和 [WaterFixtures.cs](Shared/WaterFixtures.cs) 复制到 Unity 2022.3 工程的 `Assets/Editor/`。在保存后重新打开水域场景，让地图根节点处于激活状态，传入地图的 data 对象文本。检查器不依赖游戏、BepInEx 或特定内容包。

```csharp
WaterSurvey.Check(root, mapDataJson, deckY, spawn.position, northPier, southPier);
```

导入 `Ofcm.Authoring`。坐标用世界空间米数。角色从出生点走到主栈桥；陆路能抵达的独立钓台，分别传入一个已复核的上桥点。最后一项是可变参数，只检查主栈桥时可省略。

检查范围是同一高度的 `waterRuntime.dryRects`。按 25 厘米间距采样落脚点，核对脚下实体属于本水域，检查胶囊体净空，再沿四邻方向找通路。每个标记应在可达区 83 厘米内。对商店、工坊和鱼市，还检查柜台前方 1.25 米和 1.75 米处各三个站位的落脚点与视线。标记局部 +Z 朝顾客，保持直立、单位缩放。实体障碍参与检查，触发器跳过。路径检查只覆盖上述甲板，陆地坡度、桥接路线和实际菜单交易另验。

若地图声明停放的船或四轮车，检查器还会核对节点位置和朝向，并调用与客户端共用的落脚判定。候选点的中心及周围四点都应有本水域实体支撑，身体有净空，并能从此处重新登乘；码头下船点还必须接通栈桥。若在同一帧移动碰撞体，调用落脚判定前执行 `Physics.SyncTransforms()`。正常航行中无岸可下时，角色留在船上钓鱼。

可选灯组用 [WaterFixtures](Shared/WaterFixtures.cs) 与客户端共用同一套校验。水域根下的 `OFCM_Lamps` 可放 1 至 32 盏点光源；每辆载具根下的 `OFCM_DriveLamps` 可放 1 至 4 盏灯，其中最多 2 盏聚光灯，灯位距载具原点不超过 4 米。灯组初始关闭，岸灯组只含 Transform；驾驶灯组根上可以另带一对 MeshFilter 和 MeshRenderer，用于显示随驾驶启停的灯罩网格。子节点初始打开，只含 Transform 和一个 Light，采用实时照明，留空 Cookie。点光源范围 1–12 米、强度大于 0 且不超过 3；聚光灯范围 1–36 米、强度大于 0 且不超过 8，锥角 12°–85°。客户端根据天气调节亮度，驾驶灯只在驾驶时参与调节。

如果地表使用 BC7 纹理数组，在编辑器中逐层调用 `Ofcm.Authoring.WaterTextures.WriteSlice(array, index, pixels)`，最后调用一次 `array.Apply(false, true)`。像素以从左到右、从下到上的顺序排列，数量正好为宽×高。新建数组时用 sRGB 存颜色、线性存法线与材质参数。工具按每个方向的 Repeat 或 Clamp 规则补齐未满 4×4 的压缩块，并核对每一级的字节数和块头。保留原始逻辑尺寸，避免远景路面、山坡出现黑线。若要继续写入，先保留数组的可读性。

复验：在独立的空白测试工程中另复制 [WaterSurveyChecks.cs](Checks/Editor/WaterSurveyChecks.cs)，以 Unity 批处理运行 `-batchmode -quit -executeMethod Ofcm.Authoring.WaterSurveyChecks.Run`。预期 `WATER_BC7_OK sizes=3 slices=6 rejects=3`、`WATER_SURVEY_OK rotated=1 rejects=4 trigger=ignored`、`WATER_LIGHT_OK rejects=7 vehicle=2 quay=1`、`WATER_FOOTING_OK rejects=5 exit=2`。移出场景根的桥板、挡路箱、遮挡交互射线的雨棚和错位的点位各触发一次失败。落脚样例另查桩顶、窄边、低棚、别的场景的地面和超出再登乘范围的落点。
