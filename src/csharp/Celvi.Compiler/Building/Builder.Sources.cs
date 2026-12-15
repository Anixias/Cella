using System.Buffers;
using System.Collections.Immutable;
using System.Text;
using Celvi.Compiler.Projects;
using Celvi.Core.Syntax;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;
using Celvi.Diagnostics;

namespace Celvi.Compiler.Building;

public sealed partial class Builder
{
	private sealed record ParsedFile(string Stamp, FileNode? Ast, List<Diagnostic> Diagnostics);
	
	private readonly Dictionary<string, Dictionary<string, ParsedFile>> _parsedFiles = [];
	
	private async Task<(ImmutableArray<FileNode> Files, ImmutableArray<ImportExpression> Imports, DiagnosticList
		Diagnostics, ImmutableArray<SourceLocation> InactiveCode)> ProcessProject(
		ProjectInfo project, ImmutableArray<ProjectInfo> references, IReadOnlyDictionary<string, bool> flags,
		CancellationToken ct = default)
	{
		var files = new List<FileNode>();
		var inactiveCode = new List<SourceLocation>();
		var diagnostics = new DiagnosticList();
		var projectImports = new List<ImportExpression>();
		foreach (var reference in references)
			projectImports.AddRange(await ParseImportList(reference, nameof(CelviProject.Prelude), flags, diagnostics,
				ct));
		
		projectImports.AddRange(await ParseImportList(project, nameof(CelviProject.Imports), flags, diagnostics, ct));
		
		var projectStamp = GetStamp(project.FilePath);
		var known = _parsedFiles.GetValueOrDefault(project.FilePath, []);
		var parsed = new Dictionary<string, ParsedFile>();
		foreach (var path in CelviProject.FindSourceFiles(project.Directory))
		{
			var stamp = $"{projectStamp}|{GetStamp(path)}";
			var file = known.GetValueOrDefault(path) is { } previous && previous.Stamp == stamp
				? previous
				: await ParseFile(project, flags, path, stamp, ct);
			
			parsed[path] = file;
			var ast = file.Ast;
			diagnostics.AddRange(file.Diagnostics);
			inactiveCode.AddRange(ast?.InactiveCode ?? []);
			if (ast is { IsExcluded: false })
				files.Add(ast);
		}
		
		_parsedFiles[project.FilePath] = parsed;
		return ([..files], [..projectImports], diagnostics, [..inactiveCode]);
	}
	
	private async Task<List<ImportExpression>> ParseImportList(ProjectInfo project, string setting,
		IReadOnlyDictionary<string, bool> flags, DiagnosticList diagnostics, CancellationToken ct)
	{
		var entries = project.Project.ImportEntries.Where(entry => entry.Setting == setting).ToList();
		if (entries.Count == 0)
			return [];
		
		var source = new StringSource(await ReadTextAsync(project.FilePath, ct), project.FilePath);
		var imports = new List<ImportExpression>();
		foreach (var entry in entries)
		{
			var span = new SourceLocation(source, new TextRange(entry.Start, entry.End));
			ImmutableArray<Token> tokens = entry.IsExact
				? ScanRange(source, entry.Start, entry.End)
				:
				[
					..new FilteredScanner(new StringSource(entry.Value, project.FilePath))
						.Select(token => token with { SourceLocation = span })
				];
			
			var parser = new FileParser(tokens, Path.GetFileName(project.FilePath), project.FilePath, flags);
			if (parser.ParseImportEntry() is { } import)
				imports.Add(import with
				{
					IsPrelude = setting == nameof(CelviProject.Prelude),
					HasEntryLocations = !entry.IsExact
				});
			
			diagnostics.AddRange(parser.Diagnostics);
		}
		
		return imports;
	}
	
	private static ImmutableArray<Token> ScanRange(StringSource source, int start, int end)
	{
		var scanner = new Scanner(source);
		var tokens = ImmutableArray.CreateBuilder<Token>();
		for (var position = start; position < end;)
		{
			var (token, next) = scanner.ScanToken(position);
			if (token.Type == TokenType.EndOfFile || next <= position)
				break;
			
			if (!token.Type.IsFiltered)
				tokens.Add(token);
			
			position = next;
		}
		
		tokens.Add(Token.EndOfFile(source, end));
		return tokens.ToImmutable();
	}
	
	private async Task<ParsedFile> ParseFile(ProjectInfo project, IReadOnlyDictionary<string, bool> flags,
		string sourcePath, string stamp, CancellationToken ct)
	{
		// TODO Create some kind of StreamSource so the entire file doesn't have to be loaded into memory
		var bytes = await ReadBytesAsync(sourcePath, ct);
		ct.ThrowIfCancellationRequested();
		
		using var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, true);
		var source = new StringSource(await reader.ReadToEndAsync(ct), sourcePath)
		{
			Name = SourcePaths.Relative(project.Directory, sourcePath)
		};
		
		var diagnostics = new List<Diagnostic>();
		if (FindInvalidUtf8(bytes) is { } offset)
			diagnostics.Add(new(DiagnosticSeverity.Error, new SourceLocation(source, new TextRange(offset, offset + 1)),
				"Invalid UTF-8"));
		
		// TODO Change parser to retrieve tokens as needed
		var scanner = new FilteredScanner(source);
		var tokens = scanner.ToImmutableArray();
		ct.ThrowIfCancellationRequested();
		
		var parser = new FileParser(tokens, source.Name, sourcePath, flags)
		{
			Probe = probe,
			Documentation = scanner.Documentation
		};
		
		var ast = parser.Parse();
		diagnostics.AddRange(parser.Diagnostics);
		return new(stamp, ast, diagnostics);
	}
	
	private async Task<byte[]> ReadBytesAsync(string path, CancellationToken ct) =>
		openFiles.TryGetValue(Path.GetFullPath(path), out var text)
			? Encoding.UTF8.GetBytes(text)
			: await File.ReadAllBytesAsync(path, ct);
	
	private async Task<string> ReadTextAsync(string path, CancellationToken ct)
	{
		var bytes = await ReadBytesAsync(path, ct);
		return Encoding.UTF8.GetString(bytes.AsSpan(bytes is [0xEF, 0xBB, 0xBF, ..] ? 3 : 0));
	}
	
	private async Task<Stream> OpenProjectFileAsync(string path, CancellationToken ct) =>
		new MemoryStream(await ReadBytesAsync(path, ct));
	
	private static int? FindInvalidUtf8(byte[] bytes)
	{
		if (bytes is [0xFF, 0xFE, ..] or [0xFE, 0xFF, ..])
			return null;
		
		var start = bytes is [0xEF, 0xBB, 0xBF, ..] ? 3 : 0;
		for (var index = start; index < bytes.Length;)
		{
			if (Rune.DecodeFromUtf8(bytes.AsSpan(index), out _, out var length) != OperationStatus.Done)
				return Encoding.UTF8.GetCharCount(bytes, start, index - start);
			
			index += length;
		}
		
		return null;
	}
}