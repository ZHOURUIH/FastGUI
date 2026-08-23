# FastGUI

这个仓库同时承担两个职责，但代码边界严格分离：

```text
FastGUI/
├── Assets/                         # FastGUI 自身测试 Unity 工程
│   └── FastGUIBenchmark/           # 所有 Benchmark / Regression 代码
├── Packages/
│   ├── com.zhourui.fastgui/        # 对外发布的干净 UPM Package
│   └── manifest.json               # 本测试工程依赖
├── ProjectSettings/
│   └── ProjectVersion.txt
└── README.md
```

## 对外发布

其他项目只安装：

```text
Packages/com.zhourui.fastgui
```

Git URL：

```text
https://github.com/ZHOURUIH/MyFramework.git?path=/Packages/com.zhourui.fastgui
```

因此 `Assets/FastGUIBenchmark` 不会随着 UPM 安装进入业务项目。

插件自身的readme

https://github.com/ZHOURUIH/FastGUI/blob/main/Packages/com.zhourui.fastgui/README.md

## FastGUI 自测

直接用 Unity 6000.3.21f1 打开仓库根目录。

初始化 Benchmark：

```text
FastGUI/Benchmark/初始化环境
```

生成的临时测试资源位于：

```text
Assets/FastUITestGenerated
```

该目录属于生成物，不应作为 FastGUI Runtime Package 内容发布。
