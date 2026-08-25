# Changelog

FastGUI 只在这里记录正式发布节点。内部开发版本、Benchmark 调参版本和补丁迭代统一汇总到对应正式版本，不单独列出。

## [1.3.0] - 2026-08-23

### Added

- 完整整理 Unity UPM 发布结构，Package 正式包含 `Runtime`、`Editor`、`Samples~`、`README.md`、`CHANGELOG.md`、`LICENSE.md` 与 `package.json`。
- `package.json` 正式声明 `Benchmark` Sample，可从 Package Manager Samples 面板或 `FastGUI/Import Benchmark Sample` 导入。
- README 增加面向新项目的完整安装流程：先安装 EasyECS，再安装 FastGUI，并提供 Package Manager、`manifest.json` 与 Embedded Package 三种接入方式。
- README 增加用户可直接阅读的 FastGUI vs UGUI Benchmark 总览，覆盖创建、运行期 CPU、GPU Render 与 End-to-End。

### Changed

- Package 正式版本更新为 `1.3.0`。
- 清理 Runtime / Editor 中仅用于开发过程说明的历史版本号注释，改为长期有效的功能语义说明。
- Benchmark 对外输出统一改为稳定的功能语义名称，清理 `Vxx` 等内部迭代编号；后续监听应基于功能标签而不是开发版本号。
- 删除已不在当前 `TEST_CASES` 中执行的 DynamicSpatial 历史专项测试链，避免公开 Sample 保留失效测试代码。
- CHANGELOG 合并历史补丁记录，只保留正式发布节点。

### Benchmark

- Prefab Instantiate → Ready：FastGUI `23.996 ms`，UGUI `51.185 ms`，约 `2.13x`。
- 2400 Item OneFrame → Ready：FastGUI `611.364 ms`，UGUI `1206.711 ms`，约 `1.97x`。
- 运行期 CPU：800 Item 混合刷新约 `7.19x`，2400 Item 全量重绑约 `8.31x`，1400 数量文字约 `10.38x`，1400 Texture 约 `15.47x`，真实混合操作约 `16.40x`。
- 高频结构路径：1400 Item 显隐约 `54.80x`，Content 持续滚动 + 裁剪约 `65.59x`。
- GPU Render：静态背包约 `1.55x`，持续滚动约 `1.61x`，2400 Item 全量重绑约 `1.47x`。
- 2400 Item 全量重绑 End-to-End Wall Median：FastGUI `16.663 ms`，UGUI `54.241 ms`，约 `3.26x`；FastGUI Main Thread 为 `5.710 ms`，UGUI 为 `54.085 ms`。

## [1.2.0] - 2026-08-23

### Added

- 新增显式静态视觉节点虚拟化。只有挂载 `FastUIVirtualizeStaticRawImage` 且通过安全校验的静态 `FastRawImage` 叶子参与 Bake。
- 新增 Editor Bake 工作流，生成独立 `.FastGUIBaked.prefab`；Player 只使用 Bake 结果，不在运行时删除节点。
- 新增 `FastUIVirtualRawImageGroup`，将可虚拟化静态 Quad 合并到保留的父节点上，同时保持原始 RenderOrder。
- 新增自动 GPU Index Format：小 Canvas 使用 UInt16，大 Canvas跨过安全 VertexSpan 后自动升级 UInt32。
- Direct GPU Index、CPU Seed、Mesh CPU Copy fallback、`SetData` 与 `LockBufferForWrite` 全路径支持 UInt16 / UInt32。
- 新增独立 Seal Validation Benchmark，用于验证静态视觉虚拟化和同一 Canvas 的 UInt16 → UInt32 升级。

### Changed

- `FastUIGraphicElement` 支持虚拟 Group 在同一父节点形成多个独立 RenderElement；具体 Graphic 组件继续限制重复挂载。
- Sparse SOA Hierarchy Role 支持同一 Transform 上多个 RenderElement。
- GPU Index Format 依据 VertexSpan 而不是 IndexCount 决策，并避开 `0xFFFF` 索引兼容风险。

### Validation

- 静态视觉虚拟化验证：12 Rect Item 精简为 8 Rect；2000 Item TotalReady `78.089 ms → 73.542 ms`，提升约 `5.8%`，正确性验证通过。
- AutoIndex 同 Canvas 验证：`VertexSpan=64000` 使用 `UInt16/2B + SetData16`；扩展到 `72192` 后自动升级 `UInt32/4B + SetData32`，升级次数为 1，GPU Index fallback 为 0。

## [1.1.0] - 2026-08-20

> 本节汇总 1.1 系列开发周期最终进入正式生产路径的主要能力，不单独列出内部补丁版本。

### Added

- 建立 FastGUI 的集中式增量渲染体系，Position、Color、UV、Visibility、BatchKey、Geometry 与 Index 更新按 Dirty Range 局部处理。
- 引入 EasyECS SoA / Direct Column 热路径，并逐步将 VertexSlot、Batch、DrawOrder、TransformRange、Text Work 等热点状态迁移到连续数据结构。
- 新增 `FastSOARenderGroup`，支持 Fixed Structure、Sparse Structure、Nested SOA、Dirty Lane 与局部 BatchKey 重排。
- 新增 `FastRectMask2D` / `FastMask` Stencil 裁剪流程，支持 Writer、Reader、Pop 与嵌套 Mask。
- 新增 FastText 生产路径，包括 Simple Text 快路径、Persistent Glyph、Multi-Atlas / Fallback 与批量 Geometry 更新。
- 新增 `FastInputField` 与外部输入适配接口。
- 新增 Direct GPU Vertex / Index Buffer 上传、局部 Dirty Upload、Position Delta、批量 Position 与 Burst Position 计算。
- 新增生产 Benchmark / Regression 体系，覆盖 CPU、GPU、End-to-End、SOA、Mask、Text、InputField、ECS 与创建成本。

### Optimized

- 父节点或 Content 整体移动优先使用 Position Delta，不重新生成全部子节点 Geometry。
- Text、Batch、DrawOrder、Clip 与 TransformRange 共享稳定数据，减少重复 Hierarchy 扫描和对象跳转。
- 稳定 Vertex / Index Capacity 配合局部 Patch，避免为了压缩统计顶点数而引入运行时搬移。
- 根据不同 Position 工作负载使用独立 Burst 阈值，避免统一阈值带来的小规模 Job 开销。

### Fixed

- 修复 Editor Play Mode / Domain 生命周期变化后 GPU Buffer Capacity 与原生 Buffer 状态不同步的问题。
- 修复 SOA、Mask、Text、多 Atlas、Visibility、Index Patch 等生产路径中在长期回归测试发现的正确性问题。

## [1.0.0] - 2026-08-19

### Added

- FastGUI 首个 Unity UPM 正式版本。
- 提供 `FastCanvas`、`FastRawImage`、基础 Geometry / Batch / Dirty 更新和 MeshRenderer 渲染框架。
- 建立以替代 UGUI 高频运行时开销为目标的基础架构。
