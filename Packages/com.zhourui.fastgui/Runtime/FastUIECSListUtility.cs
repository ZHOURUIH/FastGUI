// FastUI只保留EasyECS当前没有提供，或者还需要先做FastUI实测性能门槛的List算法。
// RemoveRange/InsertRange等结构操作直接使用EasyECS生成API。
// SortFast暂时保留旧Direct Column路径，与EasyECS SortByValue/SortByStart做V55.1同数据性能对照，通过后即可继续删除。
public static class FastUIECSListUtility
{
	public static void EnsureCount(this FastUIIntDataECSList list, int count, int fillValue = 0)
	{
		if (count <= list.Count)
		{
			return;
		}
		list.EnsureCapacity(count);
		while (list.Count < count)
		{
			list.Add(new FastUIIntData { mValue = fillValue });
		}
	}
	public static void SortFast(this FastUIIntDataECSList list)
	{
		int count = list.Count;
		if (count <= 1)
		{
			return;
		}
		var values = list.getValueColumn();
		for (int start = (count - 2) >> 1; start >= 0; --start)
		{
			int root = start;
			while (true)
			{
				int child = root * 2 + 1;
				if (child >= count)
				{
					break;
				}
				if (child + 1 < count && values[child] < values[child + 1])
				{
					++child;
				}
				if (values[root] >= values[child])
				{
					break;
				}
				int temp = values[root];
				values[root] = values[child];
				values[child] = temp;
				root = child;
			}
		}
		for (int end = count - 1; end > 0; --end)
		{
			int temp = values[end];
			values[end] = values[0];
			values[0] = temp;
			int root = 0;
			while (true)
			{
				int child = root * 2 + 1;
				if (child >= end)
				{
					break;
				}
				if (child + 1 < end && values[child] < values[child + 1])
				{
					++child;
				}
				if (values[root] >= values[child])
				{
					break;
				}
				int swap = values[root];
				values[root] = values[child];
				values[child] = swap;
				root = child;
			}
		}
	}
	public static void SortFast(this FastUIRangeDataECSList list)
	{
		int count = list.Count;
		if (count <= 1)
		{
			return;
		}
		var starts = list.getStartColumn();
		var ends = list.getEndColumn();
		for (int start = (count - 2) >> 1; start >= 0; --start)
		{
			int root = start;
			while (true)
			{
				int child = root * 2 + 1;
				if (child >= count)
				{
					break;
				}
				if (child + 1 < count && starts[child] < starts[child + 1])
				{
					++child;
				}
				if (starts[root] >= starts[child])
				{
					break;
				}
				int startValue = starts[root];
				int endValue = ends[root];
				starts[root] = starts[child];
				ends[root] = ends[child];
				starts[child] = startValue;
				ends[child] = endValue;
				root = child;
			}
		}
		for (int end = count - 1; end > 0; --end)
		{
			int startValue = starts[end];
			int endValue = ends[end];
			starts[end] = starts[0];
			ends[end] = ends[0];
			starts[0] = startValue;
			ends[0] = endValue;
			int root = 0;
			while (true)
			{
				int child = root * 2 + 1;
				if (child >= end)
				{
					break;
				}
				if (child + 1 < end && starts[child] < starts[child + 1])
				{
					++child;
				}
				if (starts[root] >= starts[child])
				{
					break;
				}
				int swapStart = starts[root];
				int swapEnd = ends[root];
				starts[root] = starts[child];
				ends[root] = ends[child];
				starts[child] = swapStart;
				ends[child] = swapEnd;
				root = child;
			}
		}
	}
	public static void EnsureCount(this FastUIBoolDataECSList list, int count, bool fillValue = false)
	{
		if (count <= list.Count)
		{
			return;
		}
		list.EnsureCapacity(count);
		while (list.Count < count)
		{
			list.Add(new FastUIBoolData { mValue = fillValue });
		}
	}
	public static void EnsureCount(this FastUISpatialBoundsDataECSList list, int count)
	{
		if (count <= list.Count)
		{
			return;
		}
		list.EnsureCapacity(count);
		while (list.Count < count)
		{
			list.Add(default(FastUISpatialBoundsData));
		}
	}
}
