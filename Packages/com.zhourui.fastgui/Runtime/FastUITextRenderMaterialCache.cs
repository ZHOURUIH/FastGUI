using System.Collections.Generic;
using UnityEngine;

// FastText最终GPU渲染统一使用标准UV0 Float2，不再依赖TMP专用Float4/TexCoord1 Vertex Layout。
// 每个源Material+Atlas Texture只创建一个共享Runtime Material，直接把_MainTex写进Material本身，
// 从而避免文字正确性依赖SubMesh MaterialPropertyBlock是否被Unity在其他状态切换中保留。
public static class FastUITextRenderMaterialCache
{
	private struct Key
	{
		public int mSourceID;
		public int mTextureID;
		public Key(Material source, Texture texture)
		{
			mSourceID = source != null ? source.GetInstanceID() : 0;
			mTextureID = texture != null ? texture.GetInstanceID() : 0;
		}
		public override int GetHashCode()
		{
			unchecked
			{
				return mSourceID * 397 ^ mTextureID;
			}
		}
		public override bool Equals(object obj)
		{
			return obj is Key other && mSourceID == other.mSourceID && mTextureID == other.mTextureID;
		}
	}
	private sealed class Entry
	{
		public Material mSource;
		public Texture mTexture;
		public Material mRuntime;
	}
	private static readonly Dictionary<Key, Entry> mEntries = new();
	private static readonly int MAIN_TEX_ID = Shader.PropertyToID("_MainTex");
	private static readonly int FACE_COLOR_ID = Shader.PropertyToID("_FaceColor");
	private static readonly int FACE_DILATE_ID = Shader.PropertyToID("_FaceDilate");
	private static readonly int OUTLINE_COLOR_ID = Shader.PropertyToID("_OutlineColor");
	private static readonly int OUTLINE_WIDTH_ID = Shader.PropertyToID("_OutlineWidth");
	private static readonly int OUTLINE_SOFTNESS_ID = Shader.PropertyToID("_OutlineSoftness");
	private static Shader mShader;
	private static bool mShaderErrorLogged;
	public static Material get(Material source, Texture texture)
	{
		if (source == null)
		{
			return null;
		}
		texture ??= source.mainTexture;
		Key key = new(source, texture);
		if (mEntries.TryGetValue(key, out Entry entry) && entry.mSource == source && entry.mTexture == texture && entry.mRuntime != null)
		{
			return entry.mRuntime;
		}
		Shader shader = getShader();
		if (shader == null)
		{
			return source;
		}
		Material runtime = new Material(shader)
		{
			name = source.name + " [FastUI Text UV0]",
			hideFlags = HideFlags.HideAndDontSave,
		};
		copyProperties(source, texture, runtime);
		mEntries[key] = new Entry
		{
			mSource = source,
			mTexture = texture,
			mRuntime = runtime,
		};
		return runtime;
	}
	public static void refresh(Material source)
	{
		if (source == null || mEntries.Count == 0)
		{
			return;
		}
		foreach (KeyValuePair<Key, Entry> pair in mEntries)
		{
			Entry entry = pair.Value;
			if (entry.mSource != source || entry.mRuntime == null)
			{
				continue;
			}
			copyProperties(source, entry.mTexture, entry.mRuntime);
			FastUIMaskMaterialCache.refresh(entry.mRuntime);
		}
	}
	public static bool isCompatibilityMaterial(Material material)
	{
		return material != null && material.shader != null && material.shader.name == "FastUI/TMP SDF";
	}
	public static int getCachedMaterialCount() { return mEntries.Count; }
	private static Shader getShader()
	{
		if (mShader != null)
		{
			return mShader;
		}
		mShader = Resources.Load<Shader>("FastUITMPSDF");
		if (mShader == null)
		{
			mShader = Shader.Find("FastUI/TMP SDF");
		}
		if (mShader == null && !mShaderErrorLogged)
		{
			mShaderErrorLogged = true;
			Debug.LogError("[FastUI] 找不到FastUITMPSDF.shader,FastText将回退源Material.");
		}
		return mShader;
	}
	private static void copyProperties(Material source, Texture texture, Material target)
	{
		if (source == null || target == null)
		{
			return;
		}
		if (target.HasProperty(MAIN_TEX_ID))
		{
			target.SetTexture(MAIN_TEX_ID, texture != null ? texture : source.mainTexture);
		}
		copyColor(source, target, FACE_COLOR_ID);
		copyFloat(source, target, FACE_DILATE_ID);
		copyColor(source, target, OUTLINE_COLOR_ID);
		copyFloat(source, target, OUTLINE_WIDTH_ID);
		copyFloat(source, target, OUTLINE_SOFTNESS_ID);
	}
	private static void copyFloat(Material source, Material target, int id)
	{
		if (source.HasProperty(id) && target.HasProperty(id))
		{
			target.SetFloat(id, source.GetFloat(id));
		}
	}
	private static void copyColor(Material source, Material target, int id)
	{
		if (source.HasProperty(id) && target.HasProperty(id))
		{
			target.SetColor(id, source.GetColor(id));
		}
	}
}
