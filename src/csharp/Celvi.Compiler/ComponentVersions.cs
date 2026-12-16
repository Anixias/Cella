using System.Text.Json;
using Celvi.Compiler.Projects;

namespace Celvi.Compiler;

public sealed record ComponentVersions
(
	string Llvm,
	IReadOnlyDictionary<string, string> Toolchains,
	SemanticVersion? OldestRead = null
)
{
	public const string FileName = "components.json";
	
	public static ComponentVersions? Load(string versionDirectory)
	{
		var path = Path.Combine(versionDirectory, FileName);
		if (!File.Exists(path))
			return null;
		
		using var document = JsonDocument.Parse(File.ReadAllText(path));
		var root = document.RootElement;
		var oldestRead = root.TryGetProperty("reads", out var reads) && reads.ValueKind == JsonValueKind.String
			? SemanticVersion.Parse(reads.GetString()!)
			: null;
		
		return new ComponentVersions(root.GetProperty("llvm").GetString()!, root.GetProperty("toolchains")
				.EnumerateObject()
				.ToDictionary(static toolchain => toolchain.Name, static toolchain => toolchain.Value.GetString()!),
			oldestRead);
	}
	
	public static string GetLlvmDirectory(string home, string version) => Path.Combine(home, "llvm", version);
	
	public static string GetToolchainDirectory(string home, string target, string version) =>
		Path.Combine(home, "toolchains", target, version);
	
	public IEnumerable<string> GetDirectories(string home) => Toolchains
		.Select(toolchain => GetToolchainDirectory(home, toolchain.Key, toolchain.Value))
		.Prepend(GetLlvmDirectory(home, Llvm));
}