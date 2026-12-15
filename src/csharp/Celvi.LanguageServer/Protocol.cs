using System.Text.Json.Nodes;
using Celvi.Compiler.Projects;
using Celvi.Core.Text;
using Celvi.Diagnostics;

namespace Celvi.LanguageServer;

public static class Protocol
{
	private const int ErrorSeverity = 1;
	private const int WarningSeverity = 2;
	private const int HintSeverity = 4;
	private const int UnnecessaryTag = 1;
	
	public static StringComparer PathComparer { get; } =
		OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
	
	public static string ToPath(string uri)
	{
		var parsed = new Uri(uri);
		var path = Uri.UnescapeDataString(parsed.AbsolutePath);
		if (!OperatingSystem.IsWindows())
			return Path.GetFullPath(path);
		
		if (path is ['/', var drive, ':', ..] && char.IsAsciiLetter(drive))
			path = path[1..];
		
		return Path.GetFullPath(parsed.Host.Length > 0 ? $@"\\{parsed.Host}{path}" : path);
	}
	
	public static string ToUri(string path) => new Uri(path).AbsoluteUri;
	
	public static JsonObject Notification(string method, JsonNode? parameters) => new()
	{
		["jsonrpc"] = "2.0",
		["method"] = method,
		["params"] = parameters
	};
	
	public static JsonObject Request(string id, string method) => new()
	{
		["jsonrpc"] = "2.0",
		["id"] = id,
		["method"] = method
	};
	
	public static JsonObject Response(JsonNode id, JsonNode? result) => new()
	{
		["jsonrpc"] = "2.0",
		["id"] = id,
		["result"] = result?.Parent is null ? result : result.DeepClone()
	};
	
	public static JsonObject ErrorResponse(JsonNode? id, int code, string message) => new()
	{
		["jsonrpc"] = "2.0",
		["id"] = id,
		["error"] = new JsonObject { ["code"] = code, ["message"] = message }
	};
	
	public static JsonObject? ToUnnecessaryLsp(Diagnostic diagnostic) => diagnostic.UnnecessaryLocation is { } location
		? ToUnnecessaryLsp(location, diagnostic.Message)
		: null;
	
	public static JsonObject ToInactiveLsp(SourceLocation location) => ToUnnecessaryLsp(location, "Inactive code");
	
	private static JsonObject ToUnnecessaryLsp(SourceLocation location, string message) => new()
	{
		["range"] = ToRange(location),
		["severity"] = HintSeverity,
		["source"] = "celvi",
		["message"] = message,
		["tags"] = new JsonArray(UnnecessaryTag)
	};
	
	public static JsonObject ToLsp(Diagnostic diagnostic)
	{
		var (source, range) = diagnostic.SourceLocation;
		var message = diagnostic.Hints.IsEmpty
			? diagnostic.Message
			: $"{diagnostic.Message}\n{string.Join("\n", diagnostic.Hints)}";
		
		var converted = new JsonObject
		{
			["range"] = new JsonObject
			{
				["start"] = ToPosition(source, range.Start),
				["end"] = ToPosition(source, range.End)
			},
			["severity"] = ToSeverity(diagnostic.Severity),
			["source"] = "celvi",
			["message"] = message
		};
		
		if (diagnostic.Lint is { } lint)
			converted["code"] = lint;
		
		return converted;
	}
	
	public static JsonObject ToLsp(ProjectDiagnostic diagnostic, string? text)
	{
		var line = Math.Max(diagnostic.Line - 1, 0);
		var content = text?.Split('\n').ElementAtOrDefault(line)?.TrimEnd() ?? "";
		var start = content.Length - content.TrimStart().Length;
		return new JsonObject
		{
			["range"] = new JsonObject
			{
				["start"] = new JsonObject { ["line"] = line, ["character"] = start },
				["end"] = new JsonObject { ["line"] = line, ["character"] = content.Length }
			},
			["severity"] = ToSeverity(diagnostic.Severity),
			["source"] = "celvi",
			["message"] = diagnostic.Message
		};
	}
	
	private static int ToSeverity(DiagnosticSeverity severity) => severity switch
	{
		DiagnosticSeverity.Error => ErrorSeverity,
		DiagnosticSeverity.Warning => WarningSeverity,
		_ => HintSeverity
	};
	
	public static int ToOffset(string text, int line, int character)
	{
		var offset = 0;
		for (var current = 0; current < line && offset < text.Length; current++)
		{
			var end = text.IndexOf('\n', offset);
			if (end < 0)
				return text.Length;
			
			offset = end + 1;
		}
		
		return Math.Min(offset + character, text.Length);
	}
	
	public static JsonObject ToRange(SourceLocation location) => new()
	{
		["start"] = ToPosition(location.Source, location.Range.Start),
		["end"] = ToPosition(location.Source, location.Range.End)
	};
	
	public static (int Line, int Character) ToLineCharacter(ISource source, int offset)
	{
		if (source.Length == 0)
			return (0, 0);
		
		offset = Math.Clamp(offset, 0, source.Length);
		var (line, _) = source.GetLineColumn(offset);
		var lineStart = source.GetLineRange(line).Start;
		return (Math.Max(line - 1, 0), Math.Max(offset - lineStart, 0));
	}
	
	private static JsonObject ToPosition(ISource source, int offset)
	{
		var (line, character) = ToLineCharacter(source, offset);
		return new JsonObject { ["line"] = line, ["character"] = character };
	}
}