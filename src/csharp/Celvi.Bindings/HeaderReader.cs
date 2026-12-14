using System.Globalization;
using System.Text;

namespace Celvi.Bindings;

internal sealed class HeaderReader
{
	private const string ProbePrefix = "celvi_constant_";
	private const string WrapperPrefix = "celvi_";
	private const string Unavailable = "celvi_unavailable";
	private const string KeepGoing = "-ferror-limit=0";
	
	private static readonly string[] _placeNames =
	[
		"__LINE__", "__FILE__", "__FILE_NAME__", "__BASE_FILE__", "__INCLUDE_LEVEL__", "__COUNTER__", "__DATE__",
		"__TIME__", "__TIMESTAMP__", "__func__", "__FUNCTION__", "__PRETTY_FUNCTION__"
	];
	
	private readonly LibraryConfig _config;
	private readonly BindingTarget _target;
	private readonly Names _names;
	private readonly TypeMapper _types;
	private readonly string _includes;
	private readonly string[] _arguments;
	private readonly List<string> _folders = [];
	private readonly HashSet<string> _symbols = [];
	private readonly HashSet<string> _macros = [];
	private readonly List<Declaration> _declarations = [];
	private readonly List<Skipped> _skipped = [];
	private readonly List<string> _constantMacros = [];
	private readonly List<string> _functionMacros = [];
	private readonly OrderedDictionary<string, string> _wrapperHeaders = [];
	private readonly List<TranslationUnit> _units = [];
	
	private HeaderReader(LibraryConfig config, IReadOnlyList<string> includes, BindingTarget target)
	{
		_config = config;
		_target = target;
		_names = new Names(config);
		_types = new TypeMapper(_names, target, IsInLibrary, _declarations, _skipped);
		_includes = string.Concat(config.Headers.Select(static header => $"#include <{header}>\n"));
		_arguments = [..target.GetArguments(config, includes), KeepGoing];
		foreach (var header in config.Headers)
		{
			var path = includes
				.Select(folder => Path.GetFullPath(Path.Combine(folder, header)))
				.FirstOrDefault(File.Exists);
			
			if (path is null)
				throw new BindingException($"Cannot find '{header}' in the include folders");
			
			_folders.Add(Path.GetDirectoryName(path)! + Path.DirectorySeparatorChar);
		}
	}
	
	public static IReadOnlyList<LibraryBindings> Read(LibraryConfig config, IReadOnlyList<string> includes) =>
		[..config.Targets.Select(target => new HeaderReader(config, includes, target).Read())];
	
	private LibraryBindings Read()
	{
		try
		{
			ReadDeclarations();
			ReadConstants();
			var wrappers = ReadWrappers();
			ReportClashes();
			return new LibraryBindings(_target, _declarations, _skipped, _functionMacros, wrappers);
		}
		finally
		{
			foreach (var unit in _units)
				unit.Dispose();
		}
	}
	
	private TranslationUnit Parse(string source)
	{
		var unit = new TranslationUnit(source, _arguments);
		_units.Add(unit);
		return unit;
	}
	
	private TranslationUnit ParseValid(string source)
	{
		var unit = Parse(source);
		return unit.Errors is [var error, ..]
			? throw new BindingException($"{error.Message} (reading for {_target.Name})")
			: unit;
	}
	
	private void ReadDeclarations()
	{
		var unit = ParseValid(_includes);
		var cursors = unit.Root.Children.Where(IsInLibrary).ToArray();
		foreach (var cursor in cursors.Where(static cursor => cursor.Kind == CursorKind.Typedef))
			_types.NameTypedef(cursor);
		
		foreach (var cursor in cursors)
		{
			var name = cursor.Name;
			if (!_config.Skip.Contains(name))
				TryRead(name, () => ReadDeclaration(cursor, name));
		}
	}
	
	private bool IsInLibrary(Cursor cursor)
	{
		if (cursor.Location.File is not { } file)
			return false;
		
		var path = Path.GetFullPath(file);
		return _folders.Any(folder => path.StartsWith(folder, StringComparison.OrdinalIgnoreCase));
	}
	
	private void TryRead(string name, Action read)
	{
		try
		{
			read();
		}
		catch (UnsupportedException exception)
		{
			_skipped.Add(new Skipped(name, exception.Message));
		}
	}
	
	private void ReadDeclaration(Cursor cursor, string name)
	{
		switch (cursor.Kind)
		{
			case CursorKind.Struct or CursorKind.Union:
				_types.ReadRecord(cursor.Type);
				break;
			
			case CursorKind.Enum when cursor.IsDefinition:
				ReadEnum(cursor);
				break;
			
			case CursorKind.Function when _symbols.Add(name):
				if (cursor.IsStatic || cursor.IsInline)
					AddWrapperHeader(cursor, name);
				else
					ReadFunction(cursor, name, false);
				
				break;
			
			case CursorKind.Variable when _symbols.Add(name):
				ReadVariable(cursor, name);
				break;
			
			case CursorKind.Macro when _macros.Add(name):
				ReadMacro(cursor, name);
				break;
		}
	}
	
	private void ReadFunction(Cursor cursor, string source, bool isWrapper)
	{
		var type = cursor.Type;
		var parameters = type.Parameters.Select((parameter, index) =>
		{
			var name = cursor.GetParameterName(index);
			return (name.Length == 0 ? $"argument{index}" : Names.GetMemberName(name), _types.MapParameter(parameter));
		});
		
		_declarations.Add(new FunctionDeclaration(isWrapper ? WrapperPrefix + source : source,
			_names.GetValueName(source), [..parameters], _types.MapResult(type.Result), type.IsVariadic, isWrapper));
	}
	
	private void ReadVariable(Cursor cursor, string source)
	{
		var type = cursor.Type;
		if (!cursor.IsStatic)
			_declarations.Add(new GlobalDeclaration(source, _names.GetValueName(source),
				_types.MapField(type, _names.GetTypeName(source)), type.IsConst || type.Element.IsConst));
		else if (ReadConstant(cursor) is var (constantType, value))
			_declarations.Add(new ConstantDeclaration(source, _names.GetValueName(source), constantType, value));
		else
			throw new UnsupportedException("variable defined in the header");
	}
	
	private void ReadMacro(Cursor cursor, string name)
	{
		if (!cursor.IsFunctionMacro)
		{
			if (cursor.HasMacroBody)
				_constantMacros.Add(name);
		}
		else if (!_config.Macros.ContainsKey(name))
		{
			_functionMacros.Add(name);
		}
	}
	
	private void ReadEnum(Cursor cursor)
	{
		var constants = cursor.Children.Where(static child => child.Kind == CursorKind.EnumConstant).ToArray();
		if (_types.GetSourceName(cursor.Type) is not { } source)
		{
			_declarations.AddRange(constants.Select(constant => new ConstantDeclaration(constant.Name,
				_names.GetValueName(constant.Name), "i32", Write(constant.EnumValue))));
			
			return;
		}
		
		var caseNames = _names.GetCaseNames([..constants.Select(static constant => constant.Name)]);
		if (caseNames.GroupBy(static name => name).FirstOrDefault(static group => group.Count() > 1) is { } clash)
			throw new BindingException(
				$"Two cases of '{source}' are both named '{clash.Key}'. Rename one in [{nameof(LibraryConfig.Rename)}].");
		
		_declarations.Add(new EnumDeclaration(source, _names.GetTypeName(source), $"i{cursor.Type.Size * 8}",
			[..caseNames.Zip(constants.Select(static constant => constant.EnumValue))]));
	}
	
	private void ReadConstants()
	{
		var probe = new StringBuilder(_includes);
		foreach (var name in _placeNames)
			probe.Append(CultureInfo.InvariantCulture, $"#define {name} {Unavailable}\n");
		
		for (var i = 0; i < _constantMacros.Count; i++)
			probe.Append(CultureInfo.InvariantCulture,
				$"static const __typeof__({_constantMacros[i]}) {ProbePrefix}{i} = ({_constantMacros[i]});\n");
		
		var unit = Parse(probe.ToString());
		var failedLines = unit.Errors
			.Where(static error => error.IsInMainFile)
			.Select(static error => error.Line)
			.ToHashSet();
		
		foreach (var cursor in unit.Root.Children.Where(static cursor => cursor.Kind == CursorKind.Variable))
		{
			var name = cursor.Name;
			if (!name.StartsWith(ProbePrefix, StringComparison.Ordinal) || failedLines.Contains(cursor.Location.Line))
				continue;
			
			var macro = _constantMacros[int.Parse(name[ProbePrefix.Length..], CultureInfo.InvariantCulture)];
			if (ReadConstant(cursor) is var (type, value))
				_declarations.Add(new ConstantDeclaration(macro, _names.GetValueName(macro), type, value));
		}
	}
	
	private static (string Type, string Value)? ReadConstant(Cursor cursor)
	{
		var type = cursor.Type.Canonical;
		return Clang.Evaluate(cursor) switch
		{
			string text when type.Kind is ClangTypeKind.Pointer or ClangTypeKind.Array =>
				("cstr", BindingWriter.Quote(text)),
			double number when double.IsFinite(number) && type.Kind == ClangTypeKind.Float =>
				("f32", WriteFloat(Write((float)number))),
			double number when double.IsFinite(number) && type.Kind == ClangTypeKind.Double =>
				("f64", WriteFloat(Write(number))),
			Int128 number when type.Kind == ClangTypeKind.Bool => ("bool", number == 0 ? "false" : "true"),
			Int128 number when type.Kind is ClangTypeKind.Enum or >= ClangTypeKind.CharSigned
				and <= ClangTypeKind.LongLong => ($"i{type.Size * 8}", Write(number)),
			Int128 number when type.Kind is >= ClangTypeKind.CharUnsigned and <= ClangTypeKind.UnsignedLongLong =>
				($"u{type.Size * 8}", Write(number)),
			_ => null
		};
	}
	
	private static string Write(IFormattable value) => value.ToString(null, CultureInfo.InvariantCulture);
	
	private static string WriteFloat(string text) =>
		text.Contains('.') || text.Contains('E') ? text.Replace("E+", "e").Replace('E', 'e') : $"{text}.0";
	
	private void AddWrapperHeader(Cursor cursor, string name)
	{
		if (_config.Wrappers is null)
			throw new UnsupportedException("defined in the header");
		
		var type = cursor.Type;
		if (type.IsVariadic)
			throw new UnsupportedException("variadic function defined in the header");
		
		var parameters = type.Parameters.Select((parameter, index) =>
		{
			var parameterName = cursor.GetParameterName(index);
			return $"__typeof__({parameter.Name}) {(parameterName.Length == 0 ? $"argument{index}" : parameterName)}";
		}).DefaultIfEmpty("void");
		
		_wrapperHeaders.Add(name,
			$"__typeof__({type.Result.Name}) {WrapperPrefix}{name}({string.Join(", ", parameters)})");
	}
	
	private List<string> ReadWrappers()
	{
		foreach (var (name, signature) in _config.Macros.Where(entry => _macros.Contains(entry.Key)))
		{
			var start = signature.IndexOf('(');
			if (start < 0)
				throw new BindingException($"'{name}' in [{nameof(LibraryConfig.Macros)}] needs a C signature, " +
				                           "such as \"int (int a, int b)\"");
			
			_wrapperHeaders[name] = $"{signature[..start].TrimEnd()} {WrapperPrefix}{name}{signature[start..]}";
		}
		
		var wrappers = new List<string>();
		var unit = ParseValid(_includes + string.Concat(_wrapperHeaders.Values.Select(static text => $"{text};\n")));
		foreach (var cursor in unit.Root.Children.Where(static cursor => cursor.Kind == CursorKind.Function))
		{
			if (!cursor.Location.IsInMainFile)
				continue;
			
			var source = cursor.Name[WrapperPrefix.Length..];
			TryRead(source, () =>
			{
				ReadFunction(cursor, source, true);
				wrappers.Add(WriteWrapper(cursor, source));
			});
		}
		
		return wrappers;
	}
	
	private string WriteWrapper(Cursor cursor, string source)
	{
		var type = cursor.Type;
		var arguments = string.Join(", ", type.Parameters.Select((_, index) => cursor.GetParameterName(index)));
		var callee = _config.Macros.ContainsKey(source) ? source : $"({source})";
		var result = type.Result.Canonical.Kind == ClangTypeKind.Void ? "" : "return ";
		return $"{_wrapperHeaders[source]}\n{{\n\t{result}{callee}({arguments});\n}}\n";
	}
	
	private void ReportClashes()
	{
		var clashes = _declarations
			.GroupBy(static declaration => declaration.Name)
			.Where(static group => group.Count() > 1)
			.Select(static group =>
				$"{string.Join(" and ", group.Select(static entry => $"'{entry.Source}'"))} share the name '{group.Key}'")
			.ToArray();
		
		if (clashes.Length > 0)
			throw new BindingException($"{string.Join('\n', clashes)}\nRename them in " +
			                           $"[{nameof(LibraryConfig.Rename)}] or list them in '{nameof(LibraryConfig.Skip)}'.");
	}
}