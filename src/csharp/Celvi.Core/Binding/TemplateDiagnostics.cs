using System.Collections.Immutable;
using Celvi.Core.Syntax.Nodes;
using Celvi.Diagnostics;

namespace Celvi.Core.Binding;

public static class TemplateDiagnostics
{
	private static readonly HashSet<string> _writtenCodeLints =
	[
		Lints.Redundant, Lints.RedundantImport, Lints.NeverChanged, Lints.UnreachableCode, Lints.UnusedLocal,
		Lints.UnusedDeclaration, Lints.UnusedImport, Lints.Naming, Lints.Documentation, Lints.MissingDocumentation
	];
	
	public static List<Diagnostic> Merge(IEnumerable<Diagnostic> diagnostics, TemplateTable table,
		IEnumerable<FileNode> files, Func<Diagnostic, IDeclarationNode?> findOwner)
	{
		var copies = FindCopies(table, files);
		var totals = copies.Values
			.Distinct(ChoiceComparer.Instance)
			.GroupBy(static choices => Shape(choices))
			.ToDictionary(static group => group.Key, static group => group.Count());
		
		var merged = new List<Diagnostic>();
		var seen = new HashSet<(Diagnostic Diagnostic, string Shape)>(DiagnosticComparer.Instance);
		var groups = new Dictionary<(Diagnostic Diagnostic, string Shape), List<ImmutableArray<TemplateChoice>>>(
			DiagnosticComparer.Instance);
		
		foreach (var diagnostic in diagnostics)
		{
			if (findOwner(diagnostic) is { } owner && copies.TryGetValue(owner, out var choices))
				groups.GetOrAdd((diagnostic, Shape(choices))).Add(choices);
			else if (seen.Add((diagnostic, "")))
				merged.Add(diagnostic);
		}
		
		foreach (var ((diagnostic, shape), found) in groups)
		{
			var distinct = found.Distinct(ChoiceComparer.Instance).ToList();
			if (distinct.Count == totals[shape])
				merged.Add(diagnostic);
			else if (diagnostic.Severity == DiagnosticSeverity.Error ||
			         !_writtenCodeLints.Contains(diagnostic.Lint ?? ""))
				merged.Add(diagnostic with { Hints = [..diagnostic.Hints, DescribeCopies(distinct)] });
		}
		
		return merged;
	}
	
	private static string DescribeCopies(List<ImmutableArray<TemplateChoice>> copies)
	{
		var names = copies.Select(static choices =>
			$"'{string.Join('.', choices.Select(static choice => choice.ItemName).OfType<string>())}'").ToList();
		
		return names.Count == 1
			? $"In the copy for {names[0]}"
			: $"In the copies for {string.Join(", ", names[..^1])} and {names[^1]}";
	}
	
	private static string Shape(ImmutableArray<TemplateChoice> choices) =>
		string.Join('|', choices.Select(static choice => choice.Template.Keyword.SourceLocation)
			.Select(static location => $"{location.Source.FilePath}:{location.Range.Start}"));
	
	private static Dictionary<IDeclarationNode, ImmutableArray<TemplateChoice>> FindCopies(TemplateTable table,
		IEnumerable<FileNode> files)
	{
		var copies =
			new Dictionary<IDeclarationNode, ImmutableArray<TemplateChoice>>(ReferenceEqualityComparer.Instance);
		
		foreach (var file in files)
			AddCopies(file.Declarations, null, table, copies);
		
		return copies;
	}
	
	private static void AddCopies(IEnumerable<IDeclarationNode> declarations,
		ImmutableArray<TemplateChoice>? inherited, TemplateTable table,
		Dictionary<IDeclarationNode, ImmutableArray<TemplateChoice>> copies)
	{
		foreach (var declaration in declarations)
		{
			var choices = table.Choices.TryGetValue(declaration, out var own) ? own : inherited;
			if (choices is { } found)
				copies[declaration] = found;
			
			IEnumerable<IDeclarationNode> nested = declaration switch
			{
				RecordNode record => record.Members,
				EnumNode enumNode => enumNode.Members,
				TraitNode trait => trait.Members,
				ImplNode impl => impl.Members,
				PropertyNode property => property.Accessors,
				_ => []
			};
			
			AddCopies(nested, choices, table, copies);
		}
	}
	
	private sealed class ChoiceComparer : IEqualityComparer<ImmutableArray<TemplateChoice>>
	{
		public static ChoiceComparer Instance { get; } = new();
		
		public bool Equals(ImmutableArray<TemplateChoice> x, ImmutableArray<TemplateChoice> y) =>
			Shape(x) == Shape(y) && x.Select(static choice => choice.Item)
				.SequenceEqual(y.Select(static choice => choice.Item));
		
		public int GetHashCode(ImmutableArray<TemplateChoice> choices) => Shape(choices).GetHashCode();
	}
	
	private sealed class DiagnosticComparer : IEqualityComparer<(Diagnostic Diagnostic, string Shape)>
	{
		public static DiagnosticComparer Instance { get; } = new();
		
		public bool Equals((Diagnostic Diagnostic, string Shape) x, (Diagnostic Diagnostic, string Shape) y) =>
			x.Shape == y.Shape && x.Diagnostic.IsSameAs(y.Diagnostic);
		
		public int GetHashCode((Diagnostic Diagnostic, string Shape) entry) =>
			HashCode.Combine(entry.Shape, entry.Diagnostic.SourceLocation, entry.Diagnostic.Message);
	}
}