namespace Celvi.Core.Collections;

public static class OrderedCollections
{
	public static OrderedSet<T> ToOrderedSet<T>(this IEnumerable<T> source) => new(source);
	
	public static OrderedSet<T> Without<T>(this IEnumerable<T> source, IEnumerable<T> removed)
	{
		var kept = source.ToOrderedSet();
		kept.ExceptWith(removed);
		return kept;
	}
	
	public static OrderedTable<TKey, TValue> ToOrderedTable<TKey, TValue>(
		this IEnumerable<KeyValuePair<TKey, TValue>> entries) where TKey : notnull => new(entries);
	
	public static IEnumerable<T> FirstOfEach<T, TKey>(this IEnumerable<T> source, Func<T, TKey> getKey,
		IEqualityComparer<TKey>? comparer = null) =>
		source.GroupBy(getKey, comparer).Select(static group => group.First());
}