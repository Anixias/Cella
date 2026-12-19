using Celvi.Core.Binding.Nodes;
using Celvi.Core.Collections;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;
using Celvi.Diagnostics;

namespace Celvi.Core.Binding;

public sealed partial class Resolver
{
	public IResolvedExpressionNode Visit(ConstraintTestExpressionNode node)
	{
		if (node.Subject is TypeOfExpressionNode)
			return RejectTypeOfTest(node, node.Subject);
		
		var described = ResolveTestedType(node.Subject);
		if (described is null)
		{
			var subject = VisitNode(node.Subject, null);
			if (IsInvalid(subject))
				return new ResolvedInvalidExpressionNode(node, NativeSymbols.Bool);
			
			described = (subject.Type as TypeInfoType)?.Described;
		}
		
		if (described is null)
			return Error(node, $"'{node.Subject.SourceLocation.GetText().ToString()}' isn't a type description",
				NativeSymbols.Bool, node.Subject);
		
		var names = DeclareTestNames(node.Constraints.Traits, node.Constraints.Declared);
		return WithTestNames(names, () => ResolveConstraintTest(node, described, names));
	}
	
	private IResolvedExpressionNode ResolveConstraintTest(ConstraintTestExpressionNode node, TypeSymbol described,
		TestNames names)
	{
		var standIn = described as TypeParameterSymbol;
		var owner = standIn is null ? null : _instantiationLoops.GetValueOrDefault(standIn);
		var loop = owner ?? (standIn is null ? null : _fieldTypeLoops.GetValueOrDefault(standIn));
		var narrowed = loop is null ? standIn : null;
		var current = owner is not null
			? _instantiationNarrowings.GetValueOrDefault(standIn!, standIn!)
			: loop is null
				? narrowed
				: _narrowings.GetValueOrDefault(loop, loop.ItemType);
		
		if (BuildConstraintTest(node.Constraints, current?.Name ?? described.Name, current,
			    owner is null ? narrowed?.Origin ?? narrowed ?? GetTypeLoopOrigin(loop) : null) is not { } tested)
			return new ResolvedInvalidExpressionNode(node, NativeSymbols.Bool);
		
		AssignDerivations(names,
			_typePool.GetBounds(tested).Concat(tested.Shapes)
				.Select(bound => (bound, (TypeSymbol?)described, DerivationSource.Conformance)), null);
		
		if (owner is not null)
			loop!.FindInstantiation(standIn!)!.Narrowed.Add(tested);
		else if (loop is not null)
		{
			loop.Narrowed.Add(tested);
			_fieldTypeLoops[tested] = loop;
		}
		
		return new ResolvedMetadataExpressionNode(MetadataKind.ConstraintTest, NativeSymbols.Bool, node)
		{
			Loop = loop,
			Described = owner is not null ? standIn : loop is null ? described : null,
			Tested = tested,
			DeclaredTypes = names.Named
		};
	}
	
	private static TypeParameterSymbol? GetTypeLoopOrigin(MetadataLoop? loop) =>
		loop is { Kind: MetadataListKind.Types or MetadataListKind.TypeArguments } ? loop.ItemType : null;
	
	private TypeParameterSymbol? BuildConstraintTest(TypeParameterNode node, string name,
		TypeParameterSymbol? current, TypeParameterSymbol? origin)
	{
		var tested = new TypeParameterSymbol(name,
			[..current?.Keywords ?? [], ..SymbolCollector.GetConstraintKeywords(node)])
		{
			IsImplicit = true,
			Origin = origin,
			Owner = origin?.Owner,
			Definition = origin?.Definition
		};
		
		return ApplyConstraints(tested, node, current) ? tested : null;
	}
	
	private bool ApplyConstraints(TypeParameterSymbol tested, TypeParameterNode node, TypeParameterSymbol? current)
	{
		var traitKeywords = node.Keywords
			.Where(static keyword => keyword.Type is TokenType.KeywordTrait or TokenType.KeywordMod)
			.ToList();
		
		foreach (var keyword in traitKeywords)
			Diagnostics.Add(new(DiagnosticSeverity.Error, keyword.SourceLocation, $"Cannot test '{keyword.Text}'"));
		
		if (traitKeywords.Count > 0)
			return false;
		
		_constraintLists.ReportConflicts(node);
		var context = CurrentResolutionContext with
		{
			TraitSelf = tested,
			TraitPlace = CompletionPlace.Constraint
		};
		
		var bounds = node.Traits
			.Select(trait =>
				context.NamesRecordOrEnum(trait) ? context.ResolveType(trait) : context.ResolveTraitReference(trait))
			.ToList();
		
		_constraintLists.ReportRepeatedTraits(node.Traits, bounds);
		if (bounds.Any(static bound => bound is null or InvalidType))
			return false;
		
		var functions = bounds.OfType<FunctionType>().ToOrderedSet();
		if (functions.Count > 1)
		{
			foreach (var functionNode in node.Traits.Where((_, j) => bounds[j] is FunctionType))
				Diagnostics.Add(new(DiagnosticSeverity.Error, functionNode.SourceLocation,
					"Cannot require more than one function type"));
			
			return false;
		}
		
		var constructors = node.Constructors
			.Select(constructor => _constraintLists.CollectConstructorBound(constructor, tested, context))
			.ToList();
		
		_constraintLists.ReportRepeatedConstructors(node.Constructors, constructors);
		var tag = node.EnumTag is { } tagNode ? _constraintLists.ResolveEnumTag(tagNode, context) : null;
		if (current is not null)
		{
			_typePool.CopyConstantBounds(current, tested);
			tag ??= _typePool.GetEnumTag(current);
		}
		
		if (tag is not null)
			_typePool.SetEnumTag(tested, tag);
		
		_typePool.SetBounds(tested,
			[..(current is null ? [] : _typePool.GetBounds(current)), ..bounds.OfType<TraitType>()]);
		
		foreach (var (bound, traitNode) in bounds.Zip(node.Traits))
		{
			if (bound is TraitType trait && node.ConstantTraits.Any(constant => ReferenceEquals(constant, traitNode)))
				_typePool.AddConstantBound(tested, trait);
		}
		
		_typePool.SetFunctionBounds(tested,
			[..(current is null ? [] : _typePool.GetFunctionBounds(current)), ..functions]);
		
		_typePool.SetParameterBounds(tested,
			[..(current is null ? [] : _typePool.GetParameterBounds(current)), ..bounds.OfType<TypeParameterSymbol>()]);
		
		_typePool.SetConstructorBounds(tested,
		[
			..current is null ? [] : _typePool.GetConstructorBounds(current),
			..constructors.Where(static constructor => constructor.Signature.ParameterTypes.Length > 1)
		]);
		
		tested.Shapes = [..current?.Shapes ?? [], ..bounds.OfType<NamedTypeSymbol>()];
		_typePool.InheritSelfConstraints(tested);
		return true;
	}
}