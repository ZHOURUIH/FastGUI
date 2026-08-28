# FastGUI 1.4.0

FastGUI 是一个面向 Unity 游戏 UI 的高性能渲染框架。它保留常规的 **GameObject + RectTransform + 组件式编辑工作流**，但不依赖 UGUI 的 `Graphic` / `Canvas` 重建链路，而是由 `FastCanvas` 集中维护 Geometry、Batch、Index、Clip 与增量上传。

当前正式版本：**1.4.0**  
UPM 包名：`com.zhourui.fastgui`

FastGUI 的目标不是让业务代码改成另一套数据驱动 UI API，而是让日常使用方式尽量接近 UGUI：

- Hierarchy 中仍然是普通 GameObject / RectTransform。
- `FastImage` 对应常见 `Image` 使用方式。
- `FastRawImage` 对应直接 Texture / RenderTexture 场景。
- `FastText` 使用 TMP Font Asset 与 SDF 材质。
- `FastRectMask2D` / `FastMask` 提供裁剪能力。
- `FastInputField` 提供输入框能力。
- `FastUIVisibility` 提供轻量子树显隐。
- `FastSOARenderGroup` 可用于结构重复的大型列表。

FastGUI **不要求对象池，也不依赖运行时 UI 虚拟化**。对象池属于上层框架或业务层的生命周期策略，FastGUI 只负责 UI 渲染与状态更新。

---

## 1. 安装

FastGUI 依赖：

- Unity Burst
- TextMesh Pro
- EasyECS Runtime

EasyECS 与 FastGUI 都位于 MyFramework 仓库的独立 UPM 子目录中。Unity Package 的 `dependencies` 不能直接声明另一个 Git `?path=` 子包，因此新项目需要先安装 EasyECS，再安装 FastGUI。

### 1.1 安装 EasyECS

在 Unity Package Manager 中选择：

`Add package from git URL...`

输入：

```text
https://github.com/ZHOURUIH/MyFramework.git?path=/Packages/com.zhourui.easyecs
```

### 1.2 安装 FastGUI

再添加：

```text
https://github.com/ZHOURUIH/MyFramework.git?path=/Packages/com.zhourui.fastgui
```

也可以直接编辑项目 `Packages/manifest.json`：

```json
{
  "dependencies": {
    "com.zhourui.easyecs": "https://github.com/ZHOURUIH/MyFramework.git?path=/Packages/com.zhourui.easyecs",
    "com.zhourui.fastgui": "https://github.com/ZHOURUIH/MyFramework.git?path=/Packages/com.zhourui.fastgui"
  }
}
```

如果项目使用固定提交，建议 EasyECS 与 FastGUI 固定到同一个 MyFramework commit。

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
- 新建 Image 默认采用常见的中心 Anchor / Pivot 与 100×100 尺寸。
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

### FastCanvas

FastGUI 的渲染入口，集中管理：

- RenderElement 注册
- Dirty 状态
- Geometry
- Vertex / Index Buffer
- Batch
- Transform Range
- Clip / Stencil
- Visibility
- Text Geometry
- GPU Buffer 更新

业务 UI 不需要自己管理这些内部结构。

### FastImage

Sprite UI 组件，支持常见的：

- Simple
- Preserve Aspect
- Sliced
- Tiled
- Filled

### FastRawImage

直接 Texture UI 组件。

### FastText

TMP Font Asset 驱动的文本组件，针对大量文本更新和重复文本布局进行了集中批处理。

### FastRectMask2D

矩形裁剪组件。FastGUI 会维护裁剪层级、可见状态以及增量裁剪更新。

### FastMask

基于 Stencil 的 Mask。

### FastSOARenderGroup

用于大量重复结构 UI 的可选组件。它不会改变 GameObject / RectTransform 节点模型，而是在 RenderOrder / Batch 热路径上提供连续数据访问。

### FastUIVisibility

轻量 UI 子树显隐，不强制触发整个 GameObject 生命周期。

---

## 4. 为什么 FastGUI 的 CPU 开销更低

FastGUI 的核心不是“换一个 Image 组件”，而是改变高频 UI 更新的组织方式。

```text
业务属性变化
    ↓
Dirty 标记
    ↓
FastCanvas 集中处理
    ↓
只更新受影响的 Position / Geometry / Color / UV / Index / Batch
    ↓
局部 GPU Buffer Patch
```

主要设计包括：

1. **稳定 Geometry Slot**  
   大量普通属性变化不需要重新创建完整 Mesh。

2. **增量 Dirty Range**  
   Position、Color、UV、Index 等流分别维护需要更新的范围。

3. **集中批处理**  
   单个组件不各自驱动 Canvas rebuild，而由 FastCanvas 在统一阶段处理。

4. **EasyECS SoA / Direct Column 热路径**  
   热点状态采用连续数据访问，降低对象跳转和容器访问成本。

5. **Position Translation / Parent Transform Reuse**  
   Content、父节点或成批 RectTransform 移动时尽量复用已有 Geometry 状态。

6. **文本缓存与批处理**  
   FastText 对常见数字、简单文本、重复布局和 Primary Atlas 路径减少重复 TMP 计算。

7. **Direct GPU Buffer / 局部上传**  
   在支持的 Unity / 平台路径中尽量只上传发生变化的 Vertex Stream 区域。

---

## 5. 1.4.0 真机 Benchmark

### 5.1 测试环境

以下数据来自正式 Android Player：

| 项目 | 配置 |
|---|---|
| Device | HUAWEI ALP-AL00 |
| OS | Android 10 / API 29 |
| CPU | ARM64, 8 cores |
| RAM | 3648 MB |
| GPU | Mali-G72 |
| Graphics API | Vulkan |
| Unity | 6000.3.21f1 |
| Scripting Backend | IL2CPP |
| Development Build | false |
| VSync | 0 |
| Target FPS | -1 |
| Inventory Items | 2400 |

正式 Publication Benchmark 使用：

- 31 个 CPU 操作 Case
- 13 个 Render Case
- `Fast / UGUI / UGUI / Fast` 交叉顺序
- 相同业务层级和功能语义
- Render 测试隔离两个 Root

Benchmark 数字说明的是**当前测试项目、当前 Unity 版本和当前硬件上的相对结果**，不代表所有项目都能得到完全相同的倍率。

数据采集使用与 1.4.0 相同的生产渲染算法；发布清理只移除了额外插装和测试入口，没有改变这些被测算法的渲染语义。

### 5.2 2400 Item 创建到可用

| 场景 | FastGUI | UGUI | UGUI / FastGUI |
|---|---:|---:|---:|
| Create | 6135.226 ms | 9315.693 ms | **1.52x** |
| First Full Flush | 394.200 ms | 700.359 ms | **1.78x** |
| Total Ready | 6529.426 ms | 10016.053 ms | **1.53x** |

这里的大头仍然包含 Unity 自身的 GameObject、RectTransform 和 Component 生命周期，所以创建阶段差距不会像运行期局部刷新那么大。

### 5.3 Prefab

| 场景 | FastGUI | UGUI | UGUI / FastGUI |
|---|---:|---:|---:|
| Cold Asset Load | 296.317 ms | 409.359 ms | **1.38x** |
| Instantiate | 281.963 ms | 408.229 ms | **1.45x** |
| First Full Flush | 54.599 ms | 210.746 ms | **3.86x** |
| Instantiate → Ready | 345.005 ms | 618.975 ms | **1.79x** |
| Load → Ready | 641.322 ms | 1028.333 ms | **1.60x** |

### 5.4 Clone

普通 `Object.Instantiate`：

| 场景 | FastGUI | UGUI | UGUI / FastGUI |
|---|---:|---:|---:|
| Clone | 293.128 ms | 406.584 ms | **1.39x** |
| Clone → Ready | 372.116 ms | 731.569 ms | **1.97x** |

使用 `FastUICloneUtility`：

- Clone：181.822 ms
- 相比普通 FastGUI Clone：**快 38.0%**
- Total Ready：252.050 ms
- 相比 UGUI Total Ready：**2.90x**

FastUICloneUtility 仍然创建标准 GameObject / RectTransform；它不实现对象池，也不把业务节点替换成另一种节点模型。

### 5.5 CPU 操作汇总

31 个正式 CPU Case 中：

```text
Stable cases                 20 / 31
FastGUI lower by >= 10%      20
UGUI lower by >= 10%          0
Within 10%                    0
```

通过稳定性判定的 20 个 Case 全部由 FastGUI 获得至少 10% 的优势；稳定 Case 的中位 `UGUI / FastGUI` 约为 **19.9x**。

额外的 34 个 Weakness Probe 中：

```text
FastGUI slower     0
Near parity        0
FastGUI advantage 34
```

其中最接近的长文本换行 Mutation：

```text
FastGUI   15.994 ms
UGUI     126.459 ms
U/F        7.91x
```

注意：CPU Case 的统计范围是业务 Mutation + 对应 UI 系统的立即更新，不包含 GPU execution time。

### 5.6 End-to-End Render

#### 静态背包

| 指标 | FastGUI | UGUI |
|---|---:|---:|
| Wall Median | 32.948 ms | 71.917 ms |
| Wall P95 | 33.898 ms | 72.285 ms |
| Draw Calls | 15 | 6 |
| SetPass | 11 | 6 |
| Triangles | 12,656 | 5,790 |
| Vertices | 33,312 | 11,580 |

End-to-End Wall Median：**2.18x**。

#### 持续滚动

| 指标 | FastGUI | UGUI |
|---|---:|---:|
| Wall Median | 33.325 ms | 175.614 ms |
| Wall P95 | 34.601 ms | 177.373 ms |
| Main Thread | 19.135 ms | 176.376 ms |
| Render Thread | 0.639 ms | 2.987 ms |
| Draw Calls | 11 | 6 |
| Triangles | 139,936 | 5,727.8 |
| Vertices | 295,140 | 11,455.6 |
| VB Upload | 0 B | ~1,043,906 B |
| IB Upload | 0 B | ~41,207 B |

持续滚动 End-to-End Wall Median：**5.27x**。

### 5.7 重要 trade-off：FastGUI 不是“最少提交顶点”方案

FastGUI 的移动列表策略明显偏向：

> 保留较稳定的 Geometry / Buffer，减少 CPU 重建与频繁上传。

因此持续滚动 Case 中，FastGUI 的 submitted vertices / triangles 明显高于 UGUI。

这意味着：

- 在本次 Mali-G72 真机上，整体 Wall / Main / Render Thread 仍然明显更快。
- 但更弱的 GPU、更高分辨率、更复杂透明 Shader 或严重 Overdraw 场景仍需要真机验证。
- 本测试设备无法获得有效的 Unity GPU Frame Timing，因此 **1.4.0 README 不宣称 FastGUI 的 GPU execution time 一定比 UGUI 更低**。

这是有意公开的设计取舍，而不是隐藏指标。

---

## 6. 性能使用建议

### 大型列表

推荐：

- 重复 Item 结构保持稳定。
- 尽量使用 `FastImage` / `FastText` 的增量 setter。
- 只改变需要改变的属性。
- 大量重复结构可以评估 `FastSOARenderGroup`。
- 对象生命周期和复用仍由业务框架管理。

不要为了减少一次 Dirty 而频繁销毁 / 重建整个节点树。

### 图片

普通图标优先使用同一 SpriteAtlas，可减少 Material / Texture Batch 断裂。

### 文本

- 数字和短文本是 FastText 的典型优势场景。
- 长文本换行成本仍明显高于简单文本，应避免每帧重排大段 RichText。
- TMP Font Asset 的字符覆盖、Atlas 大小与 Fallback 配置仍然遵循 TMP 自身规则。

### Mask

嵌套 Stencil / RectMask 会增加 Batch 和裁剪状态复杂度。应按实际 UI 语义使用，不要为了布局方便无意义叠加很多 Mask。

---

## 7. Profiler

1.4.0 正式 Runtime 只保留少量关键 Profiler Marker，不在生产热路径维护细粒度阶段计时：

```text
FastUI.Canvas.LateUpdate
FastUI.Canvas.BuildDirtyVertexStreams
FastUI.Canvas.TransformPositionBatch
FastUI.Canvas.RebuildTransformRanges
FastUI.Canvas.ClipStructure
FastUI.Canvas.DeferredStructureFlush
FastUI.Mesh.BuildBatchRange
FastUI.Mesh.UploadPositionStream
FastUI.Mesh.UploadColorStream
FastUI.Mesh.UploadUVStream
FastUI.Mesh.UploadIndexBuffer
```

同时 `FastCanvas` 保留一个整帧 CPU 时间统计，用于 Benchmark / Runtime 诊断。

这些 Marker 用于回答“时间花在哪个大阶段”，避免在生产热循环中维护额外的微观计时状态。

---

## 8. Benchmark

Package Manager 可以导入 `Benchmark` Sample。

正式发布对比建议使用：

- Release Player
- IL2CPP
- Development Build 关闭
- VSync 关闭
- 固定设备和 Unity 版本
- 同一运行中交叉执行 FastGUI / UGUI

仓库中的 `Assets/FastGUIComparison/FastUIUGUIInventoryBenchmark.cs` 是干净的 Publication Benchmark，不依赖 Runtime 内部实验 Toggle 或历史优化版本号。

Publication Profile 重点输出：

```text
[README Environment]
[README Creation]
[README CPU]
[README CPU Summary]
[README Render]
[README Benchmark Complete]
```

最终 README 数据会逐行输出，避免 Android Logcat 单条超长日志被截断。

---

## 9. Editor 工作流

FastGUI 1.4.0 的 Editor 目标是让熟悉 UGUI 的开发者尽量不需要重新学习 Inspector 结构。

当前重点：

- `GameObject > UI > FastGUI` 创建入口。
- FastImage Inspector 采用 UGUI Image 风格字段顺序。
- `Set Native Size` 支持 Undo / Prefab Override。
- FastGUI 内部状态默认不占据主 Inspector。
- 支持 Undo / Redo、SerializedProperty、Prefab 工作流。

Runtime 内部的 Vertex Slot、Render Index、Dirty Flag、ECS Entity 等实现细节不作为设计师日常配置项暴露。

---

## 10. 已知限制与边界

1. FastGUI 不是 UGUI 的逐 API 兼容层。组件使用体验接近，但底层架构不同。
2. GPU 性能必须在目标设备验证，尤其是低端 GPU、高 Overdraw 和超高分辨率场景。
3. FastGUI 追求稳定 Buffer + 增量 Patch，因此 submitted geometry 可能高于 UGUI。
4. GameObject / RectTransform 的创建成本仍然存在；FastGUI 不尝试替换 Unity 节点模型。
5. 对象池属于业务层，不由 FastGUI Runtime 管理。
6. 如果业务依赖完整 GameObject 生命周期，请使用 `SetActive`，不要用轻量 Visibility 替代生命周期语义。
7. 使用 FastSOARenderGroup 时，应保证重复结构的 RenderOrder 关系可稳定表达；无法安全转换时 FastGUI 会回退普通顺序。

---

## 11. 版本与升级

### 1.4.0

- 固化最终生产 Runtime 路径。
- 清理所有开发期版本标记、实验 Toggle、A/B 和细粒度 Stopwatch 插装。
- Runtime Profiler 只保留关键路径 Marker。
- Prefab / Clone 保持标准 GameObject + RectTransform 模型，不再提供 Prefab 虚拟化旁路。
- FastImage Editor UX 进一步对齐 UGUI Image。
- Publication Benchmark 与 Runtime 内部实现解耦。
- README 更新为 Android 真机完整对比，并公开 submitted geometry trade-off。

完整变化见 [CHANGELOG.md](CHANGELOG.md)。

---

## 12. 仓库

MyFramework：

```text
https://github.com/ZHOURUIH/MyFramework
```

EasyECS：

```text
https://github.com/ZHOURUIH/MyFramework.git?path=/Packages/com.zhourui.easyecs
```

FastGUI：

```text
https://github.com/ZHOURUIH/MyFramework.git?path=/Packages/com.zhourui.fastgui
```

---

## 13. License

见 [LICENSE.md](LICENSE.md)。
