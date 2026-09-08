# FastSpriteRenderer Benchmark — Micro + RealGame MMO2D

## 目标

V2 不再只测试“同一批、同一层级、全部可见”的规则网格，而是覆盖 `SpriteRenderer -> FastSpriteRenderer` 替换时真正会遇到的性能边界。

测试仍然是端到端对比：

- Native：`GameObject + Transform + SpriteRenderer`
- Fast：`GameObject + Transform + FastSpriteRenderer + FastSpriteRenderSystem`

两侧使用等价的 GameObject / Transform 结构。测试重点是 Sprite 渲染组件及 Fast 合批系统带来的差异，而不是移除 GameObject / Transform。

## 执行方式（V15）

现在 `runAll()` **固定执行全部测试**，不再读取 Inspector 中的 Suite 选择。无论场景里旧序列化值曾经是 `Core`、`Smoke` 还是其它值，进入 Play Mode / Run Benchmark 后都会强制：

```text
All = Full 全部微基准 + RealGame 全部综合场景
```

当前默认完整计划应输出：

```text
Suite=All(Forced)
Scenarios=45
Cases=203
```

其中微基准使用 `Warmup=4 / Samples=20`，RealGame 使用 `Warmup=6 / Samples=30`。Forced-All 不受总时间预算截断，必须把 203 个 Case 全部执行完后才写最终报告。进入 Play Mode 后会自动启动完整测试，不依赖 Inspector 的 Suite 或 RunOnStart 状态。

## Suite

### Smoke

用于改代码后的快速回归。只跑少量代表性场景：

- 单 Sprite
- 1000 Sprite 同批
- 三层分组层级
- 8 个 SortingOrder 批次
- 5000 Sprite、10% 可见

### Core

建议每次正式优化后跑。覆盖主要性能维度：

- 数量：0 / 1 / 10 / 100 / 1000 / 5000 / 10000
- Flat 同批
- 三层复杂结构
- 8 / 32 SortingOrder
- 多 Texture
- 多 Material
- 50% / 10% / 1% 可见率
- Tight Mesh
- Simple / Sliced / Tiled 混合
- Enable/Disable、SortingOrder、Material 动态变化
- Full Overlap

### Full

用于版本发布前或 Retain / Reject 决策。除了 Core，还增加：

- 500 / 3000 数量边界
- MoveOne
- Rotate / Scale 10% 与 All
- Grouped2Level / DeepGroupedHierarchy
- SortingOrder 批次数：2 / 4 / 16 / 64
- Texture / Material 变体：2 / 8 / 16
- Texture / Material / SortingOrder 全量迁移
- EnableDisable 1% / 10% / All
- Sliced / Tiled 10% / All Resize
- Registration / YAxis / CameraDistance 排序模式
- CameraMove
- 1 / 3000 / 5000 Tight Mesh
- 1000 / 3000 / 5000 Overlap / Mixed geometry


### RealGame

用于模拟真正的 2D MMO / 大地图游戏运行状态，不再把所有对象当成规则网格中的独立 Sprite。默认稳定 Sprite 总数：

- 3000
- 6000
- 10000

每个场景**同时存在**：

- 大量场景 Tile / 地表 / 摆件 Sprite，分布在多个 Scene Chunk 中，并使用多个 Texture / Atlas。
- 多层 SortingOrder：地表、建筑、角色部件、特效使用不同层级。
- 场景对象中混入 Tight Mesh；部分建筑部件使用 Sliced / Tiled，避免综合场景退化为清一色 Simple Quad。
- 多 Sprite 复合建筑。
- 1 个玩家 + 大量怪物，每个角色默认由 8 个 Sprite 子节点组成，移动的是角色 Root，子节点跟随父层级变化。
- 大量 2D 序列帧特效，每个特效有多个 Sprite 子节点，并使用运行时生成的 8 帧同 Atlas 动画。
- 大地图空间分布与自然 Camera 可见范围，不再强制所有对象全部铺满 Camera。

默认 10000 Sprite 配置会自动按比例拆分，约包含：

- 6000+ 场景 Sprite。
- 100+ 栋复合建筑。
- 300+ 个玩家/怪物 Actor，每个 8 个 Sprite 部件。
- 200+ 个序列帧特效实例。

具体数量写入 `_meta.txt`，每个 Scenario 会输出 `RealSceneSprites / Buildings / Actors / Effects`。

RealGame Cases：

- `RealGameIdle`：完整真实场景静态基线。
- `RealGameCameraScroll`：Camera 持续横向/纵向移动，观察对象级剔除、Batch Bounds 与大场景提交成本。
- `RealGameMoveAndSort`：大量角色/怪物 Root 每帧移动，位置同时改变 Z 深度，持续触发透明排序；特效同时播放。
- `RealGameAnimationStorm`：全部序列帧特效持续换帧，角色动画换帧并混合受击 Color Flash。
- `RealGameDepthSortChurn`：角色持续移动，并按 Y 深度重新计算 SortingOrder，专门测试高频排序与 Batch membership 变化。
- `RealGamePoolChurn`：角色和特效按比例持续 Enable/Disable，模拟对象池回收/激活。
- `RealGameSpawnDestroy`：**真实 `new GameObject + AddComponent` 与 `Destroy`**，每帧生成并销毁一批多节点复合对象，不用 Enable/Disable 伪装生成销毁。
- `RealGameSceneStreaming`：Camera 移动的同时持续加载/卸载式显隐 Scene Chunk，模拟地图块流式进入/离开。
- `RealGameEverything`：Camera、怪物移动、角色动画、序列帧特效、Color、深度 SortingOrder、Pool Churn、Scene Streaming、真实 Spawn/Destroy **同时发生**。

RealGame 使用独立采样配置，默认：

- Warmup = 6 frames
- Sample = 30 frames
- ABBA 仍然保持 `Fast -> Native -> Native -> Fast`

Inspector 可调整：角色部件数、建筑部件数、特效部件数、Scene Chunk 数、Texture 变体数、每帧真实 Spawn 数以及动态对象部件数。

### All

`All = Full 微基准 + RealGame 全部综合场景`。

这是现在唯一的默认执行入口。`runAll()` 会强制进入 All，并且强制忽略总时间预算，避免 Full + RealGame 在完成前被 270 秒硬上限截断。无需、也不应该再通过 Inspector 切换 Suite。

### Custom

Inspector 中自己选择：

- Counts
- Profiles
- Cases
- VariantCount
- SortMode

Custom 会做 Profile × Count，并在每个场景中执行选中的 Cases。

## SceneProfile

### FlatSameBatch

所有 Sprite：

- 同 SortingLayer
- 同 SortingOrder
- 同 Material
- 同 Texture
- 平铺 Transform

这是 FastSpriteRenderer 最理想的场景，同时也是数量缩放的基准。

### Grouped2Level / Grouped3Level / DeepGroupedHierarchy

用于测试真实业务中的 Transform 层级。

额外包含：

- ParentMoveAll
- ParentRotateAll
- RootMoveAll

这很重要，因为原生 SpriteRenderer 可以利用 Transform 层级，而 FastSpriteRenderer 在父节点变化时可能需要重新计算批次中的顶点。

### MultiSortingOrder

同材质、同纹理，但 SortingOrder 被分成多个值。

FastSpriteRenderer 当前 BatchKey 包含：

`SortingLayer + SortingOrder + Material + Texture`

因此该测试直接测拆批规模从 2 到 64 时的退化曲线。

### MultiTexture

同 Material、同 SortingOrder，不同 Texture。

用于模拟多个 Atlas / 独立 Sprite Texture。

### MultiMaterial

同 Texture、同 SortingOrder，不同 Material 实例。

用于模拟材质变体、特殊 shader、不同材质状态。

### Visibility50Percent / 10Percent / 1Percent

总对象数保持不变，但只有指定比例位于 Camera 内，其余对象放到很远的位置。

这是 V2 必须保留的关键测试。

Native SpriteRenderer 可以对象级剔除；FastSpriteRenderer 合成 Mesh 后主要是 Batch / Mesh 级剔除。如果一个大 Batch 同时跨越屏幕内外，即使只有 1% Sprite 可见，也可能提交整个 Mesh。

重点观察：

- Vertices / Triangles
- DrawCalls
- GPUFrameMS
- WallMedianMS / WallP95MS

不要只看 DrawCall。

### FullOverlap

大量 Sprite 几乎完全重叠，用于观察 overdraw / GPU 压力。

### TightMesh

使用固定 8 顶点、18 索引的非矩形 Sprite geometry，避免所有测试都只测 4 顶点 FullRect。

### MixedDrawModes

比例：

- 70% Simple
- 20% Sliced
- 10% Tiled

用于模拟真实复杂场景，不让测试结果只来自最简单 Quad。

### MMO2DRealGame

这是场景级综合 Profile，不等价于单一 micro case。它刻意保留真实项目里常见的不规则性：

- 多 Texture / Atlas。
- Simple / Tight / Sliced / Tiled 混合 geometry。
- 多 SortingOrder 层。
- 静态场景与动态角色混合。
- 角色 Root + 多 Sprite Child 的父子层级。
- 建筑 Root + 多部件。
- 特效 Root + 多序列帧 Sprite。
- 大地图中屏幕内外对象同时存在。
- Fast 与 Native 使用完全对应的 GameObject/Transform 结构。

需要特别注意：`RealGameSpawnDestroy` 会把 GameObject / Transform / AddComponent / Destroy 的成本也算进端到端 Wall 和 Mutation，因此它不是纯 renderer microbenchmark；这是有意设计，因为真实游戏运行时同样要支付这些生命周期成本。

## BenchmarkCase

### Transform

- Static
- MoveOne
- Move10Percent
- MoveAll
- Rotate10Percent
- RotateAll
- Scale10Percent
- ScaleAll
- RootMoveAll
- ParentMoveAll
- ParentRotateAll
- CameraMove

### Vertex / Sprite

- SpriteSwap10Percent
- SpriteSwapAll
- Color10Percent
- ColorAll
- FlipAll

`SpriteSwap` 默认使用同一 Texture / Atlas 的 A/B，用来测试同批动画帧切换。

### Batch migration

- TextureSwap10Percent
- TextureSwapAll
- MaterialSwap10Percent
- MaterialSwapAll
- SortingOrder10Percent
- SortingOrderAll

这几组不能和普通 SpriteSwap 混在一起看，因为 Fast 端会触发 Batch membership 变化。

### Churn

- EnableDisable1Percent
- EnableDisable10Percent
- EnableDisableAll

用于测注册 / 反注册和 topology rebuild 压力。

### Geometry

- SlicedResize10Percent
- SlicedResizeAll
- TiledResize10Percent
- TiledResizeAll

Tiled Resize 尤其重要，因为尺寸变化可能改变 quad 数量并触发 topology rebuild。

## 数量范围为什么包含 0 和 1

V1 从 500 开始，无法回答两个问题：

1. FastSpriteRenderer 在单个 Sprite 时是否反而更贵？
2. 固定系统开销是多少？

V2 增加 0 / 1 / 10。

`0` 是空场景基线，`1` 是单 Sprite，后续再观察 10 / 100 / 1000 进入规模化后的拐点。

注意：单 Sprite 的差异非常小，容易被 PlayerLoop、Camera、驱动等固定开销淹没，因此不能只看一次 WallMean；至少看 ABBA 两次结果、Median/P95，并和 Count=0 一起解释。

## 公平性修正

V1 在 Native segment 中虽然 Fast Root 已关闭，但 `FastSpriteRenderSystem` 本身仍保持 enabled，会继续执行空的 `LateUpdate -> flushNow()`。

V2 中：

- Native segment：关闭 Fast Root，并禁用 `FastSpriteRenderSystem`
- Fast segment：关闭 Native Root，启用 `FastSpriteRenderSystem` 和 Fast Root

这样单 Sprite、小规模和空场景结果不会被 Fast system 的固定更新成本污染。

## 执行顺序

默认使用 ABBA：

`Fast -> Native -> Native -> Fast`

它比单纯 `Fast -> Native` 更能降低：

- CPU turbo / thermal drift
- GPU 温度变化
- cache warm state
- 后台系统抖动

CSV 会保留每一个 Segment，而不是只输出平均值。

## 输出指标

CSV 包含：

- ScenarioID / Segment
- Target
- Profile / Case / SortMode
- Count
- VariantCount
- VisiblePercent
- Wall Mean / Median / P95 / P99
- MutationMeanMS
- Draw Calls
- Total Batches
- SetPass
- Vertices / Triangles
- Vertex / Index Buffer Upload Bytes
- GC Allocated In Frame
- Gen0 Collection Count
- CPU Frame
- Main Thread
- Render Thread
- GPU Frame
- Fast Batch Count
- Fast Vertex / Index Count
- Fast Internal Vertex / Index Upload Bytes

另有 `_meta.txt`，记录：

- Unity 版本
- 平台
- Graphics API
- GPU / CPU
- Render Pipeline
- 分辨率
- Warmup / Sample Frames
- Suite
- 每个 Scenario 的完整定义

## 推荐执行环境

正式结论不要使用 Editor。

建议：

- 空 Scene
- 单 Orthographic Camera
- 非 Development Build
- VSync Off
- 固定分辨率
- 同一 Quality
- 同一 Graphics API
- 同一设备
- Android / iOS / Windows 分别测试

移动端每组版本最好至少完整跑 3 次，并保留原始 CSV。

## 如何解读

### 主要指标

优先级建议：

1. WallMedianMS
2. WallP95MS / WallP99MS
3. MainThreadMS
4. RenderThreadMS
5. GPUFrameMS
6. VB/IB Upload
7. DrawCalls / Batches

`MutationMeanMS` 只是脚本调用属性的直接时间，并不包含 Unity / Fast 延迟到后续 PlayerLoop 中处理的全部成本，不能作为最终结论。

### 不要只看 DrawCall

Fast 可能把 10000 个 Sprite 合成 1 DrawCall，但如果 Camera 只看到其中 100 个，整个大 Mesh 仍被提交，则 GPU 和顶点吞吐可能比 Native 更差。

因此 Visibility 组必须同时看 Vertices、GPUFrame、WallMedian。

### Sorting Mode

`Registration` 是 Fast 的最高吞吐模式，但它与 Native SpriteRenderer 的透明排序语义并不完全等价。

所以：

- `CameraDistance` 更适合作为兼容性主对比
- `Registration` / `YAxis` 用来理解 Fast 自身的性能上限和排序代价

不要把 Registration 更快直接宣传为“完全等价替代下更快”。

## 建议的 Retain / Reject 方式

不要依据某一个 5000 Sprite Static 场景做决定。

至少同时检查：

- Count=1
- Count=1000
- Count=10000
- Move10Percent
- MoveAll
- Grouped3Level ParentMoveAll
- MultiSortingOrder 32
- MultiTexture 4
- Visibility10Percent
- Visibility1Percent
- TightMesh
- TiledResizeAll
- EnableDisable10Percent

如果某次优化让理想同批场景更快，却让 Visibility / hierarchy / batch migration 明显恶化，应单独分析，而不是直接 Retain。
