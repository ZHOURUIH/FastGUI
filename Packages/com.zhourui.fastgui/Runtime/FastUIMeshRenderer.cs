using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// FastUI底层Mesh渲染Facade。
// 负责Unity Mesh/MeshRenderer生命周期，并组合VertexStream、Batch和DynamicSpatial三个独立子系统。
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
	protected FastUIDynamicSpatialSystem mDynamicSpatial;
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
	public string getPositionBackendName()
	{
		return FastUIPositionDataECSList.BackendName;
	}
	public string getPositionBackendReason()
	{
		return FastUIPositionDataECSList.BackendReason;
	}
	public bool isPositionUnsafeBackend()
	{
		return FastUIPositionDataECSList.IsUnsafeBackend;
	}
	public string getPositionDeltaBackendName()
	{
		return FastUIPositionDeltaDataECSList.BackendName;
	}
	public string getPositionDeltaBackendReason()
	{
		return FastUIPositionDeltaDataECSList.BackendReason;
	}
	public bool isPositionDeltaUnsafeBackend()
	{
		return FastUIPositionDeltaDataECSList.IsUnsafeBackend;
	}
	public string getDynamicRunDecisionBackendName()
	{
		return FastUIDynamicRunDecisionDataECSList.BackendName;
	}
	public string getDynamicRunDecisionBackendReason()
	{
		return FastUIDynamicRunDecisionDataECSList.BackendReason;
	}
	public bool isDynamicRunDecisionUnsafeBackend()
	{
		return FastUIDynamicRunDecisionDataECSList.IsUnsafeBackend;
	}
	public string getIntBackendName()
	{
		return FastUIIntDataECSList.BackendName;
	}
	public string getIntBackendReason()
	{
		return FastUIIntDataECSList.BackendReason;
	}
	public bool isIntUnsafeBackend()
	{
		return FastUIIntDataECSList.IsUnsafeBackend;
	}
	public string getBoolBackendName()
	{
		return FastUIBoolDataECSList.BackendName;
	}
	public string getBoolBackendReason()
	{
		return FastUIBoolDataECSList.BackendReason;
	}
	public bool isBoolUnsafeBackend()
	{
		return FastUIBoolDataECSList.IsUnsafeBackend;
	}
	public string getRangeBackendName()
	{
		return FastUIRangeDataECSList.BackendName;
	}
	public string getRangeBackendReason()
	{
		return FastUIRangeDataECSList.BackendReason;
	}
	public bool isRangeUnsafeBackend()
	{
		return FastUIRangeDataECSList.IsUnsafeBackend;
	}
	public string getColorBackendName()
	{
		return FastUIColorDataECSList.BackendName;
	}
	public string getColorBackendReason()
	{
		return FastUIColorDataECSList.BackendReason;
	}
	public bool isColorUnsafeBackend()
	{
		return FastUIColorDataECSList.IsUnsafeBackend;
	}
	public string getUVBackendName()
	{
		return FastUIUVDataECSList.BackendName;
	}
	public string getUVBackendReason()
	{
		return FastUIUVDataECSList.BackendReason;
	}
	public bool isUVUnsafeBackend()
	{
		return FastUIUVDataECSList.IsUnsafeBackend;
	}
	public string getGeometryRangeBackendName()
	{
		return FastUIGeometryRangeDataECSList.BackendName;
	}
	public string getGeometryRangeBackendReason()
	{
		return FastUIGeometryRangeDataECSList.BackendReason;
	}
	public bool isGeometryRangeUnsafeBackend()
	{
		return FastUIGeometryRangeDataECSList.IsUnsafeBackend;
	}
	public string getBatchRunBackendName()
	{
		return FastUIBatchRunDataECSList.BackendName;
	}
	public string getBatchRunBackendReason()
	{
		return FastUIBatchRunDataECSList.BackendReason;
	}
	public bool isBatchRunUnsafeBackend()
	{
		return FastUIBatchRunDataECSList.IsUnsafeBackend;
	}
	public string getSpatialRunBackendName()
	{
		return FastUISpatialRunDataECSList.BackendName;
	}
	public string getSpatialRunBackendReason()
	{
		return FastUISpatialRunDataECSList.BackendReason;
	}
	public bool isSpatialRunUnsafeBackend()
	{
		return FastUISpatialRunDataECSList.IsUnsafeBackend;
	}
	public string getDrawRunBackendName()
	{
		return FastUIDrawRunDataECSList.BackendName;
	}
	public string getDrawRunBackendReason()
	{
		return FastUIDrawRunDataECSList.BackendReason;
	}
	public bool isDrawRunUnsafeBackend()
	{
		return FastUIDrawRunDataECSList.IsUnsafeBackend;
	}
	public string getSubMeshDescriptorBackendName()
	{
		return FastUISubMeshDescriptorDataECSList.BackendName;
	}
	public string getSubMeshDescriptorBackendReason()
	{
		return FastUISubMeshDescriptorDataECSList.BackendReason;
	}
	public bool isSubMeshDescriptorUnsafeBackend()
	{
		return FastUISubMeshDescriptorDataECSList.IsUnsafeBackend;
	}
	public FastUIColorDataECSList getColorECS()
	{
		ensureSystems();
		return mVertexStreams.getColorECS();
	}
	public FastUIUVDataECSList getUVECS()
	{
		ensureSystems();
		return mVertexStreams.getUVECS();
	}
	public FastUITMPUV0DataECSList getTMPUV0ECS()
	{
		ensureSystems();
		return mVertexStreams.getTMPUV0ECS();
	}
	public FastUITMPUV2DataECSList getTMPUV2ECS()
	{
		ensureSystems();
		return mVertexStreams.getTMPUV2ECS();
	}
	public bool isTMPVertexLayoutEnabled()
	{
		return mVertexStreams != null && mVertexStreams.isTMPVertexLayoutEnabled();
	}
	public void setTMPVertexLayoutEnabled(bool enabled)
	{
		ensureSystems();
		mVertexStreams.setTMPVertexLayoutEnabled(enabled);
	}
	public int getAllocatedSlotCount()
	{
		return mVertexStreams != null ? mVertexStreams.getAllocatedSlotCount() : 0;
	}
	public int getSlotSpan()
	{
		return mVertexStreams != null ? mVertexStreams.getSlotSpan() : 0;
	}
	public int getVertexSlotCapacity()
	{
		return mVertexStreams != null ? mVertexStreams.getVertexSlotCapacity() : 0;
	}
	public int getBatchCount()
	{
		return mBatchSystem != null ? mBatchSystem.getBatchCount() : 0;
	}
	public int getSubMeshCapacity()
	{
		return mBatchSystem != null ? mBatchSystem.getSubMeshCapacity() : 1;
	}
	public int getMaxPartialSubMeshApplyCount()
	{
		return mBatchSystem != null ? mBatchSystem.getMaxPartialSubMeshApplyCount() : 1;
	}
	public int getActiveElementCount()
	{
		return mCurrentActiveElementCount;
	}
	public void setActiveElementCount(int count)
	{
		mCurrentActiveElementCount = Mathf.Max(count, 0);
	}
	public void setDynamicBatchMaxInterval(int interval)
	{
		ensureSystems();
		mDynamicSpatial.setDynamicBatchMaxInterval(interval);
	}
	public int getDynamicBatchMaxInterval()
	{
		return mDynamicSpatial != null ? mDynamicSpatial.getDynamicBatchMaxInterval() : 0;
	}
	public bool isDynamicSpatialBatchActive()
	{
		return mDynamicSpatial != null && mDynamicSpatial.isDynamicSpatialBatchActive();
	}
	public bool isDrawOrderReordered()
	{
		return mDynamicSpatial != null && mDynamicSpatial.isDrawOrderReordered();
	}
	public void beginDynamicSpatialRefresh()
	{
		ensureSystems();
		mDynamicSpatial.beginDynamicSpatialRefresh();
	}
	public void appendDynamicSpatialRefreshRange(int renderStart, int renderCount)
	{
		ensureSystems();
		mDynamicSpatial.appendDynamicSpatialRefreshRange(renderStart, renderCount);
	}
	public void setHiddenRenderRanges(FastUIRangeDataECSList drawHiddenRanges, FastUIRangeDataECSList indexHiddenRanges)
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
	public void applyPositionDeltaQueue(FastUIPositionDeltaDataECSList deltaECS, int deltaCount)
	{
		ensureSystems();
		mVertexStreams.applyPositionDeltaQueue(deltaECS, deltaCount);
	}
	public void transformPositionSlotRange(int startSlot, int slotCount, Matrix4x4 deltaMatrix)
	{
		ensureSystems();
		mVertexStreams.transformPositionSlotRange(startSlot, slotCount, deltaMatrix);
	}
	public void syncVertexBufferCapacity(ref FastUIFrameStats stats)
	{
		ensureSystems();
		mVertexStreams.syncVertexBufferCapacity(ref stats);
	}
	// Facade入口：完整DrawStructure重建由DynamicSpatial和Batch子系统协作完成。
	public void rebuildFullDrawStructure(List<FastRawImage> renderElements, Material defaultMaterial, ref FastUIFrameStats stats)
	{
		ensureSystems();
		mDynamicSpatial.rebuildFullDrawStructure(renderElements, defaultMaterial, ref stats);
	}
	// Facade入口：把Canvas收集的Dynamic Dirty范围交给DynamicSpatial执行增量更新。
	public bool refreshDynamicSpatialOrder(List<FastRawImage> renderElements, Material defaultMaterial, ref FastUIFrameStats stats)
	{
		ensureSystems();
		return mDynamicSpatial.refreshDynamicSpatialOrder(renderElements, defaultMaterial, ref stats);
	}
	public bool prepareStaticRenderSlotInsert(int renderIndex, int oldRenderCount)
	{
		ensureSystems();
		return mDynamicSpatial.prepareStaticRenderSlotInsert(renderIndex, oldRenderCount);
	}
	public bool patchIndexRange(List<FastRawImage> renderElements, int renderStart, int renderCount, ref FastUIFrameStats stats)
	{
		ensureSystems();
		return mDynamicSpatial.patchIndexRange(renderElements, renderStart, renderCount, ref stats);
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
		mDynamicSpatial.finishBatchRefresh(renderElements, defaultMaterial, ref stats);
	}
	public int getAdaptiveCursorMinRangeCount()
	{
		return mBatchSystem != null ? mBatchSystem.getAdaptiveCursorMinRangeCount() : 16;
	}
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
			mDynamicSpatial = new FastUIDynamicSpatialSystem(mOwner, mVertexStreams, mBatchSystem);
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
		if (mDynamicSpatial != null)
		{
			mDynamicSpatial.dispose();
			mDynamicSpatial = null;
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
