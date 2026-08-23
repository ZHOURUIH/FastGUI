using EasyECS;
using Unity.Collections;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

// FastUI Mesh顶点与索引流子系统。
// 独立拥有Position/Color/UV/Index CPU数据、VertexSlot映射、Dirty Range和Mesh上传逻辑。

public enum FastUIDirtyUploadMode
{
	LegacyRangeLimit,
	AdaptiveCost,
}
public enum FastUIDirtyUploadChoice
{
	None,
	Partial,
	Envelope,
	Full,
}
public sealed class FastUIVertexStreamSystem
{
	private static readonly ProfilerMarker UPLOAD_POSITION_MARKER = new("FastUI.Mesh.UploadPositionStream");
	private static readonly ProfilerMarker UPLOAD_COLOR_MARKER = new("FastUI.Mesh.UploadColorStream");
	private static readonly ProfilerMarker UPLOAD_UV_MARKER = new("FastUI.Mesh.UploadUVStream");
	private static readonly ProfilerMarker SORT_RANGE_MARKER = new("FastUI.Mesh.SortRanges");
	private static readonly ProfilerMarker APPLY_POSITION_DELTA_QUEUE_MARKER = new("FastUI.Mesh.ApplyPositionDeltaQueue");
	private static readonly double TICK_TO_MS = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
	// Mesh引用由Renderer注入。该System不负责创建或销毁Unity组件，只管理CPU Stream和上传。
	private Mesh mMesh;
	private FastUIVertexUploadBackend mVertexUploadBackend = FastUIVertexUploadBackend.DirectGPUBuffer;
	private FastUIVertexUploadBackend mIndexUploadBackend = FastUIVertexUploadBackend.DirectGPUBuffer;
	private GraphicsBuffer mPositionGPUBuffer;
	private GraphicsBuffer mColorGPUBuffer;
	private GraphicsBuffer mUV0GPUBuffer;
	private GraphicsBuffer mUV2GPUBuffer;
	private GraphicsBuffer mIndexGPUBuffer;
	private bool mDirectGPUVertexFallbackSyncPending;
	// Mesh.SetIndexBufferParams之后先通过CPU路径做一次Seed，确保Unity底层Index Buffer已经真正建立；
	// 后续稳定帧再直接写GetIndexBuffer返回的GPU Buffer，避免首次访问失败后永久误降级。
	private bool mDirectGPUIndexSeedRequired = true;
	private int mDirectGPUIndexSeedUploadCount;
	private int mDirectGPUIndexSetDataUploadCount;
	private int mDirectGPUIndexLockUploadCount;
	private int mDirectGPUIndexTransientRetryCount;
	private int mDirectGPUIndexFallbackTotalCount;
	private int mDirectGPUIndexBufferCount;
	private int mDirectGPUIndexBufferStride;
	private GraphicsBuffer.Target mDirectGPUIndexBufferTarget;
	private GraphicsBuffer.UsageFlags mDirectGPUIndexBufferUsageFlags;
	private string mDirectGPUIndexLastFailure = "None";
	private string mDirectGPUIndexLastWriteMode = "None";
	// VertexSlot只作为稳定元素ID，不再通过slot*4推导真实顶点地址。
	// 每个Slot映射到GeometryRange；范围扩容时只搬当前元素，其他元素地址保持不变。
	private readonly FastUIGeometryRangeData_ECSList mGeometryRanges;
	private readonly FastUIRangeData_ECSList mFreeVertexRanges;
	private FastUIPositionData_ECSList mPositionECS;
	private int mPositionDataCount;
	private FastUIColorData_ECSList mColorECS;
	private int mColorDataCount;
	private FastUIUVData_ECSList mUVECS;
	private int mUVDataCount;
	private FastUITMPUV0Data_ECSList mTMPUV0ECS;
	private int mTMPUV0DataCount;
	private FastUITMPUV2Data_ECSList mTMPUV2ECS;
	private int mTMPUV2DataCount;
	private Int_ECSList mIndexECS;
	private int mIndexDataCount;
	private readonly Int_ECSList mFreeSlots;
	private readonly FastUIRangeData_ECSList mDirtyPositionRanges;
	private readonly FastUIRangeData_ECSList mDirtyColorRanges;
	private readonly FastUIRangeData_ECSList mDirtyUVRanges;
	private readonly FastUIRangeData_ECSList mMergedRanges;
	private int mNextSlot;
	private int mVertexSpan;
	private int mLiveVertexCount;
	private int mAllocatedSlotCount;
	private int mGPUVertexCapacity;
	private int mGPUIndexCapacity;
	private IndexFormat mGPUIndexFormat = IndexFormat.UInt16;
	private bool mGPUIndexFormatInitialized;
	private int mGPUIndexFormatUpgradeCount;
	private ushort[] mIndex16Staging;
	private int mCurrentIndexCount;
	private const int POSITION_BYTES_PER_VERTEX = 12;
	private const int COLOR_BYTES_PER_VERTEX = 4;
	private const int IMAGE_UV_BYTES_PER_VERTEX = 8;
	private const int TMP_UV_BYTES_PER_VERTEX = 24;
	private const int FULL_UPLOAD_REASON_NONE = 0;
	private const int FULL_UPLOAD_REASON_FORCE = 1;
	private const int FULL_UPLOAD_REASON_BUFFER_RESIZE = 2;
	private bool mForceFullPositionUpload;
	private bool mForceFullColorUpload;
	private bool mForceFullUVUpload;
	private int mForceFullPositionReason;
	private int mForceFullColorReason;
	private int mForceFullUVReason;
	private bool mTMPVertexLayoutEnabled;
	private bool mVertexLayoutDirty;
	private int mDirtyRangeMergeGap;
	private FastUIDirtyUploadMode mDirtyUploadMode = FastUIDirtyUploadMode.AdaptiveCost;
	// 把一次额外Mesh/GraphicsBuffer上传调用折算成等价字节成本。
	// AdaptiveCost会按各Stream实际每顶点字节数自动换算允许跨越的Gap，不再使用统一“顶点个数阈值”。
	private int mUploadCallPenaltyBytes = 1024;
	public FastUIVertexStreamSystem(Mesh mesh)
	{
		mMesh = mesh;
		mGeometryRanges = new FastUIGeometryRangeData_ECSList(256);
		mFreeVertexRanges = new FastUIRangeData_ECSList(64);
		mFreeSlots = new Int_ECSList(256);
		mDirtyPositionRanges = new FastUIRangeData_ECSList(64);
		mDirtyColorRanges = new FastUIRangeData_ECSList(64);
		mDirtyUVRanges = new FastUIRangeData_ECSList(64);
		mMergedRanges = new FastUIRangeData_ECSList(64);
	}
	public FastUIPositionData_ECSList getPositionECS() { return mPositionECS; }
	public FastUIGeometryRangeData_ECSList getGeometryRangeECS() { return mGeometryRanges; }
	public FastUIColorData_ECSList getColorECS() { return mColorECS; }
	public FastUIUVData_ECSList getUVECS() { return mUVECS; }
	public FastUITMPUV0Data_ECSList getTMPUV0ECS() { return mTMPUV0ECS; }
	public FastUITMPUV2Data_ECSList getTMPUV2ECS() { return mTMPUV2ECS; }
	public bool isTMPVertexLayoutEnabled() { return mTMPVertexLayoutEnabled; }
	public Int_ECSList getIndexECS() { return mIndexECS; }
	public int getPositionDataCount() { return mPositionDataCount; }
	public int getAllocatedSlotCount() { return mAllocatedSlotCount; }
	public int getSlotSpan() { return mNextSlot; }
	public int getVertexSlotCapacity() { return Mathf.NextPowerOfTwo(Mathf.Max(mNextSlot, 1)); }
	public int getVertexSpan() { return mVertexSpan; }
	public int getLiveVertexCount() { return mLiveVertexCount; }
	// 只Reserve稳定VertexSlot的Geometry Range记录，不创建几何、不推进mNextSlot。
	public void prewarmInitialVertexSlotStorage(int minimumSlotCount)
	{
		if (minimumSlotCount <= 0 || mNextSlot > 0)
		{
			return;
		}
		mGeometryRanges.EnsureCapacity(minimumSlotCount);
	}
	// 首次FullFlush只做容量预热，不改变VertexSpan/LiveVertexCount。
	// RenderElement至少按4顶点作为保守下界，复杂Text/自定义Geometry不足部分仍由正常Range增长补齐。
	public int prewarmInitialCPUVertexStorage(int minimumVertexCount)
	{
		if (minimumVertexCount <= 0 || mVertexSpan > 0 || mPositionDataCount > 0)
		{
			return mPositionECS != null ? mPositionECS.Capacity : 0;
		}
		int capacity = Mathf.NextPowerOfTwo(Mathf.Max(minimumVertexCount, 4));
		ensureCPUVertexCapacity(capacity);
		return mPositionECS != null ? mPositionECS.Capacity : 0;
	}
	public int getGeometryVertexStart(int slot)
	{
		return slot >= 0 && slot < mGeometryRanges.Count ? mGeometryRanges[slot].mVertexStart : -1;
	}
	public int getGeometryVertexCount(int slot)
	{
		return slot >= 0 && slot < mGeometryRanges.Count ? mGeometryRanges[slot].mVertexCount : 0;
	}
	public int getGeometryVertexCapacity(int slot)
	{
		return slot >= 0 && slot < mGeometryRanges.Count ? mGeometryRanges[slot].mVertexCapacity : 0;
	}
	public int getGeometryIndexCount(int slot) { return getGeometryVertexCount(slot) / 4 * 6; }
	// Index保留容量直接复用GeometryRange的VertexCapacity，不再维护第二套容量状态。
	// 普通单Quad仍然只保留6个Index；复杂Image/TMP扩过一次后可在该容量内局部改变实际Quad数量。
	public int getGeometryIndexCapacity(int slot) { return getGeometryVertexCapacity(slot) / 4 * 6; }
	public int getGPUIndexCapacity() { return mGPUIndexCapacity; }
	public IndexFormat getGPUIndexFormat() { return mGPUIndexFormat; }
	public int getGPUIndexStride() { return mGPUIndexFormat == IndexFormat.UInt16 ? sizeof(ushort) : sizeof(int); }
	public int getCurrentIndexCount() { return mCurrentIndexCount; }
	public void setCurrentIndexCount(int count) { mCurrentIndexCount = count; }
	public FastUIVertexUploadBackend getVertexUploadBackend() { return mVertexUploadBackend; }
	public FastUIVertexUploadBackend getIndexUploadBackend() { return mIndexUploadBackend; }
	public string getDirectGPUIndexStatus()
	{
		return "Seed=" + mDirectGPUIndexSeedUploadCount +
			"/SetData=" + mDirectGPUIndexSetDataUploadCount +
			"/Lock=" + mDirectGPUIndexLockUploadCount +
			"/Retry=" + mDirectGPUIndexTransientRetryCount +
			"/Fallback=" + mDirectGPUIndexFallbackTotalCount +
			"/LastWrite=" + mDirectGPUIndexLastWriteMode +
			"/LastFailure=" + mDirectGPUIndexLastFailure +
			"/Buffer=" + mDirectGPUIndexBufferCount + "x" + mDirectGPUIndexBufferStride +
			"/Target=" + mDirectGPUIndexBufferTarget +
			"/Usage=" + mDirectGPUIndexBufferUsageFlags +
			"/Format=" + mGPUIndexFormat +
			"/FormatUpgrades=" + mGPUIndexFormatUpgradeCount;
	}
	public int getDirtyRangeMergeGap() { return mDirtyRangeMergeGap; }
	public void setDirtyRangeMergeGap(int gap) { mDirtyRangeMergeGap = Mathf.Max(gap, 0); }
	public FastUIDirtyUploadMode getDirtyUploadMode() { return mDirtyUploadMode; }
	public void setDirtyUploadMode(FastUIDirtyUploadMode mode) { mDirtyUploadMode = mode; }
	public int getUploadCallPenaltyBytes() { return mUploadCallPenaltyBytes; }
	public void setUploadCallPenaltyBytes(int bytes) { mUploadCallPenaltyBytes = Mathf.Max(bytes, 0); }
	public void setVertexUploadBackend(FastUIVertexUploadBackend backend)
	{
		if (mVertexUploadBackend == backend)
		{
			return;
		}
		releaseDirectGPUBuffers();
		mVertexUploadBackend = backend;
		forceFullVertexStreams(FULL_UPLOAD_REASON_FORCE);
	}
	public void setIndexUploadBackend(FastUIVertexUploadBackend backend)
	{
		if (mIndexUploadBackend == backend)
		{
			return;
		}
		FastUIVertexUploadBackend oldBackend = mIndexUploadBackend;
		disposeDirectGPUIndexBuffer();
		mIndexUploadBackend = backend;
		if (backend == FastUIVertexUploadBackend.DirectGPUBuffer)
		{
			mDirectGPUIndexSeedRequired = true;
			mDirectGPUIndexTransientRetryCount = 0;
			mDirectGPUIndexLastFailure = "RetryRequested";
		}
		else if (oldBackend == FastUIVertexUploadBackend.DirectGPUBuffer)
		{
			syncFullIndexCPUCopy();
		}
	}
	public void setMesh(Mesh mesh)
	{
		if (mMesh == mesh)
		{
			return;
		}
		releaseDirectGPUBuffers();
		mMesh = mesh;
		mDirectGPUIndexSeedRequired = mIndexUploadBackend == FastUIVertexUploadBackend.DirectGPUBuffer;
		mDirectGPUIndexTransientRetryCount = 0;
		forceFullVertexStreams(FULL_UPLOAD_REASON_FORCE);
	}
	// Unity Editor在PlayMode/Domain生命周期切换时可能保留FastGUI托管状态，但清空Mesh原生Buffer。
	// 这里只在Canvas OnEnable后的首个LateUpdate调用；Player编译时整段检测被移除，不增加正式运行期开销。
	public bool validateEditorGPUBufferState()
	{
#if UNITY_EDITOR
		if (mMesh == null || mGPUVertexCapacity <= 0)
		{
			return false;
		}
		if (mMesh.vertexBufferCount > 0 && mMesh.vertexCount >= mGPUVertexCapacity)
		{
			return false;
		}
		releaseDirectGPUBuffers();
		mGPUVertexCapacity = 0;
		mGPUIndexCapacity = 0;
		mGPUIndexFormatInitialized = false;
		mGPUIndexFormat = IndexFormat.UInt16;
		mGPUIndexFormatUpgradeCount = 0;
		mVertexLayoutDirty = true;
		forceFullVertexStreams(FULL_UPLOAD_REASON_FORCE);
		return true;
#else
		return false;
#endif
	}
	// Canvas一旦进入TMP顶点布局后保持到Renderer销毁。
	// IMAGE->TMP提升时需要把已有普通UV补到TMP Stream；若之后再降级并二次提升，
	// copyBaseUVToTMPData会把已存在文字的SDF Scale/Character Mapping覆盖成普通图片默认值。
	// 图片Shader只读取TexCoord0.xy，不受额外TMP Stream影响，因此这里使用单向提升换取稳定正确性。
	public void setTMPVertexLayoutEnabled(bool enabled)
	{
		if (!enabled || mTMPVertexLayoutEnabled)
		{
			return;
		}
		mTMPVertexLayoutEnabled = true;
		mVertexLayoutDirty = true;
		ensureTMPVertexCapacity(Mathf.Max(mPositionDataCount, Mathf.Max(mVertexSpan, 4)));
		copyBaseUVToTMPData();
		forceFullVertexStreams(FULL_UPLOAD_REASON_FORCE);
	}
	public void dispose()
	{
		releaseDirectGPUBuffers();
		mGeometryRanges.Dispose();
		mFreeVertexRanges.Dispose();
		mFreeSlots.Dispose();
		mDirtyPositionRanges.Dispose();
		mDirtyColorRanges.Dispose();
		mDirtyUVRanges.Dispose();
		mMergedRanges.Dispose();
		if (mPositionECS != null)
		{
			mPositionECS.Dispose();
			mPositionECS = null;
		}
		if (mColorECS != null)
		{
			mColorECS.Dispose();
			mColorECS = null;
		}
		if (mUVECS != null)
		{
			mUVECS.Dispose();
			mUVECS = null;
		}
		if (mTMPUV0ECS != null)
		{
			mTMPUV0ECS.Dispose();
			mTMPUV0ECS = null;
		}
		if (mTMPUV2ECS != null)
		{
			mTMPUV2ECS.Dispose();
			mTMPUV2ECS = null;
		}
		if (mIndexECS != null)
		{
			mIndexECS.Dispose();
			mIndexECS = null;
		}
		mIndex16Staging = null;
		mMesh = null;
	}
	// VertexSlot保持稳定，回收后的Slot可以复用，但不会因为RenderOrder变化重新编号。
	public int allocateVertexSlot()
	{
		int slot;
		if (mFreeSlots.Count > 0)
		{
			int lastIndex = mFreeSlots.Count - 1;
			slot = mFreeSlots[lastIndex];
			mFreeSlots.RemoveAt(lastIndex);
		}
		else
		{
			slot = mNextSlot++;
		}
		ensureGeometrySlotRecord(slot);
		++mAllocatedSlotCount;
		return slot;
	}

	public void releaseVertexSlot(int slot)
	{
		if (slot < 0 || slot >= mNextSlot)
		{
			return;
		}
		releaseGeometryRange(slot);
		mFreeSlots.Add(slot);
		mAllocatedSlotCount = Mathf.Max(0, mAllocatedSlotCount - 1);
	}

	public void markPositionSlotDirty(int slot)
	{
		addSlotVertexRange(mDirtyPositionRanges, slot);
	}

	public void markColorSlotDirty(int slot)
	{
		addSlotVertexRange(mDirtyColorRanges, slot);
	}

	public void markUVSlotDirty(int slot)
	{
		addSlotVertexRange(mDirtyUVRanges, slot);
	}

	public void markPositionSlotRangeDirty(int startSlot, int slotCount)
	{
		int endSlot = Mathf.Min(startSlot + slotCount, mGeometryRanges.Count);
		for (int slot = Mathf.Max(startSlot, 0); slot < endSlot; ++slot)
		{
			addSlotVertexRange(mDirtyPositionRanges, slot);
		}
	}
	// Bulk PositionDelta 已经知道一整块顶点区域都会在本帧提交时保持CPU数据有效，直接记录物理Vertex Range，避免先拆成逐Slot DirtyRange再排序合并。
	public void markPositionVertexRangeDirty(int startVertex, int vertexCount)
	{
		if (vertexCount <= 0 || startVertex < 0)
		{
			return;
		}
		int endVertex = Mathf.Min(startVertex + vertexCount, mVertexSpan);
		if (endVertex <= startVertex)
		{
			return;
		}
		mDirtyPositionRanges.Add(new FastUIRangeData(startVertex, endVertex));
	}

	// 把Builder中的完整几何写入当前Slot。返回值用于上层判断是否需要重建Index布局。
	public FastUIGeometryUpdateResult rebuildGeometrySlot(int slot, FastUIGeometryBuilder builder, Color32 color)
	{
		int vertexCount = builder != null ? builder.getVertexCount() : 0;
		FastUIGeometryUpdateResult result = ensureGeometryRange(slot, vertexCount);
		if (vertexCount <= 0)
		{
			return result;
		}
		int vertexStart = getGeometryVertexStart(slot);
		Vector3[] sourcePositions = builder.getPositions();
		Vector2[] sourceUVs = builder.getUVs();
		Vector4[] sourceTMPUV0s = builder.getTMPUV0s();
		Vector2[] sourceTMPUV2s = builder.getTMPUV2s();
		Color32[] sourceColors = builder.getColors();
		bool hasVertexColors = builder.hasVertexColors();
		bool hasTMPVertexData = builder.hasTMPVertexData();
		if (hasTMPVertexData && !mTMPVertexLayoutEnabled)
		{
			setTMPVertexLayoutEnabled(true);
		}
		var positionColumn = mPositionECS.getPositionColumn();
		var colorColumn = mColorECS.getColorColumn();
		var uvColumn = mUVECS.getUVColumn();
		if (mTMPVertexLayoutEnabled)
		{
			var tmpUV0Column = mTMPUV0ECS.getUVColumn();
			var tmpUV2Column = mTMPUV2ECS.getUVColumn();
			for (int i = 0; i < vertexCount; ++i)
			{
				int target = vertexStart + i;
				positionColumn[target] = sourcePositions[i];
				colorColumn[target] = hasVertexColors ? multiplyColor(color, sourceColors[i]) : color;
				Vector2 uv = sourceUVs[i];
				uvColumn[target] = uv;
				tmpUV0Column[target] = hasTMPVertexData ? sourceTMPUV0s[i] : new Vector4(uv.x, uv.y, 0.0f, 1.0f);
				tmpUV2Column[target] = hasTMPVertexData ? sourceTMPUV2s[i] : default;
			}
		}
		else
		{
			for (int i = 0; i < vertexCount; ++i)
			{
				int target = vertexStart + i;
				positionColumn[target] = sourcePositions[i];
				colorColumn[target] = hasVertexColors ? multiplyColor(color, sourceColors[i]) : color;
				uvColumn[target] = sourceUVs[i];
			}
		}
		return result;
	}

	// 小批量Text使用直接路径，Glyph的Scale/Padding/UV已在Layout阶段预计算。
	public FastUIGeometryUpdateResult rebuildSimpleTMPTextSlot(int slot, FastUITextSimpleGlyphData_ECSList glyphData, int glyphStart, int glyphCount,
		float lineStartX, float baseline, bool translationOnly, Vector3 translation, Matrix4x4 geometryMatrix, Color32 color)
	{
		int safeGlyphCount = Mathf.Max(glyphCount, 0);
		int vertexCount = safeGlyphCount * 4;
		FastUIGeometryUpdateResult result = ensureGeometryRange(slot, vertexCount);
		if (vertexCount <= 0 || glyphData == null)
		{
			return result;
		}
		if (!mTMPVertexLayoutEnabled)
		{
			setTMPVertexLayoutEnabled(true);
		}
		int vertexStart = getGeometryVertexStart(slot);
		var positionColumn = mPositionECS.getPositionColumn();
		var colorColumn = mColorECS.getColorColumn();
		var uvColumn = mUVECS.getUVColumn();
		var tmpUV0Column = mTMPUV0ECS.getUVColumn();
		var tmpUV2Column = mTMPUV2ECS.getUVColumn();
		var penXColumn = glyphData.getPenXColumn();
		var leftOffsetColumn = glyphData.getLeftOffsetColumn();
		var topOffsetColumn = glyphData.getTopOffsetColumn();
		var rightOffsetColumn = glyphData.getRightOffsetColumn();
		var bottomOffsetColumn = glyphData.getBottomOffsetColumn();
		var uvLeftColumn = glyphData.getUVLeftColumn();
		var uvBottomColumn = glyphData.getUVBottomColumn();
		var uvRightColumn = glyphData.getUVRightColumn();
		var uvTopColumn = glyphData.getUVTopColumn();
		var sdfScaleColumn = glyphData.getSDFScaleColumn();
		for (int i = 0; i < safeGlyphCount; ++i)
		{
			int source = glyphStart + i;
			float penX = lineStartX + penXColumn[source];
			float left = penX + leftOffsetColumn[source];
			float top = baseline + topOffsetColumn[source];
			float right = penX + rightOffsetColumn[source];
			float bottom = baseline + bottomOffsetColumn[source];
			Vector3 bottomLeft;
			Vector3 topLeft;
			Vector3 topRight;
			Vector3 bottomRight;
			if (translationOnly)
			{
				bottomLeft = new Vector3(left + translation.x, bottom + translation.y, translation.z);
				topLeft = new Vector3(left + translation.x, top + translation.y, translation.z);
				topRight = new Vector3(right + translation.x, top + translation.y, translation.z);
				bottomRight = new Vector3(right + translation.x, bottom + translation.y, translation.z);
			}
			else
			{
				bottomLeft = geometryMatrix.MultiplyPoint3x4(new Vector3(left, bottom, 0.0f));
				topLeft = geometryMatrix.MultiplyPoint3x4(new Vector3(left, top, 0.0f));
				topRight = geometryMatrix.MultiplyPoint3x4(new Vector3(right, top, 0.0f));
				bottomRight = geometryMatrix.MultiplyPoint3x4(new Vector3(right, bottom, 0.0f));
			}
			float uvLeft = uvLeftColumn[source];
			float uvBottom = uvBottomColumn[source];
			float uvRight = uvRightColumn[source];
			float uvTop = uvTopColumn[source];
			float sdfScale = sdfScaleColumn[source];
			int target = vertexStart + i * 4;
			positionColumn[target + 0] = bottomLeft;
			positionColumn[target + 1] = topLeft;
			positionColumn[target + 2] = topRight;
			positionColumn[target + 3] = bottomRight;
			colorColumn[target + 0] = color;
			colorColumn[target + 1] = color;
			colorColumn[target + 2] = color;
			colorColumn[target + 3] = color;
			uvColumn[target + 0] = new Vector2(uvLeft, uvBottom);
			uvColumn[target + 1] = new Vector2(uvLeft, uvTop);
			uvColumn[target + 2] = new Vector2(uvRight, uvTop);
			uvColumn[target + 3] = new Vector2(uvRight, uvBottom);
			tmpUV0Column[target + 0] = new Vector4(uvLeft, uvBottom, 0.0f, sdfScale);
			tmpUV0Column[target + 1] = new Vector4(uvLeft, uvTop, 0.0f, sdfScale);
			tmpUV0Column[target + 2] = new Vector4(uvRight, uvTop, 0.0f, sdfScale);
			tmpUV0Column[target + 3] = new Vector4(uvRight, uvBottom, 0.0f, sdfScale);
			tmpUV2Column[target + 0] = new Vector2(0.0f, 0.0f);
			tmpUV2Column[target + 1] = new Vector2(0.0f, 1.0f);
			tmpUV2Column[target + 2] = new Vector2(1.0f, 1.0f);
			tmpUV2Column[target + 3] = new Vector2(1.0f, 0.0f);
		}
		return result;
	}
	public FastUIGeometryUpdateResult prepareSimpleTMPTextSlot(int slot, int glyphCount)
	{
		return ensureGeometryRange(slot, Mathf.Max(glyphCount, 0) * 4);
	}
	// Work ECS只保存Glyph Range引用；Glyph直接来自Canvas Persistent Glyph ECS。
	// 不再存在Per-Text Glyph -> 临时Canvas Glyph的每帧搬运。
	public void rebuildSimpleTMPTextBatch(FastUITextBatchWorkData_ECSList workECS, FastUITextSimpleGlyphData_ECSList glyphECS, int workCount)
	{
		if (workECS == null || glyphECS == null || workCount <= 0)
		{
			return;
		}
		if (!mTMPVertexLayoutEnabled)
		{
			setTMPVertexLayoutEnabled(true);
		}
		var slotColumn = workECS.getSlotColumn();
		var vertexStartColumn = workECS.getVertexStartColumn();
		var glyphStartColumn = workECS.getGlyphStartColumn();
		var glyphCountColumn = workECS.getGlyphCountColumn();
		var m00Column = workECS.getM00Column();
		var m01Column = workECS.getM01Column();
		var m03Column = workECS.getM03Column();
		var m10Column = workECS.getM10Column();
		var m11Column = workECS.getM11Column();
		var m13Column = workECS.getM13Column();
		var m20Column = workECS.getM20Column();
		var m21Column = workECS.getM21Column();
		var m23Column = workECS.getM23Column();
		var workColorColumn = workECS.getColorColumn();
		var writeUVColumn = workECS.getWriteUVColumn();
		var writeColorColumn = workECS.getWriteColorColumn();
		var penXColumn = glyphECS.getPenXColumn();
		var leftOffsetColumn = glyphECS.getLeftOffsetColumn();
		var topOffsetColumn = glyphECS.getTopOffsetColumn();
		var rightOffsetColumn = glyphECS.getRightOffsetColumn();
		var bottomOffsetColumn = glyphECS.getBottomOffsetColumn();
		var uvLeftColumn = glyphECS.getUVLeftColumn();
		var uvBottomColumn = glyphECS.getUVBottomColumn();
		var uvRightColumn = glyphECS.getUVRightColumn();
		var uvTopColumn = glyphECS.getUVTopColumn();
		var sdfScaleColumn = glyphECS.getSDFScaleColumn();
		var positionColumn = mPositionECS.getPositionColumn();
		var colorColumn = mColorECS.getColorColumn();
		var uvColumn = mUVECS.getUVColumn();
		var tmpUV0Column = mTMPUV0ECS.getUVColumn();
		var tmpUV2Column = mTMPUV2ECS.getUVColumn();
		int safeWorkCount = Mathf.Min(workCount, workECS.Count);
		for (int workIndex = 0; workIndex < safeWorkCount; ++workIndex)
		{
			int slot = slotColumn[workIndex];
			int vertexStart = vertexStartColumn[workIndex];
			int glyphStart = glyphStartColumn[workIndex];
			int glyphCount = glyphCountColumn[workIndex];
			float m00 = m00Column[workIndex];
			float m01 = m01Column[workIndex];
			float m03 = m03Column[workIndex];
			float m10 = m10Column[workIndex];
			float m11 = m11Column[workIndex];
			float m13 = m13Column[workIndex];
			float m20 = m20Column[workIndex];
			float m21 = m21Column[workIndex];
			float m23 = m23Column[workIndex];
			Color32 color = workColorColumn[workIndex];
			bool writeUV = writeUVColumn[workIndex] != 0;
			bool writeColor = writeColorColumn[workIndex] != 0;
			for (int glyphIndex = 0; glyphIndex < glyphCount; ++glyphIndex)
			{
				int source = glyphStart + glyphIndex;
				int target = vertexStart + glyphIndex * 4;
				float penX = penXColumn[source];
				float left = penX + leftOffsetColumn[source];
				float top = topOffsetColumn[source];
				float right = penX + rightOffsetColumn[source];
				float bottom = bottomOffsetColumn[source];
				float xLeft0 = left * m00;
				float xRight0 = right * m00;
				float yBottom0 = bottom * m01;
				float yTop0 = top * m01;
				float xLeft1 = left * m10;
				float xRight1 = right * m10;
				float yBottom1 = bottom * m11;
				float yTop1 = top * m11;
				float xLeft2 = left * m20;
				float xRight2 = right * m20;
				float yBottom2 = bottom * m21;
				float yTop2 = top * m21;
				positionColumn[target + 0] = new Vector3(xLeft0 + yBottom0 + m03, xLeft1 + yBottom1 + m13, xLeft2 + yBottom2 + m23);
				positionColumn[target + 1] = new Vector3(xLeft0 + yTop0 + m03, xLeft1 + yTop1 + m13, xLeft2 + yTop2 + m23);
				positionColumn[target + 2] = new Vector3(xRight0 + yTop0 + m03, xRight1 + yTop1 + m13, xRight2 + yTop2 + m23);
				positionColumn[target + 3] = new Vector3(xRight0 + yBottom0 + m03, xRight1 + yBottom1 + m13, xRight2 + yBottom2 + m23);
				if (writeColor)
				{
					colorColumn[target + 0] = color;
					colorColumn[target + 1] = color;
					colorColumn[target + 2] = color;
					colorColumn[target + 3] = color;
				}
				if (writeUV)
				{
					float uvLeft = uvLeftColumn[source];
					float uvBottom = uvBottomColumn[source];
					float uvRight = uvRightColumn[source];
					float uvTop = uvTopColumn[source];
					float sdfScale = sdfScaleColumn[source];
					uvColumn[target + 0] = new Vector2(uvLeft, uvBottom);
					uvColumn[target + 1] = new Vector2(uvLeft, uvTop);
					uvColumn[target + 2] = new Vector2(uvRight, uvTop);
					uvColumn[target + 3] = new Vector2(uvRight, uvBottom);
					tmpUV0Column[target + 0] = new Vector4(uvLeft, uvBottom, 0.0f, sdfScale);
					tmpUV0Column[target + 1] = new Vector4(uvLeft, uvTop, 0.0f, sdfScale);
					tmpUV0Column[target + 2] = new Vector4(uvRight, uvTop, 0.0f, sdfScale);
					tmpUV0Column[target + 3] = new Vector4(uvRight, uvBottom, 0.0f, sdfScale);
					tmpUV2Column[target + 0] = new Vector2(0.0f, 0.0f);
					tmpUV2Column[target + 1] = new Vector2(0.0f, 1.0f);
					tmpUV2Column[target + 2] = new Vector2(1.0f, 1.0f);
					tmpUV2Column[target + 3] = new Vector2(1.0f, 0.0f);
				}
			}
			if (writeUV)
			{
				addSlotVertexRange(mDirtyUVRanges, slot);
			}
			if (writeColor)
			{
				addSlotVertexRange(mDirtyColorRanges, slot);
			}
		}
	}

	// SimpleQuad专用Position路径。首次创建时可直接从0顶点建立4顶点Range，避免先走GeometryBuilder再回写SOA。
	public FastUIGeometryUpdateResult rebuildSimpleQuadPositionSlot(int slot, Vector3 bottomLeft, Vector3 topLeft, Vector3 topRight, Vector3 bottomRight)
	{
		if (slot < 0)
		{
			return default;
		}
		ensureGeometrySlotRecord(slot);
		int currentVertexCount = getGeometryVertexCount(slot);
		if (currentVertexCount != 0 && currentVertexCount != 4)
		{
			return new FastUIGeometryUpdateResult(getGeometryVertexStart(slot), currentVertexCount, false, false, false);
		}
		FastUIGeometryUpdateResult result = ensureGeometryRange(slot, 4);
		int vertexStart = result.mVertexStart;
		var positionColumn = mPositionECS.getPositionColumn();
		positionColumn[vertexStart + 0] = bottomLeft;
		positionColumn[vertexStart + 1] = topLeft;
		positionColumn[vertexStart + 2] = topRight;
		positionColumn[vertexStart + 3] = bottomRight;
		return result;
	}
	// 兼容旧版单Quad调用入口。
	public void setPositionSlot(int slot, Vector3 bottomLeft, Vector3 topLeft, Vector3 topRight, Vector3 bottomRight)
	{
		rebuildSimpleQuadPositionSlot(slot, bottomLeft, topLeft, topRight, bottomRight);
	}
	public void setColorSlot(int slot, Color32 color)
	{
		int vertexStart = getGeometryVertexStart(slot);
		int vertexCount = getGeometryVertexCount(slot);
		if (vertexStart < 0 || vertexCount <= 0 || mColorECS == null)
		{
			return;
		}
		var colorColumn = mColorECS.getColorColumn();
		for (int i = 0; i < vertexCount; ++i)
		{
			colorColumn[vertexStart + i] = color;
		}
	}

	public void setUVSlot(int slot, Rect uvRect)
	{
		int vertexStart = getGeometryVertexStart(slot);
		int vertexCount = getGeometryVertexCount(slot);
		if (vertexStart < 0 || vertexCount != 4 || mUVECS == null)
		{
			return;
		}
		float left = uvRect.xMin;
		float bottom = uvRect.yMin;
		float right = uvRect.xMax;
		float top = uvRect.yMax;
		var uvColumn = mUVECS.getUVColumn();
		uvColumn[vertexStart + 0] = new Vector2(left, bottom);
		uvColumn[vertexStart + 1] = new Vector2(left, top);
		uvColumn[vertexStart + 2] = new Vector2(right, top);
		uvColumn[vertexStart + 3] = new Vector2(right, bottom);
		if (mTMPVertexLayoutEnabled)
		{
			var tmpUV0Column = mTMPUV0ECS.getUVColumn();
			var tmpUV2Column = mTMPUV2ECS.getUVColumn();
			tmpUV0Column[vertexStart + 0] = new Vector4(left, bottom, 0.0f, 1.0f);
			tmpUV0Column[vertexStart + 1] = new Vector4(left, top, 0.0f, 1.0f);
			tmpUV0Column[vertexStart + 2] = new Vector4(right, top, 0.0f, 1.0f);
			tmpUV0Column[vertexStart + 3] = new Vector4(right, bottom, 0.0f, 1.0f);
			tmpUV2Column[vertexStart + 0] = default;
			tmpUV2Column[vertexStart + 1] = default;
			tmpUV2Column[vertexStart + 2] = default;
			tmpUV2Column[vertexStart + 3] = default;
		}
	}

	public void offsetPositionSlotRange(int startSlot, int slotCount, Vector3 canvasDelta)
	{
		if (slotCount <= 0 || mPositionECS == null)
		{
			return;
		}
		int safeStart = Mathf.Max(startSlot, 0);
		int endSlot = Mathf.Min(startSlot + slotCount, mGeometryRanges.Count);
		int safeCount = endSlot - safeStart;
		if (safeCount <= 0)
		{
			return;
		}
		if (FastUIBurstPositionJobs.shouldUseOffset(safeCount))
		{
			FastUIBurstPositionJobs.applyOffsetSlotRange(mGeometryRanges, mPositionECS, safeStart, safeCount, canvasDelta);
			return;
		}
		var vertexStartColumn = mGeometryRanges.getVertexStartColumn();
		var vertexCountColumn = mGeometryRanges.getVertexCountColumn();
		var positionColumn = mPositionECS.getPositionColumn();
		for (int slot = safeStart; slot < endSlot; ++slot)
		{
			int vertexStart = vertexStartColumn[slot];
			int vertexCount = vertexCountColumn[slot];
			for (int i = 0; i < vertexCount; ++i)
			{
				positionColumn[vertexStart + i] += canvasDelta;
			}
		}
	}
	public int offsetPositionSlotRanges(FastUIRangeData_ECSList slotRanges, int rangeCount, Vector3 canvasDelta, out int dirtyVertexStart, out int dirtyVertexEnd)
	{
		dirtyVertexStart = int.MaxValue;
		dirtyVertexEnd = -1;
		if (slotRanges == null || rangeCount <= 0 || mPositionECS == null || canvasDelta == Vector3.zero)
		{
			return 0;
		}
		int count = Mathf.Min(rangeCount, slotRanges.Count);
		if (count <= 0)
		{
			return 0;
		}
		var rangeStarts = slotRanges.getStartColumn();
		var rangeEnds = slotRanges.getEndColumn();
		var vertexStarts = mGeometryRanges.getVertexStartColumn();
		var vertexCounts = mGeometryRanges.getVertexCountColumn();
		var positions = mPositionECS.getPositionColumn();
		int geometryCount = mGeometryRanges.Count;
		int changedVertexCount = 0;
		for (int rangeIndex = 0; rangeIndex < count; ++rangeIndex)
		{
			int startSlot = Mathf.Clamp(rangeStarts[rangeIndex], 0, geometryCount);
			int endSlot = Mathf.Clamp(rangeEnds[rangeIndex], startSlot, geometryCount);
			for (int slot = startSlot; slot < endSlot; ++slot)
			{
				int vertexStart = vertexStarts[slot];
				int vertexCount = vertexCounts[slot];
				if (vertexStart < 0 || vertexCount <= 0)
				{
					continue;
				}
				dirtyVertexStart = Mathf.Min(dirtyVertexStart, vertexStart);
				dirtyVertexEnd = Mathf.Max(dirtyVertexEnd, vertexStart + vertexCount);
				changedVertexCount += vertexCount;
				for (int vertex = 0; vertex < vertexCount; ++vertex)
				{
					positions[vertexStart + vertex] += canvasDelta;
				}
			}
		}
		return changedVertexCount;
	}

	// PackedQueue批量应用PositionDelta。小规模继续Direct Column，大规模使用EasyECS BurstView并行原地更新。
	public void applyPositionDeltaQueue(FastUIPositionDeltaData_ECSList deltaECS, int deltaCount)
	{
		if (deltaECS == null || deltaCount <= 0 || mPositionECS == null)
		{
			return;
		}
		int count = Mathf.Min(deltaCount, deltaECS.Count);
		if (count <= 0)
		{
			return;
		}
		using (APPLY_POSITION_DELTA_QUEUE_MARKER.Auto())
		{
			if (FastUIBurstPositionJobs.shouldUseDeltaQueue(count))
			{
				FastUIBurstPositionJobs.applyPositionDeltaQueue(deltaECS, mGeometryRanges, mPositionECS, count);
				return;
			}
			var slotColumn = deltaECS.getVertexSlotColumn();
			var deltaColumn = deltaECS.getDeltaColumn();
			var vertexStartColumn = mGeometryRanges.getVertexStartColumn();
			var vertexCountColumn = mGeometryRanges.getVertexCountColumn();
			var positionColumn = mPositionECS.getPositionColumn();
			for (int i = 0; i < count; ++i)
			{
				int slot = slotColumn[i];
				if ((uint)slot >= (uint)mGeometryRanges.Count)
				{
					continue;
				}
				int vertexStart = vertexStartColumn[slot];
				int vertexCount = vertexCountColumn[slot];
				Vector3 delta = deltaColumn[i];
				for (int vertex = 0; vertex < vertexCount; ++vertex)
				{
					positionColumn[vertexStart + vertex] += delta;
				}
			}
		}
	}

	public void transformPositionSlotRange(int startSlot, int slotCount, Matrix4x4 deltaMatrix)
	{
		if (slotCount <= 0 || mPositionECS == null)
		{
			return;
		}
		int safeStart = Mathf.Max(startSlot, 0);
		int endSlot = Mathf.Min(startSlot + slotCount, mGeometryRanges.Count);
		int safeCount = endSlot - safeStart;
		if (safeCount <= 0)
		{
			return;
		}
		if (FastUIBurstPositionJobs.shouldUseTransform(safeCount))
		{
			FastUIBurstPositionJobs.applyTransformSlotRange(mGeometryRanges, mPositionECS, safeStart, safeCount, deltaMatrix);
			return;
		}
		var vertexStartColumn = mGeometryRanges.getVertexStartColumn();
		var vertexCountColumn = mGeometryRanges.getVertexCountColumn();
		var positionColumn = mPositionECS.getPositionColumn();
		float m00 = deltaMatrix.m00;
		float m01 = deltaMatrix.m01;
		float m02 = deltaMatrix.m02;
		float m03 = deltaMatrix.m03;
		float m10 = deltaMatrix.m10;
		float m11 = deltaMatrix.m11;
		float m12 = deltaMatrix.m12;
		float m13 = deltaMatrix.m13;
		float m20 = deltaMatrix.m20;
		float m21 = deltaMatrix.m21;
		float m22 = deltaMatrix.m22;
		float m23 = deltaMatrix.m23;
		for (int slot = safeStart; slot < endSlot; ++slot)
		{
			int vertexStart = vertexStartColumn[slot];
			int vertexCount = vertexCountColumn[slot];
			for (int vertex = 0; vertex < vertexCount; ++vertex)
			{
				int positionIndex = vertexStart + vertex;
				Vector3 position = positionColumn[positionIndex];
				float x = position.x;
				float y = position.y;
				float z = position.z;
				positionColumn[positionIndex] = new Vector3(m00 * x + m01 * y + m02 * z + m03, m10 * x + m11 * y + m12 * z + m13, m20 * x + m21 * y + m22 * z + m23);
			}
		}
	}

	// 结构容量发生变化时统一调整CPU/GPU Buffer。Direct Column只能在结构变化完成后重新获取。
	public void syncVertexBufferCapacity(ref FastUIFrameStats stats)
	{
		int requiredVertexCapacity = Mathf.NextPowerOfTwo(Mathf.Max(mVertexSpan, 4));
		bool capacityChanged = requiredVertexCapacity > mGPUVertexCapacity;
		if (!capacityChanged && !mVertexLayoutDirty)
		{
			return;
		}
		if (capacityChanged)
		{
			mGPUVertexCapacity = requiredVertexCapacity;
		}
		releaseDirectGPUBuffers();
		if (mTMPVertexLayoutEnabled)
		{
			ensureTMPVertexCapacity(Mathf.Max(mPositionDataCount, mGPUVertexCapacity));
			mMesh.SetVertexBufferParams(mGPUVertexCapacity, FastUIVertex.TMP_VERTEX_LAYOUT);
		}
		else
		{
			mMesh.SetVertexBufferParams(mGPUVertexCapacity, FastUIVertex.IMAGE_VERTEX_LAYOUT);
		}
		mMesh.bounds = FastUIMeshUtility.HUGE_BOUNDS;
		forceFullVertexStreams(capacityChanged ? FULL_UPLOAD_REASON_BUFFER_RESIZE : FULL_UPLOAD_REASON_FORCE);
		mVertexLayoutDirty = false;
		if (capacityChanged)
		{
			stats.mVertexBufferResized = true;
		}
	}

	// 仅上传本帧实际Dirty的Position/Color/UV顶点区间，未变化Stream不会产生Mesh API调用。
	// DirectGPUBuffer会持续缓存GraphicsBuffer wrapper；只有已知会重建Mesh GPU Buffer的操作才主动失效缓存。
	public void uploadDirtyVertexStreams(ref FastUIFrameStats stats)
	{
		uploadPositionStream(ref stats);
		uploadColorStream(ref stats);
		uploadUVStream(ref stats);
		if (mDirectGPUVertexFallbackSyncPending)
		{
			syncFullVertexCPUCopyAfterDirectFallback(ref stats);
			mDirectGPUVertexFallbackSyncPending = false;
		}
	}

	public void clearDirtyVertexRanges()
	{
		mDirtyPositionRanges.Clear();
		mDirtyColorRanges.Clear();
		mDirtyUVRanges.Clear();
		mMergedRanges.Clear();
	}

	private void uploadPositionStream(ref FastUIFrameStats stats)
	{
		int dirtyCount = mDirtyPositionRanges.Count;
		int mergedCount = buildMergedRanges(mDirtyPositionRanges, POSITION_BYTES_PER_VERTEX, 1, ref stats, out int mergedVertexCount, out int gapMergeCount, out int gapExtraVertexCount);
		stats.mPositionDirtyRangeCount += dirtyCount;
		stats.mPositionMergedUploadRangeCount += mergedCount;
		stats.mPositionMergedVertexCount += mergedVertexCount;
		stats.mPositionGapMergeCount += gapMergeCount;
		stats.mPositionGapExtraVertexCount += gapExtraVertexCount;
		FastUIDirtyUploadChoice choice = chooseDirtyUploadChoice(mForceFullPositionUpload, mergedCount, mergedVertexCount, POSITION_BYTES_PER_VERTEX, 1);
		if (choice == FastUIDirtyUploadChoice.None)
		{
			return;
		}
		if (!FastUIPositionData_ECSList.IsUnsafeBackend)
		{
			Debug.LogError("[FastUI] Position直接上传要求EasyECS Unsafe Backend,当前:" + FastUIPositionData_ECSList.BackendName + ",Reason:" + FastUIPositionData_ECSList.BackendReason);
			mForceFullPositionUpload = false;
			mForceFullPositionReason = FULL_UPLOAD_REASON_NONE;
			mDirtyPositionRanges.Clear();
			return;
		}
		long startTick = System.Diagnostics.Stopwatch.GetTimestamp();
		using (UPLOAD_POSITION_MARKER.Auto())
		{
			if (choice == FastUIDirtyUploadChoice.Full)
			{
				int vertexCount = mVertexSpan;
				if (vertexCount > 0)
				{
					uploadPositionRangeDirect(0, vertexCount, ref stats);
					++stats.mPositionUploadCallCount;
					stats.mUploadedPositionCount += vertexCount;
					++stats.mFullUploadCount;
					if (mDirtyUploadMode == FastUIDirtyUploadMode.AdaptiveCost && !mForceFullPositionUpload)
					{
						++stats.mPositionAdaptiveFullCount;
						++stats.mPositionFullUploadCount;
					}
					else
					{
						recordPositionFullUpload(mForceFullPositionUpload, mForceFullPositionReason, ref stats);
					}
				}
			}
			else if (choice == FastUIDirtyUploadChoice.Envelope)
			{
				getMergedEnvelope(mergedCount, out int startVertex, out int vertexCount);
				if (vertexCount > 0)
				{
					uploadPositionRangeDirect(startVertex, vertexCount, ref stats);
					++stats.mPositionUploadCallCount;
					stats.mUploadedPositionCount += vertexCount;
				}
				++stats.mPositionAdaptiveEnvelopeCount;
			}
			else
			{
				var rangeStarts = mMergedRanges.getStartColumn();
				var rangeEnds = mMergedRanges.getEndColumn();
				for (int i = 0; i < mergedCount; ++i)
				{
					int startVertex = rangeStarts[i];
					int vertexCount = rangeEnds[i] - startVertex;
					if (vertexCount <= 0)
					{
						continue;
					}
					uploadPositionRangeDirect(startVertex, vertexCount, ref stats);
					++stats.mPositionUploadCallCount;
					stats.mUploadedPositionCount += vertexCount;
				}
				if (mDirtyUploadMode == FastUIDirtyUploadMode.AdaptiveCost)
				{
					++stats.mPositionAdaptivePartialCount;
				}
			}
		}
		double cost = (System.Diagnostics.Stopwatch.GetTimestamp() - startTick) * TICK_TO_MS;
		stats.mPositionUploadCPUTimeMS += cost;
		stats.mUploadCPUTimeMS += cost;
		mForceFullPositionUpload = false;
		mForceFullPositionReason = FULL_UPLOAD_REASON_NONE;
		mDirtyPositionRanges.Clear();
	}
	private void uploadPositionRangeDirect(int startVertex, int vertexCount, ref FastUIFrameStats stats)
	{
		if (vertexCount <= 0 || mPositionECS == null || startVertex < 0 || startVertex + vertexCount > mPositionDataCount)
		{
			return;
		}
		var positionColumn = mPositionECS.getPositionColumn();
		ref Vector3 firstPosition = ref positionColumn[startVertex];
		NativeArray<Vector3> positionView = FastUINativeArrayBridge.createView(ref firstPosition, vertexCount);
		uploadVertexStreamData(positionView, startVertex, vertexCount, FastUIVertex.POSITION_STREAM, ref stats);
	}
	private void uploadColorStream(ref FastUIFrameStats stats)
	{
		int dirtyCount = mDirtyColorRanges.Count;
		int mergedCount = buildMergedRanges(mDirtyColorRanges, COLOR_BYTES_PER_VERTEX, 1, ref stats, out int mergedVertexCount, out int gapMergeCount, out int gapExtraVertexCount);
		stats.mColorDirtyRangeCount += dirtyCount;
		stats.mColorMergedUploadRangeCount += mergedCount;
		stats.mColorMergedVertexCount += mergedVertexCount;
		stats.mColorGapMergeCount += gapMergeCount;
		stats.mColorGapExtraVertexCount += gapExtraVertexCount;
		FastUIDirtyUploadChoice choice = chooseDirtyUploadChoice(mForceFullColorUpload, mergedCount, mergedVertexCount, COLOR_BYTES_PER_VERTEX, 1);
		if (choice == FastUIDirtyUploadChoice.None)
		{
			return;
		}
		long startTick = System.Diagnostics.Stopwatch.GetTimestamp();
		using (UPLOAD_COLOR_MARKER.Auto())
		{
			if (choice == FastUIDirtyUploadChoice.Full)
			{
				uploadColorRangeDirect(0, mVertexSpan, ref stats);
				++stats.mColorUploadCallCount;
				stats.mUploadedColorCount += mVertexSpan;
				++stats.mFullUploadCount;
				if (mDirtyUploadMode == FastUIDirtyUploadMode.AdaptiveCost && !mForceFullColorUpload)
				{
					++stats.mColorAdaptiveFullCount;
					++stats.mColorFullUploadCount;
				}
				else
				{
					recordColorFullUpload(mForceFullColorUpload, mForceFullColorReason, ref stats);
				}
			}
			else if (choice == FastUIDirtyUploadChoice.Envelope)
			{
				getMergedEnvelope(mergedCount, out int startVertex, out int vertexCount);
				uploadColorRangeDirect(startVertex, vertexCount, ref stats);
				++stats.mColorUploadCallCount;
				stats.mUploadedColorCount += vertexCount;
				++stats.mColorAdaptiveEnvelopeCount;
			}
			else
			{
				var starts = mMergedRanges.getStartColumn();
				var ends = mMergedRanges.getEndColumn();
				for (int i = 0; i < mergedCount; ++i)
				{
					int startVertex = starts[i];
					int vertexCount = ends[i] - startVertex;
					if (vertexCount <= 0)
					{
						continue;
					}
					uploadColorRangeDirect(startVertex, vertexCount, ref stats);
					++stats.mColorUploadCallCount;
					stats.mUploadedColorCount += vertexCount;
				}
				if (mDirtyUploadMode == FastUIDirtyUploadMode.AdaptiveCost)
				{
					++stats.mColorAdaptivePartialCount;
				}
			}
		}
		double cost = (System.Diagnostics.Stopwatch.GetTimestamp() - startTick) * TICK_TO_MS;
		stats.mColorUploadCPUTimeMS += cost;
		stats.mUploadCPUTimeMS += cost;
		mForceFullColorUpload = false;
		mForceFullColorReason = FULL_UPLOAD_REASON_NONE;
		mDirtyColorRanges.Clear();
	}
	private void uploadUVStream(ref FastUIFrameStats stats)
	{
		int dirtyCount = mDirtyUVRanges.Count;
		int bytesPerVertex = mTMPVertexLayoutEnabled ? TMP_UV_BYTES_PER_VERTEX : IMAGE_UV_BYTES_PER_VERTEX;
		int callsPerRange = mTMPVertexLayoutEnabled ? 2 : 1;
		int mergedCount = buildMergedRanges(mDirtyUVRanges, bytesPerVertex, callsPerRange, ref stats, out int mergedVertexCount, out int gapMergeCount, out int gapExtraVertexCount);
		stats.mUVDirtyRangeCount += dirtyCount;
		stats.mUVMergedUploadRangeCount += mergedCount;
		stats.mUVMergedVertexCount += mergedVertexCount;
		stats.mUVGapMergeCount += gapMergeCount;
		stats.mUVGapExtraVertexCount += gapExtraVertexCount;
		FastUIDirtyUploadChoice choice = chooseDirtyUploadChoice(mForceFullUVUpload, mergedCount, mergedVertexCount, bytesPerVertex, callsPerRange);
		if (choice == FastUIDirtyUploadChoice.None)
		{
			return;
		}
		long startTick = System.Diagnostics.Stopwatch.GetTimestamp();
		using (UPLOAD_UV_MARKER.Auto())
		{
			if (choice == FastUIDirtyUploadChoice.Full)
			{
				uploadUVRangeDirect(0, mVertexSpan, ref stats);
				stats.mUVUploadCallCount += callsPerRange;
				stats.mUploadedUVCount += mVertexSpan;
				++stats.mFullUploadCount;
				if (mDirtyUploadMode == FastUIDirtyUploadMode.AdaptiveCost && !mForceFullUVUpload)
				{
					++stats.mUVAdaptiveFullCount;
					++stats.mUVFullUploadCount;
				}
				else
				{
					recordUVFullUpload(mForceFullUVUpload, mForceFullUVReason, ref stats);
				}
			}
			else if (choice == FastUIDirtyUploadChoice.Envelope)
			{
				getMergedEnvelope(mergedCount, out int startVertex, out int vertexCount);
				uploadUVRangeDirect(startVertex, vertexCount, ref stats);
				stats.mUVUploadCallCount += callsPerRange;
				stats.mUploadedUVCount += vertexCount;
				++stats.mUVAdaptiveEnvelopeCount;
			}
			else
			{
				var starts = mMergedRanges.getStartColumn();
				var ends = mMergedRanges.getEndColumn();
				for (int i = 0; i < mergedCount; ++i)
				{
					int startVertex = starts[i];
					int vertexCount = ends[i] - startVertex;
					if (vertexCount <= 0)
					{
						continue;
					}
					uploadUVRangeDirect(startVertex, vertexCount, ref stats);
					stats.mUVUploadCallCount += callsPerRange;
					stats.mUploadedUVCount += vertexCount;
				}
				if (mDirtyUploadMode == FastUIDirtyUploadMode.AdaptiveCost)
				{
					++stats.mUVAdaptivePartialCount;
				}
			}
		}
		double cost = (System.Diagnostics.Stopwatch.GetTimestamp() - startTick) * TICK_TO_MS;
		stats.mUVUploadCPUTimeMS += cost;
		stats.mUploadCPUTimeMS += cost;
		mForceFullUVUpload = false;
		mForceFullUVReason = FULL_UPLOAD_REASON_NONE;
		mDirtyUVRanges.Clear();
	}

	private void uploadColorRangeDirect(int startVertex, int vertexCount, ref FastUIFrameStats stats)
	{
		if (vertexCount <= 0 || mColorECS == null || startVertex < 0 || startVertex + vertexCount > mColorDataCount)
		{
			return;
		}
		var colorColumn = mColorECS.getColorColumn();
		ref Color32 first = ref colorColumn[startVertex];
		NativeArray<Color32> view = FastUINativeArrayBridge.createView(ref first, vertexCount);
		uploadVertexStreamData(view, startVertex, vertexCount, FastUIVertex.COLOR_STREAM, ref stats);
	}
	private void uploadUVRangeDirect(int startVertex, int vertexCount, ref FastUIFrameStats stats)
	{
		if (vertexCount <= 0 || startVertex < 0 || startVertex + vertexCount > mUVDataCount)
		{
			return;
		}
		if (mTMPVertexLayoutEnabled)
		{
			if (mTMPUV0ECS == null || mTMPUV2ECS == null)
			{
				return;
			}
			var uv0Column = mTMPUV0ECS.getUVColumn();
			var uv2Column = mTMPUV2ECS.getUVColumn();
			ref Vector4 firstUV0 = ref uv0Column[startVertex];
			NativeArray<Vector4> uv0View = FastUINativeArrayBridge.createView(ref firstUV0, vertexCount);
			uploadVertexStreamData(uv0View, startVertex, vertexCount, FastUIVertex.UV_STREAM, ref stats);
			ref Vector2 firstUV2 = ref uv2Column[startVertex];
			NativeArray<Vector2> uv2View = FastUINativeArrayBridge.createView(ref firstUV2, vertexCount);
			uploadVertexStreamData(uv2View, startVertex, vertexCount, FastUIVertex.TMP_UV2_STREAM, ref stats);
			return;
		}
		if (mUVECS == null)
		{
			return;
		}
		var uvColumn = mUVECS.getUVColumn();
		ref Vector2 first = ref uvColumn[startVertex];
		NativeArray<Vector2> view = FastUINativeArrayBridge.createView(ref first, vertexCount);
		uploadVertexStreamData(view, startVertex, vertexCount, FastUIVertex.UV_STREAM, ref stats);
	}




	private void uploadVertexStreamData<T>(NativeArray<T> view, int startVertex, int vertexCount, int stream, ref FastUIFrameStats stats) where T : struct
	{
		if (mVertexUploadBackend == FastUIVertexUploadBackend.DirectGPUBuffer)
		{
			try
			{
				GraphicsBuffer buffer = getDirectGPUVertexBuffer(stream, ref stats);
				if (buffer != null && buffer.IsValid())
				{
					buffer.SetData(view, 0, startVertex, vertexCount);
					++stats.mDirectGPUVertexUploadCallCount;
					return;
				}
			}
			catch (System.Exception)
			{
				releaseDirectGPUVertexBuffers();
			}
			++stats.mDirectGPUBufferFallbackCount;
		}
		mMesh.SetVertexBufferData(
			view,
			0,
			startVertex,
			vertexCount,
			stream,
			MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers
		);
		++stats.mMeshVertexUploadCallCount;
		if (mVertexUploadBackend == FastUIVertexUploadBackend.DirectGPUBuffer)
		{
			// Direct Vertex在当前平台/当前Mesh不可用时稳定降级到MeshCPUCopy。
			// 不按场景、顶点数量或Dirty规模反复切换；本帧结束前完整同步一次CPU Mesh副本，确保此前Direct写入不会留下分叉状态。
			releaseDirectGPUVertexBuffers();
			mVertexUploadBackend = FastUIVertexUploadBackend.MeshCPUCopy;
			mDirectGPUVertexFallbackSyncPending = true;
		}
	}
	private void syncFullVertexCPUCopyAfterDirectFallback(ref FastUIFrameStats stats)
	{
		int vertexCount = mVertexSpan;
		if (vertexCount <= 0)
		{
			return;
		}
		uploadPositionRangeDirect(0, vertexCount, ref stats);
		++stats.mPositionUploadCallCount;
		stats.mUploadedPositionCount += vertexCount;
		uploadColorRangeDirect(0, vertexCount, ref stats);
		++stats.mColorUploadCallCount;
		stats.mUploadedColorCount += vertexCount;
		uploadUVRangeDirect(0, vertexCount, ref stats);
		stats.mUVUploadCallCount += mTMPVertexLayoutEnabled ? 2 : 1;
		stats.mUploadedUVCount += vertexCount;
	}
	private GraphicsBuffer getDirectGPUVertexBuffer(int stream, ref FastUIFrameStats stats)
	{
		GraphicsBuffer buffer = getCachedDirectGPUVertexBuffer(stream);
		if (buffer != null && buffer.IsValid())
		{
			++stats.mDirectGPUBufferCacheHitCount;
			return buffer;
		}
		disposeDirectGPUVertexBuffer(stream);
		if (mMesh == null || stream < 0 || stream >= mMesh.vertexBufferCount)
		{
			return null;
		}
		buffer = mMesh.GetVertexBuffer(stream);
		setCachedDirectGPUVertexBuffer(stream, buffer);
		++stats.mDirectGPUBufferAcquireCount;
		return buffer;
	}
	private GraphicsBuffer getCachedDirectGPUVertexBuffer(int stream)
	{
		if (stream == FastUIVertex.POSITION_STREAM)
		{
			return mPositionGPUBuffer;
		}
		if (stream == FastUIVertex.COLOR_STREAM)
		{
			return mColorGPUBuffer;
		}
		if (stream == FastUIVertex.UV_STREAM)
		{
			return mUV0GPUBuffer;
		}
		if (stream == FastUIVertex.TMP_UV2_STREAM)
		{
			return mUV2GPUBuffer;
		}
		return null;
	}
	private void setCachedDirectGPUVertexBuffer(int stream, GraphicsBuffer buffer)
	{
		if (stream == FastUIVertex.POSITION_STREAM)
		{
			mPositionGPUBuffer = buffer;
		}
		else if (stream == FastUIVertex.COLOR_STREAM)
		{
			mColorGPUBuffer = buffer;
		}
		else if (stream == FastUIVertex.UV_STREAM)
		{
			mUV0GPUBuffer = buffer;
		}
		else if (stream == FastUIVertex.TMP_UV2_STREAM)
		{
			mUV2GPUBuffer = buffer;
		}
	}
	private void disposeDirectGPUVertexBuffer(int stream)
	{
		GraphicsBuffer buffer = getCachedDirectGPUVertexBuffer(stream);
		if (buffer != null)
		{
			buffer.Dispose();
		}
		setCachedDirectGPUVertexBuffer(stream, null);
	}
	private GraphicsBuffer getDirectGPUIndexBuffer(ref FastUIFrameStats stats)
	{
		if (mIndexGPUBuffer != null && mIndexGPUBuffer.IsValid())
		{
			++stats.mDirectGPUIndexBufferCacheHitCount;
			captureDirectGPUIndexBufferState(mIndexGPUBuffer);
			return mIndexGPUBuffer;
		}
		disposeDirectGPUIndexBuffer();
		if (mMesh == null || mGPUIndexCapacity <= 0)
		{
			return null;
		}
		mIndexGPUBuffer = mMesh.GetIndexBuffer();
		++stats.mDirectGPUIndexBufferAcquireCount;
		captureDirectGPUIndexBufferState(mIndexGPUBuffer);
		return mIndexGPUBuffer;
	}
	private void captureDirectGPUIndexBufferState(GraphicsBuffer buffer)
	{
		if (buffer == null)
		{
			mDirectGPUIndexBufferCount = 0;
			mDirectGPUIndexBufferStride = 0;
			mDirectGPUIndexBufferTarget = default;
			mDirectGPUIndexBufferUsageFlags = default;
			return;
		}
		mDirectGPUIndexBufferCount = buffer.count;
		mDirectGPUIndexBufferStride = buffer.stride;
		mDirectGPUIndexBufferTarget = buffer.target;
		mDirectGPUIndexBufferUsageFlags = buffer.usageFlags;
	}
	private void disposeDirectGPUIndexBuffer()
	{
		if (mIndexGPUBuffer != null)
		{
			mIndexGPUBuffer.Dispose();
			mIndexGPUBuffer = null;
		}
		captureDirectGPUIndexBufferState(null);
	}
	private void releaseDirectGPUVertexBuffers()
	{
		disposeDirectGPUVertexBuffer(FastUIVertex.POSITION_STREAM);
		disposeDirectGPUVertexBuffer(FastUIVertex.COLOR_STREAM);
		disposeDirectGPUVertexBuffer(FastUIVertex.UV_STREAM);
		disposeDirectGPUVertexBuffer(FastUIVertex.TMP_UV2_STREAM);
	}
	private void releaseDirectGPUBuffers()
	{
		releaseDirectGPUVertexBuffers();
		disposeDirectGPUIndexBuffer();
	}
	private bool seedDirectGPUIndexBuffer(int requiredCount, ref FastUIFrameStats stats)
	{
		disposeDirectGPUIndexBuffer();
		if (!syncFullIndexCPUCopy(requiredCount))
		{
			if (mGPUIndexFormatInitialized && mGPUIndexFormat == IndexFormat.UInt16)
			{
				upgradeGPUIndexFormatToUInt32(ref stats);
				if (!syncFullIndexCPUCopy(requiredCount))
				{
					return false;
				}
			}
			else
			{
				return false;
			}
		}
		++stats.mMeshIndexUploadCallCount;
		++mDirectGPUIndexSeedUploadCount;
		mDirectGPUIndexSeedRequired = false;
		mDirectGPUIndexTransientRetryCount = 0;
		mDirectGPUIndexLastWriteMode = mGPUIndexFormat == IndexFormat.UInt16 ? "SeedCPU16" : "SeedCPU32";
		mDirectGPUIndexLastFailure = "None";
		return true;
	}
	private bool tryDirectGPUIndexSetData(GraphicsBuffer buffer, NativeArray<int> view, int destinationStart, int indexCount, out System.Exception failure)
	{
		failure = null;
		try
		{
			buffer.SetData(view, 0, destinationStart, indexCount);
			++mDirectGPUIndexSetDataUploadCount;
			mDirectGPUIndexLastWriteMode = "SetData32";
			return true;
		}
		catch (System.Exception exception)
		{
			failure = exception;
			return false;
		}
	}
	private bool tryDirectGPUIndexSetData16(GraphicsBuffer buffer, ushort[] data, int destinationStart, int indexCount, out System.Exception failure)
	{
		failure = null;
		try
		{
			buffer.SetData(data, 0, destinationStart, indexCount);
			++mDirectGPUIndexSetDataUploadCount;
			mDirectGPUIndexLastWriteMode = "SetData16";
			return true;
		}
		catch (System.Exception exception)
		{
			failure = exception;
			return false;
		}
	}
	private bool tryDirectGPUIndexLockWrite(GraphicsBuffer buffer, NativeArray<int> view, int destinationStart, int indexCount, out System.Exception failure)
	{
		failure = null;
		if ((buffer.usageFlags & GraphicsBuffer.UsageFlags.LockBufferForWrite) == 0)
		{
			return false;
		}
		NativeArray<int> writeView = default;
		bool locked = false;
		try
		{
			writeView = buffer.LockBufferForWrite<int>(destinationStart, indexCount);
			locked = true;
			NativeArray<int>.Copy(view, 0, writeView, 0, indexCount);
			buffer.UnlockBufferAfterWrite<int>(indexCount);
			locked = false;
			++mDirectGPUIndexLockUploadCount;
			mDirectGPUIndexLastWriteMode = "LockBufferForWrite32";
			return true;
		}
		catch (System.Exception exception)
		{
			failure = exception;
			if (locked)
			{
				try
				{
					buffer.UnlockBufferAfterWrite<int>(0);
				}
				catch (System.Exception)
				{
				}
			}
			return false;
		}
	}
	private bool tryDirectGPUIndexLockWrite16(GraphicsBuffer buffer, ushort[] data, int destinationStart, int indexCount, out System.Exception failure)
	{
		failure = null;
		if ((buffer.usageFlags & GraphicsBuffer.UsageFlags.LockBufferForWrite) == 0)
		{
			return false;
		}
		NativeArray<ushort> writeView = default;
		bool locked = false;
		try
		{
			writeView = buffer.LockBufferForWrite<ushort>(destinationStart, indexCount);
			locked = true;
			for (int i = 0; i < indexCount; ++i)
			{
				writeView[i] = data[i];
			}
			buffer.UnlockBufferAfterWrite<ushort>(indexCount);
			locked = false;
			++mDirectGPUIndexLockUploadCount;
			mDirectGPUIndexLastWriteMode = "LockBufferForWrite16";
			return true;
		}
		catch (System.Exception exception)
		{
			failure = exception;
			if (locked)
			{
				try
				{
					buffer.UnlockBufferAfterWrite<ushort>(0);
				}
				catch (System.Exception)
				{
				}
			}
			return false;
		}
	}
	private string formatDirectGPUIndexFailure(string stage, System.Exception exception)
	{
		if (exception == null)
		{
			return stage;
		}
		string message = exception.Message ?? string.Empty;
		message = message.Replace('|', '/').Replace('\r', ' ').Replace('\n', ' ');
		if (message.Length > 160)
		{
			message = message.Substring(0, 160);
		}
		return stage + ":" + exception.GetType().Name + (message.Length > 0 ? ":" + message : string.Empty);
	}
	private void fallbackDirectGPUIndexToMeshCPUCopy(string reason, int requiredSyncCount, ref FastUIFrameStats stats)
	{
		++stats.mDirectGPUIndexBufferFallbackCount;
		++mDirectGPUIndexFallbackTotalCount;
		mDirectGPUIndexLastFailure = reason;
		mDirectGPUIndexLastWriteMode = "MeshFallback";
		disposeDirectGPUIndexBuffer();
		mIndexUploadBackend = FastUIVertexUploadBackend.MeshCPUCopy;
		mDirectGPUIndexSeedRequired = false;
		if (syncFullIndexCPUCopy(requiredSyncCount))
		{
			++stats.mMeshIndexUploadCallCount;
		}
	}
	public void uploadIndexRangeDirect(int sourceStart, int destinationStart, int indexCount, ref FastUIFrameStats stats)
	{
		if (indexCount <= 0 || mIndexECS == null || sourceStart < 0 || sourceStart + indexCount > mIndexDataCount)
		{
			return;
		}
		bool use16 = mGPUIndexFormatInitialized && mGPUIndexFormat == IndexFormat.UInt16;
		if (use16 && !fillIndex16Staging(sourceStart, indexCount))
		{
			upgradeGPUIndexFormatToUInt32(ref stats);
			use16 = false;
		}
		var indexColumn = mIndexECS.getValueColumn();
		NativeArray<int> view32 = default;
		if (!use16)
		{
			ref int first = ref indexColumn[sourceStart];
			view32 = FastUINativeArrayBridge.createView(ref first, indexCount);
		}
		if (mIndexUploadBackend == FastUIVertexUploadBackend.DirectGPUBuffer)
		{
			int requiredSyncCount = Mathf.Max(mCurrentIndexCount, destinationStart + indexCount);
			if (mDirectGPUIndexSeedRequired)
			{
				if (seedDirectGPUIndexBuffer(requiredSyncCount, ref stats))
				{
					return;
				}
				fallbackDirectGPUIndexToMeshCPUCopy("SeedFailed", requiredSyncCount, ref stats);
				return;
			}
			GraphicsBuffer buffer = null;
			try
			{
				buffer = getDirectGPUIndexBuffer(ref stats);
			}
			catch (System.Exception exception)
			{
				fallbackDirectGPUIndexToMeshCPUCopy(formatDirectGPUIndexFailure("Acquire", exception), requiredSyncCount, ref stats);
				return;
			}
			if (buffer == null || !buffer.IsValid())
			{
				if (mDirectGPUIndexSetDataUploadCount == 0 && mDirectGPUIndexLockUploadCount == 0 && mDirectGPUIndexTransientRetryCount < 2 && syncFullIndexCPUCopy(requiredSyncCount))
				{
					++stats.mMeshIndexUploadCallCount;
					++mDirectGPUIndexTransientRetryCount;
					mDirectGPUIndexLastWriteMode = "TransientCPU";
					mDirectGPUIndexLastFailure = "AcquireDeferred";
					disposeDirectGPUIndexBuffer();
					return;
				}
				fallbackDirectGPUIndexToMeshCPUCopy("AcquireInvalid", requiredSyncCount, ref stats);
				return;
			}
			captureDirectGPUIndexBufferState(buffer);
			int expectedStride = use16 ? sizeof(ushort) : sizeof(int);
			if (destinationStart < 0 || destinationStart + indexCount > buffer.count || buffer.stride != expectedStride)
			{
				fallbackDirectGPUIndexToMeshCPUCopy("RangeOrStrideMismatch:" + destinationStart + "+" + indexCount + "/" + buffer.count + "x" + buffer.stride + "/ExpectedStride=" + expectedStride, requiredSyncCount, ref stats);
				return;
			}
			System.Exception setDataFailure;
			bool setDataOK = use16 ?
				tryDirectGPUIndexSetData16(buffer, mIndex16Staging, destinationStart, indexCount, out setDataFailure) :
				tryDirectGPUIndexSetData(buffer, view32, destinationStart, indexCount, out setDataFailure);
			if (setDataOK)
			{
				++stats.mDirectGPUIndexUploadCallCount;
				mDirectGPUIndexTransientRetryCount = 0;
				mDirectGPUIndexLastFailure = "None";
				return;
			}
			System.Exception lockFailure;
			bool lockOK = use16 ?
				tryDirectGPUIndexLockWrite16(buffer, mIndex16Staging, destinationStart, indexCount, out lockFailure) :
				tryDirectGPUIndexLockWrite(buffer, view32, destinationStart, indexCount, out lockFailure);
			if (lockOK)
			{
				++stats.mDirectGPUIndexUploadCallCount;
				mDirectGPUIndexTransientRetryCount = 0;
				mDirectGPUIndexLastFailure = "SetDataRecoveredByLock";
				return;
			}
			string failure = formatDirectGPUIndexFailure("SetData", setDataFailure);
			if (lockFailure != null)
			{
				failure += "/" + formatDirectGPUIndexFailure("Lock", lockFailure);
			}
			fallbackDirectGPUIndexToMeshCPUCopy(failure, requiredSyncCount, ref stats);
			return;
		}
		if (use16)
		{
			mMesh.SetIndexBufferData(
				mIndex16Staging,
				0,
				destinationStart,
				indexCount,
				MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers
			);
		}
		else
		{
			mMesh.SetIndexBufferData(
				view32,
				0,
				destinationStart,
				indexCount,
				MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers
			);
		}
		++stats.mMeshIndexUploadCallCount;
	}

	private void syncFullIndexCPUCopy() { syncFullIndexCPUCopy(mCurrentIndexCount); }
	private bool syncFullIndexCPUCopy(int indexCount)
	{
		if (mMesh == null || mIndexECS == null || indexCount <= 0 || indexCount > mIndexDataCount)
		{
			return false;
		}
		if (mGPUIndexFormatInitialized && mGPUIndexFormat == IndexFormat.UInt16)
		{
			if (!fillIndex16Staging(0, indexCount))
			{
				return false;
			}
			mMesh.SetIndexBufferData(
				mIndex16Staging,
				0,
				0,
				indexCount,
				MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers
			);
			return true;
		}
		var indexColumn = mIndexECS.getValueColumn();
		ref int first = ref indexColumn[0];
		NativeArray<int> view = FastUINativeArrayBridge.createView(ref first, indexCount);
		mMesh.SetIndexBufferData(
			view,
			0,
			0,
			indexCount,
			MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers
		);
		return true;
	}
	private bool fillIndex16Staging(int sourceStart, int indexCount)
	{
		if (mIndexECS == null || sourceStart < 0 || indexCount <= 0 || sourceStart + indexCount > mIndexDataCount)
		{
			return false;
		}
		if (mIndex16Staging == null || mIndex16Staging.Length < indexCount)
		{
			mIndex16Staging = new ushort[Mathf.NextPowerOfTwo(Mathf.Max(indexCount, 64))];
		}
		var indexColumn = mIndexECS.getValueColumn();
		for (int i = 0; i < indexCount; ++i)
		{
			int value = indexColumn[sourceStart + i];
			if ((uint)value >= ushort.MaxValue)
			{
				return false;
			}
			mIndex16Staging[i] = (ushort)value;
		}
		return true;
	}
	private IndexFormat chooseGPUIndexFormat()
	{
		// 16位索引限制的是最大顶点地址，不是Index数量。VertexSpan<=65535时最大索引<=65534，避开部分图形API把0xFFFF作为特殊索引值的兼容风险。
		if (mGPUIndexFormatInitialized && mGPUIndexFormat == IndexFormat.UInt32)
		{
			return IndexFormat.UInt32;
		}
		return mVertexSpan <= ushort.MaxValue ? IndexFormat.UInt16 : IndexFormat.UInt32;
	}
	private void upgradeGPUIndexFormatToUInt32(ref FastUIFrameStats stats)
	{
		if (mGPUIndexFormatInitialized && mGPUIndexFormat == IndexFormat.UInt32)
		{
			return;
		}
		disposeDirectGPUIndexBuffer();
		mGPUIndexFormat = IndexFormat.UInt32;
		mGPUIndexFormatInitialized = true;
		++mGPUIndexFormatUpgradeCount;
		if (mMesh != null && mGPUIndexCapacity > 0)
		{
			mMesh.SetIndexBufferParams(mGPUIndexCapacity, IndexFormat.UInt32);
			mDirectGPUIndexSeedRequired = mIndexUploadBackend == FastUIVertexUploadBackend.DirectGPUBuffer;
			mDirectGPUIndexTransientRetryCount = 0;
			stats.mIndexBufferResized = true;
		}
	}

	private void forceFullVertexStreams(int reason)
	{
		mForceFullPositionUpload = true;
		mForceFullColorUpload = true;
		mForceFullUVUpload = true;
		mForceFullPositionReason = mergeFullUploadReason(mForceFullPositionReason, reason);
		mForceFullColorReason = mergeFullUploadReason(mForceFullColorReason, reason);
		mForceFullUVReason = mergeFullUploadReason(mForceFullUVReason, reason);
	}
	private int mergeFullUploadReason(int currentReason, int newReason)
	{
		if (currentReason == FULL_UPLOAD_REASON_BUFFER_RESIZE || newReason == FULL_UPLOAD_REASON_BUFFER_RESIZE)
		{
			return FULL_UPLOAD_REASON_BUFFER_RESIZE;
		}
		return newReason != FULL_UPLOAD_REASON_NONE ? newReason : currentReason;
	}
	private void recordPositionFullUpload(bool forced, int forceReason, ref FastUIFrameStats stats)
	{
		++stats.mPositionFullUploadCount;
		if (!forced)
		{
			++stats.mPositionFullUploadRangeLimitCount;
			return;
		}
		if (forceReason == FULL_UPLOAD_REASON_BUFFER_RESIZE)
		{
			++stats.mPositionFullUploadBufferResizeCount;
		}
		else
		{
			++stats.mPositionFullUploadForceCount;
		}
	}
	private void recordColorFullUpload(bool forced, int forceReason, ref FastUIFrameStats stats)
	{
		++stats.mColorFullUploadCount;
		if (!forced)
		{
			++stats.mColorFullUploadRangeLimitCount;
			return;
		}
		if (forceReason == FULL_UPLOAD_REASON_BUFFER_RESIZE)
		{
			++stats.mColorFullUploadBufferResizeCount;
		}
		else
		{
			++stats.mColorFullUploadForceCount;
		}
	}
	private void recordUVFullUpload(bool forced, int forceReason, ref FastUIFrameStats stats)
	{
		++stats.mUVFullUploadCount;
		if (!forced)
		{
			++stats.mUVFullUploadRangeLimitCount;
			return;
		}
		if (forceReason == FULL_UPLOAD_REASON_BUFFER_RESIZE)
		{
			++stats.mUVFullUploadBufferResizeCount;
		}
		else
		{
			++stats.mUVFullUploadForceCount;
		}
	}
	// 合并重叠、相邻或小Gap Dirty Range；允许少量冗余顶点换取更少的上传区间与Native边界切换。
	// 先得到严格有序区间，再按“额外上传字节 vs 省一次Upload调用”做成本型Gap合并。
	// LegacyRangeLimit保留旧行为用于同进程A/B；AdaptiveCost不再依赖统一的顶点Gap阈值。
	private int buildMergedRanges(FastUIRangeData_ECSList source, int bytesPerVertex, int uploadCallsPerRange, ref FastUIFrameStats stats, out int mergedVertexCount, out int gapMergeCount, out int gapExtraVertexCount)
	{
		mMergedRanges.Clear();
		mergedVertexCount = 0;
		gapMergeCount = 0;
		gapExtraVertexCount = 0;
		int count = source.Count;
		stats.mDirtyVertexRangeCount += count;
		if (count == 0)
		{
			return 0;
		}
		var sourceStarts = source.getStartColumn();
		var sourceEnds = source.getEndColumn();
		bool ordered = true;
		int previousStart = sourceStarts[0];
		for (int i = 0; i < count; ++i)
		{
			int currentStart = sourceStarts[i];
			if (i > 0 && currentStart < previousStart)
			{
				ordered = false;
			}
			previousStart = currentStart;
			mMergedRanges.Add(new FastUIRangeData(currentStart, sourceEnds[i]));
		}
		if (count > 1 && !ordered)
		{
			long sortStart = System.Diagnostics.Stopwatch.GetTimestamp();
			using (SORT_RANGE_MARKER.Auto())
			{
				mMergedRanges.SortFast();
			}
			stats.mDirtySortCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - sortStart) * TICK_TO_MS;
		}
		var starts = mMergedRanges.getStartColumn();
		var ends = mMergedRanges.getEndColumn();
		int writeIndex = 0;
		int safeBytesPerVertex = Mathf.Max(bytesPerVertex, 1);
		int safeCallsPerRange = Mathf.Max(uploadCallsPerRange, 1);
		long savedCallCostBytes = (long)Mathf.Max(mUploadCallPenaltyBytes, 0) * safeCallsPerRange;
		for (int readIndex = 1; readIndex < count; ++readIndex)
		{
			int previousEnd = ends[writeIndex];
			int currentStart = starts[readIndex];
			int currentEnd = ends[readIndex];
			int gap = currentStart - previousEnd;
			bool merge = gap <= 0;
			if (!merge && gap <= mDirtyRangeMergeGap)
			{
				merge = true;
			}
			if (!merge && mDirtyUploadMode == FastUIDirtyUploadMode.AdaptiveCost)
			{
				long extraUploadBytes = (long)gap * safeBytesPerVertex;
				merge = extraUploadBytes <= savedCallCostBytes;
			}
			if (merge)
			{
				if (gap > 0)
				{
					++gapMergeCount;
					gapExtraVertexCount += gap;
				}
				if (currentEnd > previousEnd)
				{
					ends[writeIndex] = currentEnd;
				}
				continue;
			}
			++writeIndex;
			starts[writeIndex] = currentStart;
			ends[writeIndex] = currentEnd;
		}
		int mergedCount = writeIndex + 1;
		for (int i = 0; i < mergedCount; ++i)
		{
			mergedVertexCount += ends[i] - starts[i];
		}
		if (mMergedRanges.Count > mergedCount)
		{
			mMergedRanges.RemoveRange(mergedCount, mMergedRanges.Count - mergedCount);
		}
		stats.mMergedUploadRangeCount += mergedCount;
		return mergedCount;
	}
	private FastUIDirtyUploadChoice chooseDirtyUploadChoice(bool forceFull, int mergedCount, int mergedVertexCount, int bytesPerVertex, int uploadCallsPerRange)
	{
		if (forceFull)
		{
			return FastUIDirtyUploadChoice.Full;
		}
		if (mergedCount <= 0)
		{
			return FastUIDirtyUploadChoice.None;
		}
		if (mDirtyUploadMode == FastUIDirtyUploadMode.LegacyRangeLimit)
		{
			return mergedCount > FastUIMeshUtility.MAX_PARTIAL_UPLOAD_RANGE ? FastUIDirtyUploadChoice.Full : FastUIDirtyUploadChoice.Partial;
		}
		if (mergedCount == 1)
		{
			return FastUIDirtyUploadChoice.Partial;
		}
		var starts = mMergedRanges.getStartColumn();
		var ends = mMergedRanges.getEndColumn();
		int envelopeStart = starts[0];
		int envelopeEnd = ends[mergedCount - 1];
		int envelopeVertexCount = Mathf.Max(envelopeEnd - envelopeStart, 0);
		int safeBytesPerVertex = Mathf.Max(bytesPerVertex, 1);
		int safeCallsPerRange = Mathf.Max(uploadCallsPerRange, 1);
		long callPenalty = Mathf.Max(mUploadCallPenaltyBytes, 0);
		long partialCost = (long)mergedVertexCount * safeBytesPerVertex + (long)mergedCount * safeCallsPerRange * callPenalty;
		long envelopeCost = (long)envelopeVertexCount * safeBytesPerVertex + (long)safeCallsPerRange * callPenalty;
		long fullCost = (long)mVertexSpan * safeBytesPerVertex + (long)safeCallsPerRange * callPenalty;
		if (partialCost <= envelopeCost && partialCost <= fullCost)
		{
			return FastUIDirtyUploadChoice.Partial;
		}
		if (envelopeCost < fullCost || envelopeStart > 0 || envelopeEnd < mVertexSpan)
		{
			return FastUIDirtyUploadChoice.Envelope;
		}
		return FastUIDirtyUploadChoice.Full;
	}
	private void getMergedEnvelope(int mergedCount, out int startVertex, out int vertexCount)
	{
		startVertex = 0;
		vertexCount = 0;
		if (mergedCount <= 0)
		{
			return;
		}
		var starts = mMergedRanges.getStartColumn();
		var ends = mMergedRanges.getEndColumn();
		startVertex = starts[0];
		vertexCount = Mathf.Max(ends[mergedCount - 1] - startVertex, 0);
	}
	private void addSlotVertexRange(FastUIRangeData_ECSList list, int slot)
	{
		int vertexStart = getGeometryVertexStart(slot);
		int vertexCount = getGeometryVertexCount(slot);
		if (vertexStart < 0 || vertexCount <= 0)
		{
			return;
		}
		list.Add(new FastUIRangeData(vertexStart, vertexStart + vertexCount));
	}

	private Color32 multiplyColor(Color32 baseColor, Color32 vertexColor)
	{
		return new Color32(
			(byte)((baseColor.r * vertexColor.r + 127) / 255),
			(byte)((baseColor.g * vertexColor.g + 127) / 255),
			(byte)((baseColor.b * vertexColor.b + 127) / 255),
			(byte)((baseColor.a * vertexColor.a + 127) / 255)
		);
	}
	// CPU Stream首次创建时使用2次幂作为构造容量。
	// 后续只补齐有效Count；如果Count超过当前Capacity，由EasyECS Add内部按自身规则自动resize。
	private void ensureCPUVertexCapacity(int vertexCount)
	{
		int positionCapacity = mPositionECS != null ? mPositionECS.Capacity : 0;
		int colorCapacity = mColorECS != null ? mColorECS.Capacity : 0;
		int uvCapacity = mUVECS != null ? mUVECS.Capacity : 0;
		bool baseReady = positionCapacity >= vertexCount && colorCapacity >= vertexCount && uvCapacity >= vertexCount;
		bool tmpReady = !mTMPVertexLayoutEnabled || (mTMPUV0ECS != null && mTMPUV2ECS != null &&
			mTMPUV0ECS.Capacity >= vertexCount && mTMPUV2ECS.Capacity >= vertexCount);
		if (baseReady && tmpReady)
		{
			return;
		}
		int capacity = Mathf.NextPowerOfTwo(Mathf.Max(vertexCount, 4));
		if (mPositionECS == null)
		{
			mPositionECS = new FastUIPositionData_ECSList(capacity);
			mPositionDataCount = 0;
		}
		if (mColorECS == null)
		{
			mColorECS = new FastUIColorData_ECSList(capacity);
			mColorDataCount = 0;
		}
		if (mUVECS == null)
		{
			mUVECS = new FastUIUVData_ECSList(capacity);
			mUVDataCount = 0;
		}
		mPositionECS.EnsureCapacity(capacity);
		mColorECS.EnsureCapacity(capacity);
		mUVECS.EnsureCapacity(capacity);
		while (mPositionDataCount < capacity)
		{
			mPositionECS.Add(new FastUIPositionData { mPosition = Vector3.zero });
			++mPositionDataCount;
		}
		while (mColorDataCount < capacity)
		{
			mColorECS.Add(new FastUIColorData { mColor = default });
			++mColorDataCount;
		}
		while (mUVDataCount < capacity)
		{
			mUVECS.Add(new FastUIUVData { mUV = default });
			++mUVDataCount;
		}
		if (mTMPVertexLayoutEnabled)
		{
			ensureTMPVertexCapacity(capacity);
		}
	}
	private void ensureTMPVertexCapacity(int vertexCount)
	{
		if (vertexCount <= 0)
		{
			return;
		}
		int capacity = Mathf.NextPowerOfTwo(Mathf.Max(vertexCount, 4));
		if (mTMPUV0ECS == null)
		{
			mTMPUV0ECS = new FastUITMPUV0Data_ECSList(capacity);
			mTMPUV0DataCount = 0;
		}
		if (mTMPUV2ECS == null)
		{
			mTMPUV2ECS = new FastUITMPUV2Data_ECSList(capacity);
			mTMPUV2DataCount = 0;
		}
		mTMPUV0ECS.EnsureCapacity(capacity);
		mTMPUV2ECS.EnsureCapacity(capacity);
		while (mTMPUV0DataCount < capacity)
		{
			mTMPUV0ECS.Add(new FastUITMPUV0Data { mUV = default });
			++mTMPUV0DataCount;
		}
		while (mTMPUV2DataCount < capacity)
		{
			mTMPUV2ECS.Add(new FastUITMPUV2Data { mUV = default });
			++mTMPUV2DataCount;
		}
	}
	private void copyBaseUVToTMPData()
	{
		if (mUVECS == null || mTMPUV0ECS == null || mTMPUV2ECS == null)
		{
			return;
		}
		int count = Mathf.Min(mUVDataCount, mTMPUV0DataCount);
		var uvColumn = mUVECS.getUVColumn();
		var tmpUV0Column = mTMPUV0ECS.getUVColumn();
		var tmpUV2Column = mTMPUV2ECS.getUVColumn();
		for (int i = 0; i < count; ++i)
		{
			Vector2 uv = uvColumn[i];
			tmpUV0Column[i] = new Vector4(uv.x, uv.y, 0.0f, 1.0f);
			tmpUV2Column[i] = default;
		}
	}
	private void ensureGeometrySlotRecord(int slot)
	{
		while (mGeometryRanges.Count <= slot)
		{
			mGeometryRanges.Add(new FastUIGeometryRangeData
			{
				mVertexStart = -1,
				mVertexCount = 0,
				mVertexCapacity = 0,
			});
		}
	}
	private FastUIGeometryUpdateResult ensureGeometryRange(int slot, int requiredVertexCount)
	{
		ensureGeometrySlotRecord(slot);
		var vertexStarts = mGeometryRanges.getVertexStartColumn();
		var vertexCounts = mGeometryRanges.getVertexCountColumn();
		var vertexCapacities = mGeometryRanges.getVertexCapacityColumn();
		int oldStart = vertexStarts[slot];
		int oldCount = vertexCounts[slot];
		int oldCapacity = vertexCapacities[slot];
		if (requiredVertexCount <= oldCapacity)
		{
			vertexCounts[slot] = requiredVertexCount;
			mLiveVertexCount += requiredVertexCount - oldCount;
			return new FastUIGeometryUpdateResult(oldStart, requiredVertexCount, false, oldCount != requiredVertexCount, false);
		}
		int newCapacity = Mathf.NextPowerOfTwo(Mathf.Max(requiredVertexCount, 4));
		int newStart = allocateVertexRange(newCapacity);
		ensureCPUVertexCapacity(newStart + newCapacity);
		if (oldStart >= 0 && oldCapacity > 0)
		{
			releaseVertexRange(oldStart, oldCapacity);
		}
		vertexStarts[slot] = newStart;
		vertexCounts[slot] = requiredVertexCount;
		vertexCapacities[slot] = newCapacity;
		mLiveVertexCount += requiredVertexCount - oldCount;
		return new FastUIGeometryUpdateResult(
			newStart,
			requiredVertexCount,
			oldStart != newStart,
			oldCount != requiredVertexCount,
			oldCapacity != newCapacity
		);
	}
	private int allocateVertexRange(int capacity)
	{
		int bestIndex = -1;
		int bestSize = int.MaxValue;
		var freeStarts = mFreeVertexRanges.getStartColumn();
		var freeEnds = mFreeVertexRanges.getEndColumn();
		for (int i = 0; i < mFreeVertexRanges.Count; ++i)
		{
			int size = freeEnds[i] - freeStarts[i];
			if (size >= capacity && size < bestSize)
			{
				bestIndex = i;
				bestSize = size;
			}
		}
		if (bestIndex >= 0)
		{
			int start = freeStarts[bestIndex];
			if (bestSize == capacity)
			{
				mFreeVertexRanges.RemoveAt(bestIndex);
			}
			else
			{
				freeStarts[bestIndex] = start + capacity;
			}
			return start;
		}
		int appendedStart = mVertexSpan;
		mVertexSpan += capacity;
		return appendedStart;
	}
	private void releaseGeometryRange(int slot)
	{
		if (slot < 0 || slot >= mGeometryRanges.Count)
		{
			return;
		}
		var vertexStarts = mGeometryRanges.getVertexStartColumn();
		var vertexCounts = mGeometryRanges.getVertexCountColumn();
		var vertexCapacities = mGeometryRanges.getVertexCapacityColumn();
		int vertexStart = vertexStarts[slot];
		int vertexCount = vertexCounts[slot];
		int vertexCapacity = vertexCapacities[slot];
		if (vertexStart >= 0 && vertexCapacity > 0)
		{
			releaseVertexRange(vertexStart, vertexCapacity);
		}
		mLiveVertexCount = Mathf.Max(0, mLiveVertexCount - vertexCount);
		vertexStarts[slot] = -1;
		vertexCounts[slot] = 0;
		vertexCapacities[slot] = 0;
	}
	private void releaseVertexRange(int start, int capacity)
	{
		if (start < 0 || capacity <= 0)
		{
			return;
		}
		mFreeVertexRanges.Add(new FastUIRangeData(start, start + capacity));
		mFreeVertexRanges.SortFast();
		var starts = mFreeVertexRanges.getStartColumn();
		var ends = mFreeVertexRanges.getEndColumn();
		int write = 0;
		for (int read = 1; read < mFreeVertexRanges.Count; ++read)
		{
			if (starts[read] <= ends[write])
			{
				ends[write] = Mathf.Max(ends[write], ends[read]);
				continue;
			}
			++write;
			starts[write] = starts[read];
			ends[write] = ends[read];
		}
		int mergedCount = write + 1;
		if (mFreeVertexRanges.Count > mergedCount)
		{
			mFreeVertexRanges.RemoveRange(mergedCount, mFreeVertexRanges.Count - mergedCount);
		}
		while (mFreeVertexRanges.Count > 0)
		{
			int lastIndex = mFreeVertexRanges.Count - 1;
			var tailStarts = mFreeVertexRanges.getStartColumn();
			var tailEnds = mFreeVertexRanges.getEndColumn();
			if (tailEnds[lastIndex] != mVertexSpan)
			{
				break;
			}
			mVertexSpan = tailStarts[lastIndex];
			mFreeVertexRanges.RemoveAt(lastIndex);
		}
	}
	public bool tryGetGeometryBounds(int slot, out FastUISpatialBoundsData bounds)
	{
		bounds = default;
		int vertexStart = getGeometryVertexStart(slot);
		int vertexCount = getGeometryVertexCount(slot);
		if (vertexStart < 0 || vertexCount <= 0 || mPositionECS == null)
		{
			return false;
		}
		var positions = mPositionECS.getPositionColumn();
		Vector3 first = positions[vertexStart];
		float minX = first.x;
		float minY = first.y;
		float maxX = first.x;
		float maxY = first.y;
		float minZ = first.z;
		float maxZ = first.z;
		for (int i = 1; i < vertexCount; ++i)
		{
			Vector3 p = positions[vertexStart + i];
			minX = Mathf.Min(minX, p.x);
			minY = Mathf.Min(minY, p.y);
			maxX = Mathf.Max(maxX, p.x);
			maxY = Mathf.Max(maxY, p.y);
			minZ = Mathf.Min(minZ, p.z);
			maxZ = Mathf.Max(maxZ, p.z);
		}
		// Dynamic Spatial目前只对Canvas平面内的2D几何排序。
		// 如果一个自定义几何跨越明显Z厚度，继续沿用旧逻辑并把它视为不可参与Spatial排序。
		if (maxZ - minZ > 0.0001f)
		{
			return false;
		}
		bounds = new FastUISpatialBoundsData(minX, minY, maxX, maxY, (minZ + maxZ) * 0.5f);
		return true;
	}

	public void ensureCPUIndexCapacity(int indexCount)
	{
		int capacity = Mathf.NextPowerOfTwo(Mathf.Max(indexCount, 6));
		if (mIndexECS == null)
		{
			mIndexECS = new Int_ECSList(capacity);
			mIndexDataCount = 0;
		}
		else if (mIndexECS.Capacity >= capacity)
		{
			return;
		}
		mIndexECS.EnsureCount(capacity);
		mIndexDataCount = capacity;
	}
	private int calculateGPUIndexCapacity(int requiredIndexCount)
	{
		// Index走MeshCPUCopy fallback时，Unity可能按整个GPU Index Buffer提交；PowerOfTwo会把当前约17万Index放大到26万。
		// 保留6.25%增长空间并按256个Index对齐，在降低整Buffer上传/显存的同时避免小幅Geometry增长频繁重建。
		int required = Mathf.Max(requiredIndexCount, 6);
		long spare = Mathf.Max(1024, required >> 4);
		long wanted = (long)required + spare;
		long aligned = (wanted + 255L) & ~255L;
		return aligned >= int.MaxValue ? int.MaxValue : (int)aligned;
	}
	public void ensureGPUIndexCapacity(int requiredIndexCount, ref FastUIFrameStats stats)
	{
		IndexFormat desiredFormat = chooseGPUIndexFormat();
		bool formatChanged = !mGPUIndexFormatInitialized || desiredFormat != mGPUIndexFormat;
		if (requiredIndexCount <= mGPUIndexCapacity && !formatChanged)
		{
			return;
		}
		int capacity = requiredIndexCount > mGPUIndexCapacity ? calculateGPUIndexCapacity(requiredIndexCount) : mGPUIndexCapacity;
		if (capacity <= 0)
		{
			capacity = calculateGPUIndexCapacity(requiredIndexCount);
		}
		if (mGPUIndexFormatInitialized && mGPUIndexFormat == IndexFormat.UInt16 && desiredFormat == IndexFormat.UInt32)
		{
			++mGPUIndexFormatUpgradeCount;
		}
		mGPUIndexCapacity = capacity;
		mGPUIndexFormat = desiredFormat;
		mGPUIndexFormatInitialized = true;
		disposeDirectGPUIndexBuffer();
		mMesh.SetIndexBufferParams(mGPUIndexCapacity, mGPUIndexFormat);
		mDirectGPUIndexSeedRequired = mIndexUploadBackend == FastUIVertexUploadBackend.DirectGPUBuffer;
		mDirectGPUIndexTransientRetryCount = 0;
		stats.mIndexBufferResized = true;
	}

}
