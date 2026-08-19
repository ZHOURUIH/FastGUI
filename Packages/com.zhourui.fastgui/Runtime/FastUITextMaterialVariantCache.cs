using UnityEngine;

// FastUI的Batch本身已经把Material和Texture作为两个独立渲染状态处理。
// TMP多Atlas页只需要复用原TMP Material，并由FastRawImage/FastTextAtlasRun的Texture绑定具体Atlas页。
// 保留这个兼容入口是为了不让V54已有调用点产生无意义的大范围改动；这里不再创建任何运行时Material Variant。
public static class FastUITextMaterialVariantCache
{
	public static Material acquire(Material baseMaterial, Texture texture)
	{
		return baseMaterial;
	}
	public static void release(Material baseMaterial, Texture texture, Material material)
	{
	}
	public static void refresh(Material baseMaterial)
	{
		FastUIMaskMaterialCache.refresh(baseMaterial);
	}
	public static Texture getMaterialAtlasTexture(Material material)
	{
		if (material == null)
		{
			return null;
		}
		int mainTexID = Shader.PropertyToID("_MainTex");
		return material.HasProperty(mainTexID) ? material.GetTexture(mainTexID) : material.mainTexture;
	}
	public static int getVariantCount()
	{
		return 0;
	}
}
