using EasyECS;
using Unity.Collections;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

// FastUI Mesh顶点与索引流子系统。
// 独立拥有Position/Color/UV/Index CPU数据、VertexSlot映射、Dirty Range和Mesh上传逻辑。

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
	private int mCurrentIndexCount;
	private bool mForceFullPositionUpload;
	private bool mForceFullColorUpload;
	private bool mForceFullUVUpload;
	private bool mTMPVertexLayoutEnabled;
	private bool mVertexLayoutDirty;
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
	public int getCurrentIndexCount() { return mCurrentIndexCount; }
	public void setCurrentIndexCount(int count) { mCurrentIndexCount = count; }
	public void setMesh(Mesh mesh) { mMesh = mesh; }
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
		mGPUVertexCapacity = 0;
		mGPUIndexCapacity = 0;
		mVertexLayoutDirty = true;
		mForceFullPositionUpload = true;
		mForceFullColorUpload = true;
		mForceFullUVUpload = true;
		return true;
#else
		return false;
#endif
	}
	public void setTMPVertexLayoutEnabled(bool enabled)
	{
		if (mTMPVertexLayoutEnabled == enabled)
		{
			return;
		}
		mTMPVertexLayoutEnabled = enabled;
		mVertexLayoutDirty = true;
		if (enabled)
		{
			ensureTMPVertexCapacity(Mathf.Max(mPositionDataCount, Mathf.Max(mVertexSpan, 4)));
			copyBaseUVToTMPData();
		}
		mForceFullPositionUpload = true;
		mForceFullColorUpload = true;
		mForceFullUVUpload = true;
	}
	public void dispose()
	{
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

	// 兼容旧版单Quad调用入口。
	// Slot尚未建立几何时允许初始化为4顶点；已经是多Quad的元素不能通过旧API截断GeometryRange。
	public void setPositionSlot(int slot, Vector3 bottomLeft, Vector3 topLeft, Vector3 topRight, Vector3 bottomRight)
	{
		if (slot < 0)
		{
			return;
		}
		ensureGeometrySlotRecord(slot);
		int currentVertexCount = getGeometryVertexCount(slot);
		if (currentVertexCount != 0 && currentVertexCount != 4)
		{
			return;
		}
		ensureGeometryRange(slot, 4);
		int vertexStart = getGeometryVertexStart(slot);
		var positionColumn = mPositionECS.getPositionColumn();
		positionColumn[vertexStart + 0] = bottomLeft;
		positionColumn[vertexStart + 1] = topLeft;
		positionColumn[vertexStart + 2] = topRight;
		positionColumn[vertexStart + 3] = bottomRight;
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

	// PackedQueue批量应用PositionDelta。小规模继续Direct Column，大规模使用EasyECS 1.3.0 BurstView并行原地更新。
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
		mForceFullPositionUpload = true;
		mForceFullColorUpload = true;
		mForceFullUVUpload = true;
		mVertexLayoutDirty = false;
		if (capacityChanged)
		{
			stats.mVertexBufferResized = true;
		}
	}

	// 仅上传本帧实际Dirty的Position/Color/UV顶点区间，未变化Stream不会产生Mesh API调用。
	public void uploadDirtyVertexStreams(ref FastUIFrameStats stats)
	{
		uploadPositionStream(ref stats);
		uploadColorStream(ref stats);
		uploadUVStream(ref stats);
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
		int mergedCount = buildMergedRanges(mDirtyPositionRanges, ref stats);
		if (!mForceFullPositionUpload && mergedCount == 0)
		{
			return;
		}
		if (!FastUIPositionData_ECSList.IsUnsafeBackend)
		{
			Debug.LogError("[FastUI] Position直接上传要求EasyECS Unsafe Backend,当前:" + FastUIPositionData_ECSList.BackendName + ",Reason:" +
				FastUIPositionData_ECSList.BackendReason);
			mForceFullPositionUpload = false;
			mDirtyPositionRanges.Clear();
			return;
		}
		long startTick = System.Diagnostics.Stopwatch.GetTimestamp();
		using (UPLOAD_POSITION_MARKER.Auto())
		{
			if (mForceFullPositionUpload || mergedCount > FastUIMeshUtility.MAX_PARTIAL_UPLOAD_RANGE)
			{
				int vertexCount = mVertexSpan;
				if (vertexCount > 0)
				{
					uploadPositionRangeDirect(0, vertexCount);
					++stats.mPositionUploadCallCount;
					stats.mUploadedPositionCount += vertexCount;
					++stats.mFullUploadCount;
				}
			}
			else
			{
				var rangeStarts = mMergedRanges.getStartColumn();
				var rangeEnds = mMergedRanges.getEndColumn();
				for (int i = 0; i < mergedCount; ++i)
				{
					int startVertex = rangeStarts[i];
					int vertexCount = rangeEnds[i] - rangeStarts[i];
					if (vertexCount <= 0)
					{
						continue;
					}
					uploadPositionRangeDirect(startVertex, vertexCount);
					++stats.mPositionUploadCallCount;
					stats.mUploadedPositionCount += vertexCount;
				}
			}
		}
		double cost = (System.Diagnostics.Stopwatch.GetTimestamp() - startTick) * TICK_TO_MS;
		stats.mPositionUploadCPUTimeMS += cost;
		stats.mUploadCPUTimeMS += cost;
		mForceFullPositionUpload = false;
		mDirtyPositionRanges.Clear();
	}
	private void uploadPositionRangeDirect(int startVertex, int vertexCount)
	{
		if (vertexCount <= 0 || mPositionECS == null || startVertex < 0 || startVertex + vertexCount > mPositionDataCount)
		{
			return;
		}
		var positionColumn = mPositionECS.getPositionColumn();
		ref Vector3 firstPosition = ref positionColumn[startVertex];
		NativeArray<Vector3> positionView = FastUINativeArrayBridge.createView(ref firstPosition, vertexCount);
		mMesh.SetVertexBufferData(
			positionView,
			0,
			startVertex,
			vertexCount,
			FastUIVertex.POSITION_STREAM,
			MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers
		);
	}
	private void uploadColorStream(ref FastUIFrameStats stats)
	{
		int mergedCount = buildMergedRanges(mDirtyColorRanges, ref stats);
		if (!mForceFullColorUpload && mergedCount == 0)
		{
			return;
		}
		long startTick = System.Diagnostics.Stopwatch.GetTimestamp();
		using (UPLOAD_COLOR_MARKER.Auto())
		{
			uploadColorStreamDirect(
				mForceFullColorUpload,
				mergedCount,
				ref stats.mColorUploadCallCount,
				ref stats.mUploadedColorCount,
				ref stats.mFullUploadCount
			);
		}
		double cost = (System.Diagnostics.Stopwatch.GetTimestamp() - startTick) * TICK_TO_MS;
		stats.mColorUploadCPUTimeMS += cost;
		stats.mUploadCPUTimeMS += cost;
		mForceFullColorUpload = false;
		mDirtyColorRanges.Clear();
	}
	private void uploadUVStream(ref FastUIFrameStats stats)
	{
		int mergedCount = buildMergedRanges(mDirtyUVRanges, ref stats);
		if (!mForceFullUVUpload && mergedCount == 0)
		{
			return;
		}
		long startTick = System.Diagnostics.Stopwatch.GetTimestamp();
		using (UPLOAD_UV_MARKER.Auto())
		{
			uploadUVStreamDirect(mForceFullUVUpload, mergedCount, ref stats.mUVUploadCallCount, ref stats.mUploadedUVCount, ref stats.mFullUploadCount);
		}
		double cost = (System.Diagnostics.Stopwatch.GetTimestamp() - startTick) * TICK_TO_MS;
		stats.mUVUploadCPUTimeMS += cost;
		stats.mUploadCPUTimeMS += cost;
		mForceFullUVUpload = false;
		mDirtyUVRanges.Clear();
	}

	private void uploadColorStreamDirect(bool forceFull, int mergedCount, ref int uploadCallCount, ref int uploadedCount, ref int fullUploadCount)
	{
		if (mColorECS == null || mColorDataCount <= 0)
		{
			return;
		}
		var colorColumn = mColorECS.getColorColumn();
		if (forceFull || mergedCount > FastUIMeshUtility.MAX_PARTIAL_UPLOAD_RANGE)
		{
			int vertexCount = mVertexSpan;
			if (vertexCount <= 0)
			{
				return;
			}
			ref Color32 first = ref colorColumn[0];
			NativeArray<Color32> view = FastUINativeArrayBridge.createView(ref first, vertexCount);
			mMesh.SetVertexBufferData(
				view,
				0,
				0,
				vertexCount,
				FastUIVertex.COLOR_STREAM,
				MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers
			);
			++uploadCallCount;
			uploadedCount += vertexCount;
			++fullUploadCount;
			return;
		}
		var rangeStarts = mMergedRanges.getStartColumn();
		var rangeEnds = mMergedRanges.getEndColumn();
		for (int i = 0; i < mergedCount; ++i)
		{
			int startVertex = rangeStarts[i];
			int vertexCount = rangeEnds[i] - rangeStarts[i];
			if (vertexCount <= 0)
			{
				continue;
			}
			ref Color32 first = ref colorColumn[startVertex];
			NativeArray<Color32> view = FastUINativeArrayBridge.createView(ref first, vertexCount);
			mMesh.SetVertexBufferData(
				view,
				0,
				startVertex,
				vertexCount,
				FastUIVertex.COLOR_STREAM,
				MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers
			);
			++uploadCallCount;
			uploadedCount += vertexCount;
		}
	}
	private void uploadUVStreamDirect(bool forceFull, int mergedCount, ref int uploadCallCount, ref int uploadedCount, ref int fullUploadCount)
	{
		if (mUVECS == null || mUVDataCount <= 0)
		{
			return;
		}
		if (mTMPVertexLayoutEnabled)
		{
			uploadTMPUVStreamDirect(forceFull, mergedCount, ref uploadCallCount, ref uploadedCount, ref fullUploadCount);
			return;
		}
		var uvColumn = mUVECS.getUVColumn();
		if (forceFull || mergedCount > FastUIMeshUtility.MAX_PARTIAL_UPLOAD_RANGE)
		{
			int vertexCount = mVertexSpan;
			if (vertexCount <= 0)
			{
				return;
			}
			ref Vector2 first = ref uvColumn[0];
			NativeArray<Vector2> view = FastUINativeArrayBridge.createView(ref first, vertexCount);
			mMesh.SetVertexBufferData(view, 0, 0, vertexCount, FastUIVertex.UV_STREAM,
				MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers);
			++uploadCallCount;
			uploadedCount += vertexCount;
			++fullUploadCount;
			return;
		}
		var rangeStarts = mMergedRanges.getStartColumn();
		var rangeEnds = mMergedRanges.getEndColumn();
		for (int i = 0; i < mergedCount; ++i)
		{
			int startVertex = rangeStarts[i];
			int vertexCount = rangeEnds[i] - rangeStarts[i];
			if (vertexCount <= 0)
			{
				continue;
			}
			ref Vector2 first = ref uvColumn[startVertex];
			NativeArray<Vector2> view = FastUINativeArrayBridge.createView(ref first, vertexCount);
			mMesh.SetVertexBufferData(view, 0, startVertex, vertexCount, FastUIVertex.UV_STREAM,
				MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers);
			++uploadCallCount;
			uploadedCount += vertexCount;
		}
	}
	private void uploadTMPUVStreamDirect(bool forceFull, int mergedCount, ref int uploadCallCount, ref int uploadedCount, ref int fullUploadCount)
	{
		if (mTMPUV0ECS == null || mTMPUV2ECS == null)
		{
			return;
		}
		var uv0Column = mTMPUV0ECS.getUVColumn();
		var uv2Column = mTMPUV2ECS.getUVColumn();
		if (forceFull || mergedCount > FastUIMeshUtility.MAX_PARTIAL_UPLOAD_RANGE)
		{
			int vertexCount = mVertexSpan;
			if (vertexCount <= 0)
			{
				return;
			}
			ref Vector4 firstUV0 = ref uv0Column[0];
			NativeArray<Vector4> uv0View = FastUINativeArrayBridge.createView(ref firstUV0, vertexCount);
			mMesh.SetVertexBufferData(uv0View, 0, 0, vertexCount, FastUIVertex.UV_STREAM,
				MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers);
			ref Vector2 firstUV2 = ref uv2Column[0];
			NativeArray<Vector2> uv2View = FastUINativeArrayBridge.createView(ref firstUV2, vertexCount);
			mMesh.SetVertexBufferData(uv2View, 0, 0, vertexCount, FastUIVertex.TMP_UV2_STREAM,
				MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers);
			uploadCallCount += 2;
			uploadedCount += vertexCount;
			++fullUploadCount;
			return;
		}
		var rangeStarts = mMergedRanges.getStartColumn();
		var rangeEnds = mMergedRanges.getEndColumn();
		for (int i = 0; i < mergedCount; ++i)
		{
			int startVertex = rangeStarts[i];
			int vertexCount = rangeEnds[i] - rangeStarts[i];
			if (vertexCount <= 0)
			{
				continue;
			}
			ref Vector4 firstUV0 = ref uv0Column[startVertex];
			NativeArray<Vector4> uv0View = FastUINativeArrayBridge.createView(ref firstUV0, vertexCount);
			mMesh.SetVertexBufferData(uv0View, 0, startVertex, vertexCount, FastUIVertex.UV_STREAM,
				MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers);
			ref Vector2 firstUV2 = ref uv2Column[startVertex];
			NativeArray<Vector2> uv2View = FastUINativeArrayBridge.createView(ref firstUV2, vertexCount);
			mMesh.SetVertexBufferData(uv2View, 0, startVertex, vertexCount, FastUIVertex.TMP_UV2_STREAM,
				MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers);
			uploadCallCount += 2;
			uploadedCount += vertexCount;
		}
	}

	public void uploadIndexRangeDirect(int sourceStart, int destinationStart, int indexCount)
	{
		if (indexCount <= 0 || mIndexECS == null || sourceStart < 0 || sourceStart + indexCount > mIndexDataCount)
		{
			return;
		}
		var indexColumn = mIndexECS.getValueColumn();
		ref int first = ref indexColumn[sourceStart];
		NativeArray<int> view = FastUINativeArrayBridge.createView(ref first, indexCount);
		mMesh.SetIndexBufferData(
			view,
			0,
			destinationStart,
			indexCount,
			MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers
		);
	}
	// 合并相邻Dirty Range，减少SetVertexBufferData调用次数和Native边界切换。
	private int buildMergedRanges(FastUIRangeData_ECSList source, ref FastUIFrameStats stats)
	{
		mMergedRanges.Clear();
		int count = source.Count;
		stats.mDirtyVertexRangeCount += count;
		if (count == 0)
		{
			return 0;
		}
		// MergedRanges是追加式临时缓冲，不主动修改Capacity；Add会按EasyECS规则自动resize。
		var sourceStarts = source.getStartColumn();
		var sourceEnds = source.getEndColumn();
		for (int i = 0; i < count; ++i)
		{
			mMergedRanges.Add(new FastUIRangeData(sourceStarts[i], sourceEnds[i]));
		}
		if (count > 1)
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
		for (int readIndex = 1; readIndex < count; ++readIndex)
		{
			int previousEnd = ends[writeIndex];
			int currentStart = starts[readIndex];
			int currentEnd = ends[readIndex];
			if (currentStart <= previousEnd)
			{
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
		if (mMergedRanges.Count > mergedCount)
		{
			mMergedRanges.RemoveRange(mergedCount, mMergedRanges.Count - mergedCount);
		}
		stats.mMergedUploadRangeCount += mergedCount;
		return mergedCount;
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
		FastUIGeometryRangeDataRef range = mGeometryRanges[slot];
		int oldStart = range.mVertexStart;
		int oldCount = range.mVertexCount;
		int oldCapacity = range.mVertexCapacity;
		if (requiredVertexCount <= oldCapacity)
		{
			range.mVertexCount = requiredVertexCount;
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
		range = mGeometryRanges[slot];
		range.mVertexStart = newStart;
		range.mVertexCount = requiredVertexCount;
		range.mVertexCapacity = newCapacity;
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
		for (int i = 0; i < mFreeVertexRanges.Count; ++i)
		{
			FastUIRangeDataRef free = mFreeVertexRanges[i];
			int size = free.mEnd - free.mStart;
			if (size >= capacity && size < bestSize)
			{
				bestIndex = i;
				bestSize = size;
			}
		}
		if (bestIndex >= 0)
		{
			FastUIRangeDataRef free = mFreeVertexRanges[bestIndex];
			int start = free.mStart;
			if (bestSize == capacity)
			{
				mFreeVertexRanges.RemoveAt(bestIndex);
			}
			else
			{
				free.mStart += capacity;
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
		FastUIGeometryRangeDataRef range = mGeometryRanges[slot];
		if (range.mVertexStart >= 0 && range.mVertexCapacity > 0)
		{
			releaseVertexRange(range.mVertexStart, range.mVertexCapacity);
		}
		mLiveVertexCount = Mathf.Max(0, mLiveVertexCount - range.mVertexCount);
		range.mVertexStart = -1;
		range.mVertexCount = 0;
		range.mVertexCapacity = 0;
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
			FastUIRangeDataRef last = mFreeVertexRanges[mFreeVertexRanges.Count - 1];
			if (last.mEnd != mVertexSpan)
			{
				break;
			}
			mVertexSpan = last.mStart;
			mFreeVertexRanges.RemoveAt(mFreeVertexRanges.Count - 1);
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
	public void ensureGPUIndexCapacity(int requiredIndexCount, ref FastUIFrameStats stats)
	{
		int capacity = Mathf.NextPowerOfTwo(Mathf.Max(requiredIndexCount, 6));
		if (capacity <= mGPUIndexCapacity)
		{
			return;
		}
		mGPUIndexCapacity = capacity;
		mMesh.SetIndexBufferParams(mGPUIndexCapacity, IndexFormat.UInt32);
		stats.mIndexBufferResized = true;
	}
}
