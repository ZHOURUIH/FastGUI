# FastGUI Benchmark Sample

这是 FastGUI **1.3.0** 随 UPM Package 发布的 Benchmark / Regression Sample。

Sample 用于验证 FastGUI Runtime 的生产路径正确性、性能变化和历史回归，不属于业务 Runtime 依赖。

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
FastUI
→ 初始化环境
```

工具会生成测试纹理、材质和 Benchmark Scene：

```text
Assets/FastUITestGenerated
```

打开生成的测试场景即可运行 Benchmark。

## Sample 覆盖内容

当前 Sample 覆盖：

- Position / PositionDelta
- Color / UV Dirty Stream
- Visibility
- Clip / Mask
- Batch / SubMesh
- Dynamic Spatial
- FastText
- FastInputField
- EasyECS / Burst 热路径
- 生产路径正确性断言
- 历史性能回归检查

## Benchmark 输出标识

部分 Benchmark 日志仍带有历史测试 ID。只有在这些标识仍承担以下用途时才保留：

- 自动 Benchmark 监听
- 日志解析
- 回归结果定位
- 与历史基线做长期对比

这些 ID 是测试协议的一部分，不代表当前 FastGUI Package 版本。普通源码注释、实现说明和已经不再承担回归用途的内部版本残留不会保留。

## FastGUI vs UGUI 对比

UPM Sample 主要用于 FastGUI 自身生产路径回归。

README 首页已经整理正式 Player 环境下的 FastGUI vs UGUI 结果，包括：

- Prefab / 大量 Item 创建到 Ready
- 运行期 CPU
- 持续滚动与裁剪
- 大批量文字 / Texture / 显隐
- GPU Render
- End-to-End Frame Timing

需要对外展示性能时优先引用 README 中的稳定结果，不要只挑单个极端倍率。

## 正式性能测试建议

建议使用 Player：

```text
IL2CPP
Development Build = false
VSync = 0
```

Editor 主要用于功能验证，不建议把 Editor 时间作为最终性能数据。
