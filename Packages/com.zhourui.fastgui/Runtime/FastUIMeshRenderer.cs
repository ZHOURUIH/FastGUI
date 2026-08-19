using EasyECS;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// FastUI底层Mesh渲染Facade。
// 负责Unity Mesh/MeshRenderer生命周期，并组合VertexStream、Batch和DrawOrder三个独立子系统。
// 外部通过该类访问底层渲染能力，具体算法状态由各子系统自己持有。

public enum FastUIBatchRefreshMode
{
	IncrementalBoundary,
	CursorLinearMerge,
}
[DisallowMultipleComponent]
public class FastUIMeshRenderer : MonoBehaviour
{
	// Renderer只持有三个真正独立的运行时子系统，具体ECS状态不再堆在MonoBehaviour本体中。
	protected FastCanvas mOwner;
	protected MeshFilter mMeshFilter;
	protected MeshRenderer mMeshRenderer;
	protected Mesh mMesh;
	protected MaterialPropertyBlock mPropertyBlock;
	protected FastUIVertexStreamSystem mVertexStreams;
	protected FastUIBatchSystem mBatchSystem;
	protected FastUIDrawOrderSystem mDrawOrder;
	protected int mCurrentActiveElementCount;
	protected bool mInitialized;
	protected bool mSystemsInitialized;
	protected bool mDestroyed;
#if UNITY_EDITOR
	protected bool mDomainUnloadHookRegistered;
#endif
	// 由FastCanvas统一初始化。Unity组件先就绪，再创建依赖Mesh的运行时System。
	public void init(FastCanvas owner)
	{
		mOwner = owner;
		ensureInit();
		ensureSystems();
	}
	public MeshRenderer getRenderer()
	{
		ensureInit();
		return mMeshRenderer;
	}
	public string getPositionBackendName() { return FastUIPositionData_ECSList.BackendName; }
	public string getPositionBackendReason() { return FastUIPositionData_ECSList.BackendReason; }
	public bool isPositionUnsafeBackend() { return FastUIPositionData_ECSList.IsUnsafeBackend; }
	public string getPositionDeltaBackendName() { return FastUIPositionDeltaData_ECSList.BackendName; }
	public string getPositionDeltaBackendReason() { return FastUIPositionDeltaData_ECSList.BackendReason; }
	public bool isPositionDeltaUnsafeBackend() { return FastUIPositionDeltaData_ECSList.IsUnsafeBackend; }
	public string getDynamicRunDecisionBackendName() { return FastUIDynamicRunDecisionData_ECSList.BackendName; }
	public string getDynamicRunDecisionBackendReason() { return FastUIDynamicRunDecisionData_ECSList.BackendReason; }
	public bool isDynamicRunDecisionUnsafeBackend() { return FastUIDynamicRunDecisionData_ECSList.IsUnsafeBackend; }
	public string getIntBackendName() { return Int_ECSList.BackendName; }
	public string getIntBackendReason() { return Int_ECSList.BackendReason; }
	public bool isIntUnsafeBackend() { return Int_ECSList.IsUnsafeBackend; }
	public string getBoolBackendName() { return Bool_ECSList.BackendName; }
	public string getBoolBackendReason() { return Bool_ECSList.BackendReason; }
	public bool isBoolUnsafeBackend() { return Bool_ECSList.IsUnsafeBackend; }
	public string getRangeBackendName() { return FastUIRangeData_ECSList.BackendName; }
	public string getRangeBackendReason() { return FastUIRangeData_ECSList.BackendReason; }
	public bool isRangeUnsafeBackend() { return FastUIRangeData_ECSList.IsUnsafeBackend; }
	public string getColorBackendName() { return FastUIColorData_ECSList.BackendName; }
	public string getColorBackendReason() { return FastUIColorData_ECSList.BackendReason; }
	public bool isColorUnsafeBackend() { return FastUIColorData_ECSList.IsUnsafeBackend; }
	public string getUVBackendName() { return FastUIUVData_ECSList.BackendName; }
	public string getUVBackendReason() { return FastUIUVData_ECSList.BackendReason; }
	public bool isUVUnsafeBackend() { return FastUIUVData_ECSList.IsUnsafeBackend; }
	public string getGeometryRangeBackendName() { return FastUIGeometryRangeData_ECSList.BackendName; }
	public string getGeometryRangeBackendReason() { return FastUIGeometryRangeData_ECSList.BackendReason; }
	public bool isGeometryRangeUnsafeBackend() { return FastUIGeometryRangeData_ECSList.IsUnsafeBackend; }
	public string getBatchRunBackendName() { return FastUIBatchRunData_ECSList.BackendName; }
	public string getBatchRunBackendReason() { return FastUIBatchRunData_ECSList.BackendReason; }
	public bool isBatchRunUnsafeBackend() { return FastUIBatchRunData_ECSList.IsUnsafeBackend; }
	public string getSpatialRunBackendName() { return FastUISpatialRunData_ECSList.BackendName; }
	public string getSpatialRunBackendReason() { return FastUISpatialRunData_ECSList.BackendReason; }
	public bool isSpatialRunUnsafeBackend() { return FastUISpatialRunData_ECSList.IsUnsafeBackend; }
	public string getDrawRunBackendName() { return FastUIDrawRunData_ECSList.BackendName; }
	public string getDrawRunBackendReason() { return FastUIDrawRunData_ECSList.BackendReason; }
	public bool isDrawRunUnsafeBackend() { return FastUIDrawRunData_ECSList.IsUnsafeBackend; }
	public string getSubMeshDescriptorBackendName() { return FastUISubMeshDescriptorData_ECSList.BackendName; }
	public string getSubMeshDescriptorBackendReason() { return FastUISubMeshDescriptorData_ECSList.BackendReason; }
	public bool isSubMeshDescriptorUnsafeBackend() { return FastUISubMeshDescriptorData_ECSList.IsUnsafeBackend; }
	public FastUIColorData_ECSList getColorECS()
	{
		ensureSystems();
		return mVertexStreams.getColorECS();
	}
	public FastUIUVData_ECSList getUVECS()
	{
		ensureSystems();
		return mVertexStreams.getUVECS();
	}
	public FastUITMPUV0Data_ECSList getTMPUV0ECS()
	{
		ensureSystems();
		return mVertexStreams.getTMPUV0ECS();
	}
	public FastUITMPUV2Data_ECSList getTMPUV2ECS()
	{
		ensureSystems();
		return mVertexStreams.getTMPUV2ECS();
	}
	public bool isTMPVertexLayoutEnabled() { return mVertexStreams != null && mVertexStreams.isTMPVertexLayoutEnabled(); }
	public void setTMPVertexLayoutEnabled(bool enabled)
	{
		ensureSystems();
		mVertexStreams.setTMPVertexLayoutEnabled(enabled);
	}
	public int getAllocatedSlotCount() { return mVertexStreams != null ? mVertexStreams.getAllocatedSlotCount() : 0; }
	public int getSlotSpan() { return mVertexStreams != null ? mVertexStreams.getSlotSpan() : 0; }
	public int getVertexSlotCapacity() { return mVertexStreams != null ? mVertexStreams.getVertexSlotCapacity() : 0; }
	public int getBatchCount() { return mBatchSystem != null ? mBatchSystem.getBatchCount() : 0; }
	public int getSubMeshCapacity() { return mBatchSystem != null ? mBatchSystem.getSubMeshCapacity() : 1; }
	public int getMaxPartialSubMeshApplyCount() { return mBatchSystem != null ? mBatchSystem.getMaxPartialSubMeshApplyCount() : 1; }
	public int getActiveElementCount() { return mCurrentActiveElementCount; }
	public void setActiveElementCount(int count) { mCurrentActiveElementCount = Mathf.Max(count, 0); }
	public bool isDrawOrderReordered() { return mDrawOrder != null && mDrawOrder.isReordered(); }
	public int getMeshVertexCount() { return mMesh != null ? mMesh.vertexCount : 0; }
	public int getVertexSpan() { return mVertexStreams != null ? mVertexStreams.getVertexSpan() : 0; }
	public int getLiveVertexCount() { return mVertexStreams != null ? mVertexStreams.getLiveVertexCount() : 0; }
	public int getCurrentIndexCount() { return mVertexStreams != null ? mVertexStreams.getCurrentIndexCount() : 0; }
	public int getGPUIndexCapacity() { return mVertexStreams != null ? mVertexStreams.getGPUIndexCapacity() : 0; }
	public int getGeometryVertexCapacity(int slot)
	{
		ensureSystems();
		return mVertexStreams.getGeometryVertexCapacity(slot);
	}
	public int getRenderIndexForDrawIndex(int drawIndex)
	{
		return mDrawOrder != null ? mDrawOrder.getRenderIndexForDrawIndex(drawIndex) : drawIndex;
	}
	public int getDrawIndexForRenderIndex(int renderIndex)
	{
		return mDrawOrder != null ? mDrawOrder.getDrawIndexForRenderIndex(renderIndex) : renderIndex;
	}
	public int getBatchRunCount() { return mBatchSystem != null ? mBatchSystem.getBatchRunCount() : 0; }
	public int getHiddenRenderRangeCount() { return mBatchSystem != null ? mBatchSystem.getHiddenRenderRangeCount() : 0; }
	public int getIndexHiddenRenderRangeCount() { return mBatchSystem != null ? mBatchSystem.getIndexHiddenRenderRangeCount() : 0; }
	public int getEffectiveDrawRunCount(int renderElementCount)
	{
		return mBatchSystem != null ? mBatchSystem.getEffectiveDrawRunCount(renderElementCount) : 0;
	}
	public int getEffectiveDrawRunStart(int runIndex, int renderElementCount)
	{
		return mBatchSystem != null ? mBatchSystem.getEffectiveDrawRunStart(runIndex, renderElementCount) : -1;
	}
	public int getEffectiveDrawRunEnd(int runIndex, int renderElementCount)
	{
		return mBatchSystem != null ? mBatchSystem.getEffectiveDrawRunEnd(runIndex, renderElementCount) : -1;
	}
	public Material getEffectiveDrawRunMaterial(int runIndex, int renderElementCount)
	{
		return mBatchSystem != null ? mBatchSystem.getEffectiveDrawRunMaterial(runIndex, renderElementCount) : null;
	}
	public Texture getEffectiveDrawRunTexture(int runIndex, int renderElementCount)
	{
		return mBatchSystem != null ? mBatchSystem.getEffectiveDrawRunTexture(runIndex, renderElementCount) : null;
	}
	public bool isIndexHiddenRenderIndex(int renderIndex)
	{
		return mBatchSystem != null && mBatchSystem.isIndexHiddenRenderIndex(renderIndex);
	}
	public void setHiddenRenderRanges(FastUIRangeData_ECSList drawHiddenRanges, FastUIRangeData_ECSList indexHiddenRanges)
	{
		ensureSystems();
		mBatchSystem.setHiddenRenderRanges(drawHiddenRanges, indexHiddenRanges);
	}
	public void refreshVisibility(Material defaultMaterial, int renderElementCount, ref FastUIFrameStats stats)
	{
		ensureSystems();
		mBatchSystem.refreshVisibility(defaultMaterial, renderElementCount, ref stats);
	}
	public void shiftBatchRunRenderIndices(int startRenderIndex, int delta)
	{
		ensureSystems();
		mBatchSystem.shiftBatchRunRenderIndices(startRenderIndex, delta);
	}
	public int allocateVertexSlot()
	{
		ensureSystems();
		return mVertexStreams.allocateVertexSlot();
	}
	public void releaseVertexSlot(int slot)
	{
		if (mVertexStreams != null)
		{
			mVertexStreams.releaseVertexSlot(slot);
		}
	}
	public void markPositionSlotDirty(int slot)
	{
		ensureSystems();
		mVertexStreams.markPositionSlotDirty(slot);
	}
	public void markColorSlotDirty(int slot)
	{
		ensureSystems();
		mVertexStreams.markColorSlotDirty(slot);
	}
	public void markUVSlotDirty(int slot)
	{
		ensureSystems();
		mVertexStreams.markUVSlotDirty(slot);
	}

	public void markPositionSlotRangeDirty(int startSlot, int slotCount)
	{
		ensureSystems();
		mVertexStreams.markPositionSlotRangeDirty(startSlot, slotCount);
	}

	public FastUIGeometryUpdateResult rebuildGeometrySlot(int slot, FastUIGeometryBuilder builder, Color32 color)
	{
		ensureSystems();
		return mVertexStreams.rebuildGeometrySlot(slot, builder, color);
	}
	public int getGeometryVertexStart(int slot)
	{
		ensureSystems();
		return mVertexStreams.getGeometryVertexStart(slot);
	}
	public int getGeometryVertexCount(int slot)
	{
		ensureSystems();
		return mVertexStreams.getGeometryVertexCount(slot);
	}
	public int getGeometryIndexCount(int slot)
	{
		ensureSystems();
		return mVertexStreams.getGeometryIndexCount(slot);
	}
	public int getGeometryIndexCapacity(int slot)
	{
		ensureSystems();
		return mVertexStreams.getGeometryIndexCapacity(slot);
	}
	public bool tryGetGeometryBounds(int slot, out FastUISpatialBoundsData bounds)
	{
		ensureSystems();
		return mVertexStreams.tryGetGeometryBounds(slot, out bounds);
	}
	// 保留旧版单QuadPosition写入API，实际地址由GeometryRange解析，不再使用slot*4。
	public void setPositionSlot(int slot, Vector3 bottomLeft, Vector3 topLeft, Vector3 topRight, Vector3 bottomRight)
	{
		ensureSystems();
		mVertexStreams.setPositionSlot(slot, bottomLeft, topLeft, topRight, bottomRight);
	}
	public void setColorSlot(int slot, Color32 color)
	{
		ensureSystems();
		mVertexStreams.setColorSlot(slot, color);
	}
	public void setUVSlot(int slot, Rect uvRect)
	{
		ensureSystems();
		mVertexStreams.setUVSlot(slot, uvRect);
	}

	public void offsetPositionSlotRange(int startSlot, int slotCount, Vector3 canvasDelta)
	{
		ensureSystems();
		mVertexStreams.offsetPositionSlotRange(startSlot, slotCount, canvasDelta);
	}
	public void applyPositionDeltaQueue(FastUIPositionDeltaData_ECSList deltaECS, int deltaCount)
	{
		ensureSystems();
		mVertexStreams.applyPositionDeltaQueue(deltaECS, deltaCount);
	}
	public void transformPositionSlotRange(int startSlot, int slotCount, Matrix4x4 deltaMatrix)
	{
		ensureSystems();
		mVertexStreams.transformPositionSlotRange(startSlot, slotCount, deltaMatrix);
	}
	public bool validateEditorGPUBufferState()
	{
		ensureSystems();
		return mVertexStreams != null && mVertexStreams.validateEditorGPUBufferState();
	}
	public void syncVertexBufferCapacity(ref FastUIFrameStats stats)
	{
		ensureSystems();
		mVertexStreams.syncVertexBufferCapacity(ref stats);
	}
	// Full DrawStructure只在Hierarchy/SOA结构改变时执行；SOA只改变DrawOrder，不改变Logical RenderOrder和VertexSlot。
	public void rebuildFullDrawStructure(List<FastRawImage> renderElements, Material defaultMaterial, Int_ECSList drawOrder, ref FastUIFrameStats stats)
	{
		ensureSystems();
		mBatchSystem.getPendingRefreshRanges().Clear();
		mBatchSystem.getExpandedRefreshRanges().Clear();
		mBatchSystem.getMergeBuffer().Clear();
		mDrawOrder.setDrawOrder(drawOrder, renderElements != null ? renderElements.Count : 0);
		long indexBuildStart = System.Diagnostics.Stopwatch.GetTimestamp();
		int indexCount = mDrawOrder.writeFullIndexBuffer(renderElements);
		stats.mIndexBuildCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - indexBuildStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
		long batchRunStart = System.Diagnostics.Stopwatch.GetTimestamp();
		mBatchSystem.rebuildBatchRunsFull(renderElements, defaultMaterial);
		stats.mBatchPatchRunsCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - batchRunStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
		mVertexStreams.ensureGPUIndexCapacity(Mathf.Max(indexCount, 1), ref stats);
		long uploadStart = System.Diagnostics.Stopwatch.GetTimestamp();
		if (indexCount > 0)
		{
			mVertexStreams.uploadIndexRangeDirect(0, 0, indexCount);
			++stats.mIndexUploadCallCount;
			stats.mUploadedIndexCount += indexCount;
		}
		stats.mIndexUploadCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - uploadStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
		mVertexStreams.setCurrentIndexCount(indexCount);
		stats.mIndexRebuilt = true;
		long batchStart = System.Diagnostics.Stopwatch.GetTimestamp();
		mBatchSystem.applyBatchRuns(defaultMaterial, renderElements != null ? renderElements.Count : 0, ref stats, true);
		stats.mBatchBuildCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - batchStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
		stats.mBatchRebuilt = true;
	}
	public bool prepareStaticRenderSlotInsert(int renderIndex, int oldRenderCount)
	{
		ensureSystems();
		return mDrawOrder.prepareStaticRenderSlotInsert(renderIndex, oldRenderCount);
	}
	public bool patchIndexRange(List<FastRawImage> renderElements, int renderStart, int renderCount, ref FastUIFrameStats stats)
	{
		ensureSystems();
		return mDrawOrder.patchIndexRange(renderElements, renderStart, renderCount, ref stats);
	}
	// Index Prefix发生位移时BatchRun本身没有变化，只需要按现有Run重新计算SubMeshDescriptor。
	public void refreshIndexLayoutDescriptors(Material defaultMaterial, int renderElementCount, ref FastUIFrameStats stats)
	{
		ensureSystems();
		mBatchSystem.refreshIndexLayout(defaultMaterial, renderElementCount, ref stats);
	}
	public void beginBatchRefresh()
	{
		ensureSystems();
		mBatchSystem.beginBatchRefresh();
	}
	public void appendBatchRefreshRange(int renderStart, int renderCount)
	{
		ensureSystems();
		mBatchSystem.appendBatchRefreshRange(renderStart, renderCount);
	}
	public void refreshBatchRange(List<FastRawImage> renderElements, Material defaultMaterial, int renderStart, int renderCount, ref FastUIFrameStats stats)
	{
		beginBatchRefresh();
		appendBatchRefreshRange(renderStart, renderCount);
		finishBatchRefresh(renderElements, defaultMaterial, ref stats);
	}
	public void finishBatchRefresh(List<FastRawImage> renderElements, Material defaultMaterial, ref FastUIFrameStats stats)
	{
		ensureSystems();
		long batchStart = System.Diagnostics.Stopwatch.GetTimestamp();
		if (mDrawOrder.isReordered())
		{
			mBatchSystem.rebuildBatchRunsFull(renderElements, defaultMaterial);
		}
		else
		{
			FastUIBatchRefreshMode actualMode = mBatchSystem.resolveBatchRefreshMode(ref stats);
			if (actualMode == FastUIBatchRefreshMode.CursorLinearMerge)
			{
				++stats.mBatchCursorRefreshCount;
				mBatchSystem.rebuildBatchRunsCursorLinear(renderElements, defaultMaterial, ref stats);
			}
			else
			{
				++stats.mBatchBoundaryRefreshCount;
				mBatchSystem.rebuildBatchRunsIncremental(renderElements, defaultMaterial, ref stats);
			}
		}
		stats.mBatchPatchRunsCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - batchStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
		mBatchSystem.applyBatchRuns(defaultMaterial, renderElements != null ? renderElements.Count : 0, ref stats, true);
		stats.mBatchBuildCPUTimeMS += (System.Diagnostics.Stopwatch.GetTimestamp() - batchStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
		stats.mBatchRebuilt = true;
		mBatchSystem.getPendingRefreshRanges().Clear();
	}
	public int getAdaptiveCursorMinRangeCount() { return mBatchSystem != null ? mBatchSystem.getAdaptiveCursorMinRangeCount() : 16; }
	public int getAdaptiveCursorMinEstimatedScanCount()
	{
		return mBatchSystem != null ? mBatchSystem.getAdaptiveCursorMinEstimatedScanCount() : 64;
	}
	// Facade入口：最终Mesh Stream上传由VertexStreamSystem完成。
	public void uploadDirtyVertexStreams(ref FastUIFrameStats stats)
	{
		ensureSystems();
		mVertexStreams.uploadDirtyVertexStreams(ref stats);
	}
	public void clearDirtyVertexRanges()
	{
		if (mVertexStreams != null)
		{
			mVertexStreams.clearDirtyVertexRanges();
		}
	}
	public void refreshRendererSetting(string sortingLayerName, int sortingOrder, int layer)
	{
		ensureInit();
		gameObject.layer = layer;
		mMeshRenderer.sortingLayerName = sortingLayerName;
		mMeshRenderer.sortingOrder = sortingOrder;
	}
	protected void OnDestroy()
	{
		destroyRenderer();
	}
	public void destroyRenderer()
	{
		if (mDestroyed)
		{
			return;
		}
		mDestroyed = true;
		unregisterDomainUnloadHook();
		disposeSystems();
		if (mMesh != null)
		{
			if (Application.isPlaying)
			{
				Destroy(mMesh);
			}
			else
			{
				DestroyImmediate(mMesh);
			}
			mMesh = null;
		}
		mOwner = null;
		mMeshFilter = null;
		mMeshRenderer = null;
		mPropertyBlock = null;
		mInitialized = false;
	}
	protected void ensureInit()
	{
		if (mInitialized)
		{
			return;
		}
		mMeshFilter = GetComponent<MeshFilter>();
		if (mMeshFilter == null)
		{
			mMeshFilter = gameObject.AddComponent<MeshFilter>();
		}
		mMeshRenderer = GetComponent<MeshRenderer>();
		if (mMeshRenderer == null)
		{
			mMeshRenderer = gameObject.AddComponent<MeshRenderer>();
		}
		mMeshRenderer.shadowCastingMode = ShadowCastingMode.Off;
		mMeshRenderer.receiveShadows = false;
		mMeshRenderer.lightProbeUsage = LightProbeUsage.Off;
		mMeshRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
		mMeshRenderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
		mPropertyBlock = new MaterialPropertyBlock();
		mMesh = new Mesh
		{
			name = "FastUIStableGeometryMesh",
		};
		mMesh.subMeshCount = 1;
		mMesh.MarkDynamic();
		mMesh.bounds = FastUIMeshUtility.HUGE_BOUNDS;
		mMeshFilter.sharedMesh = mMesh;
		mInitialized = true;
	}
	// 子系统只在Mesh就绪后创建，并通过显式依赖连接，不使用owner反向访问隐藏状态。
	protected void ensureSystems()
	{
		if (mSystemsInitialized)
		{
			return;
		}
		ensureInit();
		if (mOwner == null)
		{
			return;
		}
		try
		{
			mVertexStreams = new FastUIVertexStreamSystem(mMesh);
			mBatchSystem = new FastUIBatchSystem(mOwner, mVertexStreams, mMesh, mMeshRenderer, mPropertyBlock);
			mDrawOrder = new FastUIDrawOrderSystem(mOwner, mVertexStreams, mBatchSystem);
			mBatchSystem.setDrawOrderSystem(mDrawOrder);
			mSystemsInitialized = true;
			registerDomainUnloadHook();
		}
		catch
		{
			disposeSystems();
			throw;
		}
	}
	protected void disposeSystems()
	{
		if (mDrawOrder != null)
		{
			mBatchSystem?.setDrawOrderSystem(null);
			mDrawOrder.dispose();
			mDrawOrder = null;
		}
		if (mBatchSystem != null)
		{
			mBatchSystem.dispose();
			mBatchSystem = null;
		}
		if (mVertexStreams != null)
		{
			mVertexStreams.dispose();
			mVertexStreams = null;
		}
		mSystemsInitialized = false;
	}
	protected void registerDomainUnloadHook()
	{
#if UNITY_EDITOR
		if (mDomainUnloadHookRegistered)
		{
			return;
		}
		AppDomain.CurrentDomain.DomainUnload += onDomainUnload;
		mDomainUnloadHookRegistered = true;
#endif
	}
	protected void unregisterDomainUnloadHook()
	{
#if UNITY_EDITOR
		if (!mDomainUnloadHookRegistered)
		{
			return;
		}
		AppDomain.CurrentDomain.DomainUnload -= onDomainUnload;
		mDomainUnloadHookRegistered = false;
#endif
	}
#if UNITY_EDITOR
	protected void onDomainUnload(object sender, EventArgs e)
	{
		disposeSystems();
	}
#endif
}
