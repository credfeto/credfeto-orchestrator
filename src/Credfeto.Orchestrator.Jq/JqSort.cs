using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Jq;

// The order jq 1.8.2's sort_by and group_by leave items in (sort_items in jv_aux.c): glibc 2.44's qsort, which is the
// top-down merge sort msort_with_tmp (the heap sort it falls back to needs a failed malloc), over (key, index)
// entries compared by the keys and then by index. With a consistent comparison that is a stable sort; where jv_cmp is
// not transitive (a literal and a double that differ from a third number in different ways) only this exact sequence
// of comparisons gives jq's order.
public static class JqSort
{
    // Sorts items in place as msort_with_tmp does: split at n / 2, sort each half, then merge, taking from the left
    // half while compare(left, right) <= 0
    public static void Sort<T>(Span<T> items, Comparison<T> compare)
    {
        if (items.Length <= 1)
        {
            return;
        }

        MergeSort(items: items, merged: new T[items.Length], compare: compare);
    }

    // sort_items: the items ordered by their keys (keyCompare is jv_cmp's), equal keys keeping their order
    public static IReadOnlyList<T> SortBy<T, TKey>(
        IReadOnlyList<T> items,
        Func<T, TKey> key,
        Comparison<TKey> keyCompare
    )
    {
        Entry<T, TKey>[] entries = new Entry<T, TKey>[items.Count];

        for (int index = 0; index < entries.Length; index++)
        {
            entries[index] = new(Item: items[index], Key: key(items[index]), Index: index);
        }

        Sort(items: entries, compare: (left, right) =>
        {
            int compared = keyCompare(x: left.Key, y: right.Key);

            return compared != 0 ? compared : left.Index.CompareTo(right.Index);
        });

        T[] sorted = new T[entries.Length];

        for (int index = 0; index < entries.Length; index++)
        {
            sorted[index] = entries[index].Item;
        }

        return sorted;
    }

    // jv_group: sort_items, then each run of keys jv_equal to the run's first key is one group
    public static IReadOnlyList<IReadOnlyList<T>> GroupBy<T, TKey>(
        IReadOnlyList<T> items,
        Func<T, TKey> key,
        Comparison<TKey> keyCompare
    )
    {
        IReadOnlyList<T> sorted = SortBy(items: items, key: key, keyCompare: keyCompare);
        List<IReadOnlyList<T>> groups = [];
        List<T>? group = null;
        TKey? groupKey = default;

        foreach (T item in sorted)
        {
            TKey itemKey = key(item);

            if (group is null || keyCompare(x: groupKey!, y: itemKey) != 0)
            {
                group = [];
                groups.Add(group);
                groupKey = itemKey;
            }

            group.Add(item);
        }

        return groups;
    }

    private static void MergeSort<T>(Span<T> items, Span<T> merged, Comparison<T> compare)
    {
        int count = items.Length;

        if (count <= 1)
        {
            return;
        }

        int leftCount = count / 2;
        int rightCount = count - leftCount;
        int left = 0;
        int right = leftCount;

        MergeSort(items: items[..leftCount], merged: merged, compare: compare);
        MergeSort(items: items[leftCount..], merged: merged, compare: compare);

        int written = 0;

        while (leftCount > 0 && rightCount > 0)
        {
            if (compare(x: items[left], y: items[right]) <= 0)
            {
                merged[written++] = items[left++];
                leftCount--;
            }
            else
            {
                merged[written++] = items[right++];
                rightCount--;
            }
        }

        // What is left of the right half is already in place
        items.Slice(start: left, length: leftCount).CopyTo(merged[written..]);
        merged[..(count - rightCount)].CopyTo(items);
    }

    [DebuggerDisplay("Index={Index}")]
    private readonly record struct Entry<T, TKey>(T Item, TKey Key, int Index);
}
