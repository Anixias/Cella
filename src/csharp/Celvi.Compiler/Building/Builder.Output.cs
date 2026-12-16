using Celvi.Compiler.Projects;

namespace Celvi.Compiler.Building;

public sealed partial class Builder
{
	private static List<string> CopyOutputFiles(ProjectInfo project, IEnumerable<AssemblyInfo> dependencies,
		IEnumerable<string> libraries, TargetTriple target, string outputDir)
	{
		var problems = new List<string>();
		var copies = new OrderedDictionary<string, string>(ContentFiles.PathComparer);
		foreach (var runtime in libraries.SelectMany(library => FindRuntimeFiles(library, target)))
			Add(Path.GetFileName(runtime), runtime);
		
		IEnumerable<(string Directory, IReadOnlyList<string> Patterns)> sources =
		[
			(project.Directory, project.Project.Content ?? []),
			..dependencies.Where(static dependency => dependency.Directory is not null)
				.Select(static dependency => (dependency.Directory!, (IReadOnlyList<string>)dependency.Content))
		];
		
		foreach (var (directory, patterns) in sources)
		{
			foreach (var relative in patterns.SelectMany(pattern => ContentFiles.Expand(directory, pattern)))
				Add(relative, Path.Combine(directory, relative));
		}
		
		foreach (var (relative, source) in copies)
		{
			if (!CopyIfChanged(source, Path.Combine(outputDir, relative)))
				problems.Add($"Cannot copy '{relative}' to the output");
		}
		
		return problems;
		
		void Add(string relative, string source)
		{
			var full = Path.GetFullPath(source);
			if (!copies.TryGetValue(relative, out var existing))
				copies[relative] = full;
			else if (!ContentFiles.PathComparer.Equals(existing, full))
				problems.Add($"'{relative}' is copied to the output from both '{existing}' and '{full}'");
		}
	}
	
	private static IEnumerable<string> FindRuntimeFiles(string library, TargetTriple target)
	{
		if (!Path.IsPathRooted(library) || !File.Exists(library))
			return [];
		
		if (!target.IsElf)
		{
			var runtime = Path.ChangeExtension(library, ".dll");
			return File.Exists(runtime) ? [runtime] : [];
		}
		
		var name = Path.GetFileName(library);
		return name.EndsWith(".so", StringComparison.Ordinal)
			? ProjectSearch.FindFiles(Path.GetDirectoryName(library)!, $"{name}*")
			: [];
	}
	
	private static bool CopyIfChanged(string source, string destination)
	{
		try
		{
			var original = new FileInfo(source);
			var copy = new FileInfo(destination);
			if (copy.Exists && copy.Length == original.Length && copy.LastWriteTimeUtc == original.LastWriteTimeUtc)
				return true;
			
			Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
			File.Copy(source, destination, true);
			File.SetLastWriteTimeUtc(destination, original.LastWriteTimeUtc);
			return true;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return false;
		}
	}
}