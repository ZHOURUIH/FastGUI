﻿using UnityEngine;

// Benchmark模式分类与名称工具。
// 已经得出结论并冻结到生产代码的历史A/B模式全部删除，这里只保留仍有回归价值的场景分类。
public static class FastUIBenchmarkModeUtility
{
	// Dynamic Spatial的MaxInterval本身就是公开功能参数，因此仍然是有效测试维度。
	public static void configureDynamicBatchInterval(FastCanvas canvas, FastUIStructureTestMode mode)
	{
		int interval = 0;
		switch (mode)
		{
			case FastUIStructureTestMode.DynamicSpatialStaticInterval1:
			case FastUIStructureTestMode.DynamicSpatialMoveCrossInterval1:
			case FastUIStructureTestMode.DynamicSpatialMoveCrossMiddleInterval1:
				interval = 1;
				break;
			case FastUIStructureTestMode.DynamicSpatialStaticInterval4:
			case FastUIStructureTestMode.DynamicSpatialSteadyInterval4:
			case FastUIStructureTestMode.DynamicSpatialMoveStableInterval4:
			case FastUIStructureTestMode.DynamicSpatialRunOrderWindowInterval4:
			case FastUIStructureTestMode.DynamicSpatialTexture1Interval4:
			case FastUIStructureTestMode.DynamicSpatialMaterial1Interval4:
			case FastUIStructureTestMode.DynamicSpatialStrictMergeLeftInterval4:
			case FastUIStructureTestMode.DynamicSpatialStrictMergeRightInterval4:
				interval = 4;
				break;
			case FastUIStructureTestMode.DynamicSpatialStaticInterval8:
			case FastUIStructureTestMode.DynamicSpatialOverlapInterval8:
			case FastUIStructureTestMode.DynamicSpatialHiddenFallbackInterval8:
				interval = 8;
				break;
		}
		canvas.setDynamicBatchMaxInterval(interval);
	}
	// 这些Case需要先把100个Group构造成交替Texture，验证真实多Batch场景。
	public static bool isMultiBatchBaselineMode(FastUIStructureTestMode mode)
	{
		return mode == FastUIStructureTestMode.StaticMultiBatch ||
			mode == FastUIStructureTestMode.MoveLeaves1000MultiBatch ||
			mode == FastUIStructureTestMode.PositionDeltaMutationSplit1000 ||
			isDuplicateDirtyMode(mode);
	}
	// DynamicSpatial测试必须先走专用Baseline构造。
	// 如果这里漏掉某个模式，该Case会按普通单Batch基线运行，测试虽然能执行，但结果已经失去意义。
	public static bool isDynamicSpatialMode(FastUIStructureTestMode mode)
	{
		switch (mode)
		{
			case FastUIStructureTestMode.DynamicSpatialStaticInterval0:
			case FastUIStructureTestMode.DynamicSpatialStaticInterval1:
			case FastUIStructureTestMode.DynamicSpatialStaticInterval4:
			case FastUIStructureTestMode.DynamicSpatialStaticInterval8:
			case FastUIStructureTestMode.DynamicSpatialOverlapInterval8:
			case FastUIStructureTestMode.DynamicSpatialHiddenFallbackInterval8:
			case FastUIStructureTestMode.DynamicSpatialSteadyInterval4:
			case FastUIStructureTestMode.DynamicSpatialMoveStableInterval4:
			case FastUIStructureTestMode.DynamicSpatialRunOrderWindowInterval4:
			case FastUIStructureTestMode.DynamicSpatialMoveCrossInterval1:
			case FastUIStructureTestMode.DynamicSpatialMoveCrossMiddleInterval1:
			case FastUIStructureTestMode.DynamicSpatialTexture1Interval4:
			case FastUIStructureTestMode.DynamicSpatialMaterial1Interval4:
			case FastUIStructureTestMode.DynamicSpatialStrictMergeLeftInterval4:
			case FastUIStructureTestMode.DynamicSpatialStrictMergeRightInterval4:
				return true;
			default:
				return false;
		}
	}
	public static bool isDuplicateDirtyMode(FastUIStructureTestMode mode)
	{
		return mode == FastUIStructureTestMode.DuplicateDirty1x1000 ||
			mode == FastUIStructureTestMode.DuplicateDirty10x100 ||
			mode == FastUIStructureTestMode.DuplicateDirty100x10 ||
			mode == FastUIStructureTestMode.DuplicateDirty1000x1;
	}
	public static bool isFastImageMode(FastUIStructureTestMode mode)
	{
		switch (mode)
		{
			case FastUIStructureTestMode.FastImageSimple:
			case FastUIStructureTestMode.FastImageSliced:
			case FastUIStructureTestMode.FastImageSlicedNoCenter:
			case FastUIStructureTestMode.FastImageTiled:
			case FastUIStructureTestMode.FastImageFilledHorizontal:
			case FastUIStructureTestMode.FastImageFilledVertical:
			case FastUIStructureTestMode.FastImageRadial90:
			case FastUIStructureTestMode.FastImageRadial180:
			case FastUIStructureTestMode.FastImageRadial360:
			case FastUIStructureTestMode.FastImageFillAmountAnimation:
			case FastUIStructureTestMode.FastImageTopologySimpleSliced:
				return true;
			default:
				return false;
		}
	}
	public static bool isFastClipMode(FastUIStructureTestMode mode)
	{
		switch (mode)
		{
			case FastUIStructureTestMode.FastClipRawInset:
			case FastUIStructureTestMode.FastClipRawOutside:
			case FastUIStructureTestMode.FastClipNested:
			case FastUIStructureTestMode.FastClipMoveLeaf:
			case FastUIStructureTestMode.FastClipFastImageSliced:
				return true;
			default:
				return false;
		}
	}
	public static string getModeName(FastUIStructureTestMode mode)
	{
		switch (mode)
		{
			case FastUIStructureTestMode.StaticSingleBatch:
				return "静态10000/单Batch";
			case FastUIStructureTestMode.Move1:
				return "移动1个节点(Position Stream)";
			case FastUIStructureTestMode.Color1:
				return "修改1个节点颜色(Color Stream)";
			case FastUIStructureTestMode.UV1:
				return "修改1个节点UV(UV Stream)";
			case FastUIStructureTestMode.ToggleEnabled1:
				return "每帧切换1个enabled";
			case FastUIStructureTestMode.ToggleTexture1:
				return "每帧切换1个Texture";
			case FastUIStructureTestMode.ToggleTexture100Contiguous:
				return "每帧切换连续100个Texture";
			case FastUIStructureTestMode.SubMeshVisibilityFirstChanged1:
				return "SubMesh生产回归 Visibility FirstGroup Changed1";
			case FastUIStructureTestMode.SubMeshVisibilityMiddleChanged2:
				return "SubMesh生产回归 Visibility MiddleGroup Changed2";
			case FastUIStructureTestMode.ToggleTexture100Sparse:
				return "每帧切换离散100个Texture";
			case FastUIStructureTestMode.ToggleMaterial1:
				return "每帧切换1个Material";
			case FastUIStructureTestMode.ToggleActive1:
				return "每帧SetActive 1个";
			case FastUIStructureTestMode.ToggleActive100:
				return "每帧SetActive 100个";
			case FastUIStructureTestMode.ToggleGroupActive100:
				return "每帧Group SetActive(影响100图)";
			case FastUIStructureTestMode.ToggleWindowActive10000:
				return "每帧Window SetActive(影响10000图)";
			case FastUIStructureTestMode.ToggleVisible1:
				return "每帧setVisible 1个(Leaf FastPath)";
			case FastUIStructureTestMode.ToggleCull1:
				return "每帧cull 1个(Index FastPath)";
			case FastUIStructureTestMode.ToggleGroupVisible100:
				return "每帧Group setVisible(影响100图)";
			case FastUIStructureTestMode.ToggleWindowVisible10000:
				return "每帧Window setVisible(影响10000图)";
			case FastUIStructureTestMode.MoveGroup100:
				return "移动Group(影响100图 Position Range)";
			case FastUIStructureTestMode.MoveWindow10000:
				return "移动Window(RenderBoundary 10000图)";
			case FastUIStructureTestMode.RotateGroup100:
				return "旋转Group(影响100图 Matrix)";
			case FastUIStructureTestMode.RotateWindow10000:
				return "旋转Window(RenderBoundary 10000图)";
			case FastUIStructureTestMode.ScaleWindow10000:
				return "缩放Window(RenderBoundary 10000图)";
			case FastUIStructureTestMode.ChangeSibling1:
				return "修改1个Sibling顺序";
			case FastUIStructureTestMode.DynamicCreateDestroy1:
				return "动态创建/销毁1个节点";
			case FastUIStructureTestMode.StaticMultiBatch:
				return "静态10000/100 Batch";
			case FastUIStructureTestMode.MoveLeaves1000MultiBatch:
				return "100 Batch下移动1000叶节点(FastNotify DirtySlot)";
			case FastUIStructureTestMode.PositionDeltaMutationSplit1000:
				return "1000叶节点FastNotify拆分诊断(RectWrite/Notify)";
			case FastUIStructureTestMode.DuplicateDirty1x1000:
				return "重复Dirty合并 1节点x1000次写入";
			case FastUIStructureTestMode.DuplicateDirty10x100:
				return "重复Dirty合并 10节点x100次写入";
			case FastUIStructureTestMode.DuplicateDirty100x10:
				return "重复Dirty合并 100节点x10次写入";
			case FastUIStructureTestMode.DuplicateDirty1000x1:
				return "重复Dirty基线 1000节点x1次写入";
			case FastUIStructureTestMode.FastImageSimple:
				return "FastImage Simple 固定4顶点";
			case FastUIStructureTestMode.FastImageSliced:
				return "FastImage Sliced 9宫格";
			case FastUIStructureTestMode.FastImageSlicedNoCenter:
				return "FastImage Sliced NoCenter 8宫格";
			case FastUIStructureTestMode.FastImageTiled:
				return "FastImage Tiled 可变多Quad";
			case FastUIStructureTestMode.FastImageFilledHorizontal:
				return "FastImage Filled Horizontal";
			case FastUIStructureTestMode.FastImageFilledVertical:
				return "FastImage Filled Vertical";
			case FastUIStructureTestMode.FastImageRadial90:
				return "FastImage Filled Radial90";
			case FastUIStructureTestMode.FastImageRadial180:
				return "FastImage Filled Radial180";
			case FastUIStructureTestMode.FastImageRadial360:
				return "FastImage Filled Radial360";
			case FastUIStructureTestMode.FastImageFillAmountAnimation:
				return "FastImage Radial360 FillAmount连续变化";
			case FastUIStructureTestMode.FastImageTopologySimpleSliced:
				return "FastImage Simple/Sliced 局部拓扑切换";
			case FastUIStructureTestMode.FastClipRawInset:
				return "FastClip RawImage 单层Inset裁剪";
			case FastUIStructureTestMode.FastClipRawOutside:
				return "FastClip RawImage 完全裁掉";
			case FastUIStructureTestMode.FastClipNested:
				return "FastClip 嵌套Rect裁剪";
			case FastUIStructureTestMode.FastClipMoveLeaf:
				return "FastClip 内移动叶节点";
			case FastUIStructureTestMode.FastClipFastImageSliced:
				return "FastClip + FastImage Sliced";
			case FastUIStructureTestMode.DynamicSpatialStaticInterval0:
				return "Dynamic Spatial 静态交错100 [Interval0]";
			case FastUIStructureTestMode.DynamicSpatialStaticInterval1:
				return "Dynamic Spatial 静态交错100 [Interval1]";
			case FastUIStructureTestMode.DynamicSpatialStaticInterval4:
				return "Dynamic Spatial 静态交错100 [Interval4]";
			case FastUIStructureTestMode.DynamicSpatialStaticInterval8:
				return "Dynamic Spatial 静态交错100 [Interval8]";
			case FastUIStructureTestMode.DynamicSpatialOverlapInterval8:
				return "Dynamic Spatial 重叠交错100 [Interval8]";
			case FastUIStructureTestMode.DynamicSpatialHiddenFallbackInterval8:
				return "Dynamic Spatial HiddenRange回退Strict [Interval8]";
			case FastUIStructureTestMode.DynamicSpatialSteadyInterval4:
				return "Dynamic Spatial 静态稳态无Dirty [Interval4]";
			case FastUIStructureTestMode.DynamicSpatialMoveStableInterval4:
				return "Dynamic Spatial 移动但DrawOrder稳定 [Interval4]";
			case FastUIStructureTestMode.DynamicSpatialRunOrderWindowInterval4:
				return "Dynamic Spatial 碎片区Local RunOrder窗口 [Interval4]";
			case FastUIStructureTestMode.DynamicSpatialMoveCrossInterval1:
				return "Dynamic Spatial 移动跨越Overlap边界 [Interval1]";
			case FastUIStructureTestMode.DynamicSpatialMoveCrossMiddleInterval1:
				return "Dynamic Spatial 中部移动跨越Overlap边界 [Interval1]";
			case FastUIStructureTestMode.DynamicSpatialTexture1Interval4:
				return "Dynamic Spatial 单Texture 大Run Split/BothMerge [Interval4]";
			case FastUIStructureTestMode.DynamicSpatialMaterial1Interval4:
				return "Dynamic Spatial 单Material 大Run Split/BothMerge [Interval4]";
			case FastUIStructureTestMode.DynamicSpatialStrictMergeLeftInterval4:
				return "Dynamic Spatial BatchKey StrictRun左Merge [Interval4]";
			case FastUIStructureTestMode.DynamicSpatialStrictMergeRightInterval4:
				return "Dynamic Spatial BatchKey StrictRun右Merge [Interval4]";
			default:
				return mode.ToString();
		}
	}
}
