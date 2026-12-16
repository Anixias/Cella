namespace Celvi.Compiler.Projects;

public static class ProjectSearch
{
	private const string ProjectSearchPattern = "*.celp";
	private const string SolutionFileExtension = ".cels";
	
	public static string? FindSolution(string path) => Directory.Exists(path)
		? FindSolutions(path).FirstOrDefault()
		: IsSolutionFile(path) && File.Exists(path)
			? path
			: null;
	
	public static bool IsSolutionFile(string path) =>
		path.EndsWith(SolutionFileExtension, StringComparison.OrdinalIgnoreCase);
	
	public static string[] FindSolutions(string directory) => FindFiles(directory, $"*{SolutionFileExtension}");
	
	public static IEnumerable<string> FindProjects(string directory)
	{
		var pending = new Queue<string>([directory]);
		while (pending.TryDequeue(out var next))
		{
			foreach (var project in FindFiles(next, ProjectSearchPattern))
				yield return project;
			
			foreach (var subdirectory in FindSubdirectories(next))
				pending.Enqueue(subdirectory);
		}
	}
	
	public static string[] FindFiles(string directory, string pattern) => ReadFolder(() =>
		[..Directory.EnumerateFiles(directory, pattern).Order(StringComparer.Ordinal)]);
	
	public static string[] FindSubdirectories(string directory) => ReadFolder(() =>
	[
		..new DirectoryInfo(directory).EnumerateDirectories()
			.Where(static subdirectory => !subdirectory.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
			                              subdirectory.LinkTarget is null)
			.Select(static subdirectory => subdirectory.Name)
			.Order(StringComparer.Ordinal)
			.Select(name => Path.Join(directory, name))
	]);
	
	private static string[] ReadFolder(Func<string[]> read)
	{
		try
		{
			return read();
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return [];
		}
	}
}