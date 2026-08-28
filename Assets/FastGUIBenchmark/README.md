# FastGUI 1.4.0 Benchmark Helpers

This folder contains only the helper code used by the public FastGUI vs UGUI publication benchmark:

- `FastUIPrefabLoadBenchmark`
- `FastUIItemCloneBenchmark`
- `FastUIImageComparisonBenchmark`
- `FastUIWeaknessComparisonBenchmark`
- `FastUIInventoryBenchmarkAtlas`

The orchestration entry point is `Assets/FastGUIComparison/FastUIUGUIInventoryBenchmark.cs`.

The helpers intentionally avoid historical Runtime A/B switches, per-stage `FastUIFrameStats` breakdown fields and Direct Index diagnostic APIs.
