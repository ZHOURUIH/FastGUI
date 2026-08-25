# FastGUI Benchmark Sample

这是 FastGUI **1.3.0** 随 UPM Package 发布的 Benchmark / Regression Sample。

Sample 分成两类测试：

1. **真实用法对比**：按正常游戏 UI 用法构造 FastGUI / UGUI，例如背包 Item 使用 `Sprite + FastImage/Image`。
2. **低层专项回归**：专门压测 Texture、UV、Index、Batch、PositionDelta 等内部路径，这些测试可能故意大量使用 `FastRawImage`，不代表业务推荐写法。

## 导入

推荐在 Unity Package Manager 中打开 FastGUI 的 `Samples` 面板，导入：

```text
Benchmark
```

也可以使用：

```text
FastGUI
→ Import Benchmark Sample
```

## 初始化测试环境

Sample 导入后执行：

```text
FastGUI
→ Benchmark
→ 初始化测试环境
```

工具会**自己生成测试所需的图集、Sprite、Prefab、材质和 Scene**，不需要用户准备图片资源。

生成目录：

```text
Assets/FastUITestGenerated/
├── FastUITestScene.unity
├── Inventory/
│   ├── Atlas/
│   │   └── FastGUIInventoryAtlas.png   (Sprite Mode: Multiple)
│   └── Prefabs/
│       ├── FastGUIInventoryItem.prefab
│       ├── UGUIInventoryItem.prefab
│       └── FastGUIInventoryUsageExample.prefab
├── Materials/
└── RawImage/
```

图集本身就是标准 Unity MultiSprite 纹理资源。展开 `FastGUIInventoryAtlas.png` 可以直接看到 `SlotBackground`、`QualityFrame`、`ItemIcon_00` 等子 Sprite，不再生成额外的 Sprite 容器 `.asset`。

### 背包测试的图片用法

背包 Item 按正常项目用法生成：

```text
InventoryItem
├── Background      FastImage / Image (Sprite, Sliced)
├── Content
│   ├── Icon        FastImage / Image (Sprite)
│   ├── QualityFrame FastImage / Image (Sprite)
│   ├── State
│   │   ├── Bind    FastImage / Image (Sprite)
│   │   └── Lock    FastImage / Image (Sprite)
│   └── Text
│       ├── Count   FastText / TextMeshProUGUI
│       └── Level   FastText / TextMeshProUGUI
└── Selected        FastImage / Image (Sprite)
```

Item Prefab 中 **没有 RawImage**。所有小图 Sprite 都来自同一张自动生成的 `FastGUIInventoryAtlas.png`，因此图标切换属于真实的“同图集 Sprite 切换”，不会因为换 Sprite 就改变 Texture/Batch。

`FastGUIInventoryUsageExample.prefab` 会放置一组真实 Item，方便直接打开 Prefab 检查 Hierarchy 和组件使用方式。

### RawImage 在哪里测试

`FastRawImage` 仍然保留，但只用于它真正适合的专项：

- 大 Texture
- RenderTexture
- 直接 Texture / UV 修改
- 单 Quad、Texture、UV、Index 等底层回归

因此不要根据低层专项场景里 RawImage 数量很多，就理解为普通背包也应该大量使用 RawImage。

## 真实背包 FastGUI vs UGUI

主回归完成后会追加：

```text
[InventorySprite Shape]
[InventorySprite Compare]
[InventorySprite Summary]
```

覆盖：

- 2400 个真实 Item
- 1400 个图标在**同一 Atlas**内切换 Sprite
- 1400 个数量文字变化
- 800 个选中框显示/隐藏
- 2400 个 Item 完整重绑：Sprite + Text + Color + Selection
- 整个 Content 滚动移动

`[InventorySprite Shape]` 会先验证：

```text
FastRawImage=0
UGUIRawImage=0
NormalSpriteUsage=True
SameAtlasTexture=True
```

如果这些条件不成立，说明测试资源没有按正常 Sprite 用法生成，不能拿该轮数据做正式比较。

## Sample 其他覆盖内容

当前 Sample 还覆盖：

- Position / PositionDelta，包括 1 / 100 / 1000 / 5000 级规模曲线
- Size / Scale / Sibling 顺序变化
- Color / UV Dirty Stream
- Visibility
- Clip / Mask
- Batch / SubMesh / Texture / Material 碎片化
- 动态创建/销毁
- FastText
- FastInputField
- EasyECS / Burst 热路径
- FastGUI vs UGUI Weakness Probe
- FastImage vs UGUI Image 独立 Sprite 微测试
- UInt16 → UInt32 GPU Index 边界回归

## Benchmark 输出标识

公开 Sample 的日志标识使用稳定的功能语义名称：

```text
[InventorySprite Compare]
[InventorySprite Summary]
[Weakness Compare]
[Weakness Summary]
[SpriteImage Compare]
[SpriteImage Summary]
[FastText Assert]
[FastMask Assert]
[Index Boundary Assert]
```

后续自动监听、日志解析和历史回归依赖这些功能标签，不依赖内部开发版本号。

## 正式性能测试建议

建议使用 Player：

```text
IL2CPP
Development Build = false
VSync = 0
```

Editor 主要用于功能验证，不建议把 Editor 时间作为最终性能数据。

## 如何看 Weakness Probe

重点关注：

```text
Verdict=FastWorse
Verdict=NearParity
```

- `FastWorse`：FastGUI 在该使用方式下比 UGUI 慢，优先分析。
- `NearParity`：差距小于约 20%，如果绝对耗时较高也值得分析。
- `FastAdvantage`：FastGUI 仍有明显优势。

最终优化决策同时看**倍率和绝对耗时**，不要只追求某一个微测试倍率。
