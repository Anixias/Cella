using Celvi.Compiler;
using Celvi.Compiler.Projects;

namespace Celvi.Launcher;

internal static class Installer
{
	public static async Task<int> InstallAsync(string? requested)
	{
		var index = await ReleaseIndexDownload.LoadAsync();
		var version = requested is null
			? index.Latest ?? throw new LauncherException("No release has been published yet")
			: ParseVersion(requested);
		
		if (!index.Releases.TryGetValue(version, out var release))
			throw new LauncherException($"Celvi {version} doesn't exist");
		
		if (release.OldestLauncher is { } oldest && SemanticVersion.Current.CompareTo(oldest) < 0)
			throw new LauncherException($"Celvi {version} needs a newer launcher. Run 'celvi self update'.");
		
		var target = Home.GetVersionDirectory(version);
		if (Directory.Exists(target))
		{
			Console.WriteLine($"Celvi {version} is already installed");
			return 0;
		}
		
		if (!release.Hosts.TryGetValue(Home.HostName, out var host) ||
		    !release.Llvm.TryGetValue(Home.HostName, out var llvm))
			throw new LauncherException($"Celvi {version} isn't available for {Home.HostName}");
		
		var components = release.Toolchains
			.OrderBy(static toolchain => toolchain.Key, StringComparer.Ordinal)
			.Select(static toolchain => (Label: toolchain.Key, Component: toolchain.Value,
				Directory: ComponentVersions.GetToolchainDirectory(Home.Directory, toolchain.Key,
					toolchain.Value.Version)))
			.Prepend(("LLVM", llvm, ComponentVersions.GetLlvmDirectory(Home.Directory, llvm.Version)));
		
		foreach (var (label, component, directory) in components)
		{
			if (!Directory.Exists(directory))
				await Downloads.InstallAsync(component.File, directory, $"{label} {component.Version}");
		}
		
		await Downloads.InstallAsync(host, target, $"Celvi {version}");
		Console.WriteLine($"Installed Celvi {version}");
		return 0;
	}
	
	public static int Uninstall(string requested)
	{
		var version = ParseVersion(requested);
		var directory = Home.GetVersionDirectory(version);
		if (!Directory.Exists(directory))
			throw new LauncherException($"Celvi {version} isn't installed");
		
		Directory.Delete(directory, true);
		RemoveUnusedComponents();
		Console.WriteLine($"Uninstalled Celvi {version}");
		return 0;
	}
	
	public static int ListInstalled()
	{
		foreach (var version in Home.FindInstalledVersions())
			Console.WriteLine(version);
		
		return 0;
	}
	
	public static async Task<int> ListAsync()
	{
		Console.WriteLine($"Launcher {SemanticVersion.Current}");
		if (Home.FindInstalledBind() is { } bind)
			Console.WriteLine($"celvi bind {bind}");
		
		var installed = Home.FindInstalledVersions();
		Console.WriteLine(installed.Count == 0 ? "No versions installed" : "Installed:");
		foreach (var version in installed)
			Console.WriteLine($"  {version}");
		
		ReleaseIndex index;
		try
		{
			index = await ReleaseIndexDownload.LoadAsync();
		}
		catch (LauncherException exception)
		{
			Console.WriteLine(exception.Message);
			return 1;
		}
		
		var available = index.Releases.Keys.Where(version => !installed.Contains(version)).OrderDescending().ToList();
		if (available.Count == 0)
			return 0;
		
		Console.WriteLine("Available:");
		foreach (var version in available)
			Console.WriteLine(version == index.Latest ? $"  {version} (latest)" : $"  {version}");
		
		return 0;
	}
	
	public static async Task<int> InstallBindAsync()
	{
		var index = await ReleaseIndexDownload.LoadAsync();
		if (index.Bind is not { } bind || !bind.Hosts.TryGetValue(Home.HostName, out var file))
			throw new LauncherException($"celvi bind isn't available for {Home.HostName}");
		
		var installed = Home.FindInstalledBind();
		if (installed == bind.Version)
		{
			Console.WriteLine($"celvi bind {bind.Version} is already installed");
			return 0;
		}
		
		await Downloads.InstallAsync(file, Home.GetBindDirectory(bind.Version), $"celvi bind {bind.Version}");
		if (installed is { } replaced)
			Directory.Delete(Home.GetBindDirectory(replaced), true);
		
		Console.WriteLine($"Installed celvi bind {bind.Version}");
		return 0;
	}
	
	public static int UninstallBind()
	{
		if (!Directory.Exists(Home.BindDirectory))
			throw new LauncherException("celvi bind isn't installed");
		
		Directory.Delete(Home.BindDirectory, true);
		Console.WriteLine("Uninstalled celvi bind");
		return 0;
	}
	
	private static void RemoveUnusedComponents()
	{
		var used = Home.FindInstalledVersions()
			.SelectMany(static version => Home.ReadComponents(version).GetDirectories(Home.Directory))
			.Select(Path.GetFullPath)
			.ToHashSet(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
		
		var llvm = Path.Combine(Home.Directory, "llvm");
		var toolchains = Path.Combine(Home.Directory, "toolchains");
		var folders = (Directory.Exists(llvm) ? Directory.EnumerateDirectories(llvm) : [])
			.Concat(Directory.Exists(toolchains)
				? Directory.EnumerateDirectories(toolchains).SelectMany(Directory.EnumerateDirectories)
				: []);
		
		foreach (var folder in folders.ToList().Where(folder => !used.Contains(Path.GetFullPath(folder))))
			Directory.Delete(folder, true);
		
		var targets = Directory.Exists(toolchains) ? Directory.EnumerateDirectories(toolchains).ToList() : [];
		foreach (var empty in targets.Append(toolchains).Append(llvm).Where(IsEmptyDirectory))
			Directory.Delete(empty);
	}
	
	private static bool IsEmptyDirectory(string folder) =>
		Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any();
	
	public static SemanticVersion ParseVersion(string text) =>
		SemanticVersion.Parse(text) ?? throw new LauncherException($"'{text}' is not a valid version");
}