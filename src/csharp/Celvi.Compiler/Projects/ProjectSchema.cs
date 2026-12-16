using System.Collections.Immutable;
using Celvi.Compiler.Linking;
using Celvi.Core.Analysis;
using Celvi.Diagnostics;

namespace Celvi.Compiler.Projects;

public enum SettingKind
{
	Choice,
	Boolean,
	Text,
	Version,
	TextList,
	Flags,
	Lints,
	Naming,
	References
}

public sealed record SettingInfo(string Name, string Label, SettingKind Kind, bool IsConditional, string? Default)
{
	public ImmutableArray<string> Choices { get; init; } = [];
	public bool DefaultsToProjectName { get; init; }
}

public static class ProjectSchema
{
	public static ImmutableArray<SettingInfo> Settings { get; } =
	[
		Choice<ProjectOutputType>(nameof(CelviProject.OutputType), "Output type", false, null),
		new(nameof(CelviProject.CelviVersion), "Celvi version", SettingKind.Version, false, "Newest installed"),
		Choice<StandardLibrary>(nameof(CelviProject.StandardLibrary), "Standard library", false,
			default(StandardLibrary).ToString()),
		Choice<SystemLinkPreference>(nameof(CelviProject.SystemLinkPreference), "System link preference", true,
			default(SystemLinkPreference).ToString()),
		new(nameof(CelviProject.AssemblyName), "Assembly name", SettingKind.Text, true, null)
		{
			DefaultsToProjectName = true
		},
		new(nameof(CelviProject.BoundsChecks), "Bounds checks", SettingKind.Boolean, true, "On"),
		new(nameof(CelviProject.OverflowChecks), "Overflow checks", SettingKind.Boolean, true, "On in debug builds"),
		new(nameof(CelviProject.DebugInfo), "Debug info", SettingKind.Boolean, true, "On"),
		new(nameof(CelviProject.Referenceable), "Referenceable", SettingKind.Boolean, true, "Off"),
		new(nameof(CelviProject.Flags), "Flags", SettingKind.Flags, false, null),
		new(nameof(CelviProject.Lints), "Lints", SettingKind.Lints, true, null)
		{
			Choices = [..Enum.GetNames<LintLevel>()]
		},
		new(nameof(CelviProject.Naming), "Naming", SettingKind.Naming, false, null)
		{
			Choices = [..Enum.GetNames<NamingCategory>()]
		},
		new(nameof(CelviProject.Imports), "Imports", SettingKind.TextList, false, null),
		new(nameof(CelviProject.Prelude), "Prelude", SettingKind.TextList, false, null),
		new(nameof(CelviProject.Content), "Content", SettingKind.TextList, false, null),
		new(nameof(CelviProject.ProjectReferences), "Project references", SettingKind.References, true, null)
	];
	
	public static SettingInfo? Find(string name) => Settings.FirstOrDefault(setting => setting.Name == name);
	
	private static SettingInfo Choice<T>(string name, string label, bool isConditional, string? defaultValue)
		where T : struct, Enum => new(name, label, SettingKind.Choice, isConditional, defaultValue)
	{
		Choices = [..Enum.GetNames<T>()]
	};
}