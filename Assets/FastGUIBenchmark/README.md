# FastGUI Benchmark Project

这里是 FastGUI 仓库自身的 Benchmark 测试代码，不属于 `com.zhourui.fastgui` UPM Package。

## 目录职责

```text
Assets/FastGUIBenchmark
├── FastGUI.Benchmark.asmdef
├── FastUITest.cs
├── FastUIBenchmarkCaseExecutor.cs
├── FastUIBenchmarkReporter.cs
├── FastUIBenchmarkData.cs
├── FastUIBenchmarkModeUtility.cs
├── FastUIBurstPositionBenchmark.cs
├── FastUIECSContainerCleanupBenchmark.cs
├── FastUIInputFieldBenchmark.cs
├── FastUIInputFieldInputAdapterBenchmark.cs
├── FastUIMaskBenchmark.cs
├── FastUITextBenchmark.cs
├── FastUITextMultiAtlasFallbackBenchmark.cs
├── FastUIV125SealValidationBenchmark.cs
└── Editor
    ├── FastGUI.Benchmark.Editor.asmdef
    └── FastUITestEnvironmentEditor.cs
```

## 初始化环境

打开仓库根目录作为 Unity 工程后执行：

```text
FastGUI/Benchmark/初始化环境
```

会生成：

```text
Assets/FastUITestGenerated
```

其中包含 Benchmark 使用的测试纹理、材质和场景。

## 正式性能测试建议

```text
WindowsPlayer
IL2CPP
Master
Development Build = false
VSync = 0
```

Benchmark 代码只用于 FastGUI 自身开发、正确性回归和性能验证，不应复制进业务项目。

## 1.2.0 SealValidation

`FastUIV125SealValidationBenchmark` 是独立封版回归，不属于原有性能 Benchmark 控制流。正式 1.2.0 不自动运行它；需要验证静态节点虚拟化或 UInt16 -> UInt32 自动索引升级时再单独调用。

旧 Benchmark 视为历史回归基线：新增功能测试应优先独立增加，不修改原测试场景、规模、统计口径或执行语义。
