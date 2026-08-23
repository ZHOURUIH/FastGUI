using UnityEngine;

// 显式标记“业务代码不会访问、运行期局部布局不会变化”的静态FastRawImage叶子。
// Editor菜单会把这些节点Bake到同目录的.FastGUIBaked.prefab；Player只读取Bake结果，不修改Prefab Hierarchy。
// 未标记节点永远不会被自动虚拟化；修改Marker或Prefab布局后需要重新Bake。
[DisallowMultipleComponent]
[AddComponentMenu("FastGUI/Virtualize Static RawImage")]
public sealed class FastUIVirtualizeStaticRawImage : MonoBehaviour
{
}
