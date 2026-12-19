using System.Collections.Immutable;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Diagnostics;

namespace Celvi.Core.Binding;

public readonly record struct TemplateChoice(TemplateNode Template, int Item, string? ItemName);

public sealed class TemplateTable
{
	public Dictionary<object, ImmutableArray<TemplateChoice>> Choices { get; } =
		new(ReferenceEqualityComparer.Instance);
	
	public List<Diagnostic> Diagnostics { get; } = [];
}

public sealed class TemplateScope(Func<IReadOnlyDictionary<string, Symbol>> bind)
{
	private IReadOnlyDictionary<string, Symbol>? names;
	private bool isBinding;
	
	public static TemplateScope Of(IReadOnlyDictionary<string, Symbol> names) => new(() => names);
	
	public Symbol? Resolve(string name)
	{
		if (names is null)
		{
			if (isBinding)
				return null;
			
			isBinding = true;
			names = bind();
			isBinding = false;
		}
		
		return names.GetValueOrDefault(name);
	}
}