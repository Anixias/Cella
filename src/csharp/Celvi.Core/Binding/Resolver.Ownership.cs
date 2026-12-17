using Celvi.Core.Binding.Nodes;
using Celvi.Core.Binding.Constants;
using Celvi.Core.Binding.Operations;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;
using Celvi.Diagnostics;

namespace Celvi.Core.Binding;

public sealed partial class Resolver
{
	public IResolvedExpressionNode Visit(OwnExpressionNode node)
	{
		var isPlace = IsPlaceSyntax(node.Value) ||
		              node.Value is BinaryOpExpressionNode binary && IsAssignment(binary.Op.Type);
		
		var value = VisitNode(node.Value, isPlace ? null : CurrentTargetType);
		if (IsInvalid(value))
			return value;
		
		if (value.Type is DynType dyn)
			return Error(node, $"Cannot use '{dyn.Name}' by value", CurrentTargetType);
		
		if (isPlace && value.Type is not UntypedType)
			return new ResolvedOwnExpressionNode(value, node);
		
		Diagnostics.Add(new(DiagnosticSeverity.Error, node.Value.SourceLocation,
			"Cannot move unstored values"));
		
		return value;
	}
	
	private bool IsOwnedOutright(IResolvedExpressionNode place) => place switch
	{
		ResolvedVarExpressionNode { Symbol: LocalVariableSymbol { IsAlias: false } } or
			ResolvedVarExpressionNode { Symbol: ParameterSymbol { Mode: ParameterMode.Value } } => true,
		_ when IsDestructorSelf(place) => true,
		ResolvedAccessExpressionNode { Member: FieldSymbol } node => IsOwnedOutright(node.Target) &&
		                                                             (IsConsumedSelf(node.Target) ||
		                                                              node.Target.Type is not RecordSymbol
		                                                              {
			                                                              HasDestructor: true
		                                                              }),
		ResolvedIndexerExpressionNode { Target.Type: ArrayType } node =>
			_evaluator.Evaluate(node.Index) is IntegerConstant && IsOwnedOutright(node.Target),
		ResolvedAssignmentExpressionNode node => IsOwnedOutright(node.Left),
		_ => false
	};
	
	private static bool IsConsumedSelf(IResolvedExpressionNode node) => IsDestructorSelf(node) ||
	                                                                    node is ResolvedVarExpressionNode
	                                                                    {
		                                                                    Symbol: ParameterSymbol
		                                                                    {
			                                                                    Mode: ParameterMode.Value,
			                                                                    IsReceiver: true
		                                                                    }
	                                                                    };
	
	private static bool IsDestructorSelf(IResolvedExpressionNode node) => node is
		ResolvedVarExpressionNode { Symbol: ParameterSymbol { IsDestructorSelf: true } } or
		ResolvedUnaryOpExpressionNode
		{
			Operation.Op: TokenType.OpStar,
			Operand: ResolvedVarExpressionNode { Symbol: ParameterSymbol { IsDestructorSelf: true } }
		};
	
	private static bool IsPlaceSyntax(IExpressionNode node) =>
		node is VarExpressionNode or AccessExpressionNode or IndexerExpressionNode
			or UnaryOpExpressionNode { Op.Type: TokenType.OpStar };
	
	public IResolvedExpressionNode Visit(AtomicExpressionNode node)
	{
		if (node.Place is not { } placeSyntax)
			return node.Ordering == AtomicOrdering.Relaxed
				? Error(node, "Cannot use 'relaxed' on fences", null, node.OrderingLocation!.Value)
				: new ResolvedAtomicExpressionNode(AtomicAccess.Fence, node.Ordering, null, null, null, null,
					NativeSymbols.Void, node);
		
		var outerTarget = placeTarget;
		placeTarget = placeSyntax;
		var visited = VisitNode(placeSyntax, null);
		placeTarget = outerTarget;
		var place = AsPlace(visited.Type is UntypedType ? MaterializeAsDefault(visited) : visited);
		if (IsInvalid(place))
			return RejectAtomic(node, new ResolvedInvalidExpressionNode(node));
		
		var type = place.Type;
		if (!_typePool.IsAtomic(type))
			return RejectAtomic(node, Error(node, $"Cannot access '{type.Name}' values atomically", null, placeSyntax));
		
		var pointer = FindAtomicPointer(place, placeSyntax);
		if (pointer is ResolvedUnaryOpExpressionNode { Operand: ResolvedTemporaryExpressionNode { Value: var copied } })
			return RejectAtomic(node, Error(node,
				$"Cannot access {(TypeChecker.IsConstantPlace(copied) ? "constants" : "unstored values")} atomically",
				null, placeSyntax));
		
		var access = node.Op?.Type switch
		{
			null => AtomicAccess.Load,
			TokenType.OpEqual => AtomicAccess.Store,
			TokenType.OpEqualEqual => AtomicAccess.CompareSwap,
			_ => AtomicAccess.Modify
		};
		
		if (FindOrderingError(access, node.Ordering) is { } orderingError)
			return RejectAtomic(node, Error(node, orderingError, null, node.OrderingLocation!.Value));
		
		switch (access)
		{
			case AtomicAccess.Load:
				return new ResolvedAtomicExpressionNode(access, node.Ordering, pointer, null, null, null, type, node);
			
			case AtomicAccess.Store:
				var stored = VisitNode(node.Value!, type);
				return new ResolvedAtomicExpressionNode(access, node.Ordering, pointer, null, null, stored, type, node);
			
			case AtomicAccess.CompareSwap:
				var expected = VisitNode(node.Expected!, type);
				var desired = VisitNode(node.Value!, type);
				return new ResolvedAtomicExpressionNode(access, node.Ordering, pointer, null, expected, desired,
					NativeSymbols.Bool, node);
		}
		
		var op = node.Op!.Value;
		if (FindAtomicOperation(op.Type) is not { } operation)
			return RejectAtomic(node, Error(node, $"Cannot use '{op.Text}' atomically", null, op.SourceLocation));
		
		var owner = type is TypeParameterSymbol ? FindGenericCaller(CurrentResolutionContext) : null;
		var amountType = owner is null ? _typePool.FindAtomicAmountType(operation, type) : type;
		if (amountType is null)
			return RejectAtomic(node, Error(node, $"Cannot use '{op.Text}' atomically on '{type.Name}'", null,
				op.SourceLocation));
		
		if (owner is not null)
			AddAtomicRequirement(owner, new((TypeParameterSymbol)type, operation, op.Text, op.SourceLocation));
		
		var amount = VisitNode(node.Value!, amountType);
		return new ResolvedAtomicExpressionNode(access, node.Ordering, pointer, operation, null, amount, type, node);
	}
	
	private IResolvedExpressionNode FindAtomicPointer(IResolvedExpressionNode place, IExpressionNode syntax) =>
		place is ResolvedUnaryOpExpressionNode { Operation.Op: TokenType.OpStar, Operand: { Type: PointerType } target }
			? target
			: TakeAddress(place, syntax);
	
	private ResolvedInvalidExpressionNode RejectAtomic(AtomicExpressionNode node, ResolvedInvalidExpressionNode error)
	{
		if (node.Expected is { } expected)
			VisitNode(expected, null);
		
		if (node.Value is { } value)
			VisitNode(value, null);
		
		return error;
	}
	
	private static string? FindOrderingError(AtomicAccess access, AtomicOrdering ordering) => (access, ordering) switch
	{
		(AtomicAccess.Load, AtomicOrdering.Release or AtomicOrdering.AcquireRelease) =>
			$"Cannot use '{DescribeOrdering(ordering)}' on atomic loads",
		_ => null
	};
	
	private static string DescribeOrdering(AtomicOrdering ordering) => ordering switch
	{
		AtomicOrdering.Relaxed => TokenType.KeywordRelaxed.Representation,
		AtomicOrdering.Acquire => TokenType.KeywordAcquire.Representation,
		AtomicOrdering.Release => TokenType.KeywordRelease.Representation,
		_ => $"{TokenType.KeywordAcquire.Representation} {TokenType.KeywordRelease.Representation}"
	};
	
	private static BinaryOperation? FindAtomicOperation(TokenType op) => op switch
	{
		TokenType.OpPlusEqual => BinaryOperation.Addition,
		TokenType.OpMinusEqual => BinaryOperation.Subtraction,
		TokenType.OpPlusPercentEqual => BinaryOperation.WrappingAddition,
		TokenType.OpMinusPercentEqual => BinaryOperation.WrappingSubtraction,
		TokenType.OpAmpersandEqual => BinaryOperation.BitwiseAnd,
		TokenType.OpBarEqual => BinaryOperation.BitwiseOr,
		TokenType.OpHatEqual => BinaryOperation.BitwiseXor,
		_ => null
	};
	
	public IResolvedExpressionNode Visit(SpreadExpressionNode node) =>
		Error(node, "Cannot spread arguments into calls without variadic parameters", CurrentTargetType);
	
	private static TypeSymbol? GetMutTarget(TypeSymbol? parameterType, ParameterMode mode) =>
		mode == ParameterMode.Mut && parameterType is PointerType { BaseType: var declared } ? declared : null;
	
	private bool IsMutPlaceOf(IResolvedExpressionNode place, TypeSymbol declared) =>
		place.Type == declared || AsPlace(place).Type == declared ||
		declared is DynType dyn && CanErase(AsPlace(place).Type, dyn);
	
	private static TypeSymbol GetArgumentType(IResolvedExpressionNode arg) =>
		arg is ResolvedMutArgumentExpressionNode argument ? argument.Place.Type : arg.Type;
	
	private static string DescribeWrittenType(IResolvedExpressionNode value) => value switch
	{
		ResolvedLiteralExpressionNode { UntypedSource: { } source } => source.Name,
		_ => DiagnosticReporter.DescribeType(GetArgumentType(value))
	};
}