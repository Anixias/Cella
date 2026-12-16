using CsToml;
using CsToml.Error;
using CsToml.Values;

namespace Celvi.Compiler.Projects;

public static class ProjectPin
{
	public static SemanticVersion? Read(byte[] project)
	{
		TomlDocument document;
		try
		{
			document = CsTomlSerializer.Deserialize<TomlDocument>(project);
		}
		catch (CsTomlSerializeException)
		{
			return null;
		}
		
		var pin = document.RootNode["CelviVersion"u8];
		return pin.HasValue && pin.ValueType == TomlValueType.String ? SemanticVersion.Parse(pin.GetString()) : null;
	}
	
	public static SemanticVersion? FindHighest(string path) => FindProjects(path)
		.Select(ReadFile)
		.OfType<SemanticVersion>()
		.OrderDescending()
		.Cast<SemanticVersion?>()
		.FirstOrDefault();
	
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
		catch (Exception exception) when (exception is CsTomlSerializeException or IOException or
			                                  UnauthorizedAccessException)
		{
			return [];
		}
	}
	
	private static SemanticVersion? ReadFile(string project)
	{
		try
		{
			return Read(File.ReadAllBytes(project));
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}
}