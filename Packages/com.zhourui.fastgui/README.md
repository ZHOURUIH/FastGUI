# FastGUI

FastGUI 是一个面向 Unity 游戏 UI 场景的高性能 UI 渲染插件。

当前正式版本为 **1.1.0**。为了保持现有项目兼容性，运行时类名继续沿用现有命名，例如 `FastCanvas`、`FastRawImage`、`FastImage`、`FastText`、`FastInputField`、`FastClipRect`、`FastMask` 和 `FastSOARenderGroup`；UPM 包名统一使用 `com.zhourui.fastgui`。

## 主要特性

- 单个 `FastCanvas` 集中维护 UI RenderElement、Mesh、Vertex Stream、Index、DrawOrder 和 Batch。
- Position、Color、UV、Visibility、BatchKey 等变化使用增量 Dirty 更新。
- 大量结构数据使用 EasyECS SoA/Direct Column 热路径访问。
- 支持 `FastRawImage`、`FastImage`、`FastText`、`FastInputField`。
- 支持基于 Stencil 的 `FastClipRect` 和 `FastMask`。
- 支持嵌套 Mask 和 Stencil Writer / Reader / Pop 渲染流程。
- 支持 Position Delta 快路径，大量节点整体移动时无需重新生成完整 Geometry。
- 支持 `FastSOARenderGroup`，可将重复 Record 从逻辑 AoS 层级投影为更适合批处理的 SOA RenderOrder。
- 支持 Fixed-Structure SOA。
- 支持 Nested SOA，嵌套 Group 会在结构构建阶段完全展开为最终扁平 Lane。
- 支持 Dirty Lane，Texture / Material 等 BatchKey 变化时只重排受影响的 Lane。
- Editor 下提供 SOA Advisor，可检测明显适合使用 SOA、但尚未添加 `FastSOARenderGroup` 的层级并输出警告。
- 使用现有 `mCachedLocalPosition` 作为 `setLocalPosition` 的 old value，减少重复读取 Unity Native `RectTransform.localPosition`。
- Benchmark、回归测试和 UGUI 对比代码与正式 Package 分离，不会进入 FastGUI Runtime 程序集。

## Package 结构

```text
Packages/com.zhourui.fastgui
├── Runtime
│   ├── FastGUI.Runtime.asmdef
│   ├── FastCanvas.cs
│   ├── FastRawImage.cs
│   ├── FastImage.cs
│   ├── FastText.cs
│   ├── FastInputField.cs
│   ├── FastClipRect.cs
│   ├── FastMask.cs
│   ├── FastSOARenderGroup.cs
│   └── ...
├── Editor
│   ├── FastGUI.Editor.asmdef
│   ├── FastSOAEditorAdvisor.cs
│   └── ...
├── CHANGELOG.md
├── LICENSE.md
├── README.md
└── package.json
```

Benchmark 和对比测试位于仓库项目的 `Assets` 中：

```text
Assets
├── FastGUIBenchmark
│   ├── FastGUI.Benchmark.asmdef
│   ├── ...
│   └── Editor
│       ├── FastGUI.Benchmark.Editor.asmdef
│       └── FastUITestEnvironmentEditor.cs
│
└── FastGUIComparison
    ├── FastUIUGUIInventoryBenchmark.cs
    └── Editor
        └── FastUIUGUIInventoryBenchmarkGenerator.cs
```

正式 UPM Package 中不包含 Benchmark 和 UGUI Comparison。

## 依赖

FastGUI 依赖：

- EasyECS 1.4.0
- Unity Burst
- TextMeshPro

其中 EasyECS 与 FastGUI 一样位于 MyFramework 仓库的独立 UPM Package 中。

Unity Package Manager 不支持 `package.json` 中直接声明“包到包 Git 路径依赖”，因此通过 Git URL 安装时请先安装 EasyECS，再安装 FastGUI。

## Git URL 安装

打开：

```text
Window
→ Package Manager
→ +
→ Add package from git URL...
```

先安装 EasyECS：

```text
https://github.com/ZHOURUIH/MyFramework.git?path=/Packages/com.zhourui.easyecs
```

再安装 FastGUI：

```text
https://github.com/ZHOURUIH/MyFramework.git?path=/Packages/com.zhourui.fastgui
```

如果仓库创建了正式版本 Tag，也可以在 Git URL 后锁定对应 Tag。

## 本地 Embedded Package

开发 FastGUI 本身时，可以直接把目录放到 Unity 项目：

```text
Project
└── Packages
    ├── com.zhourui.easyecs
    └── com.zhourui.fastgui
```

两个 Package 会并列存在，互不覆盖。

## 最小使用方式

在一个带 `RectTransform` 的根节点上添加：

```csharp
FastCanvas
```

在其子节点上按需求添加：

```csharp
FastRawImage
FastImage
FastText
FastInputField
FastClipRect
FastMask
FastSOARenderGroup
```

FastGUI UI 属性修改应优先走 FastGUI API，例如：

```csharp
image.setLocalPosition(position);
image.setColor(color);
image.setTexture(texture);
image.setVisible(visible);
```

如果外部代码直接修改 `RectTransform.localPosition`，需要按照 FastGUI 的 Transform 通知契约同步通知，避免绕过位置缓存和 Dirty 系统。

## Position Delta

FastGUI 对大量节点整体移动提供 Position Delta 快路径。

例如滚动一个包含大量 Item 的 Content：

```text
Content Position Changed
        ↓
PositionDelta
        ↓
批量更新Vertex Position
        ↓
不重新生成完整Geometry
```

Position、Color、UV 等数据采用独立 Stream，可以只更新真正发生变化的数据。

## Stencil Clip

`FastClipRect` 使用 Stencil 完成裁剪，而不是对每个子节点执行 CPU Geometry Clip。

基本流程：

```text
FastClipRect
    ↓
Stencil Writer
    ↓
Children Reader
    ↓
Stencil Pop
```

因此长列表滚动时不需要不断计算每个子节点与 ClipRect 的几何交集，也不需要因为裁剪变化重新生成所有子节点 Geometry。

`FastMask` 同样使用 Stencil，并支持嵌套 Mask。

Stencil Writer / Pop 会作为 Render Barrier，SOA 不允许跨越 Stencil Barrier 改变绘制顺序。

## SOA Render Group

游戏 UI 中经常存在大量结构重复的节点，例如背包：

```text
Content
├── Item0
│   ├── Background
│   ├── Icon
│   ├── QualityFrame
│   ├── Count
│   └── Selected
├── Item1
│   ├── Background
│   ├── Icon
│   ├── QualityFrame
│   ├── Count
│   └── Selected
└── ...
```

逻辑层级通常是 AoS：

```text
Item0: Background Icon QualityFrame Count Selected
Item1: Background Icon QualityFrame Count Selected
Item2: Background Icon QualityFrame Count Selected
```

如果不同 Slot 使用不同 Material 或 Texture，这种顺序可能产生大量 BatchKey 切换。

给 `Content` 添加：

```csharp
FastSOARenderGroup
```

后，FastGUI 可以把最终 RenderOrder 投影为：

```text
Background0 Background1 Background2 ...
Icon0       Icon1       Icon2       ...
Quality0    Quality1    Quality2    ...
Count0      Count1      Count2      ...
Selected0   Selected1   Selected2   ...
```

业务层的 GameObject / Transform Hierarchy 不会被修改。

也就是：

```text
Logical Hierarchy = AoS
Render Projection  = SOA
```

## Fixed-Structure SOA

当前 SOA 使用 Fixed-Structure 模式。

例如：

```text
Record0
├── A
├── B
└── C

Record1
├── A
├── B
└── C

Record2
├── A
├── B
└── C
```

可以转换为：

```text
Lane A:
A0 A1 A2

Lane B:
B0 B1 B2

Lane C:
C0 C1 C2
```

各 Record 对应 RenderSlot 的类型需要保持一致。

如果结构不满足 Fixed-Structure 条件，FastGUI 会安全放弃该 Group 的 SOA 转换，而不会生成错误的 RenderOrder。

## Nested SOA

`FastSOARenderGroup` 支持嵌套使用。

例如：

```text
OuterSOA
├── Record0
│   ├── A
│   └── InnerSOA
│       ├── Sub0
│       │   ├── B
│       │   └── C
│       └── Sub1
│           ├── B
│           └── C
│
├── Record1
│   ├── A
│   └── InnerSOA
│       ├── Sub0
│       │   ├── B
│       │   └── C
│       └── Sub1
│           ├── B
│           └── C
```

结构构建时会完全展开成最终扁平 Lane：

```text
Lane A:
A0 A1

Lane B:
Record0/Sub0/B
Record0/Sub1/B
Record1/Sub0/B
Record1/Sub1/B

Lane C:
Record0/Sub0/C
Record0/Sub1/C
Record1/Sub0/C
Record1/Sub1/C
```

Nested SOA 的 Hierarchy 分析只发生在结构 Full Build 阶段。

普通 Position、Color、Text、Visibility、Scroll 等高频更新不会递归扫描 Nested SOA 层级。

## Dirty Lane

Texture 或 Material 改变时，不需要重新构建整个 SOA Group。

FastGUI 会维护：

```text
RenderIndex
    ↓
LaneIndex
```

BatchKey 变化后：

```text
Texture / Material Changed
        ↓
找到对应Lane
        ↓
标记Dirty Lane
        ↓
只重新排序该Lane
```

因此对于数百个 Item 的大型列表，一个 Icon Texture 变化只需要处理 Icon 所在 Lane。

Position、Color、Text、Visibility 和 Scroll 不会触发 SOA Full Build。

## Editor SOA Advisor

很多情况下开发者并不知道某个 UI 层级是否值得添加 `FastSOARenderGroup`。

FastGUI 在 Editor 中提供 SOA Advisor。

当检测到类似下面的重复 Record：

```text
Tabs
├── Tab0
│   ├── BG
│   └── Text
├── Tab1
│   ├── BG
│   └── Text
├── Tab2
│   ├── BG
│   └── Text
└── ...
```

并且估算存在明显 Batch 合并收益，但当前没有添加 `FastSOARenderGroup` 时，会在 Console 输出警告。

SOA Advisor 支持：

- Edit Mode
- Editor Play Mode
- Hierarchy Change
- Project Change
- Undo / Redo
- 运行时动态创建的 UI

也可以手动执行：

```text
Tools
→ FastGUI
→ Scan SOA Suggestions
```

FastGUI 只会给出建议，不会自动修改 Hierarchy，也不会自动添加 `FastSOARenderGroup`。

因为 SOA 会改变不同 Record 之间的绘制顺序，是否允许这种变化最终仍然应该由项目开发者决定。

## Visibility

FastGUI 提供独立 Visibility 更新路径。

对于大量节点筛选和显隐，不需要所有情况都通过：

```csharp
gameObject.SetActive(...)
```

完成。

例如：

- Inventory Filter
- List Item Hide
- Grid Item Hide
- 状态图标显隐
- 批量 UI 筛选

可以使用 FastGUI Visibility，减少不必要的 GameObject 生命周期和 Hierarchy 更新开销。

## Stable Geometry

FastGUI 使用稳定的 Vertex / Index Capacity，不会为了让 Profiler 中的 Vertex 或 Triangle 数字更小而频繁压缩 GPU Buffer。

设计重点是减少：

- Vertex 搬移
- Index 搬移
- GPU Buffer Resize
- 大块 Memory Copy
- DrawOrder 改变后的 Geometry 重排

隐藏节点或预留 Capacity 可以通过退化 Index 保持稳定 Buffer 结构。

FastGUI 优先关注真实 CPU / GPU 开销，而不是单独追求更小的统计数字。

## 推荐使用 SOA 的场景

适合使用 SOA 的典型场景：

```text
Inventory
Character List
Mail List
Shop Item
Task List
Ranking List
Friend List
Card List
Skill List
Repeated Tabs
Repeated Status Groups
```

通常具有以下特点：

```text
大量重复Record
+
Record结构一致
+
不同Slot具有稳定的Material / Texture类型
```

不建议随意使用 SOA 的情况：

```text
节点之间存在严格覆盖关系
需要跨Stencil Barrier
Record结构差异明显
绘制顺序本身具有业务语义
```

## 一个典型的 FastGUI 层级

```text
FastCanvas
└── InventoryWindow
    ├── Header
    │   ├── Background
    │   ├── Title
    │   └── Currencies [FastSOARenderGroup]
    │       ├── Currency0
    │       │   ├── Icon
    │       │   └── Text
    │       ├── Currency1
    │       │   ├── Icon
    │       │   └── Text
    │       └── Currency2
    │           ├── Icon
    │           └── Text
    │
    ├── Tabs [FastSOARenderGroup]
    │   ├── Tab0
    │   │   ├── BG
    │   │   └── Text
    │   ├── Tab1
    │   │   ├── BG
    │   │   └── Text
    │   └── ...
    │
    ├── Viewport [FastClipRect]
    │   └── Content [FastSOARenderGroup]
    │       ├── Item0
    │       ├── Item1
    │       ├── Item2
    │       └── ...
    │
    └── Detail
        ├── Icon
        ├── Name
        └── Description
```

推荐的整体使用方式是：

```text
业务层级保持自然Hierarchy
+
局部重复Record显式使用SOA
+
滚动区域使用Stencil Clip
+
高频属性优先通过FastGUI API修改
```

## Benchmark

FastGUI 的 Benchmark 不放在正式 UPM Package 中。

仓库中的测试代码主要位于：

```text
Assets/FastGUIBenchmark
Assets/FastGUIComparison
```

其中包括：

- Runtime Correctness Test
- Regression Test
- Nested SOA Validation
- FastGUI Performance Benchmark
- FastGUI vs UGUI Real-World Inventory Benchmark
- CPU Validation
- GPU Validation
- Batch Diagnosis
- Geometry Diagnosis

正式性能测试建议使用 Player：

```text
IL2CPP
Master
Development Build = false
VSync = 0
```

Editor 更适合进行功能验证和调试，不建议作为最终性能数据来源。

## 性能设计原则

FastGUI 的优化优先级是：

```text
1. CPU性能
2. GPU性能
3. Batch / DrawCall
4. Vertex / Triangle统计数量
```

不会为了降低 Vertex 数量而让 CPU 热路径变慢，也不会为了减少少量 DrawCall 引入复杂的全局排序和高频扫描。

FastGUI 更倾向于：

```text
简单的数据结构
明确的更新路径
显式的性能语义
局部可控的Batch优化
稳定的GPU Buffer
尽可能少的每帧工作
```

如果一个优化不能带来稳定且明确的收益，优先保留更简单的实现。

## 当前限制

当前 SOA 使用 Fixed-Structure 模式。

例如：

```text
Record0: A B C D
Record1: A B C D
Record2: A B C
```

这种结构不会强行进行 SOA 转换。

只有满足 Fixed-Structure 要求的 Group 才会进行 Render Projection。

对于 Record 结构差异明显的 UI，当前建议继续使用普通 Hierarchy RenderOrder。

## License

MIT License.
