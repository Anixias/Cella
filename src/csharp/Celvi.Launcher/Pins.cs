using Celvi.Compiler;
using Celvi.Compiler.Projects;
using CsToml;
using CsToml.Error;
using CsToml.Values;

namespace Celvi.Launcher;

internal static class Pins
{
	public static SemanticVersion? FindHighest(string path)
	{
		return FindProjects(path).Select(ReadPin).OfType<SemanticVersion>().OrderDescending().Cast<SemanticVersion?>()
			.FirstOrDefault();
	}
	
	private static IEnumerable<string> FindProjects(string path)
	{
		if (ProjectSearch.FindSolution(path) is { } solution)
			return ReadSolution(solution);
		
		if (File.Exists(path))
			return [path];
		
		return Directory.Exists(path) ? ProjectSearch.FindProjects(path) : [];
	}
	
	private static List<string> ReadSolution(string solution)
	{
		try
		{
			var listed = CsTomlSerializer.Deserialize<TomlDocument>(File.ReadAllBytes(solution)).RootNode["Projects"u8];
			if (!listed.TryGetArray(out var entries))
				return [];
			
			var folder = Path.GetDirectoryName(Path.GetFullPath(solution))!;
			return
			[
				..entries.Where(static entry => entry.Type == TomlValueType.String)
					.Select(entry => Path.Combine(folder, entry.GetString()))
					.Where(File.Exists)
			];
		}
		catch (Exception exception) when (exception is CsTomlSerializeException or IOException)
		{
			return [];
		}
	}
	
	public static string? FindProjectPath(IEnumerable<string> arguments) =>
		CommandLine.FindPaths([..arguments.TakeWhile(static argument => argument != "--")]).FirstOrDefault();
	
	private static SemanticVersion? ReadPin(string project)
	{
		try
		{
			return ProjectPin.Read(File.ReadAllBytes(project));
		}
		catch (IOException)
		{
			return null;
		}
	}
}