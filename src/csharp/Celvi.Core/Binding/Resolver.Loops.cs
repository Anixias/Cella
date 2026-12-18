using System.Numerics;
using Celvi.Core.Binding.Constants;
using Celvi.Core.Binding.Nodes;
using Celvi.Core.Binding.Operations;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;
using Celvi.Diagnostics;

namespace Celvi.Core.Binding;

public sealed partial class Resolver
{
	private readonly OrderedDictionary<Token, bool> _loopBindings = [];
	
	public IEnumerable<(Token Name, bool IsType)> LoopBindings =>
		_loopBindings.Select(static binding => (binding.Key, binding.Value));
	
	private sealed record ForHeader
	(
		LocalVariableSymbol? Binding,
		Func<IResolvedStatementNode, LabelSymbol?, LocalVariableSymbol?, IResolvedStatementNode> Build
	)
	{
		public MetadataLoop? Loop { get; init; }
		public TypeParameterSymbol? ScopedType { get; init; }
	}
	
	private ForHeader ResolveRange(ForStatementNode node, IExpressionNode endNode)
	{
		List<IResolvedExpressionNode> bounds = [AsPlace(VisitNode(node.Source)), AsPlace(VisitNode(endNode))];
		if (node.BindingMode is { } mode)
			Diagnostics.Add(new(DiagnosticSeverity.Error, mode.SourceLocation,
				$"Cannot iterate over ranges with '{mode.Text}'"));
		
		var open = settledTypes is null && survey is not null && bounds.All(IsOpenValue)
			? DeclareOpen(new(node, node.Binding, node.Source, CurrentResolutionContext) { IsCounter = true }, bounds)
			: null;
		
		var type = settledTypes?.GetValueOrDefault(node).Type ??
		           (AnyInvalid(bounds[0], bounds[1]) ? NativeSymbols.Invalid : FindBoundType(bounds));
		
		if (type is not (InvalidType or IntegerStorageType))
		{
			bounds = [..bounds.Select(MaterializeAsDefault)];
			var (source, range) = node.Source.SourceLocation;
			Diagnostics.Add(new(DiagnosticSeverity.Error, new(source, range.Join(endNode.SourceLocation.Range)),
				type is null
					? $"Cannot combine '{bounds[0].Type.Name}' and '{bounds[1].Type.Name}' range bounds"
					: $"Cannot use '{type.Name}' as a range bound"));
			
			type = NativeSymbols.Invalid;
		}
		
		var binding = CreateLoopBinding(node.Binding, type, false, false);
		if (open is not null && binding is not null)
			survey!.Bind(binding, open);
		
		if (type is InvalidType)
			return InvalidHeader(node, binding);
		
		var counter = binding ?? new LocalVariableSymbol(HiddenName(node.Binding, "counter"), type, false)
			{ IsSynthesized = true };
		
		var start = CoerceToType(bounds[0], type);
		var end = CoerceToType(bounds[1], type);
		var isInclusive = node.RangeOperator?.Type == TokenType.OpDotDotEqual;
		return new(binding, (body, label, position) =>
			new ResolvedRangeForStatementNode(counter, start, end, isInclusive, null, null, body, label, node)
				{ Index = position });
	}
	
	private LocalVariableSymbol? ResolveLoopIndex(ForIndexNode node, MetadataLoop? loop)
	{
		var name = node.Name;
		RejectBuiltInName(name);
		if (name.IsDiscard)
		{
			Diagnostics.Add(new(DiagnosticSeverity.Error, name.SourceLocation, "Cannot use '_' as the index"));
			return null;
		}
		
		var start = new LiteralExpressionNode(new Token(TokenType.IntegerLiteral, name.SourceLocation, "0"));
		var open = settledTypes is null && survey is not null
			? DeclareOpen(new(node, name, start, CurrentResolutionContext) { IsCounter = true }, [])
			: null;
		
		var type = settledTypes?.GetValueOrDefault(node).Type ?? MaterializeAsDefault(VisitNode(start)).Type;
		var index = new LocalVariableSymbol(name, type, false)
		{
			IsLoopBinding = true,
			IsConstant = loop is not null,
			ConstantValue = loop is null
				? null
				: new ParametricConstant(new ResolvedMetadataExpressionNode(MetadataKind.ItemIndex, type,
					new VarExpressionNode(name)) { Loop = loop })
		};
		
		if (open is not null)
			survey!.Bind(index, open);
		
		return index;
	}
	
	private TypeSymbol? FindBoundType(List<IResolvedExpressionNode> bounds)
	{
		if (bounds.All(static bound => bound.Type is UntypedType))
			return UnifyTypes(bounds);
		
		if (bounds.All(static bound => bound.Type == NativeSymbols.Char))
			return NativeSymbols.Char;
		
		var trial = OpenCheckpoint();
		var sums = ResolveCallable(_operatorRegistry.GetBinaryCandidates(TokenType.OpPlus), [..bounds],
			MaterializationMode.Overload);
		
		Rollback(trial);
		return sums is { HasResult: true, IsAmbiguous: false } &&
		       sums[0].Callable.ParameterTypes is [var left, var right] && left == right
			? left
			: null;
	}
	
	private ForHeader ResolveIteration(ForStatementNode node)
	{
		var outerTarget = placeTarget;
		if (node.BindingMode is not null)
			placeTarget = node.Source;
		
		var source = VisitNode(node.Source);
		placeTarget = outerTarget;
		if (ResolveFieldLoop(node, source) is { } fieldLoop)
			return fieldLoop;
		
		if (!IsInvalid(source) && source.Type is UntypedType)
			source = MaterializeAsDefault(source);
		
		source = AsPlace(source);
		if (IsInvalid(source))
			return InvalidHeader(node, CreateLoopBinding(node.Binding, NativeSymbols.Invalid, false, false));
		
		if (source.Type is NeverType)
			return new(CreateLoopBinding(node.Binding, NativeSymbols.Never, false, false),
				(_, _, _) => new ResolvedExpressionStatementNode(source, node));
		
		var bindsPointer = node.BindingMode is not null;
		if (source.Type is PointerType { BaseType: var pointee } pointer && pointee != NativeSymbols.Void)
		{
			if (pointee is not ArrayType && FindLoopOperators(pointee, TokenType.KeywordIn).Count == 0 &&
			    FindLoopOperators(pointee, TokenType.KeywordFor).Count > 0)
				return ResolveCursor(node, new LocalVariableSymbol(HiddenName(node.Binding, "cursor"), pointer, false)
				{
					IsSynthesized = true,
					IsAlias = true,
					IsMutBinding = !pointer.IsReadOnly
				}, source, bindsPointer);
			
			source = new ResolvedUnaryOpExpressionNode(source, new NativeImpl(TokenType.OpStar, pointee), node.Source);
		}
		
		var type = source.Type;
		if (type is ArrayType array)
			return ResolveArrayIteration(node, source, array, bindsPointer);
		
		var collection = FindLoopOperators(type, TokenType.KeywordIn);
		if (collection.Count > 0)
			return ResolveCollection(node, source, collection, bindsPointer);
		
		if (FindLoopOperators(type, TokenType.KeywordFor) is not [_, ..])
			return RejectIteration(node, $"Cannot iterate over '{type.Name}'", node.Source.SourceLocation);
		
		return TypePool.FindValueDyn(type) is { } dyn
			? RejectIteration(node, $"Cannot use '{dyn.Name}' by value", node.Source.SourceLocation)
			: ResolveCursor(node,
				new LocalVariableSymbol(HiddenName(node.Binding, "cursor"), type, true)
					{ IsSynthesized = true }, source, bindsPointer);
	}
	
	private bool IsWritableSource(IResolvedExpressionNode source) => IsAddressable(source) && IsWritablePlace(source);
	
	private IResolvedExpressionNode? ResolveArrayBuild(CallExpressionNode node, ArrayType array, IExpressionNode maker)
	{
		var function = _typePool.GetFunctionType(false, [NativeSymbols.UIntSize], array.ElementType);
		
		IResolvedExpressionNode value;
		if (maker is LambdaExpressionNode lambda)
			value = ResolveLambda(lambda, function);
		else
		{
			var trial = OpenCheckpoint();
			value = VisitNode(maker, null);
			if (value.Type is not (FunctionType or FunctionGroupType or ClosureType))
			{
				Rollback(trial);
				return null;
			}
			
			Commit(trial);
		}
		
		var make = value.Type is ClosureType && _typePool.IsCallableAs(value.Type, function)
			? ResolveCallTarget(value)
			: CoerceToType(value, function);
		
		if (IsInvalid(make))
			return new ResolvedInvalidExpressionNode(node, array);
		
		var length = array.LengthParameter is { } parameter
			? ConvertLength(new ResolvedValueParameterExpressionNode(parameter, node))
			: MaterializeLiteral(node, NativeSymbols.UIntSize, array.Length);
		
		return new ResolvedArrayBuildExpressionNode(array, make, length, function, node);
	}
	
	private ForHeader ResolveArrayIteration(ForStatementNode node, IResolvedExpressionNode source, ArrayType array,
		bool bindsPointer)
	{
		var elementType = array.ElementType;
		if (!bindsPointer && !node.Binding.IsDiscard && !_typePool.IsCopy(elementType) &&
		    (!IsStored(source) || IsOwnedOutright(source)))
			return ResolveOwnedArrayIteration(node, source, array);
		
		if (bindsPointer && !IsAddressable(source))
		{
			if (!IsTemporary(source))
				return RejectIteration(node, $"Cannot take the address of {TypeChecker.DescribeUnstored(source)}",
					node.Source.SourceLocation);
			
			source = new ResolvedTemporaryExpressionNode(source, source.Syntax);
		}
		
		var isMut = bindsPointer && IsWritableSource(source);
		var syntax = node.Source;
		var pointer = _typePool.GetPointerType(array);
		var sourceSymbol = new LocalVariableSymbol(HiddenName(node.Binding, "source"), pointer, false)
		{
			IsSynthesized = true,
			IsAlias = true,
			IsMutBinding = isMut
		};
		
		IResolvedExpressionNode sourceValue = isMut
			? new ResolvedMutArgumentExpressionNode(MakeWritable(source), pointer, syntax)
			: source;
		
		var index = new LocalVariableSymbol(HiddenName(node.Binding, "index"), NativeSymbols.UIntSize, false)
			{ IsSynthesized = true };
		
		var start = MaterializeLiteral(syntax, NativeSymbols.UIntSize, BigInteger.Zero);
		var end = array.LengthParameter is { } length
			? ConvertLength(new ResolvedValueParameterExpressionNode(length, syntax))
			: MaterializeLiteral(syntax, NativeSymbols.UIntSize, array.Length);
		
		if (!bindsPointer && !node.Binding.IsDiscard && !_typePool.IsCopy(elementType))
			Diagnostics.Add(new(DiagnosticSeverity.Error, node.Binding.SourceLocation,
				$"Cannot copy '{elementType.Name}'"));
		
		var binding = CreateLoopBinding(node.Binding, elementType, bindsPointer, isMut);
		if (binding is not null && FindElement(source) is { } open)
		{
			if (bindsPointer)
				survey!.Bind(binding, new OpenAddress(open, !isMut));
			else
				survey!.Bind(binding, open);
		}
		
		var element = binding is null
			? null
			: new ResolvedLoopVariable(binding, new ResolvedIndexerExpressionNode(elementType,
				Dereference(sourceSymbol, syntax), new ResolvedVarExpressionNode(index, index.Type, syntax), syntax));
		
		return new(binding, (body, label, position) => new ResolvedRangeForStatementNode(index, start, end, false,
			new(sourceSymbol, sourceValue), element, body, label, node) { Index = position });
	}
	
	private ForHeader ResolveOwnedArrayIteration(ForStatementNode node, IResolvedExpressionNode source,
		ArrayType array)
	{
		var syntax = node.Source;
		var sourceSymbol = new LocalVariableSymbol(HiddenName(node.Binding, "source"), array, false)
		{
			IsSynthesized = true
		};
		
		IResolvedExpressionNode sourceValue =
			IsPlaceSyntax(syntax) ? new ResolvedOwnExpressionNode(source, syntax) : source;
		
		var index = new LocalVariableSymbol(HiddenName(node.Binding, "index"), NativeSymbols.UIntSize, false)
			{ IsSynthesized = true };
		
		var start = MaterializeLiteral(syntax, NativeSymbols.UIntSize, BigInteger.Zero);
		var end = array.LengthParameter is { } length
			? ConvertLength(new ResolvedValueParameterExpressionNode(length, syntax))
			: MaterializeLiteral(syntax, NativeSymbols.UIntSize, array.Length);
		
		var binding = CreateLoopBinding(node.Binding, array.ElementType, false, false);
		var element = binding is null
			? null
			: new ResolvedLoopVariable(binding, new ResolvedOwnExpressionNode(new ResolvedIndexerExpressionNode(
				array.ElementType, new ResolvedVarExpressionNode(sourceSymbol, array, syntax),
				new ResolvedVarExpressionNode(index, index.Type, syntax), syntax), syntax));
		
		return new(binding, (body, label, position) => new ResolvedRangeForStatementNode(index, start, end, false,
			new(sourceSymbol, sourceValue), element, body, label, node) { Index = position });
	}
	
	private IResolvedExpressionNode ConvertLength(IResolvedExpressionNode length) =>
		length.Type == NativeSymbols.UIntSize || IsInvalid(length)
			? length
			: new ResolvedConversionExpressionNode(length,
				_conversionTable.FindExplicit(length.Type, NativeSymbols.UIntSize)!, length.Syntax);
	
	private ForHeader ResolveCollection(ForStatementNode node, IResolvedExpressionNode source,
		List<MethodSymbol> operators, bool bindsPointer)
	{
		var type = source.Type;
		var location = node.Source.SourceLocation;
		var accessible = operators.Where(method => CanAccess(type, method.Function)).ToList();
		if (accessible.Count == 0)
			return RejectIteration(node, ReportHiddenMember(location, "in", operators.Select(static m => m.Function)));
		
		List<ParameterMode> modes = [ParameterMode.Imm];
		if (IsWritableSource(source))
			modes.Insert(bindsPointer ? 0 : 1, ParameterMode.Mut);
		
		var movesElements = (!IsStored(source) || IsOwnedOutright(source)) &&
		                    modes.Any(mode => FindCollectionElement(type, accessible, mode) is { } element &&
		                                      !_typePool.IsCopy(element));
		
		if (!bindsPointer)
			modes.Insert(movesElements ? 0 : modes.Count, ParameterMode.Value);
		
		foreach (var mode in modes)
		{
			var matching = accessible.Where(method => ReceiverMode(method, type) == mode).ToList();
			if (matching.Count > 1)
				return RejectIteration(node, DescribeAmbiguousOperator("in", type), location);
			
			if (matching is not [var method])
				continue;
			
			var call = CallOperator(source, method, node.Source);
			return ResolveCursor(node,
				new LocalVariableSymbol(HiddenName(node.Binding, "cursor"), call.Type, true)
					{ IsSynthesized = true }, call, bindsPointer);
		}
		
		return RejectIteration(node, $"Cannot iterate over '{type.Name}'", location);
	}
	
	private TypeSymbol? FindCollectionElement(TypeSymbol type, List<MethodSymbol> operators, ParameterMode mode)
	{
		if (operators.FirstOrDefault(method => ReceiverMode(method, type) == mode) is not { } method)
			return null;
		
		var cursor = GetFunctionInfo(method, type).Signature.ReturnType;
		if (FindLoopOperators(cursor, TokenType.KeywordFor) is [var step] && FindCursorItem(cursor, step) is { } item)
			return item;
		
		return FindDereference(cursor, ParameterMode.Imm) is { } dereference
			? GetFunctionInfo(dereference, cursor).Signature.ReturnType switch
			{
				PointerType pointer => pointer.BaseType,
				var result => result
			}
			: null;
	}
	
	private ForHeader ResolveCursor(ForStatementNode node, LocalVariableSymbol cursor,
		IResolvedExpressionNode cursorValue, bool bindsPointer)
	{
		var syntax = node.Source;
		var type = cursor.Type is PointerType { BaseType: var target } && cursor.IsAlias ? target : cursor.Type;
		var steps = FindLoopOperators(type, TokenType.KeywordFor);
		if (steps.FirstOrDefault(method => CanAccess(type, method.Function)) is not { } step)
			return steps.Count > 0
				? RejectIteration(node, ReportHiddenMember(syntax.SourceLocation, "for",
					steps.Select(static method => method.Function)))
				: RejectIteration(node, $"'{type.Name}' has no 'for' operator", syntax.SourceLocation);
		
		if (steps.Count(other => CanAccess(type, other.Function)) > 1)
			return RejectIteration(node, DescribeAmbiguousOperator("for", type), syntax.SourceLocation);
		
		if (FindCursorItem(type, step) is { } itemType)
			return ResolveFilledCursor(node, cursor, cursorValue, ReadCursor(), step, itemType, bindsPointer);
		
		var stepCall = CallOperator(ReadCursor(), step, syntax);
		if (node.Binding.IsDiscard)
			return new(null, (body, label, position) =>
				new ResolvedCursorForStatementNode(new(cursor, cursorValue), stepCall, null, body, label, node)
					{ Index = position });
		
		var dereference = bindsPointer
			? FindDereference(type, ParameterMode.Mut) ?? FindDereference(type, ParameterMode.Imm)
			: FindDereference(type, ParameterMode.Imm) ?? FindDereference(type, ParameterMode.Value) ??
			FindDereference(type, ParameterMode.Mut);
		
		if (dereference is null)
		{
			var location = node.Binding.SourceLocation;
			var hidden = FindLoopOperators(type, TokenType.OpStar);
			return hidden.Count > 0
				? RejectIteration(node, ReportHiddenMember(location, "*", hidden.Select(static m => m.Function)))
				: RejectIteration(node, $"'{type.Name}' has no '*' operator", location);
		}
		
		if (IsAmbiguousOperator(type, dereference))
			return RejectIteration(node, DescribeAmbiguousOperator("*", type), node.Binding.SourceLocation);
		
		var result = GetFunctionInfo(dereference, type).Signature.ReturnType;
		var element = AsPlace(CallOperator(ReadCursor(), dereference, syntax, PlaceOperator.Dereference));
		if (!bindsPointer && !_typePool.IsCopy(element.Type))
			Diagnostics.Add(new(DiagnosticSeverity.Error, node.Binding.SourceLocation,
				$"Cannot copy '{element.Type.Name}'"));
		
		var binding = CreateLoopBinding(node.Binding, element.Type, bindsPointer,
			result is PointerType { IsReadOnly: false })!;
		
		return new(binding, (body, label, position) => new ResolvedCursorForStatementNode(new(cursor, cursorValue),
			stepCall, new(binding, element), body, label, node) { Index = position });
		
		IResolvedExpressionNode ReadCursor() => cursor.IsAlias
			? Dereference(cursor, syntax)
			: new ResolvedVarExpressionNode(cursor, cursor.Type, syntax);
	}
	
	private ForHeader ResolveFilledCursor(ForStatementNode node, LocalVariableSymbol cursor,
		IResolvedExpressionNode cursorValue, IResolvedExpressionNode readCursor, MethodSymbol step, TypeSymbol itemType,
		bool bindsPointer)
	{
		var syntax = node.Source;
		var slot = new LocalVariableSymbol(HiddenName(node.Binding, "item"), itemType, true)
		{
			IsSynthesized = true,
			IsFilledInPlace = true
		};
		
		var slotValue = new ResolvedVarExpressionNode(slot, itemType, syntax);
		var address = new ResolvedUnaryOpExpressionNode(slotValue,
			new NativeImpl(TokenType.OpAt, _typePool.GetPointerType(itemType)), syntax);
		
		var info = GetFunctionInfo(step, readCursor.Type);
		
		TrackFunctionUse(info, syntax);
		var stepCall = new ResolvedFunctionCallExpressionNode(info, [CreateReceiver(readCursor, info), address],
			syntax);
		
		var binding = CreateLoopBinding(node.Binding, itemType, bindsPointer, false);
		var element = binding is null
			? null
			: new ResolvedLoopVariable(binding,
				bindsPointer ? slotValue : new ResolvedOwnExpressionNode(slotValue, syntax));
		
		return new(binding, (body, label, position) => new ResolvedCursorForStatementNode(new(cursor, cursorValue),
			stepCall, element, body, label, node)
		{
			Index = position,
			Item = new(slot, new ResolvedUndefExpressionNode(itemType, syntax))
		});
	}
	
	private TypeSymbol? FindCursorItem(TypeSymbol cursor, MethodSymbol step) =>
		GetFunctionInfo(step, cursor).Signature.ParameterTypes is [_, PointerType { BaseType: var item }] ? item : null;
	
	private List<MethodSymbol> FindLoopOperators(TypeSymbol type, TokenType op) =>
		[..GetOperators(type, op).Where(static method => method.HasReceiver)];
	
	private ForHeader RejectIteration(ForStatementNode node, string message, SourceLocation location) =>
		RejectIteration(node, new Diagnostic(DiagnosticSeverity.Error, location, message));
	
	private ForHeader RejectIteration(ForStatementNode node, Diagnostic diagnostic)
	{
		Diagnostics.Add(diagnostic);
		return InvalidHeader(node, CreateLoopBinding(node.Binding, NativeSymbols.Invalid, false, false));
	}
	
	private static ForHeader InvalidHeader(ForStatementNode node, LocalVariableSymbol? binding) =>
		new(binding, (body, _, position) => new ResolvedInvalidStatementNode(node)
		{
			Parts =
			[
				body,
				..new[] { binding, position }.OfType<LocalVariableSymbol>().Select(symbol =>
					new ResolvedLoopVariable(symbol, new ResolvedInvalidExpressionNode(node.Source)))
			]
		});
	
	private LocalVariableSymbol? CreateLoopBinding(Token token, TypeSymbol type, bool isPointer, bool isWritable) =>
		token.IsDiscard
			? null
			: new(token, isPointer ? _typePool.GetPointerType(type, !isWritable) : type, false)
			{
				IsLoopBinding = true,
				IsPointerBinding = isPointer,
				IsMutBinding = isPointer && isWritable
			};
	
	private static Token HiddenName(Token binding, string name) =>
		new(TokenType.Identifier, binding.SourceLocation, $".{name}");
	
	private static ResolvedUnaryOpExpressionNode Dereference(LocalVariableSymbol pointer, IExpressionNode syntax) =>
		new(new ResolvedVarExpressionNode(pointer, pointer.Type, syntax),
			new NativeImpl(TokenType.OpStar, ((PointerType)pointer.Type).BaseType), syntax);
}