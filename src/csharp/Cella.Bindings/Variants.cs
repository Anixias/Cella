namespace Cella.Bindings;

internal static class Variants
{
	public static string Merge(IReadOnlyList<LibraryBindings> bindings,
		Func<LibraryBindings, IEnumerable<string>> getItems, string separator,
		Func<BindingTarget, string, string> writeVariant)
	{
		var items = bindings.Select(entry => getItems(entry).ToArray()).ToArray();
		var shared = items.Select(static texts => texts.AsEnumerable()).Aggregate(Enumerable.Intersect).ToHashSet();
		var sections = bindings
			.Zip(items, (entry, texts) => (entry.Target,
				Text: string.Join(separator, texts.Where(text => !shared.Contains(text)))))
			.Where(static section => section.Text.Length > 0)
			.Select(section => writeVariant(section.Target, section.Text))
			.Prepend(string.Join(separator, items[0].Where(shared.Contains)))
			.Where(static text => text.Length > 0);
		
		return string.Join('\n', sections);
	}
	
	public static string WriteWhen(BindingTarget target, string text) =>
		$"when {target.Flag}\n{{\n{Indent(text)}}}\n";
	
	public static string WriteConditional(BindingTarget target, string text) =>
		$"#if defined({target.Macro})\n{text}#endif\n";
	
	public static string Indent(string text) => text.Length == 0
		? ""
		: string.Concat(text[..^1].Split('\n').Select(static line => line.Length == 0 ? "\n" : $"\t{line}\n"));
}