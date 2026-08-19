# FastGUI V72 Benchmark

这是 FastGUI 1.0.0 对应的 V72 Production Freeze Benchmark Sample。

## 导入

推荐通过：

```text
FastGUI/Import Benchmark Sample
```

导入到项目。

## 初始化测试环境

Sample 导入后执行：

```text
FastUI/初始化环境
```

工具会自动生成测试纹理、材质和 Benchmark Scene。

## 测试目的

该 Sample 用于验证：

- V72 CachedPosition Production Contract。
- Position / Color / UV Dirty Stream。
- Visibility / Clip / Mask。
- Batch / SubMesh。
- Dynamic Spatial。
- FastText / FastInputField。
- EasyECS / Burst 热路径。
- 各项历史生产回归断言。

该 Sample 不属于正式 Runtime，不应作为业务代码依赖。
