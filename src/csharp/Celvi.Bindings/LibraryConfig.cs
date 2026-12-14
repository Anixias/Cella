using CsToml;
using CsToml.Error;
using CsToml.Values;

namespace Celvi.Bindings;

internal sealed record LibraryConfig
(
	string Module,
	string? Library,
	string? Wrappers,
	IReadOnlyList<BindingTarget> Targets,
	IReadOnlyList<string> Headers,
	IReadOnlyList<string> Defines,
	IReadOnlyList<string> Prefixes,
	IReadOnlySet<string> Skip,
	SortedDictionary<string, string> Rename,
	SortedDictionary<string, string> Macros
)
{
	private static readonly HashSet<string> _settings =
	[
		nameof(Module), nameof(Library), nameof(Wrappers), nameof(Targets), nameof(Headers), nameof(Defines),
		nameof(Prefixes), nameof(Skip), nameof(Rename), nameof(Macros)
	];
	
	public static LibraryConfig Load(string path)
	{
		if (!File.Exists(path))
			throw new BindingException($"Cannot find '{path}'");
		
		TomlDocumentNode root;
		try
		{
			root = CsTomlSerializer.Deserialize<TomlDocument>(File.ReadAllBytes(path)).RootNode;
		}
		catch (CsTomlException)
		{
			throw new BindingException($"'{path}' isn't valid TOML");
		}
		
		if (GetEntries(root).Keys.FirstOrDefault(static key => !_settings.Contains(key)) is { } unknown)
			throw new BindingException($"Unknown setting '{unknown}'");
		
		var headers = ReadList(root, nameof(Headers));
		if (headers.Count == 0)
			throw new BindingException($"Missing '{nameof(Headers)}'");
		
		var wrappers = ReadText(root, nameof(Wrappers));
		var macros = ReadTable(root, nameof(Macros));
		if (wrappers is null && macros.Count > 0)
			throw new BindingException($"[{nameof(Macros)}] needs '{nameof(Wrappers)}'");
		
		return new LibraryConfig(
			ReadText(root, nameof(Module)) ?? throw new BindingException($"Missing '{nameof(Module)}'"),
			ReadText(root, nameof(Library)),
			wrappers,
			ReadTargets(root),
			headers,
			ReadList(root, nameof(Defines)),
			ReadList(root, nameof(Prefixes)),
			ReadList(root, nameof(Skip)).ToHashSet(),
			ReadTable(root, nameof(Rename)),
			macros);
	}
	
	private static IReadOnlyList<BindingTarget> ReadTargets(TomlDocumentNode root)
	{
		var chosen = ReadList(root, nameof(Targets));
		return chosen.Count == 0
			? BindingTarget.All
			:
			[
				..chosen.Select(static name => BindingTarget.All.FirstOrDefault(target => target.Name == name) ??
				                               throw new BindingException($"Unknown target '{name}'"))
			];
	}
	
	private static string? ReadText(TomlDocumentNode root, string name)
	{
		var node = root[name];
		if (!node.HasValue)
			return null;
		
		return node.ValueType == TomlValueType.String
			? node.GetString()
			: throw new BindingException($"'{name}' must be a string");
	}
	
	private static List<string> ReadList(TomlDocumentNode root, string name)
	{
		var node = root[name];
		if (!node.HasValue)
			return [];
		
		if (!node.TryGetArray(out var entries))
			throw new BindingException($"'{name}' must be a list of strings");
		
		var result = new List<string>();
		for (var i = 0; i < entries.Count; i++)
		{
			if (node[i].ValueType != TomlValueType.String)
				throw new BindingException($"'{name}' must be a list of strings");
			
			result.Add(node[i].GetString());
		}
		
		return result;
	}
	
	private static SortedDictionary<string, string> ReadTable(TomlDocumentNode root, string name)
	{
		var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
		foreach (var (key, value) in GetEntries(root[name]))
		{
			if (value.ValueType != TomlValueType.String)
				throw new BindingException($"'{key}' in [{name}] must be a string");
			
			result.Add(key, value.GetString());
		}
		
		return result;
	}
	
	private static SortedDictionary<string, TomlDocumentNode> GetEntries(TomlDocumentNode table)
	{
		var entries = new SortedDictionary<string, TomlDocumentNode>(StringComparer.Ordinal);
		foreach (var (key, value) in table)
			entries.Add(key.ToString()!, value);
		
		return entries;
	}
}