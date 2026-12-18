using Celvi.Core.Binding.Nodes;
using Celvi.Core.Binding.Operations;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;
using Celvi.Diagnostics;

namespace Celvi.Core.Binding;

public sealed partial class Resolver
{
	private TypeSymbol? GetDereferenceTarget(TypeSymbol type) => FindDereferences(type)
		.Select(dereference => GetFunctionInfo(dereference, type).Signature.ReturnType)
		.Select(static result => result is PointerType pointer ? pointer.BaseType : result)
		.FirstOrDefault();
	
	private IEnumerable<MethodSymbol> FindDereferences(TypeSymbol type) => FindPlaceOperators(type, TokenType.OpStar);
	
	private IEnumerable<MethodSymbol> FindPlaceOperators(TypeSymbol type, TokenType op) => GetOperators(type, op)
		.Where(method => method.HasReceiver && CanAccess(type, method.Function));
	
	private MethodSymbol? FindDereference(TypeSymbol type, ParameterMode mode) =>
		FindPlaceOperator(type, TokenType.OpStar, mode);
	
	private MethodSymbol? FindIndexer(TypeSymbol type, ParameterMode mode) =>
		FindPlaceOperator(type, TokenType.OpOpenBracket, mode);
	
	private MethodSymbol? FindPlaceOperator(TypeSymbol type, TokenType op, ParameterMode mode) =>
		FindPlaceOperators(type, op).FirstOrDefault(method => TakesReceiver(method, type, mode));
	
	private bool IsAmbiguousOperator(TypeSymbol type, MethodSymbol method) =>
		method.Function.Operator is { } op &&
		FindPlaceOperators(type, op).Count(other => TakesReceiver(other, type, ReceiverMode(method, type))) > 1;
	
	private ParameterMode ReceiverMode(MethodSymbol method, TypeSymbol type) =>
		GetFunctionInfo(method, type).Signature.GetMode(0);
	
	private static string DescribeAmbiguousOperator(string name, TypeSymbol type) =>
		$"Operation '{name}' on '{type.Name}' is ambiguous";
	
	private bool TakesReceiver(MethodSymbol method, TypeSymbol type, ParameterMode mode) =>
		GetFunctionInfo(method, type).Signature.GetMode(0) is var actual &&
		(actual == mode || mode.IsReadOnly() && actual.IsReadOnly());
	
	private ResolvedFunctionCallExpressionNode CallOperator(IResolvedExpressionNode receiver, MethodSymbol method,
		IExpressionNode syntax, PlaceOperator? place = null)
	{
		var info = GetFunctionInfo(method, receiver.Type);
		TrackFunctionUse(info, syntax);
		return new ResolvedFunctionCallExpressionNode(info, [CreateReceiver(receiver, info, place)], syntax)
		{
			PlaceOperator = place
		};
	}
	
	private IResolvedExpressionNode MakeWritable(IResolvedExpressionNode place)
	{
		switch (place)
		{
			case ResolvedAccessExpressionNode { Member: LoopFieldSymbol { Loop.CaseLoop: not null } }:
				return place;
			
			case ResolvedAccessExpressionNode { Member: FieldSymbol } node:
			{
				var target = MakeWritable(node.Target);
				return target == node.Target
					? node
					: new ResolvedAccessExpressionNode(target, node.Member, node.Type, node.Syntax);
			}
			
			case ResolvedIndexerExpressionNode node:
			{
				var target = MakeWritable(node.Target);
				return target == node.Target
					? node
					: new ResolvedIndexerExpressionNode(node.Type, target, node.Index, node.Syntax);
			}
			
			case ResolvedUnaryOpExpressionNode
			{
				Operation.Op: TokenType.OpStar,
				Operand: ResolvedFunctionCallExpressionNode call
			} when FindReader(call) is { } reader:
				return WriteThrough(place, call, reader);
			
			case ResolvedFunctionCallExpressionNode call when FindReader(call) is { } reader:
				return WriteThrough(place, call, reader);
			
			default:
				EndCaseNarrowing(place);
				return place;
		}
	}
	
	private PlaceOperator? FindReader(ResolvedFunctionCallExpressionNode call) =>
		call is { PlaceOperator: { } op, Arguments: [var receiver, ..] } &&
		FindPlaceOperator(receiver.Type, op.GetOperator(), ParameterMode.Value)?.Function == call.Function.Symbol
			? op
			: null;
	
	private IResolvedExpressionNode WriteThrough(IResolvedExpressionNode place, ResolvedFunctionCallExpressionNode call,
		PlaceOperator op)
	{
		var name = op.GetName();
		var receiver = call.Arguments[0];
		if (FindPlaceOperator(receiver.Type, op.GetOperator(), ParameterMode.Mut) is { } writer)
		{
			if (IsAmbiguousOperator(receiver.Type, writer))
				return Retain(call, Error(call.Syntax, DescribeAmbiguousOperator(name, receiver.Type), place.Type));
			
			var info = InstantiateLike(GetFunctionInfo(writer, receiver.Type), call.Function);
			TrackFunctionUse(info, call.Syntax);
			return AsPlace(new ResolvedFunctionCallExpressionNode(info,
				[CreateReceiver(receiver, info, op), ..call.Arguments.Skip(1)], call.Syntax) { PlaceOperator = op });
		}
		
		var hidden = GetOperators(receiver.Type, op.GetOperator())
			.Where(method => method.HasReceiver && TakesReceiver(method, receiver.Type, ParameterMode.Mut))
			.ToList();
		
		if (hidden.Count > 0)
			Diagnostics.Add(DiagnosticReporter.ReportReadOnly(call.Syntax.SourceLocation, name,
				hidden.Max(static method => method.Function.Visibility)));
		
		return place;
	}
	
	private IResolvedExpressionNode ResolveIndexing(IndexerExpressionNode node, IResolvedExpressionNode target)
	{
		target = AsPlace(target);
		if (!IsInvalid(target) && target.Type is UntypedType)
			target = MaterializeAsDefault(target);
		
		if (IsInvalid(target))
			return RejectIndexing(node, target, new ResolvedInvalidExpressionNode(node, CurrentTargetType));
		
		return target.Type switch
		{
			ArrayType { ElementType: var elementType } => ResolveBuiltInIndexing(node, target, elementType),
			StringType => ResolveBuiltInIndexing(node, target, NativeSymbols.UInt8),
			PointerType { BaseType: var baseType } pointer when baseType != NativeSymbols.Void &&
			                                                    baseType is not DynType =>
				ResolvePointerIndexing(node, target, pointer),
			var type when GetOperators(type, TokenType.OpOpenBracket)
				.Where(static method => method.HasReceiver)
				.ToList() is { Count: > 0 } declared => ResolveDeclaredIndexing(node, target, declared),
			_ => RejectIndexing(node, target,
				Error(node, $"Cannot index into type '{target.Type.Name}'", CurrentTargetType, target.Syntax))
		};
	}
	
	private ResolvedInvalidExpressionNode RejectIndexing(IndexerExpressionNode node, IResolvedExpressionNode target,
		ResolvedInvalidExpressionNode error)
	{
		var parts = new List<IResolvedExpressionNode> { target };
		foreach (var argument in node.Arguments)
		{
			if (argument is not TypeExpressionNode && CurrentResolutionContext.FindNamed(argument) is not TypeSymbol)
				parts.Add(VisitNode(argument));
		}
		
		return error.With([..parts]);
	}
	
	private IResolvedExpressionNode ResolveBuiltInIndexing(IndexerExpressionNode node, IResolvedExpressionNode target,
		TypeSymbol elementType)
	{
		if (node.Arguments.Length != 1)
			return RejectIndexing(node, target, Error(node, DescribeIndexCount(target.Type, 1), elementType));
		
		var index = VisitNode(node.Arguments[0], NativeSymbols.UIntSize);
		var place = new ResolvedIndexerExpressionNode(elementType, target, index, node);
		if (FindElement(target) is not { } element)
			return place;
		
		if (target is ResolvedArrayExpressionNode)
			return Substitute(element);
		
		survey!.Bind(place, element);
		return place;
	}
	
	private IResolvedExpressionNode ResolvePointerIndexing(IndexerExpressionNode node, IResolvedExpressionNode target,
		PointerType pointer)
	{
		if (node.Arguments.Length != 1)
			return RejectIndexing(node, target, Error(node, DescribeIndexCount(pointer, 1), pointer.BaseType));
		
		var index = VisitNode(node.Arguments[0], null);
		var offsetType = index.Type is IntegerType { IsSigned: false } ? NativeSymbols.UIntSize : NativeSymbols.IntSize;
		index = CoerceToType(index, offsetType);
		if (IsInvalid(index))
			return new ResolvedInvalidExpressionNode(node, CurrentTargetType);
		
		var offset = new PointerOffsetImpl(TokenType.OpPlus, pointer, offsetType);
		var address = new ResolvedBinaryOpExpressionNode(target, index, offset, node);
		return ReadPointee(target,
			new ResolvedUnaryOpExpressionNode(address, new NativeImpl(TokenType.OpStar, pointer.BaseType), node));
	}
	
	private IResolvedExpressionNode ResolveDeclaredIndexing(IndexerExpressionNode node, IResolvedExpressionNode target,
		List<MethodSymbol> declared)
	{
		var type = target.Type;
		if ((FindIndexer(type, ParameterMode.Value) ?? FindIndexer(type, ParameterMode.Mut)) is not { } indexer)
			return RejectIndexing(node, target, Error(node, ReportHiddenMember(node.SourceLocation, "[]",
				declared.Select(static method => method.Function)), CurrentTargetType));
		
		if (IsAmbiguousOperator(type, indexer))
			return RejectIndexing(node, target, Error(node, DescribeAmbiguousOperator("[]", type), CurrentTargetType));
		
		var info = GetFunctionInfo(indexer, type);
		var parameterTypes = info.Signature.ParameterTypes;
		if (node.Arguments.Length != parameterTypes.Length - 1)
			return RejectIndexing(node, target, Error(node, DescribeIndexCount(type, parameterTypes.Length - 1),
				CurrentTargetType));
		
		if (!GetOpenTypeParameters(info).IsEmpty)
		{
			var checkpoint = OpenCheckpoint();
			var trial = node.Arguments.Select(argument => VisitNode(argument, null)).ToList();
			if (AnyInvalid([..trial]))
			{
				Commit(checkpoint);
				return new ResolvedInvalidExpressionNode(node, CurrentTargetType);
			}
			
			Rollback(checkpoint);
			var failures = new List<Diagnostic>();
			if (Specialize(new ReceiverCallable(info, info.Signature.ReturnType), "[]", trial, null,
				    node.SourceLocation, failures) is not ReceiverCallable specialized)
			{
				Diagnostics.AddRange(failures);
				return new ResolvedInvalidExpressionNode(node, CurrentTargetType);
			}
			
			info = specialized.Info;
			parameterTypes = info.Signature.ParameterTypes;
		}
		
		var indices = node.Arguments.Select((argument, i) => VisitNode(argument, parameterTypes[i + 1])).ToList();
		if (AnyInvalid([..indices]))
			return new ResolvedInvalidExpressionNode(node, CurrentTargetType);
		
		TrackFunctionUse(info, node);
		return AsPlace(new ResolvedFunctionCallExpressionNode(info,
				[CreateReceiver(target, info, PlaceOperator.Indexer), ..indices], node)
			{ PlaceOperator = PlaceOperator.Indexer });
	}
	
	private static string DescribeIndexCount(TypeSymbol type, int count) => count == 1
		? $"Indexing '{type.Name}' takes one argument"
		: $"Indexing '{type.Name}' takes {count} arguments";
}