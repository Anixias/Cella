using System.Runtime.InteropServices;
using Celvi.Compiler;
using Celvi.Compiler.Projects;

namespace Celvi.Launcher;

internal static class Home
{
	public static string Directory => Environment.GetEnvironmentVariable("CELVI_HOME") is { Length: > 0 } home
		? Path.GetFullPath(home)
		: OperatingSystem.IsWindows()
			? @"C:\celvi"
			: Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".celvi");
	
	public static string HostName => OperatingSystemName + "-" +
	                                 RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant();
	
	private static string OperatingSystemName => OperatingSystem.IsWindows()
		? "win"
		: OperatingSystem.IsLinux()
			? "linux"
			: throw new LauncherException("Celvi doesn't run on this operating system");
	
	public static string Executable(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;
	
	public static string GetVersionDirectory(SemanticVersion version) => Path.Combine(Directory, version.ToString());
	
	public static List<SemanticVersion> FindInstalledVersions()
	{
		if (!System.IO.Directory.Exists(Directory))
			return [];
		
		return System.IO.Directory.EnumerateDirectories(Directory)
			.Select(static directory => SemanticVersion.Parse(Path.GetFileName(directory)))
			.OfType<SemanticVersion>()
			.Where(static version =>
				File.Exists(Path.Combine(GetVersionDirectory(version), ComponentVersions.FileName)))
			.OrderDescending()
			.ToList();
	}
	
	public static ComponentVersions ReadComponents(SemanticVersion version) =>
		ComponentVersions.Load(GetVersionDirectory(version)) ??
		throw new LauncherException($"Celvi {version} is missing its {ComponentVersions.FileName}");
	
	public static string BindDirectory => Path.Combine(Directory, "bind");
	
	public static string GetBindDirectory(SemanticVersion version) => Path.Combine(BindDirectory, version.ToString());
	
	public static SemanticVersion? FindInstalledBind() => System.IO.Directory.Exists(BindDirectory)
		? System.IO.Directory.EnumerateDirectories(BindDirectory)
			.Select(static directory => SemanticVersion.Parse(Path.GetFileName(directory)))
			.Where(static version => version is { } found &&
			                         File.Exists(Path.Combine(GetBindDirectory(found), Executable("celvi-bind"))))
			.Max()
		: null;
}