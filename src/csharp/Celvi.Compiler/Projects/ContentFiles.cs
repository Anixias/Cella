using System.IO.Enumeration;

namespace Celvi.Compiler.Projects;

public static class ContentFiles
{
	private static readonly string[] _outputFolders = ["bin", "obj"];
	
	public static bool HasWildcards(string pattern) => pattern.AsSpan().IndexOfAny('*', '?') >= 0;
	
	public static string? FindProblem(string directory, string pattern)
	{
		if (pattern.Trim().Length == 0)
			return "Cannot use empty paths in 'Content'";
		
		if (Split(pattern).Length == 0)
			return $"'{pattern}' in 'Content' must name files or folders inside the project's folder";
		
		if (Path.IsPathRooted(pattern))
			return $"'{pattern}' in 'Content' must be relative to the project's folder";
		
		if (Split(pattern).Any(static segment => segment == ".."))
			return $"'{pattern}' in 'Content' must stay inside the project's folder";
		
		if (Split(pattern).FirstOrDefault() is { } first && IsOutputFolder(first))
			return $"'{pattern}' in 'Content' is inside the project's output";
		
		return HasWildcards(pattern) || File.Exists(Path.Combine(directory, pattern)) ||
		       Directory.Exists(Path.Combine(directory, pattern))
			? null
			: $"Cannot find '{pattern}' in 'Content'";
	}
	
	public static IEnumerable<string> Expand(string directory, string pattern) =>
		Match(directory, "", Split(pattern), 0).Distinct(PathComparer);
	
	public static StringComparer PathComparer { get; } =
		OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
	
	private static string[] Split(string pattern) =>
		pattern.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries)
			.Where(static segment => segment != ".")
			.ToArray();
	
	private static bool IsOutputFolder(string name) => _outputFolders.Contains(name, PathComparer);
	
	private static IEnumerable<string> Match(string current, string relative, string[] segments, int index)
	{
		if (index == segments.Length)
		{
			if (File.Exists(current))
				return [relative];
			
			return Directory.Exists(current) ? AllFiles(current, relative) : [];
		}
		
		var segment = segments[index];
		if (segment == "**")
			return Match(current, relative, segments, index + 1)
				.Concat(Children(relative, ProjectSearch.FindSubdirectories(current))
					.SelectMany(child => Match(child.Path, child.Relative, segments, index)));
		
		if (!HasWildcards(segment))
		{
			var next = Path.Join(current, segment);
			return relative.Length == 0 && IsOutputFolder(segment)
				? []
				: Match(next, Path.Join(relative, segment), segments, index + 1);
		}
		
		var entries = ProjectSearch.FindFiles(current, "*").Concat(ProjectSearch.FindSubdirectories(current));
		return Children(relative, entries)
			.Where(child => FileSystemName.MatchesSimpleExpression(segment, Path.GetFileName(child.Path),
				OperatingSystem.IsWindows()))
			.SelectMany(child => Match(child.Path, child.Relative, segments, index + 1));
	}
	
	private static IEnumerable<(string Path, string Relative)> Children(string relative, IEnumerable<string> paths) =>
		paths
			.Select(path => (Path: path, Relative: Path.Join(relative, Path.GetFileName(path))))
			.Where(child => relative.Length > 0 || !IsOutputFolder(child.Relative));
	
	private static IEnumerable<string> AllFiles(string directory, string relative) =>
		ProjectSearch.FindFiles(directory, "*").Select(file => Path.Join(relative, Path.GetFileName(file)))
			.Concat(Children(relative, ProjectSearch.FindSubdirectories(directory))
				.SelectMany(static child => AllFiles(child.Path, child.Relative)));
}