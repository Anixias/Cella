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
		var subject = VisitNode(node.Subject, null);
		if (IsInvalid(subject))
			return new ResolvedInvalidExpressionNode(node, NativeSymbols.Bool);
		
		var described = subject.Type switch
		{
			TypeInfoType info => info.Described,
			LoopItemType { Loop: { Kind: MetadataListKind.TypeArguments } arguments } => arguments.ItemType,
			_ => null
		};
		
		if (described is null)
			return Error(node, $"'{node.Subject.SourceLocation.GetText().ToString()}' isn't a type description",
				NativeSymbols.Bool, node.Subject);
		
		if (described is TypeParameterSymbol standIn && _instantiationLoops.TryGetValue(standIn, out var owner))
			return ResolveInstantiationTest(node, owner, standIn);
		
		var loop = described is TypeParameterSymbol parameter ? _fieldTypeLoops.GetValueOrDefault(parameter) : null;
		var narrowed = loop is null ? described as TypeParameterSymbol : null;
		var current = loop is null ? narrowed : _narrowings.GetValueOrDefault(loop, loop.ItemType);
		if (BuildConstraintTest(node.Constraints, current?.Name ?? described.Name, current,
			    narrowed?.Origin ?? narrowed) is not { } tested)
			return new ResolvedInvalidExpressionNode(node, NativeSymbols.Bool);
		
		if (loop is not null)
		{
			loop.Narrowed.Add(tested);
			_fieldTypeLoops[tested] = loop;
		}
		
		return new ResolvedMetadataExpressionNode(MetadataKind.ConstraintTest, NativeSymbols.Bool, node)
		{
			Loop = loop,
			Described = loop is null ? described : null,
			Tested = tested
		};
	}
	
	private IResolvedExpressionNode ResolveInstantiationTest(ConstraintTestExpressionNode node, MetadataLoop loop,
		TypeParameterSymbol standIn)
	{
		var current = _instantiationNarrowings.GetValueOrDefault(standIn, standIn);
		if (BuildConstraintTest(node.Constraints, current.Name, current, null) is not { } tested)
			return new ResolvedInvalidExpressionNode(node, NativeSymbols.Bool);
		
		loop.FindInstantiation(standIn)!.Narrowed.Add(tested);
		return new ResolvedMetadataExpressionNode(MetadataKind.ConstraintTest, NativeSymbols.Bool, node)
		{
			Loop = loop,
			Described = standIn,
			Tested = tested
		};
	}
	
	private TypeParameterSymbol? BuildConstraintTest(TypeParameterNode node, string name,
		TypeParameterSymbol? current, TypeParameterSymbol? origin)
	{
		var traitKeywords = node.Keywords.Where(static keyword => keyword.Type == TokenType.KeywordTrait).ToList();
		foreach (var keyword in traitKeywords)
			Diagnostics.Add(new(DiagnosticSeverity.Error, keyword.SourceLocation, "Cannot test 'trait'"));
		
		if (traitKeywords.Count > 0)
			return null;
		
		_constraintLists.ReportConflicts(node);
		var tested = new TypeParameterSymbol(name,
			[..current?.Keywords ?? [], ..SymbolCollector.GetConstraintKeywords(node)])
		{
			IsImplicit = true,
			Origin = origin,
			Owner = origin?.Owner,
			Definition = origin?.Definition
		};
		
		var context = CurrentResolutionContext with
		{
			TraitSelf = tested,
			TraitPlace = CompletionPlace.Constraint
		};
		
		var bounds = node.Traits.Select(context.ResolveTraitReference).ToList();
		_constraintLists.ReportRepeatedTraits(node.Traits, bounds);
		if (bounds.Any(static bound => bound is null or InvalidType))
			return null;
		
		var functions = bounds.OfType<FunctionType>().ToOrderedSet();
		if (functions.Count > 1)
		{
			foreach (var functionNode in node.Traits.Where((_, j) => bounds[j] is FunctionType))
				Diagnostics.Add(new(DiagnosticSeverity.Error, functionNode.SourceLocation,
					"Cannot require more than one function type"));
			
			return null;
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
		
		_typePool.InheritSelfConstraints(tested);
		return tested;
	}
}