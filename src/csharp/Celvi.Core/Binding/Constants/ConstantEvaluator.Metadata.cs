using Celvi.Core.Binding.Nodes;
using Celvi.Core.Symbols;

namespace Celvi.Core.Binding.Constants;

public sealed partial class ConstantEvaluator
{
	private readonly Dictionary<MetadataLoop, MetadataItem> _activeItems = [];
	
	private static bool IsMetadataPattern(ResolvedPattern pattern) =>
		pattern.AttributeLoop is not null || pattern.AttributeOwner is not null || pattern.TraitLoop is not null ||
		pattern.CaseLoop is not null;
	
	private Flow ExecuteMetadataLoop(ResolvedMetadataLoopStatementNode node)
	{
		var loop = node.Loop;
		var outer = substitution;
		try
		{
			foreach (var item in typePool.FindItems(loop, SubstituteType(loop.Described), _activeItems))
			{
				Step();
				_activeItems[loop] = item;
				substitution = item.Type is not null ? Extend(outer, loop, item) : outer;
				if (node.Index is { } index)
					Declare(index, Integer(index.Type, item.Index));
				
				if (Exits(Execute(node.Body), node.Label, out var exit))
					return exit;
			}
			
			return default;
		}
		finally
		{
			substitution = outer;
			_activeItems.Remove(loop);
		}
	}
	
	private Dictionary<TypeParameterSymbol, TypeSymbol> Extend(
		IReadOnlyDictionary<TypeParameterSymbol, TypeSymbol>? outer, MetadataLoop loop, MetadataItem item)
	{
		var map = outer?.ToDictionary() ?? [];
		map[loop.ItemType] = item.Type!;
		foreach (var narrowed in loop.Narrowed)
			map[narrowed] = item.Type!;
		
		if (item.ValueType is { } valueType)
			map[loop.ValueType] = valueType;
		
		foreach (var instantiation in loop.Instantiations)
		{
			if (item.Function is not { } function ||
			    typePool.InstantiateItem(Substitute(loop.Described, outer), function,
				    [..instantiation.Arguments.Select(argument => Substitute(argument, outer))]) is not { } instance)
				continue;
			
			var instanceType = typePool.GetListedFunctionType(instance);
			map[instantiation.StandIn] = instanceType;
			foreach (var narrowed in instantiation.Narrowed)
				map[narrowed] = instanceType;
		}
		
		return map;
	}
	
	private TypeSymbol Substitute(TypeSymbol type, IReadOnlyDictionary<TypeParameterSymbol, TypeSymbol>? map) =>
		map is null ? type : typePool.Substitute(type, map);
	
	private Constant? FoldMetadata(ResolvedMetadataExpressionNode node)
	{
		var item = node.Loop is { } loop ? _activeItems.GetValueOrDefault(loop) : null;
		if (node.Loop is not null && item is null)
			return null;
		
		if (typePool.FoldMetadataTest(node.Kind, node.Loop, item, substitution, node.Tested, node.Described,
			    false) is { } test)
			return BoolConstant.From(test);
		
		return node.Kind switch
		{
			MetadataKind.TypeName => FoldConcrete(node.Described!, described => new StringConstant(node.Type,
				described.Name)),
			MetadataKind.ListLength when node.ListKind is MetadataListKind.Parameters or MetadataListKind.TypeParameters
				=>
				Integer(node.Type, TypePool.CountFunctionItems(item!.Function!.Value, node.ListKind)),
			MetadataKind.ConstantValue => FoldStored(item!.Global!.Value.Value),
			MetadataKind.ArgumentValue => Integer(node.Type, ((ValueArgumentType)item!.Type!).Value),
			MetadataKind.ListLength when node.ListKind == MetadataListKind.Payload =>
				Integer(node.Type, item!.Case!.Fields.Length),
			MetadataKind.ListLength => FoldConcrete(node.Described!, described =>
				Integer(node.Type, typePool.CountItems(described, node.ListKind, node.View!))),
			MetadataKind.ItemName => new StringConstant(node.Type, item!.Name),
			MetadataKind.ItemIndex => Integer(node.Type, item!.Index),
			MetadataKind.CaseValue => FoldCaseValue(node, item!),
			MetadataKind.FunctionValue => new FunctionConstant(
				node.Described is { } standIn && node.Loop!.FindInstantiation(standIn) is { } instantiation
					? typePool.InstantiateItem(SubstituteType(node.Loop.Described), item!.Function!.Value,
						[..instantiation.Arguments.Select(SubstituteType)])!.Value
					: item!.Function!.Value, SubstituteType(node.Type)),
			_ => null
		};
	}
	
	private Constant? FoldConcrete(TypeSymbol type, Func<TypeSymbol, Constant> fold) =>
		SubstituteType(type) is var concrete && !TypePool.ContainsTypeParameters(concrete) ? fold(concrete) : null;
	
	private EnumConstant FoldCaseValue(ResolvedMetadataExpressionNode node, MetadataItem item)
	{
		var enumType = (EnumSymbol)SubstituteType(node.Type);
		return new EnumConstant(enumType, item.Case!, typePool.GetPayloadTypes(enumType, item.Case!).Select(Zero));
	}
	
	private Constant? FoldMetadataTest(ResolvedIsExpressionNode node)
	{
		var pattern = node.Pattern;
		if (pattern.CaseLoop is { } caseLoop)
			return _activeItems.GetValueOrDefault(caseLoop) is { } active && Value(node.Value) is EnumConstant value
				? BoolConstant.From(value.Case.Index == active.Case!.Index)
				: null;
		
		var loop = pattern.AttributeLoop ?? pattern.TraitLoop;
		var item = loop is null ? null : _activeItems.GetValueOrDefault(loop);
		var kind = pattern.TraitLoop is null ? MetadataKind.AttributeTest : MetadataKind.TraitTest;
		if (typePool.FoldMetadataTest(kind, loop, item, substitution, pattern.TestedType, pattern.AttributeOwner,
			    pattern.IsConstantTest) is not { } matches)
			return null;
		
		if (matches && pattern.TypeBinding is { } binding)
		{
			var place = kind == MetadataKind.TraitTest
				? EvalPlace(node.Value)
				: Temporary(typePool.FindAttribute(item,
					pattern.AttributeOwner is { } owner ? SubstituteType(owner) : null,
					SubstituteType(pattern.TestedType!))!.Value);
			
			_bindings[binding] = new ReferenceConstant(binding.Type, place);
			_patternBindings.Add(binding);
		}
		
		return BoolConstant.From(matches);
	}
	
	private PlaceStep LoopStep(LoopFieldSymbol field)
	{
		var item = _activeItems[field.Loop];
		return field.Loop.CaseLoop is { } caseLoop
			? new PayloadStep(_activeItems[caseLoop].Case!, item.Index)
			: new FieldStep(item.Field!);
	}
}