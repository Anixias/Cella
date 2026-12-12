namespace Cella.Bindings;

internal sealed record BindingTarget(string Name, string Flag, string Macro, string Triple, bool IsHost)
{
	public static IReadOnlyList<BindingTarget> All { get; } =
	[
		new("windows-x64", "windows", "_WIN32", "x86_64-pc-windows-msvc", OperatingSystem.IsWindows()),
		new("linux-x64", "linux", "__linux__", "x86_64-unknown-linux-gnu", OperatingSystem.IsLinux())
	];
	
	public bool IsWindows => Flag == "windows";
	
	public IReadOnlyList<string> GetArguments(LibraryConfig config, IReadOnlyList<string> includes) =>
	[
		"-x", "c", "-std=c17", $"--target={Triple}",
		..(IEnumerable<string>)(Clang.FindResources() is { } resources ? ["-resource-dir", resources] : []),
		..includes.Select(static folder => $"-I{folder}"),
		..config.Defines.Select(static define => $"-D{define}"),
		..(IEnumerable<string>)(IsHost ? [] : ["-nostdlibinc", ..GetStandIns(Flag), ..GetStandIns("shared")])
	];
	
	private static string[] GetStandIns(string folder) =>
		["-isystem", Path.Combine(AppContext.BaseDirectory, "headers", folder)];
}