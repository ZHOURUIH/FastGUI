using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

// 历史DirectGPU Index诊断路径。
// V138+正式运行固定使用MeshCPUCopy Index；本文件仅保留V133/V135等既有A/B Benchmark的原始语义，
// 避免已经稳定的生产Index路径继续和诊断状态、GraphicsBuffer重试/fallback细节混在同一文件。
public sealed partial class FastUIVertexStreamSystem
{
	private GraphicsBuffer mIndexGPUBuffer;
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
	private void resetDirectGPUIndexDiagnosticSeedState()
	{
		mDirectGPUIndexSeedRequired = mIndexUploadBackend == FastUIVertexUploadBackend.DirectGPUBuffer;
		mDirectGPUIndexTransientRetryCount = 0;
	}
	private void releaseDirectGPUIndexDiagnosticBuffer()
	{
		disposeDirectGPUIndexBufferDiagnostic();
	}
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
	public void setIndexUploadBackend(FastUIVertexUploadBackend backend)
	{
		if (mIndexUploadBackend == backend)
		{
			return;
		}
		FastUIVertexUploadBackend oldBackend = mIndexUploadBackend;
		disposeDirectGPUIndexBufferDiagnostic();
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
	private GraphicsBuffer getDirectGPUIndexBuffer(ref FastUIFrameStats stats)
	{
		if (mIndexGPUBuffer != null && mIndexGPUBuffer.IsValid())
		{
			++stats.mDirectGPUIndexBufferCacheHitCount;
			captureDirectGPUIndexBufferState(mIndexGPUBuffer);
			return mIndexGPUBuffer;
		}
		disposeDirectGPUIndexBufferDiagnostic();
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
	private void disposeDirectGPUIndexBufferDiagnostic()
	{
		if (mIndexGPUBuffer != null)
		{
			mIndexGPUBuffer.Dispose();
			mIndexGPUBuffer = null;
		}
		captureDirectGPUIndexBufferState(null);
	}
	private bool seedDirectGPUIndexBuffer(int requiredCount, ref FastUIFrameStats stats)
	{
		disposeDirectGPUIndexBufferDiagnostic();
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
		disposeDirectGPUIndexBufferDiagnostic();
		mIndexUploadBackend = FastUIVertexUploadBackend.MeshCPUCopy;
		mDirectGPUIndexSeedRequired = false;
		if (syncFullIndexCPUCopy(requiredSyncCount))
		{
			++stats.mMeshIndexUploadCallCount;
		}
	}
	private void uploadIndexRangeDirectGPUDiagnostic(int destinationStart, int indexCount, bool use16, NativeArray<int> view32, ref FastUIFrameStats stats)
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
				disposeDirectGPUIndexBufferDiagnostic();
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
	}
}
