using System.Text;
using System.Text.Json;
using Celvi.Compiler.Building;
using Celvi.Compiler.Projects;
using Celvi.Core.Binding;
using Celvi.Core.Text;
using Celvi.Diagnostics;

namespace Celvi.Compiler;

internal static class DocsCommand
{
	private const string StandardLibraryAddress = "celvi-std:";
	private const string Metadata = "docs.toml";
	
	private static readonly StringComparer _pathComparer =
		OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
	
	public static async Task<int> RunAsync(string[] args)
	{
		if (Parse(args) is not var (source, folder, targets, rebuilds))
			return 1;
		
		if (rebuilds && !CanReplace(folder))
		{
			Console.WriteLine($"'{folder}' holds files that aren't documentation");
			return 1;
		}
		
		var output = new UniqueOutput(new ConsoleBuildOutput(Environment.CurrentDirectory, false));
		var rows = new OrderedDictionary<ReferenceRow, List<string>>();
		var failed = false;
		foreach (var target in targets)
		{
			var result = await new Builder(new() { Target = target, ChecksOnly = true }, output).BuildAsync(source);
			var requested = result.RequestedProjects.Select(Path.GetFullPath).ToHashSet(_pathComparer);
			var documented = result.Projects.Where(project => requested.Contains(Path.GetFullPath(project.ProjectPath)))
				.ToList();
			
			failed |= !result.Succeeded || documented.SelectMany(static project => project.Diagnostics)
				.Any(static diagnostic => diagnostic is
				{
					Severity: >= DiagnosticSeverity.Warning, Lint: Lints.Documentation or Lints.MissingDocumentation
				});
			
			var classes = documented.SelectMany(static project => project.Models)
				.SelectMany(static model => SemanticClassifier.ClassifyFile(model.Model.References, model.Syntax))
				.DistinctBy(static token => (token.Location.Source.FilePath, token.Location.Range))
				.ToDictionary(static token => (token.Location.Source.FilePath, token.Location.Range), ClassOf);
			
			foreach (var row in documented.SelectMany(project =>
				         project.Documentation?.ListReference(RootOf, ClassAt) ?? []))
			{
				var found = rows.GetOrAdd(row);
				if (!found.Contains(target.ToSystem().ToString()))
					found.Add(target.ToSystem().ToString());
			}
			
			continue;
			
			string? ClassAt(SourceLocation location) =>
				classes.GetValueOrDefault((location.Source.FilePath, location.Range));
			
			string? RootOf(Documentation documentation)
			{
				if (documented.Any(project => project.Documentation == documentation))
					return "";
				
				return result.Projects.Any(project => project.IsBundled && project.Documentation == documentation)
					? StandardLibraryAddress
					: null;
			}
		}
		
		if (failed && rows.Count == 0)
			return 1;
		
		if (rebuilds && Directory.Exists(folder))
			Directory.Delete(folder, true);
		
		var systems = targets.Select(static target => target.ToSystem().ToString()).Distinct().Count();
		var pages = rows.GroupBy(static pair => pair.Key.Page)
			.OrderBy(static page => page.Key.Module, StringComparer.Ordinal)
			.ThenBy(static page => page.Key.Type is not null)
			.ThenBy(static page => page.Key.Type, StringComparer.Ordinal)
			.ToList();
		
		foreach (var page in pages)
			Write(folder, page.Key.Path,
				Render(page.Key, [..page.Select(pair => (pair.Key, Mark(pair.Value, systems)))]));
		
		Write(folder, "index", string.Join('\n', pages.GroupBy(static page => page.Key.Module)
			.Select(static module => $"# {module.Key}\n" + string.Concat(module.Select(static page =>
				$"- [{page.Key.Title}]({page.Key.Path}.md): {KeywordOf(page).Representation}\n")))));
		
		Directory.CreateDirectory(folder);
		File.WriteAllText(Path.Combine(folder, Metadata), $"CelviVersion = \"{SemanticVersion.Current}\"\n",
			new UTF8Encoding(false));
		
		output.ReportOutput("Documentation", folder);
		return failed ? 1 : 0;
	}
	
	private static bool CanReplace(string folder) =>
		!Directory.Exists(folder) || !Directory.EnumerateFileSystemEntries(folder).Any() ||
		File.Exists(Path.Combine(folder, Metadata)) && Directory
			.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
			.All(path => path == Path.Combine(folder, Metadata) || Path.GetExtension(path) == ".md");
	
	private static TokenType KeywordOf(IGrouping<ReferencePage, KeyValuePair<ReferenceRow, List<string>>> page) =>
		page.Key.Type is null
			? TokenType.KeywordMod
			: page.Select(static pair => pair.Key.Keyword).FirstOrDefault(static keyword => keyword is not null) ??
			  TokenType.KeywordImpl;
	
	private static string ClassOf(ClassifiedToken token) => string.Join('.', Enum.GetValues<SemanticModifiers>()
		.Where(modifier => modifier != SemanticModifiers.None && token.Modifiers.HasFlag(modifier))
		.Select(static modifier => modifier.ToString())
		.Prepend(token.Kind.ToString())
		.Select(JsonNamingPolicy.CamelCase.ConvertName));
	
	private static string Mark(List<string> found, int systems) =>
		found.Count == systems ? "" : string.Join(", ", found);
	
	private static string Render(ReferencePage page, List<(ReferenceRow Row, string Mark)> rows)
	{
		var text = new StringBuilder($"# {page.Title}\n");
		var heads = rows.Where(static entry => entry.Row.Kind == ReferenceKind.Description).ToList();
		foreach (var (row, mark) in heads)
			Append(text, row, mark, "");
		
		var kinds = rows.Where(static entry => entry.Row.Kind != ReferenceKind.Description)
			.OrderBy(static entry => entry.Row.Kind)
			.ThenBy(static entry => entry.Row.Name, StringComparer.OrdinalIgnoreCase)
			.ThenBy(static entry => entry.Row.Name, StringComparer.Ordinal)
			.GroupBy(static entry => entry.Row.Kind)
			.Select(static kind => (kind.Key, Names: kind.GroupBy(static entry => entry.Row.Name).ToList()))
			.ToList();
		
		foreach (var (kind, names) in kinds)
		{
			text.Append($"\n| {TitleOf(kind)} | |\n|---|---|\n");
			foreach (var name in names)
				text.Append($"| {Cell(name.ToList())} | {name.Select(static entry => entry.Row.Summary)
					.FirstOrDefault(static summary => summary.Length > 0)} |\n");
		}
		
		foreach (var (kind, names) in kinds.Where(static kind => HasDetails(kind.Key)))
		{
			text.Append($"\n## {TitleOf(kind)}\n");
			foreach (var name in names)
			{
				text.Append($"\n### `{name.Key}`\n");
				foreach (var (row, mark) in name)
					Append(text, row, mark, heads.Count > 1 ? row.Owner : "");
			}
		}
		
		return text.ToString();
	}
	
	private static bool HasDetails(ReferenceKind kind) => kind is >= ReferenceKind.Cases and <= ReferenceKind.Operators;
	
	private static string Cell(List<(ReferenceRow Row, string Mark)> entries)
	{
		var (row, _) = entries[0];
		var name = row.Link is { } link ? $"[`{row.Name}{row.Parameters}`]({link})" : $"`{row.Name}{row.Parameters}`";
		if (HasDetails(row.Kind))
			name = $"[`{row.Name}`](#{row.Name})";
		
		var marks = entries.Select(static entry => entry.Mark).Distinct().ToList();
		return marks is [{ Length: > 0 } mark] ? $"{name} ({mark})" : name;
	}
	
	private static void Append(StringBuilder text, ReferenceRow row, string mark, string owner)
	{
		var tokens = row.SignatureTokens.Length > 0 ? $" tokens={row.SignatureTokens}" : "";
		string[] blocks =
		[
			owner.Length > 0 ? $"`{owner}`" : "",
			row.Signature.Length > 0 ? $"```celvi signature{tokens}\n{row.Signature}\n```" : "",
			row.Condition.Length > 0 ? $"When `{row.Condition}`" : "",
			mark.Length > 0 ? $"**{mark}**" : "",
			row.Text
		];
		
		text.Append('\n').AppendJoin("\n\n", blocks.Where(static block => block.Length > 0)).Append('\n');
	}
	
	private static string TitleOf(ReferenceKind kind) => kind switch
	{
		ReferenceKind.ImplementedTraits => "Traits",
		ReferenceKind.Implementations => "Implemented by",
		_ => kind.ToString()
	};
	
	private static void Write(string folder, string page, string text)
	{
		var path = Path.Combine(folder, $"{page}.md");
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllText(path, text, new UTF8Encoding(false));
	}
	
	private static (string Source, string Folder, List<TargetTriple> Targets, bool Rebuilds)? Parse(string[] args)
	{
		string? source = null;
		string? folder = null;
		var rebuilds = false;
		var targets = new List<TargetTriple>();
		for (var i = 0; i < args.Length; i++)
		{
			if (args[i] is "--output" or "--target")
			{
				if (i + 1 == args.Length || args[i + 1].StartsWith("--"))
				{
					Console.WriteLine($"Expected a {(args[i] == "--target" ? "target" : "folder")} after '{args[i]}'");
					return null;
				}
				
				if (args[i] == "--output" && folder is not null)
				{
					Console.WriteLine("'--output' is given more than once");
					return null;
				}
				
				if (args[i] == "--output")
					folder = args[++i];
				else if (Program.ParseTarget(args[++i]) is { } target)
					targets.Add(target);
				else
					return null;
			}
			else if (args[i] == "--rebuild")
				rebuilds = true;
			else if (args[i].StartsWith("--"))
			{
				Console.WriteLine($"Unknown option '{args[i]}'");
				return null;
			}
			else if (source is null)
				source = args[i];
			else
			{
				Console.WriteLine($"Unexpected argument '{args[i]}'");
				return null;
			}
		}
		
		source ??= ".";
		folder ??= Path.Combine(Directory.Exists(source) ? source : Path.GetDirectoryName(Path.GetFullPath(source))!,
			"bin", "docs");
		
		return (source, folder, targets is [] ? [TargetTriple.FromHost().WithDefaultAbi()] : targets, rebuilds);
	}
	
	private sealed class UniqueOutput(IBuildOutput output) : IBuildOutput
	{
		private readonly HashSet<string> _written = [];
		private readonly HashSet<(string Path, int Start, string Message)> _reported = [];
		
		public void WriteLine(string text)
		{
			if (_written.Add(text))
				output.WriteLine(text);
		}
		
		public void WriteError(string text) => output.WriteError(text);
		
		public void Report(IEnumerable<Diagnostic> diagnostics) => output.Report(diagnostics.Where(diagnostic =>
			_reported.Add((diagnostic.SourceLocation.Source.FilePath, diagnostic.SourceLocation.Range.Start,
				diagnostic.Message))));
		
		public void ReportOutput(string projectName, string outputPath) => output.ReportOutput(projectName, outputPath);
	}
}