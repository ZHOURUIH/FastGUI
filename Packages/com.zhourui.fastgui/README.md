# FastGUI 1.4.0

FastGUI 是一个面向 Unity 游戏 UI 的高性能渲染框架。

它保留常规的：

```text
GameObject
RectTransform
Component
Hierarchy
Inspector
Prefab
```

工作流，但不依赖 UGUI 的 `Graphic / Canvas` 重建链路，而是由 `FastCanvas` 集中维护：

```text
Geometry
Transform
Visibility
Batch
Clip / Stencil
Vertex Stream
Index Stream
GPU Buffer
```

FastGUI 的目标很直接：

> **保留接近 UGUI 的开发体验，同时显著降低大型、动态 UI 的 CPU 更新成本。**

当前正式版本：**1.4.0**

UPM 包名：

```text
com.zhourui.fastgui
```

---

## 1. 安装

FastGUI 依赖：

- Unity Burst
- TextMesh Pro
- EasyECS Runtime

新项目需要先安装 EasyECS，再安装 FastGUI。

### 1.1 安装 EasyECS

在 Unity Package Manager 中选择：

```text
Add package from git URL...
```

输入：

```text
https://github.com/ZHOURUIH/MyFramework.git?path=/Packages/com.zhourui.easyecs
```

### 1.2 安装 FastGUI

再添加：

```text
https://github.com/ZHOURUIH/FastGUI.git?path=/Packages/com.zhourui.fastgui
```

---

## 2. 快速开始

### 2.1 在 Hierarchy 创建

正式版 Editor 入口：

```text
GameObject
└─ UI
   └─ FastGUI
      ├─ Canvas
      ├─ Image
      ├─ Raw Image
      ├─ Text
      ├─ Input Field
      ├─ Visibility Group
      └─ Rect Mask 2D
```

创建普通 FastGUI 元素时：

- 如果当前选择节点已经位于 `FastCanvas` 下，会直接创建为其子节点。
- 如果场景中没有可用的 `FastCanvas`，Editor 会自动创建。
- 新建 Image 默认采用常见的中心 Anchor / Pivot 与 `100×100` 尺寸。
- UI Layer 会遵循父节点 / Canvas 的 UI 工作流。

### 2.2 FastImage

普通 UI 图片优先使用 `FastImage + Sprite`：

```csharp
FastImage image = GetComponent<FastImage>();
image.setSprite(iconSprite);
image.setColor(Color.white);
image.setVisible(true);
```

适合：

- 图标
- 按钮背景
- 面板
- 九宫格
- Tiled
- Filled 进度条 / 冷却

Inspector 按接近 UGUI Image 的使用顺序组织：

```text
Source Image
Color
Material
Image Type
  Simple / Sliced / Tiled / Filled
对应类型参数
Set Native Size
```

FastGUI 自身的 Canvas 绑定和运行时状态放在高级区域，不干扰日常编辑。

### 2.3 FastRawImage

需要直接使用 `Texture` 时使用 `FastRawImage`：

```csharp
FastRawImage image = GetComponent<FastRawImage>();
image.setTexture(texture);
image.setColor(Color.white);
```

典型场景：

- RenderTexture
- 摄像机画面
- 视频纹理
- 运行时下载图片
- 不需要 Sprite Border / Filled 语义的动态 Texture

### 2.4 FastText

```csharp
FastText text = GetComponent<FastText>();
text.setText("HP 1024");
text.setFontSize(28.0f);
text.setColor(Color.white);
```

FastText 使用 TMP Font Asset / SDF 材质，支持常见文本布局、对齐、换行、颜色和多 Atlas / Fallback 场景。

### 2.5 显隐

如果只需要 FastGUI 渲染层面的轻量显隐，优先：

```csharp
fastImage.setVisible(false);
```

或对子树使用 `FastUIVisibility`。

如果业务语义要求完整 Unity 生命周期，例如需要触发：

- `OnEnable`
- `OnDisable`
- 其他组件的激活状态

则继续正常使用：

```csharp
gameObject.SetActive(false);
```

两者语义不同，不应只按 Benchmark 数字互换。

---

## 3. 核心组件

### 3.1 FastCanvas

FastGUI 的核心渲染入口，集中管理：

- RenderElement 注册
- Dirty 状态
- Geometry
- Position Stream
- Color Stream
- UV Stream
- Index Stream
- Batch
- Transform Range
- Clip
- Stencil
- Visibility
- Text Geometry
- GPU Buffer

业务 UI 不需要自己管理这些内部结构。

### 3.2 FastImage

Sprite UI 组件，支持：

- Simple
- Preserve Aspect
- Sliced
- Tiled
- Filled

### 3.3 FastRawImage

直接 Texture UI 组件。

### 3.4 FastText

TMP Font Asset 驱动的文本组件，针对大量文本更新和重复文本布局进行了集中批处理。

### 3.5 FastRectMask2D

矩形裁剪组件。FastGUI 会维护裁剪层级、可见状态以及增量裁剪更新。

### 3.6 FastMask

基于 Stencil 的 Mask。

### 3.7 FastSOARenderGroup

用于大量重复结构 UI 的可选组件。它不会改变 GameObject / RectTransform 节点模型，而是在 RenderOrder / Batch 热路径上提供连续数据访问。

### 3.8 FastUIVisibility

轻量 UI 子树显隐，不强制触发整个 GameObject 生命周期。

---

## 4. 为什么 FastGUI 的 CPU 开销更低

FastGUI 的核心不是“换一个 Image 组件”，而是改变高频 UI 更新的组织方式。

```text
业务属性变化
    ↓
精确 Dirty 标记
    ↓
FastCanvas 集中处理
    ↓
Position / Geometry / Color / UV / Index / Batch 分别判断
    ↓
只更新真正发生变化的数据
    ↓
局部 Buffer Patch
```

主要设计包括：

### 4.1 Stable Geometry Slot

大量普通属性变化不需要重新创建完整 Mesh。

### 4.2 Independent Dirty Streams

FastGUI 不把所有变化都理解成“Mesh Dirty”，而是区分：

```text
Position
Geometry
Color
UV
Index
Batch
Clip
Visibility
```

例如只改变颜色时，不需要重新计算 Position Geometry。

### 4.3 FastCanvas 集中更新

单个组件不各自驱动 Canvas rebuild，而由 FastCanvas 在统一阶段处理：

```text
Collect
Merge
Process
Upload
Submit
```

这样更容易：

- 合并 Dirty Range
- 消除重复工作
- 批量更新
- 复用 Hierarchy 信息
- 复用 Transform 结果

### 4.4 Transform Translation Fast Path

大型 Content 滚动时，大量元素的几何形状本身没有变化，变化的是父节点 Translation。

FastGUI 会尽量复用已有 Geometry，只更新最终 Position。

### 4.5 EasyECS SoA / Direct Column

热点 Runtime 数据采用连续数据访问，减少：

```text
Managed Object Jump
Dictionary Lookup
Component Traversal
Random Memory Access
```

让大量连续 UI Element 更适合批处理。

### 4.6 文本缓存与批处理

FastText 对：

- 数字
- 短文本
- 高频内容变化
- 重复布局
- Primary Atlas

等常见场景减少重复 TMP 计算。

### 4.7 Direct GPU Buffer / 局部上传

在支持的平台路径中，FastGUI 尽量只更新发生变化的 Vertex Stream 区域。

1.4.0 Publication Benchmark 的正式 Runtime：

```text
VertexBackend = DirectGPUBuffer
IndexUpload   = MeshCPUCopy
IndexFormat   = UInt32
```

---

# 5. FastGUI 1.4.0 Publication Benchmark

FastGUI 1.4.0 使用正式 Android Player 进行了完整 Publication Benchmark。

测试覆盖：

```text
Creation
Prefab
Clone
31 CPU Cases
13 Render Cases
10 Sprite / Image Cases
34 Weakness Cases
Index Boundary
Runtime Correctness
```

## 5.1 测试环境

| 项目 | 配置 |
|---|---|
| Device | HUAWEI ALP-AL00 |
| OS | Android 10 / API 29 |
| CPU | ARM64 |
| CPU Cores | 8 |
| RAM | 3648 MB |
| GPU | Mali-G72 |
| Graphics API | Vulkan |
| Unity | 6000.3.21f1 |
| Scripting Backend | IL2CPP |
| Development Build | false |
| VSync | 0 |
| Target FPS | -1 |

主测试场景：

| 项目 | FastGUI | UGUI |
|---|---:|---:|
| Inventory Items | 2400 | 2400 |
| RectTransform | 28850 | 28848 |
| Render Elements / Graphics | 19233 | 19231 |
| Image | 14413 | 14413 |
| Text | 4818 | 4818 |
| Hierarchy Depth | 7 | 7 |
| Visual Elements / Item | 8 | 8 |
| Text / Item | 2 | 2 |

两边使用：

```text
相同业务结构
相同 SpriteAtlas
相同 Item 数量
相同视觉元素
相同文本数量
相同 Hierarchy Depth
```

CPU Benchmark 使用：

```text
FastGUI → UGUI → UGUI → FastGUI
```

交叉顺序。

稳定性判定：

```text
Spread <= 20%
```

---

## 5.2 Benchmark 总结

| Benchmark | 结果 |
|---|---:|
| 2400 Item Create | **1.52x** |
| 2400 Item First Full Flush | **1.48x** |
| 2400 Item Total Ready | **1.52x** |
| Prefab Load → Ready | **1.63x** |
| Prefab First Full Flush | **3.35x** |
| Object.Instantiate → Ready | **1.69x** |
| FastUICloneUtility → Ready | **3.03x** |
| CPU Cases | **31** |
| CPU Stable Cases | **23 / 31** |
| Stable CPU FastGUI Wins | **23 / 23** |
| Stable CPU Median | **19.31x** |
| Stable CPU Minimum | **2.15x** |
| Stable CPU Maximum | **265.08x** |
| Render Cases | **13** |
| Wall Median FastGUI Wins | **13 / 13** |
| Wall P95 FastGUI Wins | **13 / 13** |
| Render Median Speedup | **3.86x** |
| Sprite / Image Cases | **10 / 10 FastGUI Wins** |
| Weakness Cases | **34 / 34 FastGUI Wins** |
| Weakness Worst Case | **7.10x** |
| UInt16 → UInt32 Boundary | **Pass** |
| Final Runtime Validation | **Pass** |

正式稳定 CPU Case：

```text
FastGUI >= 10% faster    23
UGUI >= 10% faster        0
Within 10%                0
```

---

## 5.3 Creation

2400 个 Inventory Item 一次性创建：

| Case | FastGUI | UGUI | UGUI / FastGUI |
|---|---:|---:|---:|
| Create | 4159.110 ms | 6339.066 ms | **1.52x** |
| First Full Flush | 266.090 ms | 394.331 ms | **1.48x** |
| Total Ready | 4425.200 ms | 6733.397 ms | **1.52x** |

FastGUI 仍然创建标准：

```text
GameObject
RectTransform
Component
```

即使没有替换 Unity 节点模型，从创建到真正可用仍然比 UGUI 快约 **1.52x**。

---

## 5.4 Prefab

大型 Prefab：

```text
Items   500
Rects   5502
Images  2500
Texts   1000
```

Hierarchy 验证：

```text
Same Rects       True
Same Images      True
Same Texts       True
Hierarchy Match  True
```

| Case | FastGUI | UGUI | UGUI / FastGUI |
|---|---:|---:|---:|
| Cold Asset Load | 223.055 ms | 357.935 ms | **1.60x** |
| Instantiate | 258.528 ms | 346.771 ms | **1.34x** |
| First Full Flush | 50.026 ms | 167.467 ms | **3.35x** |
| Instantiate → Ready | 308.554 ms | 508.771 ms | **1.65x** |
| Load → Ready | 531.609 ms | 866.706 ms | **1.63x** |

Prefab 阶段最明显的差异来自首次完整 UI 更新：

```text
FastGUI    50.026 ms
UGUI      167.467 ms

UGUI / FastGUI = 3.35x
```

---

## 5.5 Clone

测试规模：

```text
Instances = 2000
Samples   = 3
```

### 5.5.1 Object.Instantiate

| Case | FastGUI | UGUI | UGUI / FastGUI |
|---|---:|---:|---:|
| Instantiate | 670.474 ms | 892.366 ms | **1.33x** |
| First Flush | 146.548 ms | 496.900 ms | **3.39x** |
| Total Ready | 817.022 ms | 1384.524 ms | **1.69x** |

### 5.5.2 FastUICloneUtility

| Case | FastUICloneUtility | FastGUI Instantiate | UGUI Instantiate |
|---|---:|---:|---:|
| Instantiate | **331.266 ms** | 670.474 ms | 892.366 ms |
| First Flush | **125.472 ms** | 146.548 ms | 496.900 ms |
| Total Ready | **456.739 ms** | 817.022 ms | 1384.524 ms |

最终倍率：

| 对比 | 倍率 |
|---|---:|
| UGUI Ready / FastGUI Object Ready | **1.69x** |
| UGUI Ready / FastUICloneUtility Ready | **3.03x** |
| FastGUI Object Ready / FastUICloneUtility Ready | **1.79x** |

FastUICloneUtility：

```text
BulkRegister = 16000
BulkFlush    = 1
```

它仍然创建标准 GameObject / RectTransform，并不是对象池或 Runtime Virtualization。

---

## 5.6 CPU Benchmark

CPU 统计范围：

```text
业务 Mutation
+
Immediate UI Update
```

FastGUI：

```text
Mutation + FastCanvas
```

UGUI：

```text
Mutation + Canvas.ForceUpdateCanvases
```

GPU execution 不包含在这一阶段。

最终结果：

```text
Cases                    31
Stable Cases             23

FastGUI Wins             23 / 23
UGUI Wins                 0 / 23

Median UGUI / FastGUI    19.31x
Minimum                   2.15x
Maximum                 265.08x
```

### 5.6.1 完整 31 Case

| # | Case | FastGUI | UGUI | UGUI / FastGUI | Stable |
|---:|---|---:|---:|---:|:---:|
| 1 | 单个道具完整刷新 | 0.206 ms | 54.599 ms | **265.08x** | ✓ |
| 2 | 可见区 800 道具混合刷新 | 5.276 ms | 89.091 ms | **16.89x** | ✓ |
| 3 | 2400 道具全量重绑 | 10.843 ms | 186.288 ms | **17.18x** | — |
| 4 | 1400 数量文字变化 | 1.914 ms | 109.423 ms | **57.18x** | ✓ |
| 5 | 1400 同图集 Sprite 变化 | 1.373 ms | 50.732 ms | **36.95x** | ✓ |
| 6 | Content 持续滚动 + Clip | 0.585 ms | 53.738 ms | **91.86x** | — |
| 7 | 选中道具 + 详情刷新 | 0.638 ms | 31.314 ms | **49.07x** | ✓ |
| 8 | 1400 Item Visibility / SetActive | 11.366 ms | 447.160 ms | **39.34x** | — |
| 9 | 整窗口 setVisible / SetActive | 0.030 ms | 597.366 ms | **19852.63x*** | — |
| 10 | 整窗口 SetActive 兼容路径 | 131.862 ms | 284.128 ms | **2.15x** | ✓ |
| 11 | 真实混合操作 | 6.093 ms | 64.643 ms | **10.61x** | ✓ |
| 12 | 1400 图标 Position | 2.618 ms | 50.555 ms | **19.31x** | ✓ |
| 13 | 800 Item Root 整体移动 | 4.038 ms | 50.333 ms | **12.47x** | ✓ |
| 14 | 1400 图标 Size | 4.746 ms | 52.621 ms | **11.09x** | ✓ |
| 15 | 1400 Quality Color | 1.110 ms | 51.053 ms | **45.98x** | ✓ |
| 16 | 1400 离散 Sprite 变化 | 2.714 ms | 51.957 ms | **19.15x** | ✓ |
| 17 | 1400 Leaf Visibility | 1.731 ms | 46.379 ms | **26.79x** | ✓ |
| 18 | 1400 Text Color | 1.177 ms | 75.979 ms | **64.58x** | — |
| 19 | 1400 Text FontSize | 1.199 ms | 76.880 ms | **64.10x** | ✓ |
| 20 | 800 Scale + Rotation | 3.846 ms | 49.915 ms | **12.98x** | ✓ |
| 21 | RectMask Size | 1.225 ms | 49.734 ms | **40.60x** | ✓ |
| 22 | 2200 Heavy Mixed Refresh | 40.976 ms | 279.937 ms | **6.83x** | ✓ |
| 23 | 2400 双文本内容变化 | 2.749 ms | 137.928 ms | **50.18x** | ✓ |
| 24 | 2400 Color + Visibility | 4.817 ms | 68.613 ms | **14.24x** | ✓ |
| 25 | 2400 Leaf Visibility | 2.726 ms | 54.944 ms | **20.15x** | ✓ |
| 26 | 1400 离散子树 Visibility | 11.688 ms | 802.932 ms | **68.70x** | — |
| 27 | 2200 Size + Sprite + Position | 11.701 ms | 67.025 ms | **5.73x** | ✓ |
| 28 | 2200 Root 批量移动 | 10.287 ms | 60.888 ms | **5.92x** | — |
| 29 | 1400 Material 变化 | 3.179 ms | 54.682 ms | **17.20x** | ✓ |
| 30 | RectMask Padding | 1.121 ms | 148.948 ms | **132.88x** | ✓ |
| 31 | RectMask Move + Size | 9.198 ms | 62.757 ms | **6.82x** | — |

`—` 表示 Sandwich Spread 超过 20%，因此不计入正式 Stable Case 胜负统计。

`*` 极小操作中 Immediate Flush 的固定成本会放大倍率，该数字不代表游戏 FPS 可以提升 19852 倍。

### 5.6.2 CPU 场景汇总

| 类型 | 代表 Case | UGUI / FastGUI |
|---|---|---:|
| 单元素刷新 | 单个道具完整刷新 | **265.08x** |
| 批量混合更新 | 800 Item Mixed | **16.89x** |
| Text | 1400 数量文字 | **57.18x** |
| Text | 2400 双文本 | **50.18x** |
| Sprite | 1400 同图集 Sprite | **36.95x** |
| Position | 1400 Position | **19.31x** |
| Root Transform | 800 Root Move | **12.47x** |
| Geometry | 2200 Size+Sprite+Position | **5.73x** |
| Visibility | 1400 Leaf Visibility | **26.79x** |
| Mask | RectMask Size | **40.60x** |
| Mask | RectMask Padding | **132.88x** |
| Heavy Mixed | 2200 Heavy Refresh | **6.83x** |
| SetActive Compatible | 整窗口 SetActive | **2.15x** |

即使只看更接近真实游戏压力的批量 Case，FastGUI 仍然保持明显优势，而不是只在微基准中占优。

---

## 5.7 End-to-End Render Benchmark

Render Benchmark：

```text
Cases          13
Warmup Frames   3
Sample Frames  20
Order           Fast / UGUI / UGUI / Fast
```

汇总：

| 指标 | 结果 |
|---|---:|
| Wall Median FastGUI Wins | **13 / 13** |
| Wall P95 FastGUI Wins | **13 / 13** |
| Median Wall Speedup | **3.86x** |
| Minimum Wall Speedup | **1.40x** |
| Maximum Wall Speedup | **30.49x** |

### 5.7.1 Wall Time

| # | Case | FastGUI Median | UGUI Median | UGUI / FastGUI | FastGUI P95 | UGUI P95 |
|---:|---|---:|---:|---:|---:|---:|
| 1 | 静态背包 | 33.219 ms | 46.431 ms | **1.40x** | 34.885 ms | 50.241 ms |
| 2 | 持续滚动 | 33.518 ms | 117.080 ms | **3.49x** | 35.141 ms | 122.262 ms |
| 3 | 1400 Sprite | 32.905 ms | 58.370 ms | **1.77x** | 34.029 ms | 60.819 ms |
| 4 | 1400 Text | 32.654 ms | 170.137 ms | **5.21x** | 34.449 ms | 177.714 ms |
| 5 | 1400 Leaf Visibility | 33.611 ms | 74.848 ms | **2.23x** | 35.950 ms | 100.206 ms |
| 6 | RectMask Size | 32.460 ms | 61.977 ms | **1.91x** | 34.979 ms | 65.532 ms |
| 7 | 2400 Full Rebind | 33.574 ms | 334.844 ms | **9.97x** | 35.313 ms | 340.591 ms |
| 8 | 1400 连续子树显隐 | 33.123 ms | 1009.786 ms | **30.49x** | 35.059 ms | 1521.139 ms |
| 9 | 1400 离散子树显隐 | 32.819 ms | 292.459 ms | **8.91x** | 37.735 ms | 409.908 ms |
| 10 | 2200 Heavy Mixed | 54.006 ms | 470.175 ms | **8.71x** | 60.270 ms | 480.853 ms |
| 11 | 1400 Material | 33.640 ms | 57.299 ms | **1.70x** | 35.597 ms | 58.265 ms |
| 12 | RectMask Padding | 33.123 ms | 186.128 ms | **5.62x** | 34.127 ms | 191.113 ms |
| 13 | 整窗口 SetActive | 196.278 ms | 757.642 ms | **3.86x** | 293.607 ms | 1001.845 ms |

### 5.7.2 Render Submission / Upload

| Case | Draw Calls F/U | Vertices F/U | VB Upload F/U | IB Upload F/U |
|---|---:|---:|---:|---:|
| 静态背包 | 15 / 6 | 17096 / 11580 | 0 / 0 B | 0 / 0 B |
| 持续滚动 | 15 / 6 | 16936 / 11456 | 0 / 1.04 MB | 0 / 41 KB |
| 1400 Sprite | 15 / 6 | 17096 / 11580 | 0 / 1.05 MB | 0 / 42 KB |
| 1400 Text | 15 / 6 | 17096 / 11580 | 0 / 1.05 MB | 0 / 42 KB |
| Leaf Visibility | 15 / 8 | 18008 / 14583 | 0 / 1.30 MB | 1.85 MB / 51 KB |
| RectMask Size | 15 / 6 | 16760 / 11354 | 0 / 1.04 MB | 0 / 41 KB |
| Full Rebind | 15 / 8 | 19466 / 16227 | 0 / 1.28 MB | 1.85 MB / 50 KB |
| 连续子树显隐 | 15 / 4 | 9590 / 6272 | 0 / 2.64 MB | 1.85 MB / 104 KB |
| 离散子树显隐 | 14.5 / 6 | 10753 / 6230 | 0 / 1.28 MB | 1.85 MB / 50 KB |
| Heavy Mixed | 15 / 6 | 19331 / 11829 | 0 / 1.63 MB | 1.85 MB / 64 KB |
| Material | 15 / 10 | 17096 / 11836 | 0 / 1.88 MB | 1.85 MB / 74 KB |
| RectMask Padding | 15 / 6 | 16760 / 11610 | 0 / 1.86 MB | 0 / 74 KB |
| SetActive | 7.5 / 3 | 8548 / 5918 | 0 / 0.94 MB | 0 / 37 KB |

FastGUI 并不追求最少 DrawCall 或最少 submitted vertex，而是优先减少 CPU rebuild 与频繁 Buffer Upload。

即使不少 Case 中 FastGUI DrawCall 更多，13 个 Render Case 的 Wall Median 仍然全部低于 UGUI。

---

## 5.8 Sprite / Image Benchmark

结果：

```text
Cases        10
FastGUI Win  10
UGUI Win      0
Near Parity   0
```

| # | Case | Changed | FastGUI | UGUI | UGUI / FastGUI |
|---:|---|---:|---:|---:|---:|
| 1 | Sprite Swap | 1 / 2048 | 0.0017 ms | 44.8171 ms | **25980.94x*** |
| 2 | Sprite Swap | 128 / 2048 | 0.0652 ms | 47.4867 ms | **728.67x*** |
| 3 | Sprite Swap | 1024 / 2048 | 0.4207 ms | 63.1187 ms | **150.03x** |
| 4 | Sprite Swap | 2048 / 2048 | 0.8595 ms | 79.8352 ms | **92.88x** |
| 5 | Simple Size | 1 / 2048 | 0.0029 ms | 44.8840 ms | **15312.23x*** |
| 6 | Simple Size | 128 / 2048 | 0.1588 ms | 47.9898 ms | **302.17x** |
| 7 | Simple Size | 1024 / 2048 | 1.7324 ms | 66.0009 ms | **38.10x** |
| 8 | Simple Size | 2048 / 2048 | 4.0680 ms | 85.3068 ms | **20.97x** |
| 9 | Sliced Size | 512 / 512 | 0.8618 ms | 55.1810 ms | **64.03x** |
| 10 | Filled Amount | 512 / 512 | 0.4974 ms | 53.7868 ms | **108.14x** |

即使只看全量 2048 个 Simple Image Size Mutation：

```text
FastGUI   4.068 ms
UGUI     85.307 ms

UGUI / FastGUI = 20.97x
```

---

## 5.9 Weakness Probe

Weakness Probe 的目的不是寻找 FastGUI 最擅长的 Case，而是主动寻找：

```text
FastGUI slower
FastGUI near parity
FastGUI scaling weakness
```

最终：

```text
Cases           34
FastGUI Worse    0
Near Parity      0
FastGUI Win     34
```

### 5.9.1 完整 34 Case

| # | Case | 配置 | FastGUI | UGUI | UGUI / FastGUI |
|---:|---|---|---:|---:|---:|
| 1 | Sparse Position | 1 / 2048 | 0.0028 ms | 44.7930 ms | **16178.07x*** |
| 2 | Sparse Position | 16 / 2048 | 0.0120 ms | 44.6996 ms | **3711.44x*** |
| 3 | Sparse Position | 128 / 2048 | 0.0871 ms | 45.4393 ms | **521.65x** |
| 4 | Sparse Position | 512 / 2048 | 0.2775 ms | 45.3501 ms | **163.42x** |
| 5 | Sparse Position | 2048 / 2048 | 1.1599 ms | 45.6002 ms | **39.31x** |
| 6 | Size Mutation | 1 / 2048 | 0.0037 ms | 45.5802 ms | **12175.02x*** |
| 7 | Size Mutation | 16 / 2048 | 0.0249 ms | 45.8755 ms | **1839.62x*** |
| 8 | Size Mutation | 128 / 2048 | 0.1599 ms | 48.0848 ms | **300.78x** |
| 9 | Size Mutation | 512 / 2048 | 0.6200 ms | 56.0528 ms | **90.41x** |
| 10 | Size Mutation | 2048 / 2048 | 4.2825 ms | 84.6002 ms | **19.75x** |
| 11 | Sibling Reorder | 1 / 2048 | 4.5545 ms | 44.8685 ms | **9.85x** |
| 12 | Sibling Reorder | 16 / 2048 | 4.5001 ms | 44.6328 ms | **9.92x** |
| 13 | Sibling Reorder | 128 / 2048 | 5.1325 ms | 45.4916 ms | **8.86x** |
| 14 | Batch Fragmentation | Batch 1 | 1.0201 ms | 47.9040 ms | **46.96x** |
| 15 | Batch Fragmentation | Batch 32 | 0.9469 ms | 47.9913 ms | **50.68x** |
| 16 | Batch Fragmentation | Batch 256 | 1.0593 ms | 48.1796 ms | **45.48x** |
| 17 | Batch Fragmentation | Batch 2048 | 3.1846 ms | 47.9682 ms | **15.06x** |
| 18 | Deep Hierarchy Root Move | Depth 1 | 0.0597 ms | 44.9848 ms | **753.51x*** |
| 19 | Deep Hierarchy Root Move | Depth 4 | 0.0591 ms | 44.6918 ms | **756.05x*** |
| 20 | Deep Hierarchy Root Move | Depth 8 | 0.0547 ms | 44.5156 ms | **814.00x*** |
| 21 | Deep Hierarchy Root Move | Depth 16 | 0.0551 ms | 45.2927 ms | **822.76x*** |
| 22 | Nested RectMask Resize | Depth 1 | 0.0789 ms | 46.1405 ms | **584.98x*** |
| 23 | Nested RectMask Resize | Depth 2 | 0.0858 ms | 46.0365 ms | **536.32x*** |
| 24 | Nested RectMask Resize | Depth 4 | 0.1057 ms | 45.8340 ms | **433.65x*** |
| 25 | Nested RectMask Resize | Depth 8 | 0.4335 ms | 46.2505 ms | **106.68x** |
| 26 | Many Canvas Dirty One | 1 Canvas | 0.0017 ms | 44.9319 ms | **26047.50x*** |
| 27 | Many Canvas Dirty One | 4 Canvas | 0.0068 ms | 45.2223 ms | **6613.87x*** |
| 28 | Many Canvas Dirty One | 16 Canvas | 0.0406 ms | 44.7811 ms | **1102.30x*** |
| 29 | Many Canvas Dirty One | 64 Canvas | 0.1780 ms | 45.0954 ms | **253.31x** |
| 30 | Short Text Mutation | 1 / 512 | 0.0068 ms | 45.5417 ms | **6722.02x*** |
| 31 | Short Text Mutation | 32 / 512 | 0.0848 ms | 47.0566 ms | **554.91x** |
| 32 | Short Text Mutation | 128 / 512 | 0.3245 ms | 50.9523 ms | **157.01x** |
| 33 | Short Text Mutation | 512 / 512 | 2.2961 ms | 66.4445 ms | **28.94x** |
| 34 | Wrapped Long Text | 128 / 512 | 11.7410 ms | 83.3431 ms | **7.10x** |

Weakness Probe 中最接近 UGUI 的 Case：

```text
Wrapped Long Text

FastGUI   11.741 ms
UGUI      83.343 ms

UGUI / FastGUI = 7.10x
```

即使是专门用于寻找 FastGUI 弱点的测试，最弱的一项仍然保持 **7.10x**。

---

## 5.10 Index Boundary

专门测试 16-bit Index 边界：

| Element Count | Vertex Span | Index Format |
|---:|---:|---|
| 16000 | 64000 | UInt16 |
| 16512 | 66048 | UInt32 |

最终：

```text
UInt16ToUInt32 = True
```

说明大规模 UI 超过 65535 Vertex 后可以正确切换到 UInt32 Index。

---

## 5.11 Runtime Correctness Validation

Publication Benchmark 不只测试性能，同时检查输出正确性。

| Validation | Result |
|---|:---:|
| Visual Layout | ✓ |
| Vertex Stream Bounds | ✓ |
| Window Geometry | ✓ |
| Item Geometry | ✓ |
| Icon Geometry | ✓ |
| Quality Geometry | ✓ |
| Clip / Stencil | ✓ |
| Batch Slot | ✓ |
| Sparse SOA | ✓ |
| Nested SOA | ✓ |
| Invalid SOA Fallback | ✓ |
| UInt16 → UInt32 | ✓ |
| TMP Layout | ✓ |
| TMP Vertex | ✓ |
| Font Source | ✓ |

最终 Runtime：

```text
CompactMode = True
Indices     = 277650
TMPLayout   = True
TMPVertex   = True
FontSource  = True
Valid       = True
```

非法 Sparse SOA：

```text
Cycle
Type Mismatch
Empty Record
Stencil Barrier
Nested Conflict
```

全部正确执行：

```text
FallbackNormal = True
Valid          = True
```

无法安全应用 SOA 优化时，FastGUI 会回退普通绘制顺序，而不是以渲染正确性换性能。

---

## 5.12 Benchmark 最终结论

FastGUI 1.4.0 在本次正式 Android Publication Benchmark 中：

| 类别 | FastGUI 结果 |
|---|---:|
| Creation | **3 / 3 更快** |
| Prefab | **5 / 5 更快** |
| Clone | **全部更快** |
| Stable CPU | **23 / 23 更快** |
| Render Wall Median | **13 / 13 更快** |
| Render Wall P95 | **13 / 13 更快** |
| Sprite / Image | **10 / 10 更快** |
| Weakness Probe | **34 / 34 更快** |
| Index Boundary | **Pass** |
| Correctness | **Pass** |

几个最具有代表性的综合数字：

| 指标 | UGUI / FastGUI |
|---|---:|
| 2400 Item Ready | **1.52x** |
| Prefab Ready | **1.65x** |
| FastUICloneUtility Ready | **3.03x** |
| Stable CPU Median | **19.31x** |
| Render Wall Median 中位优势 | **3.86x** |
| Heavy Mixed CPU | **6.83x** |
| Heavy Mixed Render Wall | **8.71x** |
| Full Rebind Render Wall | **9.97x** |
| Wrapped Long Text Weakness | **7.10x** |

所以 1.4.0 的结论不是：

```text
FastGUI 在某几个特殊微基准里比 UGUI 快
```

而是：

```text
Creation            Faster
Prefab              Faster
Clone               Faster
Runtime Mutation    Faster
Text                Faster
Sprite              Faster
Transform           Faster
Geometry            Faster
Visibility          Faster
Mask                Faster
Heavy Mixed UI      Faster
End-to-End Wall     Faster
```

同时保留：

```text
GameObject
RectTransform
Prefab
Hierarchy
Inspector
Component
```

这一套 Unity UI 工作流。

FastGUI 的核心目标就是：

> **不为了性能放弃 Unity UI 的开发体验，而是在尽量保留这种体验的前提下，大幅降低大型动态 UI 的更新成本。**

---

## 5.13 Benchmark 数据边界

README 中部分极小 Mutation Case 会出现数百倍甚至上万倍的倍率。

这些数字来自：

```text
Mutation + Immediate Flush
```

的真实测量，但不能理解为：

```text
游戏 FPS 提升几千倍
```

真正更值得关注的是：

```text
800 / 1400 / 2200 / 2400 大规模 Case
Heavy Mixed
Full Rebind
Prefab
Clone
Render Wall Median
Render Wall P95
```

这些大规模 Case 仍然表现出稳定的明显优势。

另外本次 Mali-G72 / Vulkan 环境无法获得有效 Unity GPU Frame Timing，因此：

> **FastGUI 1.4.0 不宣称 GPU execution time 一定比 UGUI 更低。**

能够确认的是：

```text
13 / 13 Render Wall Median 更低
13 / 13 Render Wall P95 更低
```

FastGUI 部分 Case 的 DrawCall 和 submitted geometry 高于 UGUI，这是稳定 Buffer + 增量 Patch 策略的明确 trade-off，需要在具体目标 GPU 上继续验证。

---

## 6. 性能使用建议

### 6.1 大型列表

推荐：

- 重复 Item 结构保持稳定。
- 尽量使用 `FastImage` / `FastText` 的增量 setter。
- 只改变需要改变的属性。
- 大量重复结构可以评估 `FastSOARenderGroup`。
- 对象生命周期和复用仍由业务框架管理。

不要为了减少一次 Dirty 而频繁销毁 / 重建整个节点树。

### 6.2 图片

普通图标优先使用同一 SpriteAtlas，可减少 Material / Texture Batch 断裂。

### 6.3 文本

- 数字和短文本是 FastText 的典型优势场景。
- 长文本换行成本仍明显高于简单文本，应避免每帧重排大段 RichText。
- TMP Font Asset 的字符覆盖、Atlas 大小与 Fallback 配置仍然遵循 TMP 自身规则。

### 6.4 Visibility

如果只是 UI 渲染隐藏：

```text
FastUIVisibility
setVisible()
```

通常成本远低于完整 `SetActive`。

如果需要 Unity 生命周期，仍然使用：

```csharp
gameObject.SetActive(false);
```

### 6.5 Mask

嵌套 Stencil / RectMask 会增加 Batch 和裁剪状态复杂度。应按实际 UI 语义使用，不要为了布局方便无意义叠加很多 Mask。

---

## 7. 对象池与 Virtualization

FastGUI：

```text
不要求对象池
不内置业务对象池
不要求 Runtime UI Virtualization
```

对象池属于：

```text
业务层
UI Framework
Game Framework
```

的生命周期策略。

FastGUI 负责：

```text
Render
Dirty
Geometry
Batch
Clip
Upload
```

如果项目已有成熟对象池，FastGUI 可以直接配合对象池使用。

---

## 8. 已知限制与边界

1. FastGUI 不是 UGUI 的逐 API 兼容层，组件使用体验接近，但底层架构不同。
2. GPU 性能必须在目标设备验证，尤其是低端 GPU、高 Overdraw 和超高分辨率场景。
3. FastGUI 追求稳定 Buffer + 增量 Patch，因此 submitted geometry 可能高于 UGUI。
4. 部分场景 FastGUI DrawCall 数可能高于 UGUI。
5. GameObject / RectTransform 的创建成本仍然存在，FastGUI 不尝试替换 Unity 节点模型。
6. 对象池属于业务层，不由 FastGUI Runtime 管理。
7. 如果业务依赖完整 GameObject 生命周期，请使用 `SetActive`，不要用轻量 Visibility 替代生命周期语义。
8. 使用 `FastSOARenderGroup` 时，应保证重复结构的 RenderOrder 关系可稳定表达；无法安全转换时 FastGUI 会回退普通顺序。
9. TMP Font Asset / Atlas / Fallback 仍需遵循 TMP 自身资源规则。
10. 长文本 Wrap / RichText 仍比短文本昂贵。

---

## 9. 版本说明

FastGUI 1.4.0 的 Runtime 已收敛到正式生产路径。

当前版本重点：

- 保留 FastCanvas 增量渲染架构。
- 保留 Direct GPU Vertex Buffer 更新路径。
- Index Upload 使用稳定的 Mesh CPU Copy 路径。
- Compact Index 为正式生产布局。
- 保留 Transform / Geometry / Visibility / Clip / Text 的增量路径。
- Publication Benchmark 已在 Android + IL2CPP + Vulkan 真机完整运行。
- Benchmark 完成 Creation、Prefab、Clone、31 CPU Case、13 Render Case、10 Image Case、34 Weakness Case 与正确性验证。

