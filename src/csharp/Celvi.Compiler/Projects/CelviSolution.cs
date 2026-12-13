namespace Celvi.Compiler.Projects;

public static class CelviSolution
{
	public const string Projects = "Projects";
	
	public static bool IsSettingPath(IReadOnlyList<string> path) => path is [Projects];
	
	public static List<string> Read(string path, string text, List<ProjectDiagnostic> errors)
	{
		var directory = Path.GetDirectoryName(path)!;
		var solutions = ProjectSearch.FindSolutions(directory).ToList();
		if (solutions.Count > 1)
		{
			errors.AddRange(solutions.Select(solution => ProjectDiagnostic.In(solution,
				"Cannot share a directory with " + string.Join(", ", solutions.Where(other => other != solution)
					.Select(static other => $"'{Path.GetFileName(other)}'")))));
			
			return [];
		}
		
		var reader = CelpReader.Read(text);
		if (reader.Errors.Count > 0)
		{
			errors.AddRange(reader.Errors.Select(error => ProjectDiagnostic.At(path, error.Line, error.Message)));
			return [];
		}
		
		errors.AddRange(reader.Items
			.Select(static item => item.Path[0].Name)
			.Distinct()
			.Where(static name => name != Projects)
			.Select(name => ProjectDiagnostic.In(path, $"Unknown setting '{name}'")));
		
		if (reader.Items.Any(static item => item.Path[0].Name == Projects && !IsStringList(item)))
			errors.Add(ProjectDiagnostic.In(path, $"'{Projects}' must be a list of strings"));
		
		var projects = new List<string>();
		foreach (var entry in reader.ListEntries.Where(static entry => entry.Setting == Projects))
		{
			var project = Path.GetFullPath(Path.Combine(directory, entry.Value));
			var problem = !File.Exists(project) ? $"Project '{entry.Value}' not found"
				: !CelviProject.IsProjectFile(project) ? $"'{entry.Value}' is not a project file"
				: null;
			
			if (problem is null)
				projects.Add(project);
			else
				errors.Add(ProjectDiagnostic.At(path, reader.GetLine(entry.Start), problem));
		}
		
		return projects;
	}
	
	private static bool IsStringList(CelpItem item) => item is { Path.Length: 1, Value: List<object?> elements } &&
	                                                   elements.All(static element => element is string);
}
