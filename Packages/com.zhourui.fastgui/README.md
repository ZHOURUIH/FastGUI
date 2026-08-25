# FastGUI

FastGUI 是一个面向 Unity 游戏 UI 的高性能 UI 渲染插件，目标是在保留常用 GameObject / RectTransform 工作流的同时，尽量绕开 UGUI 中高频的 Canvas 重建、Graphic 遍历、Geometry 重建和重复上传成本。

当前正式版本：**1.3.0**

UPM 包名：`com.zhourui.fastgui`

主要运行时组件：

- `FastCanvas`
- `FastImage`
- `FastRawImage`
- `FastText`
- `FastInputField`
- `FastRectMask2D`
- `FastMask`
- `FastSOARenderGroup`
- `FastUIVisibility`

### FastImage 和 FastRawImage 怎么选

绝大多数普通 UI 图片优先使用 **`FastImage + Sprite`**：

- 小图标
- 按钮图片
- 面板和边框
- 九宫格
- 平铺图片
- 进度条 / 技能冷却等 Filled 图片

`FastRawImage` 主要用于必须直接使用 `Texture` 的内容：

- 大背景图
- `RenderTexture`
- 运行时下载图片
- 摄像机画面
- 视频纹理
- 不需要 Sprite 切片功能的动态 Texture

简单理解：**常规小图用 FastImage，大图或动态 Texture 才用 FastRawImage。**

> FastGUI 1.3.0 是当前正式 UPM 版本。README 的 Benchmark 使用正式 Player 实测数据；`Samples~` 中保留必要的回归日志标识，以便后续自动监听和历史性能对比。

---

## Benchmark：FastGUI vs UGUI

用户如果只关心结果，可以先看这一节。

### 一句话结论

在当前正式 Benchmark 中：

- **Prefab / 大量 Item 创建到可用：FastGUI 约为 UGUI 的 2 倍速度。**
- **常见动态 UI 更新 CPU：FastGUI 通常快 7～16 倍。**
- **滚动、批量显隐等 FastGUI 专门优化路径可以达到几十倍差距。**
- **GPU Frame Time：FastGUI 当前约快 1.47～1.61 倍。**
- FastGUI 的主要剩余创建成本已经更多来自 Unity 自身的 `GameObject / RectTransform / Component / Instantiate`，而不是 FastGUI 的 Mesh 更新系统。

### 测试环境

以下数据来自正式 Player Benchmark：

```text
Unity             6000.3.21f1
Platform          WindowsPlayer
ScriptingBackend  IL2CPP
Development Build false
VSync             0
TargetFPS         -1
EasyECS Unsafe    true
Inventory Items   2400
```

主 Inventory 对比规模：

| 项目 | FastGUI | UGUI |
|---|---:|---:|
| RectTransform | 28849 | 28848 |
| Render / Graphic | 19233 | 19231 |
| Text | 4818 | 4818 |
| Hierarchy Depth | 6 | 7 |

Prefab 对比还会单独验证 Rect / Image / Text 数量和 Hierarchy 是否一致，只有校验通过的数据才进入正式比较。

> Benchmark 数字用于说明当前测试项目与当前硬件上的相对性能，不代表所有项目、所有 GPU、所有 Unity 版本都会得到完全相同的绝对时间。

### 创建 / 首次显示

| 场景 | FastGUI | UGUI | UGUI / FastGUI |
|---|---:|---:|---:|
| Prefab Asset Load | 26.040 ms | 39.035 ms | **1.50x** |
| Prefab Instantiate | 20.641 ms | 33.685 ms | **1.63x** |
| Prefab First Full Flush | 3.532 ms | 17.548 ms | **4.97x** |
| Prefab Instantiate → Ready | 23.996 ms | 51.185 ms | **2.13x** |
| Prefab Load → Ready | 50.036 ms | 90.219 ms | **1.80x** |
| 2400 Item OneFrame → Ready | 611.364 ms | 1206.711 ms | **1.97x** |

创建阶段 FastGUI 的差距没有运行期那么夸张，原因很直接：大量对象创建仍然需要经过 Unity 的 GameObject / RectTransform / Component 生命周期。

### 运行期 CPU

下面优先列出 `Stable=True` 的实际 UI 操作：

| 场景 | FastGUI | UGUI | UGUI / FastGUI |
|---|---:|---:|---:|
| 800 Item 混合刷新 | 2.269 ms | 16.314 ms | **7.19x** |
| 2400 Item 全量重绑 | 5.545 ms | 46.061 ms | **8.31x** |
| 1400 数量文字变化 | 2.377 ms | 24.667 ms | **10.38x** |
| 1400 Texture 变化 | 0.421 ms | 6.507 ms | **15.47x** |
| 选中 Item + 详情刷新 | 0.208 ms | 2.881 ms | **13.84x** |
| 真实混合：滚动 + 文字 + 图标 + 详情 | 0.561 ms | 9.206 ms | **16.40x** |
| 1400 Item 显隐 | 0.879 ms | 48.151 ms | **54.80x** |
| Content 持续滚动 + 裁剪 | 0.097 ms | 6.382 ms | **65.59x** |
| 整窗口 `SetActive` 兼容路径 | 23.728 ms | 100.045 ms | **4.22x** |

单 Item 完整刷新也会输出 Benchmark，但 FastGUI 的绝对时间已经过小，当前该项 Spread 较大，因此 README 不把它作为主要宣传数字。

`FastCanvas.setVisible` 对比 UGUI `SetActive` 的结果可以达到数千倍，但两者生命周期语义不同，因此也不把这个数字作为常规 FastGUI vs UGUI 结论。需要完整关闭 GameObject 生命周期时仍然可以使用 `SetActive`；仅需要 FastGUI 子树显隐时才使用 FastGUI Visibility 路径。

### GPU / Render

| GPU Render 场景 | FastGUI GPU | UGUI GPU | UGUI / FastGUI |
|---|---:|---:|---:|
| 静态背包 | 0.151 ms | 0.234 ms | **1.55x** |
| 持续滚动 | 0.144 ms | 0.232 ms | **1.61x** |
| 2400 Item 全量重绑 | 0.171 ms | 0.252 ms | **1.47x** |

当前 FastGUI 的 GPU 优势没有 CPU 那么大，但已经确认不是“用 GPU 换 CPU”的实现。

需要注意，FastGUI 为了降低 CPU 重建与上传开销，会保留稳定的 Geometry / Index 容量，因此统计上的 Vertex / Triangle 数量可能高于 UGUI。FastGUI 的优化目标不是单纯追求最少顶点，而是追求最终 CPU、Render Thread 和 GPU 的综合结果。

### End-to-End 示例

2400 Item 全量重绑：

```text
FastGUI
Main Thread  5.710 ms
Render       0.175 ms
GPU          0.171 ms
Wall Median  16.663 ms

UGUI
Main Thread 54.085 ms
Render       0.804 ms
GPU          0.252 ms
Wall Median 54.241 ms
```

Wall Median 为 **3.26x**。FastGUI 已低于约 16.67ms 的一帧预算，因此该组 Wall Time 已受到帧节拍限制，不能直接用 Wall Time 表达全部 CPU 差距。

### 为什么 FastGUI 能更快

FastGUI 不是单纯重新实现一个 `Graphic`，而是把常用 UI 更新路径重新组织成集中式增量系统：

```text
业务属性变化
    ↓
Dirty 标记
    ↓
FastCanvas 集中处理
    ↓
只更新变化的 Position / Color / UV / Index / Batch
    ↓
Direct GPU Buffer Patch
```

UGUI 中很多变化最终需要经过 Canvas / Graphic 的通用更新流程；FastGUI 更倾向于保留稳定 Slot、稳定 Buffer 和显式 Dirty 数据，只处理真正变化的部分。

---

## 主要特性

### 集中式渲染

一个 `FastCanvas` 集中维护：

- RenderElement
- Vertex Slot
- Geometry Range
- DrawOrder
- Batch
- Clip / Mask
- Visibility
- Vertex / Index Buffer

避免每个 UI Graphic 独立维护一套完整 UGUI CanvasRenderer 更新链。

### 增量 Dirty 更新

Position、Color、UV、Visibility、Texture、Material、BatchKey 等变化都尽量只更新受影响的数据。

热点结构数据使用 EasyECS SoA / Direct Column 访问，减少对象跳转与重复容器访问。

### Direct GPU Buffer

生产路径已经支持 Direct GPU Vertex / Index 更新。

Index Format 自动根据 Canvas 的 VertexSpan 选择：

```text
VertexSpan <= 65535  → UInt16 / 2 bytes
VertexSpan >  65535  → UInt32 / 4 bytes
```

同一个 Canvas 从 UInt16 跨过安全阈值时会自动升级到 UInt32，并保持 UInt32，不在运行期反复升降格式。

封版验证已经覆盖：

```text
VertexSpan=64000
→ UInt16
→ SetData16
→ Fallback=0

扩展到 VertexSpan=72192
→ UInt32
→ SetData32
→ FormatUpgrades=1
→ Fallback=0
```

### Position Delta

Content 或父节点整体平移时，FastGUI 可以直接对已有 Vertex Position 做批量 Delta，而不是重新生成所有子节点 Geometry。

这也是滚动场景 CPU 差距较大的主要原因之一。

### FastUIVisibility

如果只需要隐藏 FastGUI 子树，而不需要完整执行 GameObject 生命周期，可以使用 FastGUI Visibility。

完整窗口关闭、业务生命周期关闭仍建议使用：

```csharp
GameObject.SetActive(false);
```

仅 FastGUI 渲染显隐可使用：

```csharp
fastCanvas.setVisible(rootTransform, false);
```

或者在节点上使用 `FastUIVisibility`。

### FastSOARenderGroup

重复 UI Record 可以显式增加 `FastSOARenderGroup`，把自然 Hierarchy 投影成更适合连续渲染与批处理的 SOA RenderOrder。

支持：

- Fixed Structure SOA
- Sparse Structure SOA
- Nested SOA
- Dirty Lane
- BatchKey 局部重排

不要求业务代码把整个 UI Hierarchy 改造成纯数据结构。

### Mask / Clip

普通矩形裁剪优先使用：

```text
FastRectMask2D
```

异形 / Graphic Stencil 裁剪使用：

```text
FastMask
```

支持 Stencil Writer / Reader / Pop 和嵌套 Mask。

### Text / InputField

FastGUI 提供：

- `FastText`
- `FastInputField`
- TMP SDF Shader
- Primary Atlas 快路径
- Fallback Font
- Multi Atlas
- RichText
- WordWrap

常见短文本会优先进入更轻量的布局与 Geometry 路径；复杂文本自动回到完整路径。

---

## 静态视觉节点虚拟化

大量 Item 中经常存在一些只用于显示、业务代码永远不会访问的装饰节点，例如：

```text
Item
├── Background
├── QualityFrame
├── Icon            <- 业务访问
├── Bind
├── Lock
├── Count           <- 业务访问
├── Level           <- 业务访问
└── Selected        <- 业务访问
```

FastGUI 不会自动猜测哪个节点“看起来没用”。只有显式标记的静态 `FastRawImage` 叶子才会参与虚拟化。

### 标记

选中允许虚拟化的 RawImage 节点：

```text
GameObject
→ FastGUI
→ Mark Selected RawImage As Virtual Static
```

### Bake Prefab

选择源 Prefab：

```text
Assets
→ FastGUI
→ Bake Selected Prefab Virtualization
```

会在同目录生成：

```text
<SourceName>.FastGUIBaked.prefab
```

源 Prefab 上的 `FastUIVirtualizationSource` 保存 Bake 引用。

Player **不会**在运行时删除节点，也不会执行运行时 Bake。`FastUICloneUtility` 在 Clone 时自动选择已经 Bake 好的模板。

### Clone

```csharp
GameObject item = FastUICloneUtility.instantiate(itemTemplate, content);
```

批量 Clone：

```csharp
GameObject[] items = FastUICloneUtility.instantiate(itemTemplate, content, 2000);
```

当前封版验证中，一个 12 Rect Item 被精简为 8 Rect，2000 Item 的 TotalReady 从 78.089ms 降到 73.542ms，提升约 5.8%。

---

## 新项目安装 FastGUI

下面按照一个**全新的 Unity 项目**说明安装步骤。推荐使用 Unity Package Manager 的 Git URL 安装，不需要把源码手工复制到 `Assets`。

### 前置条件

FastGUI Runtime 使用：

- EasyECS
- Unity Burst
- TextMeshPro

`Burst` 和 `TextMeshPro` 已写入 FastGUI 的 `package.json` dependencies，Unity Package Manager 会处理对应 Package。

EasyECS 与 FastGUI 都位于 MyFramework 仓库的独立 UPM 子目录中。由于 Unity Package 的 `dependencies` 不能直接声明另一个 Git `?path=` 子包，因此**新项目需要先安装 EasyECS，再安装 FastGUI**。

### 方法一：Package Manager 安装（推荐）

#### 1. 安装 EasyECS

Unity 顶部菜单打开：

```text
Window
→ Package Manager
→ +
→ Install package from git URL...
```

不同 Unity 版本中菜单文字也可能显示为 `Add package from git URL...`。

输入：

```text
https://github.com/ZHOURUIH/MyFramework.git?path=/Packages/com.zhourui.easyecs
```

等待 EasyECS 安装并编译完成。

#### 2. 安装 FastGUI

再次选择 Git URL 安装，输入：

```text
https://github.com/ZHOURUIH/MyFramework.git?path=/Packages/com.zhourui.fastgui
```

安装完成后，Package Manager 中应能看到：

```text
FastGUI 1.3.0
```

如果仓库发布了对应 Git Tag，可以在 URL 最后增加 `#Tag` 固定版本，例如：

```text
https://github.com/ZHOURUIH/MyFramework.git?path=/Packages/com.zhourui.fastgui#1.3.0
```

EasyECS 也建议固定到与项目验证过的同一仓库版本。

#### 3. 可选：导入 Benchmark Sample

打开：

```text
Window → Package Manager → FastGUI → Samples
```

找到：

```text
Benchmark
```

点击 `Import`。

也可以使用 FastGUI 自带菜单：

```text
FastGUI → Import Benchmark Sample
```

Sample 会导入到项目 `Assets/Samples/...` 下，不会成为业务 Runtime 的依赖。

#### 4. 创建第一个 FastGUI 界面

新建一个带 `RectTransform` 的根节点并添加：

```text
FastCanvas
```

在子节点上根据需要添加：

```text
FastImage
FastRawImage
FastText
FastInputField
FastRectMask2D
FastMask
```

最小 Hierarchy 示例：

```text
UIRoot [RectTransform + FastCanvas]
├── Panel      [FastImage]
├── Icon       [FastImage]
├── Preview    [FastRawImage]   // 仅在需要直接 Texture 时使用
└── Count      [FastText]
```

如果项目可以正常进入 Play Mode，并且 `FastCanvas` 下的 FastGUI Graphic 正常显示，就说明 Runtime 安装完成。

### 方法二：直接修改 manifest.json

也可以在新项目的 `Packages/manifest.json` 中加入：

```json
{
  "dependencies": {
    "com.zhourui.easyecs": "https://github.com/ZHOURUIH/MyFramework.git?path=/Packages/com.zhourui.easyecs",
    "com.zhourui.fastgui": "https://github.com/ZHOURUIH/MyFramework.git?path=/Packages/com.zhourui.fastgui"
  }
}
```

这里只展示需要增加的两项；不要覆盖项目原有的其他 `dependencies`。

### 方法三：Embedded Package

如果需要直接开发或调试 FastGUI，可以把两个 Package 放到项目的 `Packages` 目录：

```text
Project
└── Packages
    ├── com.zhourui.easyecs
    └── com.zhourui.fastgui
```

同一个 Package 不要同时以 Git Package 和 Embedded Package 两种方式存在。已经安装 Git 版本时，如果要切换为 Embedded，请先从 Package Manager 移除 Git 版本，再放入 `Packages`。

---

## 最小使用方式

Hierarchy：

```text
UIRoot [RectTransform + FastCanvas]
├── Panel      [FastImage]
├── Icon       [FastImage]
├── Preview    [FastRawImage]   // 仅在需要直接 Texture 时使用
└── Count      [FastText]
```

业务更新尽量通过 FastGUI API：

```csharp
public class InventoryItemView : MonoBehaviour
{
	public FastImage mIcon;
	public FastText mCount;
	public void refresh(Sprite sprite, int count, Vector3 position, bool visible)
	{
		mIcon.setSprite(sprite);
		mIcon.setColor(Color.white);
		mIcon.setLocalPosition(position);
		mIcon.setVisible(visible);
		mCount.setText(count);
	}
}
```

高频情况下不要绕过 FastGUI API 直接反复写 `RectTransform`，否则可能绕过 Position Cache / Dirty 路径。

---

## Package 结构

```text
Packages/com.zhourui.fastgui
├── Runtime
│   ├── FastGUI.Runtime.asmdef
│   ├── FastCanvas.cs
│   ├── FastUIRenderElement.cs
│   ├── FastRawImage.cs
│   ├── FastImage.cs
│   ├── FastText.cs
│   ├── FastInputField.cs
│   ├── FastRectMask2D.cs
│   ├── FastMask.cs
│   ├── FastSOARenderGroup.cs
│   ├── FastUICloneUtility.cs
│   ├── FastUIVertexStreamSystem.cs
│   └── ...
├── Editor
│   ├── FastGUI.Editor.asmdef
│   ├── FastGUIMenu.cs
│   ├── FastSOAEditorAdvisor.cs
│   └── FastUIVirtualizationEditor.cs
├── Samples~
│   └── Benchmark
│       ├── README.md
│       ├── FastUITest.cs
│       ├── FastUIBenchmarkReporter.cs
│       └── ...
├── CHANGELOG.md
├── LICENSE.md
├── README.md
└── package.json
```

---

## Samples~

`package.json` 已正式声明 Benchmark Sample，因此可以从 Package Manager 的 Samples 面板直接 Import。

也可以使用菜单：

```text
FastGUI
→ Import Benchmark Sample
```

导入后执行：

```text
FastGUI
→ Benchmark
→ 初始化测试环境
```

Sample 会自动生成测试图集、Sprite、FastGUI/UGUI Item Prefab 和 Benchmark Scene。用户不需要额外准备图片资源。

真实背包对比按常规 UI 用法生成：

```text
小图标 / 背景 / 品质框 / 状态图标 / 选中框
→ FastImage / UGUI Image
→ Sprite
→ 全部来自同一张自动生成的 Atlas Texture

数量 / 等级
→ FastText / TextMeshProUGUI
```

背包 Item Prefab 中不会使用 `FastRawImage / RawImage`。`RawImage` 只保留在大 Texture、RenderTexture、UV/Texture 修改等独立专项回归里。

初始化后可直接检查：

```text
Assets/FastUITestGenerated/Inventory/Atlas/FastGUIInventoryAtlas.png
Assets/FastUITestGenerated/Inventory/Prefabs/FastGUIInventoryItem.prefab
Assets/FastUITestGenerated/Inventory/Prefabs/UGUIInventoryItem.prefab
Assets/FastUITestGenerated/Inventory/Prefabs/FastGUIInventoryUsageExample.prefab
```

真实背包结果使用稳定日志标签：

```text
[InventorySprite Shape]
[InventorySprite Compare]
[InventorySprite Summary]
```

其中 `InventorySprite Shape` 会验证 `FastRawImage=0`、`UGUIRawImage=0`、`NormalSpriteUsage=True` 和 `SameAtlasTexture=True`，确保拿来比较的数据确实来自正常 Sprite 用法。

---

## Benchmark 建议

正式性能比较建议使用 Player：

```text
IL2CPP
Development Build = false
VSync = 0
```

Editor 更适合正确性验证，不适合作为最终性能结论。

CPU Benchmark 与 Render / GPU Benchmark 分开统计：

```text
CPU:
FastGUI = Mutation + FastCanvas CPU
UGUI    = Mutation + Canvas.ForceUpdateCanvases

Render/GPU:
单独使用 GPU Render / FrameTiming 统计
```

不要把 CPU Scoped Time、GPU Time 和 Wall Time机械相加；它们可能存在并行、等待和帧节拍限制。

---

## 性能设计原则

FastGUI 的优化优先级：

```text
1. 最终 CPU / Main Thread 成本
2. GPU / Render Thread 成本
3. 稳定、可预测的增量更新
4. Batch / DrawCall
5. Vertex / Triangle 统计数量
```

不会为了 Benchmark 中某一个统计数字更漂亮，而加入只对单一测试有效的特殊业务路径。

历史 Benchmark 是回归基线。旧测试的场景、数量和统计意义应保持可比；新功能应使用新的独立 Benchmark 验证。

---

## 当前已知边界

FastGUI 的目标不是 100% 复制 UGUI 所有功能，而是覆盖游戏中高频、性能敏感的 UI 场景。

当前仍然需要注意：

- 大量 GameObject / RectTransform 的创建成本仍受 Unity Native Object 模型限制。
- 不应把所有 Hierarchy 都无脑转换为 SOA；重复结构明确时再使用 `FastSOARenderGroup`。
- 静态视觉虚拟化必须显式标记并通过 Editor Bake，不会自动猜测业务访问关系。
- `FastCanvas.setVisible` 与 `GameObject.SetActive` 语义不同，应根据是否需要完整生命周期选择。
- 完整 UGUI 功能兼容不是 FastGUI 的设计目标。

---

## Changelog

版本历史请查看：

```text
CHANGELOG.md
```

CHANGELOG 只保留正式发布节点，并在既有正式版本记录顶部追加当前版本；内部开发版本和补丁迭代不单独占用条目。

## License

见 `LICENSE.md`。
