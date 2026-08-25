using UnityEngine;

// V152：V151 ShaderClip实验已回退到V150正式路径。
// 该兼容壳仅用于“直接覆盖”安装时中和V151遗留源码文件；正式Runtime不再调用这里的任何API。
public static class FastUIRectClipMaterialCache
{
	public static bool isMaterialSupported(Material source) { return false; }
	public static Material acquire(Material source, FastRectMask2D clip, FastCanvas canvas) { return source; }
	public static void release(Material source, FastRectMask2D clip, Material runtimeMaterial) { }
	public static void refreshSource(Material source) { }
	public static void releaseClip(FastRectMask2D clip) { }
	public static void refreshClip(FastRectMask2D clip) { }
	public static void refreshCanvas(FastCanvas canvas) { }
	public static int getCachedMaterialCount() { return 0; }
}
