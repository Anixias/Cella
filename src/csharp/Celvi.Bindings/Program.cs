using Celvi.Core.Collections;

namespace Celvi.Bindings;

internal static class Program
{
	private const string Usage =
		"Usage: celvi bind <library.toml> --include <folder> [--include <folder>] [--layout-test <folder>] " +
		"[--list-macros] [--libclang <path>]";
	
	public static int Main(string[] args)
	{
		string? configPath = null;
		string? testFolder = null;
		string? clangPath = null;
		var listsMacros = false;
		var includes = new List<string>();
		for (var i = 0; i < args.Length; i++)
		{
			var hasValue = i + 1 < args.Length;
			switch (args[i])
			{
				case "--list-macros":
					listsMacros = true;
					break;
				
				case "--include" when hasValue:
					includes.Add(args[++i]);
					break;
				
				case "--layout-test" when hasValue:
					testFolder = args[++i];
					break;
				
				case "--libclang" when hasValue:
					clangPath = args[++i];
					break;
				
				case var path when configPath is null && !path.StartsWith('-'):
					configPath = path;
					break;
				
				default:
					return PrintUsage();
			}
		}
		
		if (configPath is null)
			return PrintUsage();
		
		try
		{
			Clang.UseLibrary(clangPath);
			if (!Clang.IsAvailable)
				throw new BindingException(
					"Cannot load libclang. Install LLVM, or give the library's path with --libclang.");
			
			Generate(configPath, includes, testFolder, listsMacros);
			return 0;
		}
		catch (BindingException exception)
		{
			Console.Error.WriteLine(exception.Message);
			return 1;
		}
	}
	
	private static int PrintUsage()
	{
		Console.WriteLine(Usage);
		return 1;
	}
	
	private static void Generate(string configPath, List<string> includes, string? testFolder, bool listsMacros)
	{
		var config = LibraryConfig.Load(configPath);
		var bindings = HeaderReader.Read(config, includes);
		var path = Path.ChangeExtension(configPath, ".ce");
		File.WriteAllText(path, BindingWriter.Write(config, bindings));
		WrapperLibrary.Build(Path.GetDirectoryName(Path.GetFullPath(configPath))!, config, includes, bindings);
		if (testFolder is not null)
			LayoutTest.Write(testFolder, config, bindings);
		
		foreach (var skipped in bindings.SelectMany(static entry => entry.Skipped).ToOrderedSet())
		{
			var targets = bindings.Where(entry => entry.Skipped.Contains(skipped)).ToArray();
			var place = targets.Length == bindings.Count
				? ""
				: $" on {string.Join(", ", targets.Select(static entry => entry.Target.Name))}";
			
			Console.WriteLine($"Skipped {skipped.Name}{place}: {skipped.Reason}");
		}
		
		var macros = bindings.SelectMany(static entry => entry.FunctionMacros).ToOrderedSet();
		if (listsMacros)
			Console.WriteLine($"Macros without signatures: {string.Join(", ", macros)}");
		else if (macros.Count > 0)
			Console.WriteLine($"{macros.Count} function-like macros have no signature (--list-macros shows them)");
		
		Console.WriteLine($"{config.Module} -> {path} ({Count<FunctionDeclaration>()} functions, " +
		                  $"{Count<RecordDeclaration>() + Count<EnumDeclaration>()} types, " +
		                  $"{Count<ConstantDeclaration>()} constants)");
		
		return;
		
		int Count<T>() => bindings.SelectMany(static entry => entry.Declarations)
			.Where(static declaration => declaration is T)
			.FirstOfEach(static declaration => declaration.Source)
			.Count();
	}
}