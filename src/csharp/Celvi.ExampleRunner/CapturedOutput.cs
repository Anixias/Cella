using System.Text;
using System.Text.Json.Nodes;
using Celvi.Compiler.Building;
using Celvi.Diagnostics;

namespace Celvi.ExampleRunner;

internal sealed class CapturedOutput : IBuildOutput
{
	private readonly StringBuilder _log = new();
	private string directory = "";
	
	public string Log => _log.ToString();
	
	public JsonArray Diagnostics { get; private set; } = [];
	
	public void Start(string exampleDirectory)
	{
		directory = exampleDirectory;
		_log.Clear();
		Diagnostics = [];
	}
	
	public void WriteLine(string text) => _log.Append(text).Append('\n');
	
	public void WriteError(string text) => _log.Append(text).Append('\n');
	
	public void Report(IEnumerable<Diagnostic> diagnostics)
	{
		foreach (var diagnostic in diagnostics
			         .OrderBy(static diagnostic => diagnostic.SourceLocation.Source.FilePath, StringComparer.Ordinal)
			         .ThenBy(static diagnostic => diagnostic.Line)
			         .ThenBy(static diagnostic => diagnostic.Column))
			Diagnostics.Add(Describe(diagnostic));
	}
	
	public string? NameInside(string path)
	{
		var relative = Path.GetRelativePath(directory, path);
		return Path.IsPathRooted(relative) || relative == ".." ||
		       relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
			? null
			: relative.Replace('\\', '/');
	}
	
	private JsonObject Describe(Diagnostic diagnostic)
	{
		var (source, range) = diagnostic.SourceLocation;
		var located = range.IsValid && !string.IsNullOrEmpty(source.FilePath);
		return new JsonObject
		{
			["severity"] = diagnostic.Severity.ToString().ToLowerInvariant(),
			["file"] = located ? NameInside(source.FilePath) ?? source.FilePath : source.FilePath,
			["line"] = located ? diagnostic.Line : 0,
			["column"] = located ? diagnostic.Column : 0,
			["length"] = located ? Math.Min(range.End, source.GetLineRange(diagnostic.Line).End) - range.Start : 0,
			["message"] = diagnostic.Message,
			["notes"] = new JsonArray([..diagnostic.Hints.Select(static hint => JsonValue.Create(hint))])
		};
	}
}