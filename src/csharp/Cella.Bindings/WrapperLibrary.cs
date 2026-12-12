using System.ComponentModel;
using System.Diagnostics;

namespace Cella.Bindings;

internal static class WrapperLibrary
{
	public static void Build(string folder, LibraryConfig config, IReadOnlyList<string> includes,
		IReadOnlyList<LibraryBindings> bindings)
	{
		if (config.Wrappers is not { } name)
			return;
		
		var sourcePath = Path.Combine(folder, $"{name}.c");
		File.WriteAllText(sourcePath, WriteSource(config, bindings));
		foreach (var target in config.Targets)
		{
			var objectPath = Path.Combine(folder, $"{name}.{target.Flag}.o");
			string[] position = target.IsWindows ? [] : ["-fPIC"];
			Run("clang", [
				..target.GetArguments(config, includes), "-c", "-O2", "-fno-stack-protector", ..position,
				"-o", objectPath, sourcePath
			]);
			
			var library = Path.Combine(folder, target.IsWindows ? $"{name}.lib" : $"lib{name}.a");
			File.Delete(library);
			Run("llvm-ar", ["rcs", library, objectPath]);
			File.Delete(objectPath);
		}
	}
	
	public static string WriteSource(LibraryConfig config, IReadOnlyList<LibraryBindings> bindings) =>
		$"{string.Concat(config.Headers.Select(static header => $"#include <{header}>\n"))}\n" +
		Variants.Merge(bindings, static entry => entry.Wrappers, "\n", Variants.WriteConditional);
	
	private static void Run(string tool, IEnumerable<string> arguments)
	{
		using var process = Start(tool, arguments);
		var errors = process.StandardError.ReadToEnd();
		process.WaitForExit();
		if (process.ExitCode != 0)
			throw new BindingException($"{tool} failed:\n{errors.TrimEnd()}");
	}
	
	private static Process Start(string tool, IEnumerable<string> arguments)
	{
		try
		{
			return Process.Start(new ProcessStartInfo(Clang.FindTool(tool), arguments)
			{
				RedirectStandardError = true
			})!;
		}
		catch (Win32Exception)
		{
			throw new BindingException($"Cannot start '{tool}'. Install LLVM.");
		}
	}
}