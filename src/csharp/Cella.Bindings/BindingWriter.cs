using System.Text;

namespace Cella.Bindings;

internal static class BindingWriter
{
	private const string Callback =
		$"{CallbackType.Wrapper}[T: null]: pub enum match T\n{{\n\tnone = null\n\tsome(value) = else\n}}\n";
	
	public static string Write(LibraryConfig config, IReadOnlyList<LibraryBindings> bindings)
	{
		var types = Merge("\n", static entry => entry.Declarations.Select(WriteType).OfType<string>());
		var imports = Merge("", static entry => entry.Declarations.Select(WriteImport).OfType<string>());
		var wrappers = Merge("", static entry => entry.Declarations.OfType<FunctionDeclaration>()
			.Where(static function => function.IsWrapper).Select(WriteFunction));
		
		var constants = Merge("", static entry => entry.Declarations.OfType<ConstantDeclaration>()
			.Select(static constant => $"{constant.Name}: pub const {constant.Type} = {constant.Value}\n"));
		
		string[] sections =
		[
			$"mod {config.Module}\n", types, Callback, WriteImports(config.Library, imports),
			WriteImports(config.Wrappers, wrappers), constants
		];
		
		return string.Join('\n', sections.Where(static section => section.Length > 0));
		
		string Merge(string separator, Func<LibraryBindings, IEnumerable<string>> getItems) =>
			Variants.Merge(bindings, getItems, separator, Variants.WriteWhen);
	}
	
	public static string Quote(string text)
	{
		var result = new StringBuilder("\"");
		foreach (var character in text)
			result.Append(character switch
			{
				'"' => "\\\"",
				'\\' => @"\\",
				'\n' => "\\n",
				'\r' => "\\r",
				'\t' => "\\t",
				'{' => "\\{",
				'}' => "\\}",
				_ => character.ToString()
			});
		
		return result.Append('"').ToString();
	}
	
	private static string WriteImports(string? library, string imports)
	{
		var name = library is null ? "" : $"({Quote(library)})";
		return imports.Length == 0 ? "" : $"pub ext{name}\n{{\n{Variants.Indent(imports)}}}\n";
	}
	
	private static string? WriteImport(Declaration declaration) => declaration switch
	{
		FunctionDeclaration { IsWrapper: false } function => WriteFunction(function),
		GlobalDeclaration global =>
			$"{global.Name}: ext(\"{global.Source}\") {(global.IsReadOnly ? "val" : "var")} {global.Type.Write()}\n",
		_ => null
	};
	
	private static string WriteFunction(FunctionDeclaration function)
	{
		var parameters = function.Parameters
			.Select(static parameter => $"{parameter.Name}: {parameter.Type.Write()}")
			.Concat(function.IsVariadic ? ["..."] : [])
			.ToArray();
		
		var list = parameters.Length == 0 ? "" : $"({string.Join(", ", parameters)})";
		var result = function.Result is null ? "" : $" -> {function.Result.Write()}";
		return $"{function.Name}: ext(\"{function.Source}\") fun{list}{result}\n";
	}
	
	private static string? WriteType(Declaration declaration) => declaration switch
	{
		EnumDeclaration enumeration => WriteEnum(enumeration),
		RecordDeclaration record => WriteRecord(record),
		_ => null
	};
	
	private static string WriteEnum(EnumDeclaration enumeration)
	{
		var tag = enumeration.Tag == "i32" ? "" : $"({enumeration.Tag})";
		var cases = enumeration.Cases.Select(static entry => $"\t{entry.Name} = {entry.Value}\n");
		return $"{enumeration.Name}: pub ext enum{tag}\n{{\n{string.Concat(cases)}}}\n";
	}
	
	private static string WriteRecord(RecordDeclaration record)
	{
		var header = $"{record.Name}: pub {(record is { IsUnion: true, Storage: null } ? "union" : "rec")}\n";
		if (record.Storage is { } storage)
			return $"{header}{{\n{StorageWriter.Write(storage, record.Fields)}}}\n";
		
		return record.Fields.Count == 0
			? header
			: $"{header}{{\n{string.Concat(record.Fields.Select(WriteField))}}}\n";
	}
	
	private static string WriteField(Field field) => $"\t{field.Name}: {field.Type.Write()}\n";
}