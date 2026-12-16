using System.Reflection;

namespace Celvi.Compiler.Projects;

public readonly record struct SemanticVersion(int Major, int Minor, int Patch, string? Prerelease, bool IsDev = false)
	: IComparable<SemanticVersion>
{
	private const string DevSuffix = "+dev";
	
	public static SemanticVersion Current { get; } = Parse(typeof(SemanticVersion).Assembly
		.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion)!.Value;
	
	public static SemanticVersion? Parse(string text)
	{
		var isDev = text.EndsWith(DevSuffix, StringComparison.Ordinal);
		if (isDev)
			text = text[..^DevSuffix.Length];
		
		var dash = text.IndexOf('-');
		var core = (dash < 0 ? text : text[..dash]).Split('.');
		var prerelease = dash < 0 ? null : text[(dash + 1)..];
		if (core.Length != 3 || !core.All(IsNumber) ||
		    prerelease is not null && !prerelease.Split('.').All(IsIdentifier))
			return null;
		
		return new SemanticVersion(int.Parse(core[0]), int.Parse(core[1]), int.Parse(core[2]), prerelease, isDev);
	}
	
	private static bool IsNumber(string part) => part.Length is > 0 and <= 9 && part.All(char.IsAsciiDigit) &&
	                                             (part.Length == 1 || part[0] != '0');
	
	private static bool IsIdentifier(string part) => part.Length > 0 &&
	                                                 part.All(static c => char.IsAsciiLetterOrDigit(c) || c == '-') &&
	                                                 (!part.All(char.IsAsciiDigit) || IsNumber(part));
	
	public int CompareMinor(SemanticVersion other) =>
		Major != other.Major ? Major.CompareTo(other.Major) : Minor.CompareTo(other.Minor);
	
	public int CompareTo(SemanticVersion other)
	{
		var result = CompareMinor(other);
		if (result == 0)
			result = Patch.CompareTo(other.Patch);
		
		if (result == 0)
			result = ComparePrerelease(Prerelease, other.Prerelease);
		
		return result != 0 ? result : IsDev.CompareTo(other.IsDev);
	}
	
	private static int ComparePrerelease(string? mine, string? theirs) => (mine, theirs) switch
	{
		(null, null) => 0,
		(null, _) => 1,
		(_, null) => -1,
		var (first, second) => CompareIdentifiers(first.Split('.'), second.Split('.'))
	};
	
	private static int CompareIdentifiers(string[] mine, string[] theirs)
	{
		for (var i = 0; i < mine.Length && i < theirs.Length; i++)
		{
			var result = (mine[i].All(char.IsAsciiDigit), theirs[i].All(char.IsAsciiDigit)) switch
			{
				(true, true) => int.Parse(mine[i]).CompareTo(int.Parse(theirs[i])),
				(true, false) => -1,
				(false, true) => 1,
				_ => string.CompareOrdinal(mine[i], theirs[i])
			};
			
			if (result != 0)
				return result;
		}
		
		return mine.Length.CompareTo(theirs.Length);
	}
	
	public override string ToString() =>
		(Prerelease is null ? $"{Major}.{Minor}.{Patch}" : $"{Major}.{Minor}.{Patch}-{Prerelease}") +
		(IsDev ? DevSuffix : "");
}