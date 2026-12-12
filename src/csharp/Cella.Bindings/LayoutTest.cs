using System.Globalization;
using System.Text;

namespace Cella.Bindings;

internal static class LayoutTest
{
	private const string Name = "layoutTest";
	
	private const string Start =
		"""
		mod layoutTest
		
		use std.io.printLine
		
		checks: var i32 = 0
		failures: var i32 = 0
		
		check: fun(name: str, actual: usize, expected: usize)
		{
			checks += 1
			if actual == expected
				ret
			
			printLine("{name}: {actual} instead of {expected}")
			failures += 1
		}
		
		
		""";
	
	private const string End =
		"""
			printLine("{checks} checks, {failures} failed")
			if failures > 0
				ret 1
			
			ret 0
		}
		
		""";
	
	public static void Write(string folder, LibraryConfig config, IReadOnlyList<LibraryBindings> bindings)
	{
		Directory.CreateDirectory(folder);
		File.WriteAllText(Path.Combine(folder, $"{Name}.celp"), "OutputType = \"Executable\"\n");
		File.WriteAllText(Path.Combine(folder, $"{Name}.ce"), WriteProgram(config.Module, bindings));
		File.WriteAllText(Path.Combine(folder, $"{config.Module}.ce"),
			BindingWriter.Write(config with { Library = null, Wrappers = null }, bindings));
	}
	
	private static string WriteProgram(string module, IReadOnlyList<LibraryBindings> bindings)
	{
		var functions = Variants.Merge(bindings,
			entry => GetRecords(entry).Select(record => WriteCheck(module, record)), "\n", Variants.WriteWhen);
		
		var calls = Variants.Merge(bindings,
			static entry => GetRecords(entry).Select(static record => $"check{record.Name}()\n"), "",
			Variants.WriteWhen);
		
		return $"{Start}{functions}\nmain: fun -> i32\n{{\n{Variants.Indent(calls)}{End}".ReplaceLineEndings("\n");
	}
	
	private static IEnumerable<RecordDeclaration> GetRecords(LibraryBindings bindings) =>
		bindings.Declarations.OfType<RecordDeclaration>().Where(static record => record.Fields.Count > 0);
	
	private static string WriteCheck(string module, RecordDeclaration record)
	{
		var type = $"{module}.{record.Name}";
		var output = new StringBuilder();
		output.Append(CultureInfo.InvariantCulture,
			$"check{record.Name}: fun\n{{\n\tcheck(\"{record.Source}\", sizeOf({type}), {record.Size})\n");
		
		if (record.Storage is null)
			output.AppendJoin("", record.Fields.Select(field => $"\tcheck(\"{record.Source}.{field.Name}\", " +
			                                                    $"usize(@ptr[{type}](usize(4096)).{field.Name}) - 4096, {field.Offset})\n"));
		
		return output.Append("}\n").ToString();
	}
}