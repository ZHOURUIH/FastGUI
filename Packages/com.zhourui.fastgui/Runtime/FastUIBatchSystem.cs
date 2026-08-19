using EasyECS;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;
// FastUI批次构建与提交子系统。
// 负责维护BatchRun/FastUIDrawRunData、局部Batch边界修补，以及SubMesh、Material、Texture的最终提交。
// 该类拥有批次相关状态，不负责SOA DrawOrder投影本身。

public sealed class FastUIBatchSystem
{
	// 已冻结的生产阈值：只变化1个SubMesh时Partial，变化2个及以上直接Bulk。
	private const int MAX_PARTIAL_SUBMESH_APPLY_COUNT = 1;
	private const int ADAPTIVE_CURSOR_MIN_RANGE_COUNT = 16;
	private const int ADAPTIVE_CURSOR_MIN_ESTIMATED_SCAN_COUNT = 64;
	private static readonly int MAIN_TEX_ID = Shader.PropertyToID("_MainTex");
	private static readonly ProfilerMarker BUILD_BATCH_RANGE_MARKER = new("FastUI.Mesh.BuildBatchRange");
	private static readonly ProfilerMarker BUILD_DRAW_RUNS_MARKER = new("FastUI.Mesh.Batch.BuildDrawRuns");
	private static readonly ProfilerMarker BUILD_BATCH_DESCRIPTOR_MARKER = new("FastUI.Mesh.Batch.BuildDescriptors");
	private static readonly ProfilerMarker APPLY_BATCH_SUBMESH_MARKER = new("FastUI.Mesh.Batch.ApplySubMesh");
	private static readonly ProfilerMarker APPLY_BATCH_MATERIAL_MARKER = new("FastUI.Mesh.Batch.ApplyMaterial");
	private static readonly ProfilerMarker APPLY_BATCH_TEXTURE_MARKER = new("FastUI.Mesh.Batch.ApplyTexture");
	private static readonly ProfilerMarker FUSED_DIRECT_BATCH_MARKER = new("FastUI.Mesh.Batch.FusedDirectPrepare");
	private static readonly double TICK_TO_MS = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
	private readonly FastCanvas mOwner;
	private readonly FastUIVertexStreamSystem mVertexStreams;
	private FastUIDrawOrderSystem mDrawOrder;
	private Mesh mMesh;
	private MeshRenderer mMeshRenderer;
	private MaterialPropertyBlock mPropertyBlock;
	private FastUIBatchRunData_ECSList mBatchRuns;
	private readonly FastUIRangeData_ECSList mPendingBatchRefreshRanges;
	private readonly FastUIRangeData_ECSList mExpandedBatchRefreshRanges;
	private FastUIBatchRunData_ECSList mBatchRunMergeBuffer;
	private readonly FastUIDrawRunData_ECSList mDrawRuns;
	private readonly FastUIRangeData_ECSList mHiddenRenderRanges;
	private readonly FastUIRangeData_ECSList mIndexHiddenRenderRanges;
	private readonly List<Material> mSharedMaterials = new();
	private readonly List<Texture> mAppliedTextures = new();
	private readonly FastUISubMeshDescriptorData_ECSList mSubMeshDescriptors;
	private readonly Int_ECSList mChangedSubMeshSlots;
	private readonly Int_ECSList mChangedTextureSlots;
	private int mCurrentBatchCount;
	private int mAppliedDrawRunCount;
	private int mSubMeshCapacity = 1;
	public FastUIBatchSystem(FastCanvas owner, FastUIVertexStreamSystem vertexStreams, Mesh mesh, MeshRenderer meshRenderer, MaterialPropertyBlock propertyBlock)
	{
		mOwner = owner;
		mVertexStreams = vertexStreams;
		mMesh = mesh;
		mMeshRenderer = meshRenderer;
		mPropertyBlock = propertyBlock;
		mBatchRuns = new FastUIBatchRunData_ECSList(64);
		mPendingBatchRefreshRanges = new FastUIRangeData_ECSList(64);
		mExpandedBatchRefreshRanges = new FastUIRangeData_ECSList(64);
		mBatchRunMergeBuffer = new FastUIBatchRunData_ECSList(64);
		mDrawRuns = new FastUIDrawRunData_ECSList(64);
		mHiddenRenderRanges = new FastUIRangeData_ECSList(64);
		mIndexHiddenRenderRanges = new FastUIRangeData_ECSList(64);
		mSubMeshDescriptors = new FastUISubMeshDescriptorData_ECSList(64);
		mChangedSubMeshSlots = new Int_ECSList(256);
		mChangedTextureSlots = new Int_ECSList(256);
	}
	public void setDrawOrderSystem(FastUIDrawOrderSystem drawOrder) { mDrawOrder = drawOrder; }
	private int getRenderIndexForDrawIndex(int drawIndex)
	{
		return mDrawOrder != null ? mDrawOrder.getRenderIndexForDrawIndex(drawIndex) : drawIndex;
	}
	public FastUIBatchRunData_ECSList getBatchRuns() { return mBatchRuns; }
	public FastUIRangeData_ECSList getPendingRefreshRanges() { return mPendingBatchRefreshRanges; }
	public FastUIRangeData_ECSList getExpandedRefreshRanges() { return mExpandedBatchRefreshRanges; }
	public FastUIBatchRunData_ECSList getMergeBuffer() { return mBatchRunMergeBuffer; }
	public FastUIRangeData_ECSList getHiddenRenderRanges() { return mHiddenRenderRanges; }
	public FastUIRangeData_ECSList getIndexHiddenRenderRanges() { return mIndexHiddenRenderRanges; }
	public int getBatchCount() { return mCurrentBatchCount; }
	public int getSubMeshCapacity() { return mSubMeshCapacity; }
	public int getMaxPartialSubMeshApplyCount() { return MAX_PARTIAL_SUBMESH_APPLY_COUNT; }
	public int getBatchRunCount() { return mBatchRuns.Count; }
	public int getHiddenRenderRangeCount() { return mHiddenRenderRanges.Count; }
	public int getIndexHiddenRenderRangeCount() { return mIndexHiddenRenderRanges.Count; }
	public int getBatchRunRenderStart(int runIndex)
	{
		return (uint)runIndex < (uint)mBatchRuns.Count ? mBatchRuns.getRenderStartColumn()[runIndex] : -1;
	}
	public Material getBatchRunMaterial(int runIndex)
	{
		return (uint)runIndex < (uint)mBatchRuns.Count ? mBatchRuns.getMaterialColumn()[runIndex] : null;
	}
	public Texture getBatchRunTexture(int runIndex)
	{
		return (uint)runIndex < (uint)mBatchRuns.Count ? mBatchRuns.getTextureColumn()[runIndex] : null;
	}
	public int getEffectiveDrawRunCount(int renderElementCount)
	{
		if (mHiddenRenderRanges.Count > 0)
		{
			return mDrawRuns.Count;
		}
		int count = mBatchRuns.Count;
		var starts = mBatchRuns.getRenderStartColumn();
		while (count > 0 && starts[count - 1] >= renderElementCount)
		{
			--count;
		}
		return count;
	}
	public int getEffectiveDrawRunStart(int runIndex, int renderElementCount)
	{
		int count = getEffectiveDrawRunCount(renderElementCount);
		if ((uint)runIndex >= (uint)count)
		{
			return -1;
		}
		return mHiddenRenderRanges.Count > 0 ? mDrawRuns.getRenderStartColumn()[runIndex] : mBatchRuns.getRenderStartColumn()[runIndex];
	}
	public int getEffectiveDrawRunEnd(int runIndex, int renderElementCount)
	{
		int count = getEffectiveDrawRunCount(renderElementCount);
		if ((uint)runIndex >= (uint)count)
		{
			return -1;
		}
		if (mHiddenRenderRanges.Count > 0)
		{
			return mDrawRuns.getRenderEndColumn()[runIndex];
		}
		return runIndex + 1 < count ? mBatchRuns.getRenderStartColumn()[runIndex + 1] : renderElementCount;
	}
	public Material getEffectiveDrawRunMaterial(int runIndex, int renderElementCount)
	{
		int count = getEffectiveDrawRunCount(renderElementCount);
		if ((uint)runIndex >= (uint)count)
		{
			return null;
		}
		return mHiddenRenderRanges.Count > 0 ? mDrawRuns.getMaterialColumn()[runIndex] : mBatchRuns.getMaterialColumn()[runIndex];
	}
	public Texture getEffectiveDrawRunTexture(int runIndex, int renderElementCount)
	{
		int count = getEffectiveDrawRunCount(renderElementCount);
		if ((uint)runIndex >= (uint)count)
		{
			return null;
		}
		return mHiddenRenderRanges.Count > 0 ? mDrawRuns.getTextureColumn()[runIndex] : mBatchRuns.getTextureColumn()[runIndex];
	}
	public bool isIndexHiddenRenderIndex(int renderIndex)
	{
		int low = 0;
		int high = mIndexHiddenRenderRanges.Count - 1;
		var starts = mIndexHiddenRenderRanges.getStartColumn();
		var ends = mIndexHiddenRenderRanges.getEndColumn();
		while (low <= high)
		{
			int mid = (low + high) >> 1;
			if (renderIndex < starts[mid])
			{
				high = mid - 1;
			}
			else if (renderIndex >= ends[mid])
			{
				low = mid + 1;
			}
			else
			{
				return true;
			}
		}
		return false;
	}
	public void clearTransientRefreshState()
	{
		mPendingBatchRefreshRanges.Clear();
		mExpandedBatchRefreshRanges.Clear();
		mBatchRunMergeBuffer.Clear();
	}
	public void dispose()
	{
		mBatchRuns.Dispose();
		mPendingBatchRefreshRanges.Dispose();
		mExpandedBatchRefreshRanges.Dispose();
		mBatchRunMergeBuffer.Dispose();
		mDrawRuns.Dispose();
		mHiddenRenderRanges.Dispose();
		mIndexHiddenRenderRanges.Dispose();
		mSubMeshDescriptors.Dispose();
		mChangedSubMeshSlots.Dispose();
		mChangedTextureSlots.Dispose();
		mSharedMaterials.Clear();
		mAppliedTextures.Clear();
		mMesh = null;
		mMeshRenderer = null;
		mPropertyBlock = null;
		mDrawOrder = null;
	}
	public void shiftBatchRunRenderIndices(int startRenderIndex, int delta)
	{
		if (delta == 0 || mBatchRuns.Count == 0)
		{
			return;
		}
		var renderStarts = mBatchRuns.getRenderStartColumn();
		for (int i = 0; i < mBatchRuns.Count; ++i)
		{
			if (renderStarts[i] < startRenderIndex)
			{
				continue;
			}
			renderStarts[i] += delta;
		}
	}
	// 开始一次局部Batch刷新，清空仅属于本帧的Range缓存，不破坏已提交BatchRun。
	public void beginBatchRefresh()
	{
		mPendingBatchRefreshRanges.Clear();
	}
	public void appendBatchRefreshRange(int renderStart, int renderCount)
	{
		if (renderCount <= 0)
		{
			return;
		}
		int start = Mathf.Max(renderStart, 0);
		int end = Mathf.Max(renderStart + renderCount, start);
		if (end <= start)
		{
			return;
		}
		if (mPendingBatchRefreshRanges.Count > 0)
		{
			FastUIRangeDataRef last = mPendingBatchRefreshRanges[mPendingBatchRefreshRanges.Count - 1];
			if (start <= last.mEnd)
			{
				if (end > last.mEnd)
				{
					last.mEnd = end;
				}
				return;
			}
		}
		mPendingBatchRefreshRanges.Add(new FastUIRangeData(start, end));
	}
	public int getAdaptiveCursorMinRangeCount() { return ADAPTIVE_CURSOR_MIN_RANGE_COUNT; }
	public int getAdaptiveCursorMinEstimatedScanCount() { return ADAPTIVE_CURSOR_MIN_ESTIMATED_SCAN_COUNT; }
	// 根据Range数量和估算扫描量选择Boundary或Cursor算法，避免小更新承担全量Merge成本。
	public FastUIBatchRefreshMode resolveBatchRefreshMode(ref FastUIFrameStats stats)
	{
		int rangeCount = mPendingBatchRefreshRanges.Count;
		int estimatedScanCount = 0;
		var rangeStarts = mPendingBatchRefreshRanges.getStartColumn();
		var rangeEnds = mPendingBatchRefreshRanges.getEndColumn();
		for (int i = 0; i < rangeCount; ++i)
		{
			estimatedScanCount += Mathf.Max(rangeEnds[i] - rangeStarts[i], 0) + 1;
		}
		stats.mBatchAdaptiveEstimatedScanCount += estimatedScanCount;
		if (rangeCount >= ADAPTIVE_CURSOR_MIN_RANGE_COUNT || estimatedScanCount >= ADAPTIVE_CURSOR_MIN_ESTIMATED_SCAN_COUNT)
		{
			return FastUIBatchRefreshMode.CursorLinearMerge;
		}
		return FastUIBatchRefreshMode.IncrementalBoundary;
	}
	// Full路径从当前DrawOrder重新生成全部BatchRun，只在结构大范围变化或局部路径回退时使用。
	public void rebuildBatchRunsFull(List<FastRawImage> renderElements, Material defaultMaterial)
	{
		mBatchRuns.Clear();
		bool hasPrevious = false;
		Material previousMaterial = null;
		Texture previousTexture = null;
		int drawCount = renderElements.Count;
		for (int drawIndex = 0; drawIndex < drawCount; ++drawIndex)
		{
			int renderIndex = getRenderIndexForDrawIndex(drawIndex);
			FastRawImage element = renderIndex >= 0 && renderIndex < renderElements.Count ? renderElements[renderIndex] : null;
			if (!isElementBatchMember(element))
			{
				continue;
			}
			Material material = element.getRenderMaterial(defaultMaterial);
			Texture texture = element.getRenderTexture();
			if (!hasPrevious || previousMaterial != material || previousTexture != texture)
			{
				mBatchRuns.Add(new FastUIBatchRunData(drawIndex, material, texture));
			}
			hasPrevious = true;
			previousMaterial = material;
			previousTexture = texture;
		}
	}
	// Boundary增量算法只替换受影响Batch边界，保持未触及区间的Run不变。
	public void rebuildBatchRunsIncremental(List<FastRawImage> renderElements, Material defaultMaterial, ref FastUIFrameStats stats)
	{
		stats.mBatchDirtyRangeCount += mPendingBatchRefreshRanges.Count;
		stats.mBatchExpandedRangeCount += mPendingBatchRefreshRanges.Count;
		if (renderElements.Count == 0)
		{
			mBatchRuns.Clear();
			return;
		}
		var pendingStarts = mPendingBatchRefreshRanges.getStartColumn();
		var pendingEnds = mPendingBatchRefreshRanges.getEndColumn();
		for (int rangeIndex = 0; rangeIndex < mPendingBatchRefreshRanges.Count; ++rangeIndex)
		{
			int start = Mathf.Clamp(pendingStarts[rangeIndex], 0, renderElements.Count);
			int end = Mathf.Clamp(pendingEnds[rangeIndex], start, renderElements.Count);
			if (end <= start)
			{
				continue;
			}
			bool hasPrevious = tryFindPreviousBatchKey(
				renderElements,
				defaultMaterial,
				start - 1,
				out Material previousMaterial,
				out Texture previousTexture,
				ref stats
			);
			for (int renderIndex = start; renderIndex < end; ++renderIndex)
			{
				++stats.mBatchScannedElementCount;
				FastRawImage element = renderElements[renderIndex];
				if (!isElementBatchMember(element))
				{
					setBoundary(renderIndex, false, null, null, ref stats);
					continue;
				}
				Material material = element.getRenderMaterial(defaultMaterial);
				Texture texture = element.getRenderTexture();
				bool boundary = !hasPrevious || previousMaterial != material || previousTexture != texture;
				setBoundary(renderIndex, boundary, material, texture, ref stats);
				hasPrevious = true;
				previousMaterial = material;
				previousTexture = texture;
			}
			int nextMember = findNextBatchMemberIndex(renderElements, end);
			if (nextMember < 0)
			{
				continue;
			}
			++stats.mBatchScannedElementCount;
			FastRawImage next = renderElements[nextMember];
			Material nextMaterial = next.getRenderMaterial(defaultMaterial);
			Texture nextTexture = next.getRenderTexture();
			bool nextBoundary = !hasPrevious || previousMaterial != nextMaterial || previousTexture != nextTexture;
			setBoundary(nextMember, nextBoundary, nextMaterial, nextTexture, ref stats);
		}
	}
	// Cursor算法适合Range较多的情况，通过一次线性游标合并避免重复二分查找。
	public void rebuildBatchRunsCursorLinear(List<FastRawImage> renderElements, Material defaultMaterial, ref FastUIFrameStats stats)
	{
		stats.mBatchDirtyRangeCount += mPendingBatchRefreshRanges.Count;
		mExpandedBatchRefreshRanges.Clear();
		mBatchRunMergeBuffer.Clear();
		if (renderElements.Count == 0)
		{
			mBatchRuns.Clear();
			return;
		}
		var pendingStarts = mPendingBatchRefreshRanges.getStartColumn();
		var pendingEnds = mPendingBatchRefreshRanges.getEndColumn();
		for (int i = 0; i < mPendingBatchRefreshRanges.Count; ++i)
		{
			int start = Mathf.Clamp(pendingStarts[i], 0, renderElements.Count);
			int end = Mathf.Clamp(pendingEnds[i], start, renderElements.Count);
			if (end <= start)
			{
				continue;
			}
			int nextMember = findNextBatchMemberIndex(renderElements, end);
			int expandedEnd = nextMember >= 0 ? nextMember + 1 : renderElements.Count;
			if (mExpandedBatchRefreshRanges.Count > 0)
			{
				FastUIRangeDataRef last = mExpandedBatchRefreshRanges[mExpandedBatchRefreshRanges.Count - 1];
				if (start <= last.mEnd)
				{
					if (expandedEnd > last.mEnd)
					{
						last.mEnd = expandedEnd;
					}
					continue;
				}
			}
			mExpandedBatchRefreshRanges.Add(new FastUIRangeData(start, expandedEnd));
		}
		stats.mBatchExpandedRangeCount += mExpandedBatchRefreshRanges.Count;
		var batchStarts = mBatchRuns.getRenderStartColumn();
		var batchMaterials = mBatchRuns.getMaterialColumn();
		var batchTextures = mBatchRuns.getTextureColumn();
		int oldCursor = 0;
		var expandedStarts = mExpandedBatchRefreshRanges.getStartColumn();
		var expandedEnds = mExpandedBatchRefreshRanges.getEndColumn();
		for (int rangeIndex = 0; rangeIndex < mExpandedBatchRefreshRanges.Count; ++rangeIndex)
		{
			int rangeStart = expandedStarts[rangeIndex];
			int rangeEnd = expandedEnds[rangeIndex];
			while (oldCursor < mBatchRuns.Count && batchStarts[oldCursor] < rangeStart)
			{
				mBatchRunMergeBuffer.Add(new FastUIBatchRunData(batchStarts[oldCursor], batchMaterials[oldCursor], batchTextures[oldCursor]));
				++oldCursor;
				++stats.mBatchCursorAdvanceCount;
				++stats.mBatchLinearMergeRunCount;
			}
			bool hasPrevious = mBatchRunMergeBuffer.Count > 0;
			Material previousMaterial = hasPrevious ? mBatchRunMergeBuffer[mBatchRunMergeBuffer.Count - 1].mMaterial : null;
			Texture previousTexture = hasPrevious ? mBatchRunMergeBuffer[mBatchRunMergeBuffer.Count - 1].mTexture : null;
			while (oldCursor < mBatchRuns.Count && batchStarts[oldCursor] < rangeEnd)
			{
				++oldCursor;
				++stats.mBatchCursorAdvanceCount;
				++stats.mBatchLinearMergeRunCount;
			}
			for (int renderIndex = rangeStart; renderIndex < rangeEnd; ++renderIndex)
			{
				++stats.mBatchScannedElementCount;
				FastRawImage element = renderElements[renderIndex];
				if (!isElementBatchMember(element))
				{
					continue;
				}
				Material material = element.getRenderMaterial(defaultMaterial);
				Texture texture = element.getRenderTexture();
				if (!hasPrevious || previousMaterial != material || previousTexture != texture)
				{
					mBatchRunMergeBuffer.Add(new FastUIBatchRunData(renderIndex, material, texture));
					++stats.mBatchBoundaryRebuildCount;
					++stats.mBatchLinearMergeRunCount;
				}
				hasPrevious = true;
				previousMaterial = material;
				previousTexture = texture;
			}
		}
		while (oldCursor < mBatchRuns.Count)
		{
			mBatchRunMergeBuffer.Add(new FastUIBatchRunData(batchStarts[oldCursor], batchMaterials[oldCursor], batchTextures[oldCursor]));
			++oldCursor;
			++stats.mBatchCursorAdvanceCount;
			++stats.mBatchLinearMergeRunCount;
		}
		FastUIBatchRunData_ECSList oldRuns = mBatchRuns;
		mBatchRuns = mBatchRunMergeBuffer;
		mBatchRunMergeBuffer = oldRuns;
		mBatchRunMergeBuffer.Clear();
	}
	private bool tryFindPreviousBatchKey(
		List<FastRawImage> renderElements,
		Material defaultMaterial,
		int startIndex,
		out Material material,
		out Texture texture,
		ref FastUIFrameStats stats
	)
	{
		for (int i = Mathf.Min(startIndex, renderElements.Count - 1); i >= 0; --i)
		{
			++stats.mBatchPreviousKeyScanCount;
			FastRawImage element = renderElements[i];
			if (!isElementBatchMember(element))
			{
				continue;
			}
			material = element.getRenderMaterial(defaultMaterial);
			texture = element.getRenderTexture();
			return true;
		}
		material = null;
		texture = null;
		return false;
	}
	private void setBoundary(int renderIndex, bool shouldExist, Material material, Texture texture, ref FastUIFrameStats stats)
	{
		++stats.mBatchBoundarySearchCount;
		int listIndex = findBoundaryListIndex(renderIndex, out bool found);
		if (!shouldExist)
		{
			if (found)
			{
				mBatchRuns.RemoveAt(listIndex);
				++stats.mBatchBoundaryRebuildCount;
			}
			return;
		}
		if (found)
		{
			FastUIBatchRunDataRef run = mBatchRuns[listIndex];
			if (run.mMaterial == material && run.mTexture == texture)
			{
				return;
			}
			run.mMaterial = material;
			run.mTexture = texture;
			++stats.mBatchBoundaryRebuildCount;
			return;
		}
		mBatchRuns.Insert(listIndex, new FastUIBatchRunData(renderIndex, material, texture));
		++stats.mBatchBoundaryRebuildCount;
	}
	private int findBoundaryListIndex(int renderIndex, out bool found)
	{
		var renderStarts = mBatchRuns.getRenderStartColumn();
		int low = 0;
		int high = mBatchRuns.Count;
		while (low < high)
		{
			int mid = (low + high) >> 1;
			if (renderStarts[mid] < renderIndex)
			{
				low = mid + 1;
			}
			else
			{
				high = mid;
			}
		}
		found = low < mBatchRuns.Count && renderStarts[low] == renderIndex;
		return low;
	}
	private int findNextBatchMemberIndex(List<FastRawImage> renderElements, int startIndex)
	{
		for (int i = Mathf.Max(startIndex, 0); i < renderElements.Count; ++i)
		{
			if (isElementBatchMember(renderElements[i]))
			{
				return i;
			}
		}
		return -1;
	}
	public bool isElementBatchMember(FastRawImage element)
	{
		return element != null && element.getCanvas() == mOwner && element.getVertexSlot() >= 0;
	}
	private bool ensureSubMeshCapacity(int requiredBatchCount)
	{
		int requiredCapacity = Mathf.NextPowerOfTwo(Mathf.Max(requiredBatchCount, 1));
		bool changed = false;
		if (requiredCapacity > mSubMeshCapacity)
		{
			mSubMeshCapacity = requiredCapacity;
			changed = true;
		}
		if (mMesh.subMeshCount != mSubMeshCapacity)
		{
			mMesh.subMeshCount = mSubMeshCapacity;
			changed = true;
		}
		while (mSubMeshDescriptors.Count < mSubMeshCapacity)
		{
			mSubMeshDescriptors.Add(new FastUISubMeshDescriptorData { mValue = createEmptySubMeshDescriptor(mVertexStreams.getVertexSpan()) });
		}
		return changed;
	}
	public void setHiddenRenderRanges(FastUIRangeData_ECSList drawHiddenRanges, FastUIRangeData_ECSList indexHiddenRanges)
	{
		mHiddenRenderRanges.Clear();
		mIndexHiddenRenderRanges.Clear();
		if (drawHiddenRanges != null)
		{
			for (int i = 0; i < drawHiddenRanges.Count; ++i)
			{
				FastUIRangeData range = drawHiddenRanges.Get(i);
				if (range.mEnd > range.mStart)
				{
					mHiddenRenderRanges.Add(range);
				}
			}
		}
		if (indexHiddenRanges != null)
		{
			for (int i = 0; i < indexHiddenRanges.Count; ++i)
			{
				FastUIRangeData range = indexHiddenRanges.Get(i);
				if (range.mEnd > range.mStart)
				{
					mIndexHiddenRenderRanges.Add(range);
				}
			}
		}
	}
	// HiddenRange存在时DrawRun需要裁剪；无HiddenRange时可以继续使用DirectBatchRun快速路径。
	public void refreshVisibility(Material defaultMaterial, int renderElementCount, ref FastUIFrameStats stats)
	{
		long startTick = System.Diagnostics.Stopwatch.GetTimestamp();
		applyBatchRuns(defaultMaterial, renderElementCount, ref stats, false);
		stats.mVisibilityBuildCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - startTick) * TICK_TO_MS;
		stats.mVisibilityRebuilt = true;
	}
	// Index容量增长只改变DrawIndex对应的IndexStart，不改变Batch边界。
	// 这里直接复用既有BatchRun/DrawRun重新计算Descriptor，避免重新扫描RenderElement构建Batch。
	public void refreshIndexLayout(Material defaultMaterial, int renderElementCount, ref FastUIFrameStats stats)
	{
		long startTick = System.Diagnostics.Stopwatch.GetTimestamp();
		applyBatchRuns(defaultMaterial, renderElementCount, ref stats, false);
		stats.mBatchBuildCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - startTick) * TICK_TO_MS;
		stats.mBatchRebuilt = true;
	}
	// 把逻辑BatchRun提交到Unity SubMesh/Material/Texture，SubMesh使用冻结的Partial/Bulk阈值。
	public void applyBatchRuns(Material defaultMaterial, int renderElementCount, ref FastUIFrameStats stats, bool recordBatchSplit)
	{
		bool hasHiddenRange = mHiddenRenderRanges.Count > 0;
		bool directDraw = !hasHiddenRange;
		int drawRunCount;
		long stageStart = 0;
		var batchStartColumn = mBatchRuns.getRenderStartColumn();
		var batchMaterialColumn = mBatchRuns.getMaterialColumn();
		var batchTextureColumn = mBatchRuns.getTextureColumn();
		if (directDraw)
		{
			drawRunCount = renderElementCount > 0 ? mBatchRuns.Count : 0;
			while (drawRunCount > 0 && batchStartColumn[drawRunCount - 1] >= renderElementCount)
			{
				--drawRunCount;
			}
			++stats.mBatchDirectDrawFrameCount;
			stats.mBatchDirectDrawRunCount += drawRunCount;
		}
		else
		{
			if (recordBatchSplit)
			{
				stageStart = System.Diagnostics.Stopwatch.GetTimestamp();
			}
			using (BUILD_DRAW_RUNS_MARKER.Auto())
			{
				buildDrawRuns(renderElementCount);
			}
			if (recordBatchSplit)
			{
				stats.mBatchDrawRunsCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - stageStart) * TICK_TO_MS;
			}
			drawRunCount = mDrawRuns.Count;
			++stats.mBatchHiddenDrawFrameCount;
		}
		var drawStartColumn = mDrawRuns.getRenderStartColumn();
		var drawEndColumn = mDrawRuns.getRenderEndColumn();
		var drawMaterialColumn = mDrawRuns.getMaterialColumn();
		var drawTextureColumn = mDrawRuns.getTextureColumn();
		bool subMeshLayoutReset;
		bool materialDirty;
		if (directDraw)
		{
			if (recordBatchSplit)
			{
				stageStart = System.Diagnostics.Stopwatch.GetTimestamp();
			}
			using (FUSED_DIRECT_BATCH_MARKER.Auto())
			{
				subMeshLayoutReset = ensureSubMeshCapacity(drawRunCount);
				var descriptorColumn = mSubMeshDescriptors.getValueColumn();
				materialDirty = ensureAppliedBatchSlotCapacity(drawRunCount, defaultMaterial);
				int vertexCount = mVertexStreams.getVertexSpan();
				mChangedSubMeshSlots.Clear();
				mChangedTextureSlots.Clear();
				for (int i = 0; i < drawRunCount; ++i)
				{
					int renderStart = batchStartColumn[i];
					int renderEnd = i + 1 < drawRunCount ? batchStartColumn[i + 1] : renderElementCount;
					SubMeshDescriptor descriptor = createSubMeshDescriptor(renderStart, renderEnd, vertexCount);
					if (!isSameSubMeshDescriptor(descriptorColumn[i], descriptor))
					{
						descriptorColumn[i] = descriptor;
						mChangedSubMeshSlots.Add(i);
					}
					Material material = batchMaterialColumn[i] != null ? batchMaterialColumn[i] : defaultMaterial;
					if (mSharedMaterials[i] != material)
					{
						mSharedMaterials[i] = material;
						materialDirty = true;
					}
					Texture texture = batchTextureColumn[i];
					if (mAppliedTextures[i] != texture)
					{
						mAppliedTextures[i] = texture;
						mChangedTextureSlots.Add(i);
					}
				}
				int clearEnd = Mathf.Min(Mathf.Max(mAppliedDrawRunCount, drawRunCount), mSubMeshDescriptors.Count);
				for (int i = drawRunCount; i < clearEnd; ++i)
				{
					SubMeshDescriptor descriptor = createEmptySubMeshDescriptor(vertexCount);
					if (!isSameSubMeshDescriptor(descriptorColumn[i], descriptor))
					{
						descriptorColumn[i] = descriptor;
						mChangedSubMeshSlots.Add(i);
					}
				}
			}
			if (recordBatchSplit)
			{
				stats.mBatchFusedDirectCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - stageStart) * TICK_TO_MS;
			}
			++stats.mBatchFusedDirectFrameCount;
			stats.mBatchFusedDirectRunCount += drawRunCount;
		}
		else
		{
			if (recordBatchSplit)
			{
				stageStart = System.Diagnostics.Stopwatch.GetTimestamp();
			}
			using (BUILD_BATCH_DESCRIPTOR_MARKER.Auto())
			{
				subMeshLayoutReset = ensureSubMeshCapacity(drawRunCount);
				var descriptorColumn = mSubMeshDescriptors.getValueColumn();
				materialDirty = ensureAppliedBatchSlotCapacity(drawRunCount, defaultMaterial);
				int vertexCount = mVertexStreams.getVertexSpan();
				mChangedSubMeshSlots.Clear();
				for (int i = 0; i < drawRunCount; ++i)
				{
					SubMeshDescriptor descriptor = createSubMeshDescriptor(drawStartColumn[i], drawEndColumn[i], vertexCount);
					if (!isSameSubMeshDescriptor(descriptorColumn[i], descriptor))
					{
						descriptorColumn[i] = descriptor;
						mChangedSubMeshSlots.Add(i);
					}
				}
				int clearEnd = Mathf.Min(Mathf.Max(mAppliedDrawRunCount, drawRunCount), mSubMeshDescriptors.Count);
				for (int i = drawRunCount; i < clearEnd; ++i)
				{
					SubMeshDescriptor descriptor = createEmptySubMeshDescriptor(vertexCount);
					if (!isSameSubMeshDescriptor(descriptorColumn[i], descriptor))
					{
						descriptorColumn[i] = descriptor;
						mChangedSubMeshSlots.Add(i);
					}
				}
			}
			if (recordBatchSplit)
			{
				stats.mBatchDescriptorCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - stageStart) * TICK_TO_MS;
			}
		}
		if (recordBatchSplit)
		{
			stageStart = System.Diagnostics.Stopwatch.GetTimestamp();
		}
		using (APPLY_BATCH_SUBMESH_MARKER.Auto())
		{
			applyChangedSubMeshes(subMeshLayoutReset, ref stats);
		}
		if (recordBatchSplit)
		{
			stats.mBatchSubMeshApplyCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - stageStart) * TICK_TO_MS;
			stageStart = System.Diagnostics.Stopwatch.GetTimestamp();
		}
		using (APPLY_BATCH_MATERIAL_MARKER.Auto())
		{
			// DirectBatchRun已经在Fused阶段同步Material；这里只有HiddenRange的DrawRun需要逐项检查。
			if (!directDraw)
			{
				for (int i = 0; i < drawRunCount; ++i)
				{
					Material material = drawMaterialColumn[i] != null ? drawMaterialColumn[i] : defaultMaterial;
					if (mSharedMaterials[i] != material)
					{
						mSharedMaterials[i] = material;
						materialDirty = true;
					}
				}
			}
			if (materialDirty)
			{
				mMeshRenderer.SetSharedMaterials(mSharedMaterials);
				++stats.mMaterialApplyCallCount;
			}
		}
		if (recordBatchSplit)
		{
			stats.mBatchMaterialApplyCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - stageStart) * TICK_TO_MS;
			stageStart = System.Diagnostics.Stopwatch.GetTimestamp();
		}
		using (APPLY_BATCH_TEXTURE_MARKER.Auto())
		{
			if (directDraw)
			{
				var changedTextureSlotColumn = mChangedTextureSlots.getValueColumn();
				for (int i = 0; i < mChangedTextureSlots.Count; ++i)
				{
					int slot = changedTextureSlotColumn[i];
					mPropertyBlock.Clear();
					mPropertyBlock.SetTexture(MAIN_TEX_ID, mAppliedTextures[slot]);
					mMeshRenderer.SetPropertyBlock(mPropertyBlock, slot);
					++stats.mPropertyBlockApplyCallCount;
				}
			}
			else
			{
				for (int i = 0; i < drawRunCount; ++i)
				{
					Texture texture = drawTextureColumn[i];
					if (mAppliedTextures[i] == texture)
					{
						continue;
					}
					mAppliedTextures[i] = texture;
					mPropertyBlock.Clear();
					mPropertyBlock.SetTexture(MAIN_TEX_ID, texture);
					mMeshRenderer.SetPropertyBlock(mPropertyBlock, i);
					++stats.mPropertyBlockApplyCallCount;
				}
			}
		}
		if (recordBatchSplit)
		{
			stats.mBatchTextureApplyCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - stageStart) * TICK_TO_MS;
		}
		mMeshRenderer.enabled = drawRunCount > 0;
		mAppliedDrawRunCount = drawRunCount;
		mCurrentBatchCount = drawRunCount;
		stats.mBatchCount = drawRunCount;
		stats.mSubMeshCapacity = mSubMeshCapacity;
		stats.mBatchRebuildCount += drawRunCount;
	}
	// Changed=1才逐项Partial提交，Changed>=2统一Bulk，避免多次Unity API调用。
	private void applyChangedSubMeshes(bool forceBulkApply, ref FastUIFrameStats stats)
	{
		int changedCount = mChangedSubMeshSlots.Count;
		stats.mChangedSubMeshSlotCount += changedCount;
		if (!forceBulkApply && changedCount == 0)
		{
			return;
		}
		bool usePartialApply = !forceBulkApply && changedCount <= MAX_PARTIAL_SUBMESH_APPLY_COUNT;
		MeshUpdateFlags flags = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers;
		if (usePartialApply)
		{
			var changedSlotColumn = mChangedSubMeshSlots.getValueColumn();
			var descriptorColumn = mSubMeshDescriptors.getValueColumn();
			for (int i = 0; i < changedCount; ++i)
			{
				int slot = changedSlotColumn[i];
				mMesh.SetSubMesh(slot, descriptorColumn[slot], flags);
			}
			stats.mSubMeshApplyCallCount += changedCount;
			stats.mSubMeshPartialApplyCallCount += changedCount;
			stats.mSubMeshDescriptorApplyCount += changedCount;
			return;
		}
		applyAllSubMeshesDirect(flags);
		++stats.mSubMeshApplyCallCount;
		++stats.mSubMeshBulkApplyCallCount;
		stats.mSubMeshDescriptorApplyCount += mSubMeshCapacity;
	}
	private void applyAllSubMeshesDirect(MeshUpdateFlags flags)
	{
		if (mSubMeshCapacity <= 0 || mSubMeshDescriptors.Count < mSubMeshCapacity)
		{
			return;
		}
		var descriptorColumn = mSubMeshDescriptors.getValueColumn();
		ref SubMeshDescriptor first = ref descriptorColumn[0];
		NativeArray<SubMeshDescriptor> view = FastUINativeArrayBridge.createView(ref first, mSubMeshCapacity);
		mMesh.SetSubMeshes(view, 0, mSubMeshCapacity, flags);
	}
	private bool ensureAppliedBatchSlotCapacity(int drawRunCount, Material defaultMaterial)
	{
		int requiredMaterialSlots = Mathf.Max(drawRunCount, 1);
		bool grew = false;
		while (mSharedMaterials.Count < requiredMaterialSlots)
		{
			mSharedMaterials.Add(defaultMaterial);
			mAppliedTextures.Add(null);
			grew = true;
		}
		return grew;
	}
	private SubMeshDescriptor createSubMeshDescriptor(int renderStart, int renderEnd, int vertexCount)
	{
		// BatchRun保存的是DrawIndex边界。可变几何后每个Draw占用的Index数量不同，
		// 因此SubMesh必须通过DrawOrder维护的Index前缀表取得真实Index区间。
		int indexStart = mDrawOrder != null ? mDrawOrder.getIndexStartForDrawIndex(renderStart) : 0;
		int indexEnd = mDrawOrder != null ? mDrawOrder.getIndexStartForDrawIndex(renderEnd) : indexStart;
		int indexCount = Mathf.Max(indexEnd - indexStart, 0);
		return new SubMeshDescriptor(indexStart, indexCount, MeshTopology.Triangles)
		{
			bounds = FastUIMeshUtility.HUGE_BOUNDS,
			firstVertex = 0,
			vertexCount = vertexCount,
		};
	}
	private SubMeshDescriptor createEmptySubMeshDescriptor(int vertexCount)
	{
		return new SubMeshDescriptor(0, 0, MeshTopology.Triangles)
		{
			bounds = FastUIMeshUtility.HUGE_BOUNDS, firstVertex = 0, vertexCount = vertexCount
		}
		;
	}
	private bool isSameSubMeshDescriptor(SubMeshDescriptor a, SubMeshDescriptor b)
	{
		return a.indexStart == b.indexStart && a.indexCount == b.indexCount && a.topology == b.topology && a.firstVertex == b.firstVertex &&
			a.vertexCount == b.vertexCount;
	}
	private void buildDrawRuns(int renderElementCount)
	{
		mDrawRuns.Clear();
		int batchCount = mBatchRuns.Count;
		if (batchCount == 0 || renderElementCount <= 0)
		{
			return;
		}
		var renderStarts = mBatchRuns.getRenderStartColumn();
		var materials = mBatchRuns.getMaterialColumn();
		var textures = mBatchRuns.getTextureColumn();
		if (mHiddenRenderRanges.Count == 0)
		{
			for (int i = 0; i < batchCount; ++i)
			{
				int runStart = renderStarts[i];
				int endRender = i + 1 < batchCount ? renderStarts[i + 1] : renderElementCount;
				if (endRender > runStart)
				{
					mDrawRuns.Add(new FastUIDrawRunData(runStart, endRender, materials[i], textures[i]));
				}
			}
			return;
		}
		var hiddenStarts = mHiddenRenderRanges.getStartColumn();
		var hiddenEnds = mHiddenRenderRanges.getEndColumn();
		int hiddenIndex = 0;
		for (int i = 0; i < batchCount; ++i)
		{
			int runStart = renderStarts[i];
			int runEnd = i + 1 < batchCount ? renderStarts[i + 1] : renderElementCount;
			Material runMaterial = materials[i];
			Texture runTexture = textures[i];
			if (runEnd <= runStart)
			{
				continue;
			}
			while (hiddenIndex < mHiddenRenderRanges.Count && hiddenEnds[hiddenIndex] <= runStart)
			{
				++hiddenIndex;
			}
			int cursor = runStart;
			int rangeIndex = hiddenIndex;
			while (rangeIndex < mHiddenRenderRanges.Count)
			{
				int hiddenStart = hiddenStarts[rangeIndex];
				int hiddenEnd = hiddenEnds[rangeIndex];
				if (hiddenStart >= runEnd)
				{
					break;
				}
				if (hiddenEnd <= cursor)
				{
					++rangeIndex;
					continue;
				}
				if (hiddenStart > cursor)
				{
					int visibleEnd = Mathf.Min(hiddenStart, runEnd);
					if (visibleEnd > cursor)
					{
						mDrawRuns.Add(new FastUIDrawRunData(cursor, visibleEnd, runMaterial, runTexture));
					}
				}
				cursor = Mathf.Max(cursor, hiddenEnd);
				if (cursor >= runEnd)
				{
					break;
				}
				++rangeIndex;
			}
			if (cursor < runEnd)
			{
				mDrawRuns.Add(new FastUIDrawRunData(cursor, runEnd, runMaterial, runTexture));
			}
		}
	}
}
