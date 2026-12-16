using Celvi.Compiler;
using Celvi.Compiler.Projects;

namespace Celvi.Launcher;

internal static class Pins
{
	public static SemanticVersion? ChooseServer(SemanticVersion? pin, IEnumerable<SemanticVersion> installed,
		Func<SemanticVersion, SemanticVersion> oldestRead)
	{
		if (pin is not { IsDev: false } released)
			return pin;
		
		return installed
			.Where(version => !version.IsDev && version.CompareTo(released) >= 0 &&
			                  released.CompareMinor(oldestRead(version)) >= 0)
			.OrderDescending()
			.Cast<SemanticVersion?>()
			.FirstOrDefault() ?? released;
	}
	
	public static string? FindProjectPath(IEnumerable<string> arguments) =>
		CommandLine.FindPaths([..arguments.TakeWhile(static argument => argument != "--")]).FirstOrDefault();
}