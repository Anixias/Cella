using System.Diagnostics;
using Celvi.Compiler.Projects;

namespace Celvi.Launcher;

internal sealed class LauncherException(string message) : Exception(message);

internal static class Program
{
	private const string Usage =
		"Usage: celvi <command> [arguments]\n" +
		"\n" +
		"  build [project, solution or folder]  Build with the pinned Celvi version\n" +
		"  run [project, solution or folder]    Build a program and run it\n" +
		"  new [name]                           Create a project\n" +
		"  bind <library.toml>                  Generate bindings for a C library\n" +
		"  install [version]                    Install a version (the latest when none is given)\n" +
		"  install bind                         Install or update celvi bind\n" +
		"  uninstall <version>                  Remove a version\n" +
		"  uninstall bind                       Remove celvi bind\n" +
		"  list [--installed]                   List installed and available versions\n" +
		"  lsp                                  Start the language server for the current folder\n" +
		"  self update                          Update this launcher\n" +
		"  self uninstall                       Remove Celvi completely\n" +
		"  +<version> <command>                 Run one command with another installed version";
	
	public static async Task<int> Main(string[] args)
	{
		SelfCommands.RemoveReplacedLauncher();
		try
		{
			SemanticVersion? chosen = null;
			if (args is [var first, ..] && first.StartsWith('+'))
			{
				chosen = Installer.ParseVersion(first[1..]);
				args = args[1..];
			}
			
			return args switch
			{
				[] or ["help"] => PrintUsage(0),
				["install"] => await Installer.InstallAsync(null),
				["install", "bind"] => await Installer.InstallBindAsync(),
				["install", var version] => await Installer.InstallAsync(version),
				["uninstall", "bind"] => Installer.UninstallBind(),
				["uninstall", var version] => Installer.Uninstall(version),
				["list"] => await Installer.ListAsync(),
				["list", "--installed"] => Installer.ListInstalled(),
				["self", "install"] => SelfCommands.Install(),
				["self", "uninstall"] => SelfCommands.Uninstall(false),
				["self", "uninstall", "--yes"] => SelfCommands.Uninstall(true),
				["self", "update"] => await SelfCommands.UpdateAsync(),
				["install" or "uninstall" or "list" or "self", ..] => PrintUsage(1),
				["lsp", .. var rest] when chosen is null => RunServer(
					ProjectPin.FindHighest(Environment.CurrentDirectory),
					rest),
				["lsp", .. var rest] => Run(chosen, "celvi-lsp", rest),
				["bind", .. var rest] => RunBind(rest),
				[_, .. var rest] => Run(
					chosen ?? ProjectPin.FindHighest(Pins.FindProjectPath(rest) ?? Environment.CurrentDirectory),
					"celvi", args)
			};
		}
		catch (LauncherException exception)
		{
			await Console.Error.WriteLineAsync(exception.Message);
			return 1;
		}
	}
	
	private static int PrintUsage(int exitCode)
	{
		Console.WriteLine(Usage);
		return exitCode;
	}
	
	private static int RunServer(SemanticVersion? pin, string[] args)
	{
		var installed = Home.FindInstalledVersions();
		var server = Pins.ChooseServer(pin, installed,
			static version => Home.ReadComponents(version).OldestRead ?? version);
		
		if (pin is not { } pinned || server == pin || !installed.Contains(pinned))
			return Run(server, "celvi-lsp", args);
		
		var standardLibrary = Path.Combine(Home.GetVersionDirectory(pinned), "lib", "std");
		return Run(server, "celvi-lsp", ["--std", standardLibrary, ..args]);
	}
	
	private static int RunBind(string[] args)
	{
		if (Home.FindInstalledBind() is not { } version)
			throw new LauncherException("celvi bind isn't installed. Run 'celvi install bind'.");
		
		return Start(Path.Combine(Home.GetBindDirectory(version), Home.Executable("celvi-bind")), args);
	}
	
	private static int Run(SemanticVersion? pinned, string program, string[] args)
	{
		var installed = Home.FindInstalledVersions();
		if (installed.Count == 0)
			throw new LauncherException("No Celvi version is installed. Run 'celvi install'.");
		
		var version = pinned ?? installed[0];
		if (!installed.Contains(version))
			throw new LauncherException($"Celvi {version} isn't installed. Run 'celvi install {version}'.");
		
		var path = Path.Combine(Home.GetVersionDirectory(version), Home.Executable(program));
		if (!File.Exists(path))
			throw new LauncherException($"Celvi {version} doesn't include '{program}'.");
		
		return Start(path, args);
	}
	
	private static int Start(string path, string[] args)
	{
		var start = new ProcessStartInfo(path) { UseShellExecute = false };
		foreach (var argument in args)
			start.ArgumentList.Add(argument);
		
		Console.CancelKeyPress += KeepRunning;
		try
		{
			using var process = Process.Start(start) ?? throw new LauncherException($"Couldn't start '{path}'");
			process.WaitForExit();
			return process.ExitCode;
		}
		finally
		{
			Console.CancelKeyPress -= KeepRunning;
		}
	}
	
	private static void KeepRunning(object? sender, ConsoleCancelEventArgs e) => e.Cancel = true;
}