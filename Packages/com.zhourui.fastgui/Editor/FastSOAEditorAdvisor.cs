using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

// 只在Editor事件触发时扫描，不进入Player，也不在Editor每帧扫描。
// Edit Mode与Editor Play Mode都支持；运行时动态创建的UI会在Hierarchy变化后被检测。
// 目标是提示“存在明显SOA收益但尚未标记”的重复Record容器；不会自动添加组件，因为是否允许跨Record改绘制顺序必须由应用层确认。
[InitializeOnLoad]
public static class FastSOAEditorAdvisor
{
	private struct BatchKey
	{
		public Type mType;
		public Material mMaterial;
		public Texture mTexture;
		public BatchKey(FastRawImage element)
		{
			mType = element != null ? element.GetType() : null;
			mMaterial = element != null ? element.getMaterial() : null;
			mTexture = element != null ? element.getTexture() : null;
		}
		public bool equals(BatchKey other) { return mType == other.mType && mMaterial == other.mMaterial && mTexture == other.mTexture; }
	}
	private const int MIN_RECORD_COUNT = 3;
	private const int MIN_ELEMENT_COUNT_PER_RECORD = 2;
	private const int MIN_BATCH_SAVING = 2;
	private static readonly HashSet<int> mWarnedCandidates = new();
	private static readonly HashSet<int> mCurrentCandidates = new();
	private static bool mScanScheduled;
	static FastSOAEditorAdvisor()
	{
		EditorApplication.hierarchyChanged += scheduleScan;
		EditorApplication.projectChanged += scheduleScan;
		EditorApplication.playModeStateChanged += onPlayModeStateChanged;
		Undo.undoRedoPerformed += scheduleScan;
		scheduleScan();
	}
	[MenuItem("Tools/FastGUI/Scan SOA Suggestions")]
	public static void scanFromMenu()
	{
		mWarnedCandidates.Clear();
		int candidateCount = scanNow();
		Debug.Log("[FastGUI SOA建议] 扫描完成 | Mode=" + (Application.isPlaying ? "Play" : "Edit") + " | Candidates=" + candidateCount);
	}
	private static void onPlayModeStateChanged(PlayModeStateChange state)
	{
		if (state == PlayModeStateChange.EnteredPlayMode || state == PlayModeStateChange.EnteredEditMode)
		{
			scheduleScan();
		}
	}
	private static void scheduleScan()
	{
		if (mScanScheduled)
		{
			return;
		}
		mScanScheduled = true;
		EditorApplication.delayCall += runScheduledScan;
	}
	private static void runScheduledScan()
	{
		mScanScheduled = false;
		scanNow();
	}
	private static int scanNow()
	{
		if (EditorApplication.isCompiling || BuildPipeline.isBuildingPlayer)
		{
			return 0;
		}
		mCurrentCandidates.Clear();
		FastCanvas[] canvases = Resources.FindObjectsOfTypeAll<FastCanvas>();
		for (int i = 0; i < canvases.Length; ++i)
		{
			FastCanvas canvas = canvases[i];
			if (!isSceneObject(canvas))
			{
				continue;
			}
			scanTransform(canvas.transform, canvas, true);
		}
		mWarnedCandidates.RemoveWhere(instanceID => !mCurrentCandidates.Contains(instanceID));
		return mCurrentCandidates.Count;
	}
	private static bool isSceneObject(FastCanvas canvas)
	{
		return canvas != null && canvas.gameObject.scene.IsValid() && canvas.gameObject.scene.isLoaded &&
			(canvas.hideFlags & HideFlags.HideAndDontSave) == 0;
	}
	private static void scanTransform(Transform root, FastCanvas canvas, bool isCanvasRoot)
	{
		if (root == null)
		{
			return;
		}
		if (!isCanvasRoot && root.TryGetComponent(out FastCanvas nestedCanvas) && nestedCanvas != canvas)
		{
			return;
		}
		if (!root.TryGetComponent(out FastSOARenderGroup _) &&
			tryEvaluateCandidate(root, canvas, out int recordCount, out int elementCount, out int currentRuns, out int soaRuns))
		{
			int instanceID = root.GetInstanceID();
			mCurrentCandidates.Add(instanceID);
			if (mWarnedCandidates.Add(instanceID))
			{
				bool nested = hasSOAAncestor(root, canvas);
				Debug.LogWarning("[FastGUI SOA建议] 检测到重复Record结构存在明显Batch合并空间，但当前节点没有FastSOARenderGroup." +
					" Path=" + getHierarchyPath(root) +
					" | Records=" + recordCount +
					" | Elements/Record=" + elementCount +
					" | EstimatedBatch=" + currentRuns + "->" + soaRuns +
					" | Saving=" + (currentRuns - soaRuns) +
					(nested ? " | NestedCandidate=True(当前版本支持嵌套SOA完全展开)" : "") +
					"。如果这些Record允许跨Record调整绘制顺序，建议在该节点添加FastSOARenderGroup；这里只提示，不会自动修改.", root);
			}
		}
		for (int i = 0; i < root.childCount; ++i)
		{
			scanTransform(root.GetChild(i), canvas, false);
		}
	}
	private static bool tryEvaluateCandidate(Transform root, FastCanvas canvas, out int recordCount, out int elementCount,
		out int currentRuns, out int soaRuns)
	{
		recordCount = root != null ? root.childCount : 0;
		elementCount = 0;
		currentRuns = 0;
		soaRuns = 0;
		if (root == null || recordCount < MIN_RECORD_COUNT)
		{
			return false;
		}
		List<List<FastRawImage>> records = new(recordCount);
		int expectedCount = -1;
		for (int recordIndex = 0; recordIndex < recordCount; ++recordIndex)
		{
			List<FastRawImage> elements = new();
			bool hasBarrier = false;
			collectRenderElements(root.GetChild(recordIndex), canvas, elements, ref hasBarrier);
			if (hasBarrier || elements.Count < MIN_ELEMENT_COUNT_PER_RECORD)
			{
				return false;
			}
			if (expectedCount < 0)
			{
				expectedCount = elements.Count;
			}
			else if (expectedCount != elements.Count)
			{
				return false;
			}
			records.Add(elements);
		}
		elementCount = expectedCount;
		for (int slot = 0; slot < elementCount; ++slot)
		{
			Type referenceType = records[0][slot].GetType();
			for (int recordIndex = 1; recordIndex < recordCount; ++recordIndex)
			{
				if (records[recordIndex][slot].GetType() != referenceType)
				{
					return false;
				}
			}
		}
		currentRuns = countRecordMajorRuns(records);
		soaRuns = countSOARuns(records, elementCount);
		int saving = currentRuns - soaRuns;
		return saving >= MIN_BATCH_SAVING && soaRuns * 4 <= currentRuns * 3;
	}
	private static void collectRenderElements(Transform root, FastCanvas canvas, List<FastRawImage> result, ref bool hasBarrier)
	{
		if (root == null || hasBarrier)
		{
			return;
		}
		if (root.TryGetComponent(out FastCanvas nestedCanvas) && nestedCanvas != canvas)
		{
			return;
		}
		if (root.GetComponent<FastClipRect>() != null || root.GetComponent<FastMask>() != null ||
			root.GetComponent<FastClipStencilGraphic>() != null || root.GetComponent<FastMaskPopGraphic>() != null)
		{
			hasBarrier = true;
			return;
		}
		if (root.TryGetComponent(out FastRawImage element))
		{
			result.Add(element);
		}
		for (int i = 0; i < root.childCount; ++i)
		{
			collectRenderElements(root.GetChild(i), canvas, result, ref hasBarrier);
		}
	}
	private static int countRecordMajorRuns(List<List<FastRawImage>> records)
	{
		int runCount = 0;
		bool hasPrevious = false;
		BatchKey previous = default;
		for (int recordIndex = 0; recordIndex < records.Count; ++recordIndex)
		{
			List<FastRawImage> elements = records[recordIndex];
			for (int slot = 0; slot < elements.Count; ++slot)
			{
				BatchKey current = new(elements[slot]);
				if (!hasPrevious || !current.equals(previous))
				{
					++runCount;
				}
				previous = current;
				hasPrevious = true;
			}
		}
		return runCount;
	}
	private static int countSOARuns(List<List<FastRawImage>> records, int elementCount)
	{
		int runCount = 0;
		bool hasPrevious = false;
		BatchKey previous = default;
		for (int slot = 0; slot < elementCount; ++slot)
		{
			for (int recordIndex = 0; recordIndex < records.Count; ++recordIndex)
			{
				BatchKey current = new(records[recordIndex][slot]);
				if (!hasPrevious || !current.equals(previous))
				{
					++runCount;
				}
				previous = current;
				hasPrevious = true;
			}
		}
		return runCount;
	}
	private static bool hasSOAAncestor(Transform root, FastCanvas canvas)
	{
		Transform current = root != null ? root.parent : null;
		while (current != null)
		{
			if (current.TryGetComponent(out FastSOARenderGroup group) && group.isActiveAndEnabled)
			{
				return true;
			}
			if (current == canvas.transform)
			{
				break;
			}
			current = current.parent;
		}
		return false;
	}
	private static string getHierarchyPath(Transform transform)
	{
		if (transform == null)
		{
			return "null";
		}
		string path = transform.name;
		Transform current = transform.parent;
		while (current != null)
		{
			path = current.name + "/" + path;
			current = current.parent;
		}
		return transform.gameObject.scene.name + ":" + path;
	}
}
