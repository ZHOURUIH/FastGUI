# Changelog

## [1.1.0] - 2026-08-20

### Added

- 新增基于 Stencil 的 UI 裁剪系统，`FastClipRect` 不再通过 CPU 修改子节点几何数据完成矩形裁剪。
- 新增 `FastMask`、Stencil Writer / Reader / Pop 渲染流程，支持 FastGUI 层级中的嵌套裁剪。
- 新增 `FastSOARenderGroup`，允许将重复 UI Record 从逻辑 AoS 层级投影为 SOA 渲染顺序，显著减少 Material / Texture 交替导致的 Batch。
- 新增 Fixed-Structure SOA 支持，可将大量结构一致的重复 UI 元素按 Lane 合并渲染，同时保持原始 GameObject 层级不变。
- 新增 Nested SOA 支持，允许 `FastSOARenderGroup` 嵌套使用；Nested Group 会在 Full Build 阶段递归展开为最终扁平 Lane。
- 新增 SOA Dirty Lane 更新机制，Texture / Material 等 BatchKey 变化时只重排受影响的 Lane，不再重新构建整个 SOA Group。
- 新增 Editor SOA Advisor，可自动检测明显适合使用 SOA、但尚未添加 `FastSOARenderGroup` 的重复 Record 结构并输出警告。
- SOA Advisor 同时支持 Edit Mode 与 Editor Play Mode，可检测运行时动态创建的 UI 层级。
- 新增 `Tools/FastGUI/Scan SOA Suggestions` 菜单，可主动扫描当前场景中的 SOA 优化候选。
- 新增 SOA Root Group、Nested Group、最大嵌套深度、Lane、BatchKey Group 等运行时诊断信息。

### Changed

- `FastClipRect` 从 CPU Geometry Clip 架构切换为 Stencil Clip，普通子节点移动不再触发裁剪几何重建。
- SOA 只改变最终 RenderOrder，不修改 FastGUI 原有逻辑 Hierarchy，业务代码仍按照普通树形 UI 结构访问节点。
- Nested SOA 的递归分析仅发生在结构 Full Build 阶段，完成后仍使用扁平的 `RenderIndex -> LaneIndex` 映射。
- SOA Group 注册容器改为 HashSet，降低大量 Nested Group Enable / Disable 时的注册和注销成本。
- Editor SOA Advisor 只负责给出优化建议，不会自动修改用户 UI 层级或添加 `FastSOARenderGroup`。

### Optimized

- 优化大量重复 UI 元素的 Batch 合并能力，避免 Image / Text 等不同 BatchKey 在 Record 之间反复切换。
- 优化 SOA BatchKey 更新路径，Dirty Lane 可以直接通过 RenderIndex 定位，不扫描整个 SOA Group。
- 为普通单层 Fixed-Structure SOA 增加独立 Fast Path，没有 Nested SOA 时不会承担递归展开、Nested Group 搜索和额外临时容器成本。
- Nested SOA Fast Path 恢复了普通 SOA Full Build 的原有性能水平。
- 优化位置修改路径，使用 FastGUI 已维护的本地位置缓存，避免重复读取原生 `RectTransform.localPosition`。
- 保持稳定 Vertex / Index Capacity 与局部 Dirty Upload 设计，避免为了压缩几何统计数据引入额外的运行时重排和内存搬移。
- SOA、Nested SOA 和 Editor Advisor 均不会给普通 Scroll、Position、Color、Text、Visibility 等高频更新路径增加额外层级扫描。

### Fixed

- 修复 Unity Editor Play Mode / Domain 生命周期切换后，Mesh 原生 Vertex / Index Buffer 被清空，但 FastGUI GPU Capacity 缓存仍保留旧值的问题。
- 修复上述状态不同步可能导致的 `SetVertexBufferData` / `SetIndexBufferData` 越界、0 Byte Buffer、Invalid AABB 和 NaN Mesh Bounds 错误。

## [1.0.0] - 2026-08-19

### Added

- 首个 FastGUI UPM 正式封版。