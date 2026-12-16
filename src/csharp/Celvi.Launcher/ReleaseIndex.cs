using System.Text.Json;
using Celvi.Compiler.Projects;

namespace Celvi.Launcher;

internal sealed record DownloadFile(string Url, string Sha256, long Size);
internal sealed record Component(string Version, DownloadFile File);

internal sealed record Release
(
	IReadOnlyDictionary<string, DownloadFile> Hosts,
	IReadOnlyDictionary<string, Component> Llvm,
	IReadOnlyDictionary<string, Component> Toolchains,
	SemanticVersion? OldestLauncher
);

internal sealed record ToolRelease(SemanticVersion Version, IReadOnlyDictionary<string, DownloadFile> Hosts);

internal sealed class ReleaseIndex
{
	public IReadOnlyDictionary<SemanticVersion, Release> Releases { get; private init; } =
		new Dictionary<SemanticVersion, Release>();
	
	public ToolRelease? Launcher { get; private init; }
	
	public ToolRelease? Bind { get; private init; }
	
	public SemanticVersion? Latest => Releases.Keys
		.Where(static version => version is { Prerelease: null, IsDev: false })
		.Cast<SemanticVersion?>()
		.Max();
	
	public static ReleaseIndex Parse(JsonElement root) => new()
	{
		Releases = ParseReleases(root),
		Launcher = TryRead(root, "launcher", ParseTool),
		Bind = TryRead(root, "bind", ParseTool)
	};
	
	private static Dictionary<SemanticVersion, Release> ParseReleases(JsonElement root)
	{
		var releases = new Dictionary<SemanticVersion, Release>();
		if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("versions", out var versions) ||
		    versions.ValueKind != JsonValueKind.Object)
			return releases;
		
		foreach (var entry in versions.EnumerateObject())
		{
			if (SemanticVersion.Parse(entry.Name) is { } version && TryRead(entry.Value, ParseRelease) is { } release)
				releases[version] = release;
		}
		
		return releases;
	}
	
	private static T? TryRead<T>(JsonElement root, string name, Func<JsonElement, T> read) where T : class =>
		root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var element)
			? TryRead(element, read)
			: null;
	
	private static T? TryRead<T>(JsonElement element, Func<JsonElement, T> read) where T : class
	{
		try
		{
			return read(element);
		}
		catch (Exception exception) when (exception is InvalidOperationException or KeyNotFoundException
			                                  or FormatException)
		{
			return null;
		}
	}
	
	private static Release ParseRelease(JsonElement element) => new(ParseHosts(element.GetProperty("hosts")),
		ParseComponents(element.GetProperty("llvm")), ParseComponents(element.GetProperty("toolchains")),
		element.TryGetProperty("oldestLauncher", out var oldest) ? ParseVersion(oldest) : null);
	
	private static ToolRelease ParseTool(JsonElement element) =>
		new(ParseVersion(element.GetProperty("version")), ParseHosts(element.GetProperty("hosts")));
	
	private static SemanticVersion ParseVersion(JsonElement element) =>
		SemanticVersion.Parse(ReadText(element)) ?? throw new FormatException($"'{element}' is not a version");
	
	private static Dictionary<string, DownloadFile> ParseHosts(JsonElement element) => element.EnumerateObject()
		.ToDictionary(static host => host.Name, static host => ParseFile(host.Value));
	
	private static Dictionary<string, Component> ParseComponents(JsonElement element) => element.EnumerateObject()
		.ToDictionary(static component => component.Name, static component =>
			new Component(ReadText(component.Value.GetProperty("version")), ParseFile(component.Value)));
	
	private static DownloadFile ParseFile(JsonElement element) => new(ReadText(element.GetProperty("url")),
		ReadText(element.GetProperty("sha256")), element.GetProperty("size").GetInt64());
	
	private static string ReadText(JsonElement element) =>
		element.GetString() ?? throw new FormatException("Expected text");
}