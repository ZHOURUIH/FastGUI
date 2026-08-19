# FastGUI

FastGUI 是一个面向 Unity 游戏 UI 场景的高性能 UI 渲染插件。

当前公开包对应内部 **FastUI V72 Production Freeze**。为了保持现有项目兼容性，运行时类名仍沿用 `FastUI` 系列命名，例如 `FastCanvas`、`FastRawImage`、`FastImage`、`FastText`、`FastInputField`、`FastClipRect` 和 `FastMask`；UPM 包名统一使用 `com.zhourui.fastgui`。

## 主要特性

- 单个 `FastCanvas` 集中维护 UI 渲染数据和 Mesh。
- Position、Color、UV、Visibility、BatchKey 等变化使用增量 Dirty 更新。
- 大量结构数据使用 EasyECS SoA/Direct Column 热路径访问。
- 支持 `FastRawImage`、`FastImage`、`FastText`、`FastInputField`。
- 支持 Rect Clip、Stencil Mask、嵌套 Mask。
- 支持动态空间排序、局部 DrawOrder/Index/Batch 更新。
- 支持 Position Delta 快路径和 Burst 大批量处理。
- V72 已正式启用现有 `mCachedLocalPosition` 作为 `setLocalPosition` 的 old value，避免重复读取 Unity Native `RectTransform.localPosition`。
- Benchmark、回归验证和测试环境生成代码全部放在 `Samples~/Benchmark`，不会进入正式 Runtime 程序集。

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
│   └── ...
├── Editor
│   ├── FastGUI.Editor.asmdef
│   └── FastGUIMenu.cs
├── Samples~
│   └── Benchmark
│       ├── Editor
│       │   └── FastUITestEnvironmentEditor.cs
│       ├── FastUITest.cs
│       ├── FastUIBenchmarkReporter.cs
│       └── ...
├── CHANGELOG.md
├── LICENSE.md
├── README.md
└── package.json
```

## 依赖

FastGUI 依赖：

- EasyECS 1.3.0
- Unity Burst
- TextMeshPro

其中 EasyECS 与 FastGUI 一样位于 MyFramework 仓库的独立 UPM Package 中。

Unity Package Manager 不支持 package.json 中的“包到包 Git 依赖”，因此使用 Git URL 安装时请先安装 EasyECS，再安装 FastGUI。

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

如果以后创建版本 Tag，也可以在 Git URL 后锁定对应 Tag。

## 本地 Embedded Package

开发 FastGUI 本身时，可以直接把目录放到 Unity 项目：

```text
Project
└── Packages
    ├── com.zhourui.easyecs
    └── com.zhourui.fastgui
```

这样两个 Package 会并列显示，互不覆盖。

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
```

FastRawImage 的常见修改应优先走 FastGUI API，例如：

```csharp
image.setLocalPosition(position);
image.setColor(color);
image.setTexture(texture);
image.setVisible(visible);
```

如果外部代码直接修改 `RectTransform.localPosition`，需要按 FastGUI 的 Transform 通知契约同步通知，避免绕过缓存和 Dirty 系统。

## Benchmark

Package 默认不会编译 Benchmark Sample。

通过菜单导入：

```text
FastGUI
→ Import Benchmark Sample
```

导入后再执行：

```text
FastUI
→ 初始化环境
```

会在项目 `Assets` 中生成 V72 Benchmark 所需测试资源和场景。

正式性能对比建议使用 Player：

```text
IL2CPP
Master
Development Build = false
VSync = 0
```

## V72 Production Freeze

V72 是当前生产封版基线：

- V65 Dynamic Spatial Local StrictRun Accumulator 保留。
- V66 Capacity-aware SubMesh Apply 已回滚。
- V67 VertexCount Local Reuse 已回滚。
- V68 Position VertexCount Fusion 已回滚。
- V70 FastNotify Single-Pass 已回滚。
- V71 Cached oldPosition 经 Sandwich A/B 验证后转正。
- V72 清理 Candidate/A-B 实验路径，并保留生产契约回归验证。

之后性能研究应优先通过真实项目场景和 UGUI 对比发现结构性问题，而不是继续为少量百分点增加 Runtime 复杂度。

## License

MIT License.
