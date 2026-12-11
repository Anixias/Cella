using Cella.Core.Symbols;
using Cella.Core.Syntax.Nodes;
using Cella.Diagnostics;

namespace Cella.Core.Binding;

public sealed partial class SignatureCollector
{
	private TypeSymbol ResolveSignatureType(FunctionSymbol function, ITypeNode node, ResolutionContext context,
		bool isReturn = false) =>
		function.Property is { Node.Type: { } shared } property && node == shared
			? GetPropertyType(property, shared)
			: isReturn
				? context.ResolveReturnType(node)
				: context.ResolveType(node);
	
	private TypeSymbol RejectValueDyn(ITypeNode node, TypeSymbol type, ParameterMode mode = ParameterMode.Value)
	{
		if (type is DynType && mode != ParameterMode.Value || TypePool.FindValueDyn(type) is not { } dyn)
			return type;
		
		Diagnostics.Add(new(DiagnosticSeverity.Error, node.SourceLocation, $"Cannot use '{dyn.Name}' by value"));
		return NativeSymbols.Invalid;
	}
	
	private void ReportHiddenType(ITypeNode node, TypeSymbol type, Visibility visibility, string name)
	{
		if (FindHiddenType(type, visibility) is { } hidden)
			Diagnostics.Add(new(DiagnosticSeverity.Error, node.SourceLocation,
				$"'{hidden.Name}' is less visible than '{name}'"));
	}
	
	private static TypeSymbol? FindHiddenType(TypeSymbol type, Visibility visibility) => type switch
	{
		DynType { Instance: { } trait } dyn =>
			trait.Trait.Visibility < visibility ? dyn : FindHiddenArgument(trait, visibility),
		FStrType { Value.Instance: { } trait } fstr =>
			trait.Trait.Visibility < visibility ? fstr : FindHiddenArgument(trait, visibility),
		TraitType trait => trait.Trait.Visibility < visibility ? trait : FindHiddenArgument(trait, visibility),
		PointerType pointer => FindHiddenType(pointer.BaseType, visibility),
		ArrayType array => FindHiddenType(array.ElementType, visibility),
		FunctionType function => function.ParameterTypes.Append(function.ReturnType)
			.Select(part => FindHiddenType(part, visibility))
			.FirstOrDefault(static hidden => hidden is not null),
		NamedTypeSymbol { IsGenericInstance: true } instance => FindHiddenType(instance.Definition, visibility) ??
		                                                        instance.TypeArguments
			                                                        .Select(argument =>
				                                                        FindHiddenType(argument, visibility))
			                                                        .FirstOrDefault(static hidden =>
				                                                        hidden is not null),
		IExportable exportable when exportable.Visibility < visibility => type,
		_ => null
	};
	
	private static TypeSymbol? FindHiddenArgument(TraitType trait, Visibility visibility) => trait.Arguments
		.Select(argument => FindHiddenType(argument, visibility))
		.FirstOrDefault(static hidden => hidden is not null);
	
	private static Visibility GetEffectiveVisibility(Visibility member, Symbol? owner)
	{
		if (owner is null)
			return member;
		
		var ownerVisibility = ModuleIndex.GetVisibility(owner);
		return member < Visibility.Project && member < ownerVisibility ? member : ownerVisibility;
	}
	
	private Visibility GetOwnerVisibility(Symbol owner, ResolutionContext context) =>
		owner is FunctionSymbol function
			? GetEffectiveVisibility(function, context)
			: ModuleIndex.GetVisibility(owner);
	
	private Visibility GetEffectiveVisibility(FunctionSymbol function, ResolutionContext context) =>
		GetEffectiveVisibility(function.Visibility, context, function.Property?.Name ?? function.DeclaredName);
	
	private Visibility GetEffectiveVisibility(Visibility member, ResolutionContext context, string name)
	{
		var visibility = GetEffectiveVisibility(member, GetVisibilityOwner(context));
		if (context is not { Trait: null, ImplBlock.Traits: [_, ..] traits })
			return visibility;
		
		var implemented = traits.Select(static trait => trait.Trait).ToList();
		implemented.AddRange([..implemented.SelectMany(GetAllRequiredTraits).Select(static trait => trait.Trait)]);
		var reach = implemented.Where(trait => DeclaresMember(trait, name))
			.Select(static trait => trait.Visibility)
			.DefaultIfEmpty(visibility)
			.Max();
		
		return reach < visibility ? reach : visibility;
	}
	
	private static bool DeclaresMember(TraitSymbol trait, string name) =>
		trait.Functions.Any(method => method.Name == name) || trait.Properties.Any(p => p.Name == name) ||
		trait.Constants.Any(constant => constant.Name == name);
	
	private static Symbol? GetVisibilityOwner(ResolutionContext context) =>
		context.ImplBlock is { IsExtension: true } ? null : (Symbol?)context.Trait ?? context.ContainingType;
}