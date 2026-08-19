using System;
using UnityEngine;

// GeometryRange更新结果。
// VertexRangeChanged表示顶点地址发生变化；IndexCountChanged表示实际Quad数量变化；IndexCapacityChanged表示保留Index区间需要重新布局。
public struct FastUIGeometryUpdateResult
{
	public int mVertexStart;
	public int mVertexCount;
	public bool mVertexRangeChanged;
	public bool mIndexCountChanged;
	public bool mIndexCapacityChanged;
	public FastUIGeometryUpdateResult(int vertexStart, int vertexCount, bool vertexRangeChanged, bool indexCountChanged, bool indexCapacityChanged)
	{
		mVertexStart = vertexStart;
		mVertexCount = vertexCount;
		mVertexRangeChanged = vertexRangeChanged;
		mIndexCountChanged = indexCountChanged;
		mIndexCapacityChanged = indexCapacityChanged;
	}
}
// FastUI可变几何的临时构建缓冲。
// Canvas在主线程逐个消费Dirty元素时复用同一个实例，因此不会因为Sliced、Tiled、Filled或Clip反复产生托管数组GC。
// 当前几何仍以Quad为基本存储单元；Clip产生三角形时继续使用退化Quad，DrawOrder只维护一种固定6索引模板。
public sealed class FastUIGeometryBuilder
{
	private struct ClipVertex
	{
		public Vector3 mCanvasPosition;
		public Vector3 mClipPosition;
		public Vector2 mUV;
		public Vector4 mTMPUV0;
		public Vector2 mTMPUV2;
		public Color32 mColor;
		public ClipVertex(Vector3 canvasPosition, Vector3 clipPosition, Vector2 uv, Vector4 tmpUV0, Vector2 tmpUV2, Color32 color)
		{
			mCanvasPosition = canvasPosition;
			mClipPosition = clipPosition;
			mUV = uv;
			mTMPUV0 = tmpUV0;
			mTMPUV2 = tmpUV2;
			mColor = color;
		}
	}
	private enum ClipEdge : byte
	{
		Left,
		Right,
		Bottom,
		Top,
	}
	private const float CLIP_EPSILON = 0.00001f;
	// 这里只是单个Dirty元素构建期间复用的Scratch Buffer，不保存跨帧业务状态。
	// 持久顶点仍统一存放在EasyECS；Scratch使用数组可以避免每处理一个元素都触发ECS结构变化和Column重新获取。
	private Vector3[] mPositions = new Vector3[16];
	private Vector2[] mUVs = new Vector2[16];
	private Vector4[] mTMPUV0s = new Vector4[16];
	private Vector2[] mTMPUV2s = new Vector2[16];
	private Color32[] mColors = new Color32[16];
	private Vector3[] mClipOutputPositions = new Vector3[32];
	private Vector2[] mClipOutputUVs = new Vector2[32];
	private Vector4[] mClipOutputTMPUV0s = new Vector4[32];
	private Vector2[] mClipOutputTMPUV2s = new Vector2[32];
	private Color32[] mClipOutputColors = new Color32[32];
	private ClipVertex[] mClipPolygonA = new ClipVertex[12];
	private ClipVertex[] mClipPolygonB = new ClipVertex[12];
	private int mVertexCount;
	private bool mHasVertexColors;
	private bool mHasTMPVertexData;
	public int getVertexCount()
	{
		return mVertexCount;
	}
	public int getQuadCount()
	{
		return mVertexCount >> 2;
	}
	public Vector3[] getPositions()
	{
		return mPositions;
	}
	public Vector2[] getUVs()
	{
		return mUVs;
	}
	public Vector4[] getTMPUV0s()
	{
		return mTMPUV0s;
	}
	public Vector2[] getTMPUV2s()
	{
		return mTMPUV2s;
	}
	public Color32[] getColors()
	{
		return mColors;
	}
	public bool hasVertexColors()
	{
		return mHasVertexColors;
	}
	public bool hasTMPVertexData()
	{
		return mHasTMPVertexData;
	}
	public void Clear()
	{
		mVertexCount = 0;
		mHasVertexColors = false;
		mHasTMPVertexData = false;
	}
	// 添加一个标准Quad。顶点顺序始终沿多边形边界保持一致，DrawOrder据此生成固定索引模板。
	public void AddQuad(
		Vector3 bottomLeft,
		Vector3 topLeft,
		Vector3 topRight,
		Vector3 bottomRight,
		Vector2 uvBottomLeft,
		Vector2 uvTopLeft,
		Vector2 uvTopRight,
		Vector2 uvBottomRight)
	{
		ensureCapacity(mVertexCount + 4);
		int start = mVertexCount;
		mPositions[start + 0] = bottomLeft;
		mPositions[start + 1] = topLeft;
		mPositions[start + 2] = topRight;
		mPositions[start + 3] = bottomRight;
		mUVs[start + 0] = uvBottomLeft;
		mUVs[start + 1] = uvTopLeft;
		mUVs[start + 2] = uvTopRight;
		mUVs[start + 3] = uvBottomRight;
		mVertexCount += 4;
	}
	public void AddQuad(
		Vector3 bottomLeft,
		Vector3 topLeft,
		Vector3 topRight,
		Vector3 bottomRight,
		Vector2 uvBottomLeft,
		Vector2 uvTopLeft,
		Vector2 uvTopRight,
		Vector2 uvBottomRight,
		Color32 color)
	{
		int start = mVertexCount;
		AddQuad(bottomLeft, topLeft, topRight, bottomRight, uvBottomLeft, uvTopLeft, uvTopRight, uvBottomRight);
		mColors[start + 0] = color;
		mColors[start + 1] = color;
		mColors[start + 2] = color;
		mColors[start + 3] = color;
		mHasVertexColors = true;
	}
	// 添加TMP兼容Quad。UV0使用Vector4，UV2写入第二套纹理坐标；普通Image仍不会触碰这两组Scratch数据。
	public void AddTMPQuad(
		Vector3 bottomLeft,
		Vector3 topLeft,
		Vector3 topRight,
		Vector3 bottomRight,
		Vector4 uv0BottomLeft,
		Vector4 uv0TopLeft,
		Vector4 uv0TopRight,
		Vector4 uv0BottomRight,
		Vector2 uv2BottomLeft,
		Vector2 uv2TopLeft,
		Vector2 uv2TopRight,
		Vector2 uv2BottomRight)
	{
		ensureCapacity(mVertexCount + 4);
		int start = mVertexCount;
		mPositions[start + 0] = bottomLeft;
		mPositions[start + 1] = topLeft;
		mPositions[start + 2] = topRight;
		mPositions[start + 3] = bottomRight;
		mUVs[start + 0] = new Vector2(uv0BottomLeft.x, uv0BottomLeft.y);
		mUVs[start + 1] = new Vector2(uv0TopLeft.x, uv0TopLeft.y);
		mUVs[start + 2] = new Vector2(uv0TopRight.x, uv0TopRight.y);
		mUVs[start + 3] = new Vector2(uv0BottomRight.x, uv0BottomRight.y);
		mTMPUV0s[start + 0] = uv0BottomLeft;
		mTMPUV0s[start + 1] = uv0TopLeft;
		mTMPUV0s[start + 2] = uv0TopRight;
		mTMPUV0s[start + 3] = uv0BottomRight;
		mTMPUV2s[start + 0] = uv2BottomLeft;
		mTMPUV2s[start + 1] = uv2TopLeft;
		mTMPUV2s[start + 2] = uv2TopRight;
		mTMPUV2s[start + 3] = uv2BottomRight;
		mVertexCount += 4;
		mHasTMPVertexData = true;
	}
	public void AddTMPQuad(
		Vector3 bottomLeft,
		Vector3 topLeft,
		Vector3 topRight,
		Vector3 bottomRight,
		Vector4 uv0BottomLeft,
		Vector4 uv0TopLeft,
		Vector4 uv0TopRight,
		Vector4 uv0BottomRight,
		Vector2 uv2BottomLeft,
		Vector2 uv2TopLeft,
		Vector2 uv2TopRight,
		Vector2 uv2BottomRight,
		Color32 color)
	{
		int start = mVertexCount;
		AddTMPQuad(bottomLeft, topLeft, topRight, bottomRight, uv0BottomLeft, uv0TopLeft, uv0TopRight, uv0BottomRight,
			uv2BottomLeft, uv2TopLeft, uv2TopRight, uv2BottomRight);
		mColors[start + 0] = color;
		mColors[start + 1] = color;
		mColors[start + 2] = color;
		mColors[start + 3] = color;
		mHasVertexColors = true;
	}
	public void AddQuad(Rect positionRect, Rect uvRect)
	{
		AddQuad(
			new Vector3(positionRect.xMin, positionRect.yMin, 0.0f),
			new Vector3(positionRect.xMin, positionRect.yMax, 0.0f),
			new Vector3(positionRect.xMax, positionRect.yMax, 0.0f),
			new Vector3(positionRect.xMax, positionRect.yMin, 0.0f),
			new Vector2(uvRect.xMin, uvRect.yMin),
			new Vector2(uvRect.xMin, uvRect.yMax),
			new Vector2(uvRect.xMax, uvRect.yMax),
			new Vector2(uvRect.xMax, uvRect.yMin)
		);
	}
	// Filled Radial和Clip都可能产生三角形。为了让整个FastUI继续只维护一种索引模板，
	// 三角形使用“第3/4顶点重合”的退化Quad表示，第二个三角形面积为0，不需要额外索引格式。
	public void AddTriangle(Vector3 p0, Vector3 p1, Vector3 p2, Vector2 uv0, Vector2 uv1, Vector2 uv2)
	{
		AddQuad(p0, p1, p2, p2, uv0, uv1, uv2, uv2);
	}
	// 用任意RectTransform局部矩形裁剪当前Canvas局部几何。
	// canvasToClip负责把Canvas顶点转换到Clip局部空间，因此旋转/缩放Clip仍然是精确矩形裁剪，而不是Canvas AABB近似。
	// 完全位于Clip内部的Quad直接原样复制，常见路径仍保持4顶点；只有真实穿过Clip边界时才做多边形裁剪和三角化。
	public void ClipAgainstRect(Matrix4x4 canvasToClip, Rect clipRect)
	{
		if (mVertexCount <= 0)
		{
			return;
		}
		if (clipRect.width <= 0.0f || clipRect.height <= 0.0f)
		{
			mVertexCount = 0;
			return;
		}
		int sourceVertexCount = mVertexCount;
		int outputVertexCount = 0;
		ensureClipOutputCapacity(Mathf.Max(sourceVertexCount, 16));
		for (int vertexStart = 0; vertexStart < sourceVertexCount; vertexStart += 4)
		{
			int polygonCount = prepareClipPolygon(vertexStart, canvasToClip, clipRect, out bool allInside);
			if (allInside)
			{
				ensureClipOutputCapacity(outputVertexCount + 4);
				copySourceQuad(vertexStart, outputVertexCount);
				outputVertexCount += 4;
				continue;
			}
			if (polygonCount <= 0)
			{
				continue;
			}
			polygonCount = clipPolygon(polygonCount, clipRect, ClipEdge.Left);
			polygonCount = clipPolygon(polygonCount, clipRect, ClipEdge.Right);
			polygonCount = clipPolygon(polygonCount, clipRect, ClipEdge.Bottom);
			polygonCount = clipPolygon(polygonCount, clipRect, ClipEdge.Top);
			polygonCount = removeDuplicatePolygonVertices(polygonCount);
			if (polygonCount < 3)
			{
				continue;
			}
			if (polygonCount == 4)
			{
				ensureClipOutputCapacity(outputVertexCount + 4);
				for (int i = 0; i < 4; ++i)
				{
					mClipOutputPositions[outputVertexCount + i] = mClipPolygonA[i].mCanvasPosition;
					mClipOutputUVs[outputVertexCount + i] = mClipPolygonA[i].mUV;
					if (mHasTMPVertexData)
					{
						mClipOutputTMPUV0s[outputVertexCount + i] = mClipPolygonA[i].mTMPUV0;
						mClipOutputTMPUV2s[outputVertexCount + i] = mClipPolygonA[i].mTMPUV2;
					}
					if (mHasVertexColors)
					{
						mClipOutputColors[outputVertexCount + i] = mClipPolygonA[i].mColor;
					}
				}
				outputVertexCount += 4;
				continue;
			}
			int triangleCount = polygonCount - 2;
			ensureClipOutputCapacity(outputVertexCount + triangleCount * 4);
			ClipVertex first = mClipPolygonA[0];
			for (int i = 1; i < polygonCount - 1; ++i)
			{
				ClipVertex second = mClipPolygonA[i];
				ClipVertex third = mClipPolygonA[i + 1];
				mClipOutputPositions[outputVertexCount + 0] = first.mCanvasPosition;
				mClipOutputPositions[outputVertexCount + 1] = second.mCanvasPosition;
				mClipOutputPositions[outputVertexCount + 2] = third.mCanvasPosition;
				mClipOutputPositions[outputVertexCount + 3] = third.mCanvasPosition;
				mClipOutputUVs[outputVertexCount + 0] = first.mUV;
				mClipOutputUVs[outputVertexCount + 1] = second.mUV;
				mClipOutputUVs[outputVertexCount + 2] = third.mUV;
				mClipOutputUVs[outputVertexCount + 3] = third.mUV;
				if (mHasTMPVertexData)
				{
					mClipOutputTMPUV0s[outputVertexCount + 0] = first.mTMPUV0;
					mClipOutputTMPUV0s[outputVertexCount + 1] = second.mTMPUV0;
					mClipOutputTMPUV0s[outputVertexCount + 2] = third.mTMPUV0;
					mClipOutputTMPUV0s[outputVertexCount + 3] = third.mTMPUV0;
					mClipOutputTMPUV2s[outputVertexCount + 0] = first.mTMPUV2;
					mClipOutputTMPUV2s[outputVertexCount + 1] = second.mTMPUV2;
					mClipOutputTMPUV2s[outputVertexCount + 2] = third.mTMPUV2;
					mClipOutputTMPUV2s[outputVertexCount + 3] = third.mTMPUV2;
				}
				if (mHasVertexColors)
				{
					mClipOutputColors[outputVertexCount + 0] = first.mColor;
					mClipOutputColors[outputVertexCount + 1] = second.mColor;
					mClipOutputColors[outputVertexCount + 2] = third.mColor;
					mClipOutputColors[outputVertexCount + 3] = third.mColor;
				}
				outputVertexCount += 4;
			}
		}
		Vector3[] oldPositions = mPositions;
		Vector2[] oldUVs = mUVs;
		Vector4[] oldTMPUV0s = mTMPUV0s;
		Vector2[] oldTMPUV2s = mTMPUV2s;
		Color32[] oldColors = mColors;
		mPositions = mClipOutputPositions;
		mUVs = mClipOutputUVs;
		mTMPUV0s = mClipOutputTMPUV0s;
		mTMPUV2s = mClipOutputTMPUV2s;
		mColors = mClipOutputColors;
		mClipOutputPositions = oldPositions;
		mClipOutputUVs = oldUVs;
		mClipOutputTMPUV0s = oldTMPUV0s;
		mClipOutputTMPUV2s = oldTMPUV2s;
		mClipOutputColors = oldColors;
		mVertexCount = outputVertexCount;
	}
	private int prepareClipPolygon(int vertexStart, Matrix4x4 canvasToClip, Rect clipRect, out bool allInside)
	{
		allInside = true;
		for (int i = 0; i < 4; ++i)
		{
			Vector3 canvasPosition = mPositions[vertexStart + i];
			Vector3 clipPosition = canvasToClip.MultiplyPoint3x4(canvasPosition);
			Color32 color = mHasVertexColors ? mColors[vertexStart + i] : default;
			Vector2 uv = mUVs[vertexStart + i];
			Vector4 tmpUV0 = mHasTMPVertexData ? mTMPUV0s[vertexStart + i] : new Vector4(uv.x, uv.y, 0.0f, 1.0f);
			Vector2 tmpUV2 = mHasTMPVertexData ? mTMPUV2s[vertexStart + i] : default;
			mClipPolygonA[i] = new ClipVertex(canvasPosition, clipPosition, uv, tmpUV0, tmpUV2, color);
			if (!isInsideRect(clipPosition, clipRect))
			{
				allInside = false;
			}
		}
		return 4;
	}
	private int clipPolygon(int inputCount, Rect clipRect, ClipEdge edge)
	{
		if (inputCount <= 0)
		{
			return 0;
		}
		int outputCount = 0;
		ClipVertex previous = mClipPolygonA[inputCount - 1];
		bool previousInside = isInsideEdge(previous.mClipPosition, clipRect, edge);
		for (int i = 0; i < inputCount; ++i)
		{
			ClipVertex current = mClipPolygonA[i];
			bool currentInside = isInsideEdge(current.mClipPosition, clipRect, edge);
			if (currentInside)
			{
				if (!previousInside)
				{
					mClipPolygonB[outputCount++] = intersectEdge(previous, current, clipRect, edge);
				}
				mClipPolygonB[outputCount++] = current;
			}
			else if (previousInside)
			{
				mClipPolygonB[outputCount++] = intersectEdge(previous, current, clipRect, edge);
			}
			previous = current;
			previousInside = currentInside;
		}
		ClipVertex[] swap = mClipPolygonA;
		mClipPolygonA = mClipPolygonB;
		mClipPolygonB = swap;
		return outputCount;
	}
	private ClipVertex intersectEdge(ClipVertex start, ClipVertex end, Rect clipRect, ClipEdge edge)
	{
		float t;
		switch (edge)
		{
			case ClipEdge.Left:
				t = safeInverseLerp(start.mClipPosition.x, end.mClipPosition.x, clipRect.xMin);
				break;
			case ClipEdge.Right:
				t = safeInverseLerp(start.mClipPosition.x, end.mClipPosition.x, clipRect.xMax);
				break;
			case ClipEdge.Bottom:
				t = safeInverseLerp(start.mClipPosition.y, end.mClipPosition.y, clipRect.yMin);
				break;
			default:
				t = safeInverseLerp(start.mClipPosition.y, end.mClipPosition.y, clipRect.yMax);
				break;
		}
		t = Mathf.Clamp01(t);
		return new ClipVertex(
			Vector3.LerpUnclamped(start.mCanvasPosition, end.mCanvasPosition, t),
			Vector3.LerpUnclamped(start.mClipPosition, end.mClipPosition, t),
			Vector2.LerpUnclamped(start.mUV, end.mUV, t),
			Vector4.LerpUnclamped(start.mTMPUV0, end.mTMPUV0, t),
			Vector2.LerpUnclamped(start.mTMPUV2, end.mTMPUV2, t),
			lerpColor(start.mColor, end.mColor, t)
		);
	}
	private float safeInverseLerp(float start, float end, float value)
	{
		float delta = end - start;
		if (Mathf.Abs(delta) <= CLIP_EPSILON)
		{
			return 0.0f;
		}
		return (value - start) / delta;
	}
	private bool isInsideRect(Vector3 position, Rect rect)
	{
		return position.x >= rect.xMin - CLIP_EPSILON && position.x <= rect.xMax + CLIP_EPSILON &&
			position.y >= rect.yMin - CLIP_EPSILON && position.y <= rect.yMax + CLIP_EPSILON;
	}
	private bool isInsideEdge(Vector3 position, Rect rect, ClipEdge edge)
	{
		switch (edge)
		{
			case ClipEdge.Left:
				return position.x >= rect.xMin - CLIP_EPSILON;
			case ClipEdge.Right:
				return position.x <= rect.xMax + CLIP_EPSILON;
			case ClipEdge.Bottom:
				return position.y >= rect.yMin - CLIP_EPSILON;
			default:
				return position.y <= rect.yMax + CLIP_EPSILON;
		}
	}
	private int removeDuplicatePolygonVertices(int count)
	{
		if (count <= 1)
		{
			return count;
		}
		int write = 0;
		for (int read = 0; read < count; ++read)
		{
			ClipVertex value = mClipPolygonA[read];
			if (write > 0 && approximatelySamePosition(mClipPolygonA[write - 1].mClipPosition, value.mClipPosition))
			{
				continue;
			}
			mClipPolygonA[write++] = value;
		}
		if (write > 1 && approximatelySamePosition(mClipPolygonA[0].mClipPosition, mClipPolygonA[write - 1].mClipPosition))
		{
			--write;
		}
		return write;
	}
	private bool approximatelySamePosition(Vector3 a, Vector3 b)
	{
		return Mathf.Abs(a.x - b.x) <= CLIP_EPSILON && Mathf.Abs(a.y - b.y) <= CLIP_EPSILON && Mathf.Abs(a.z - b.z) <= CLIP_EPSILON;
	}
	private void copySourceQuad(int sourceStart, int targetStart)
	{
		for (int i = 0; i < 4; ++i)
		{
			mClipOutputPositions[targetStart + i] = mPositions[sourceStart + i];
			mClipOutputUVs[targetStart + i] = mUVs[sourceStart + i];
			if (mHasTMPVertexData)
			{
				mClipOutputTMPUV0s[targetStart + i] = mTMPUV0s[sourceStart + i];
				mClipOutputTMPUV2s[targetStart + i] = mTMPUV2s[sourceStart + i];
			}
			if (mHasVertexColors)
			{
				mClipOutputColors[targetStart + i] = mColors[sourceStart + i];
			}
		}
	}
	private void ensureCapacity(int requiredVertexCount)
	{
		if (requiredVertexCount <= mPositions.Length)
		{
			return;
		}
		int capacity = Mathf.NextPowerOfTwo(Mathf.Max(requiredVertexCount, 16));
		Array.Resize(ref mPositions, capacity);
		Array.Resize(ref mUVs, capacity);
		Array.Resize(ref mTMPUV0s, capacity);
		Array.Resize(ref mTMPUV2s, capacity);
		Array.Resize(ref mColors, capacity);
	}
	private void ensureClipOutputCapacity(int requiredVertexCount)
	{
		if (requiredVertexCount <= mClipOutputPositions.Length)
		{
			return;
		}
		int capacity = Mathf.NextPowerOfTwo(Mathf.Max(requiredVertexCount, 32));
		Array.Resize(ref mClipOutputPositions, capacity);
		Array.Resize(ref mClipOutputUVs, capacity);
		Array.Resize(ref mClipOutputTMPUV0s, capacity);
		Array.Resize(ref mClipOutputTMPUV2s, capacity);
		Array.Resize(ref mClipOutputColors, capacity);
	}
	private Color32 lerpColor(Color32 start, Color32 end, float t)
	{
		t = Mathf.Clamp01(t);
		return new Color32(
			(byte)Mathf.RoundToInt(Mathf.LerpUnclamped(start.r, end.r, t)),
			(byte)Mathf.RoundToInt(Mathf.LerpUnclamped(start.g, end.g, t)),
			(byte)Mathf.RoundToInt(Mathf.LerpUnclamped(start.b, end.b, t)),
			(byte)Mathf.RoundToInt(Mathf.LerpUnclamped(start.a, end.a, t))
		);
	}
}
