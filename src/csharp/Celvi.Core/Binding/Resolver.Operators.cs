using System.Collections.Immutable;
using Celvi.Core.Binding.Conversions;
using Celvi.Core.Binding.Nodes;
using Celvi.Core.Binding.Operations;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;
using Celvi.Diagnostics;

namespace Celvi.Core.Binding;

public sealed partial class Resolver
{
	public IResolvedExpressionNode Visit(UnaryOpExpressionNode node)
	{
		var op = node.Op;
		var isLiteral = node.Operand is LiteralExpressionNode;
		if (isLiteral)
			_unaryOpJobs.Push(new(op.Type));
		
		var outerTarget = placeTarget;
		if (op.Type == TokenType.OpAt)
			placeTarget = node.Operand;
		
		var operand = VisitExpected(node.Operand, settledTypes?.GetValueOrDefault(node) ?? default);
		placeTarget = outerTarget;
		var consumed = isLiteral && _unaryOpJobs.Pop().Consumed;
		
		if (consumed)
			return operand is ResolvedLiteralExpressionNode literal
				? new ResolvedLiteralExpressionNode(literal.Type, literal.Value, node)
				: operand;
		
		if (IsInvalid(operand) && (op.Type != TokenType.OpAt || !IsUndecided(node.Operand, operand)))
			return new ResolvedInvalidExpressionNode(node, CurrentTargetType);
		
		if (operand.Type is NeverType && op.Type != TokenType.OpAt)
			return operand;
		
		operand = AsPlace(operand);
		switch (op.Type)
		{
			// Special unary operators that aren't stored in the registry
			case TokenType.OpAt:
				return ResolveAddressOf(operand, node);
			
			case TokenType.OpStar:
				return ResolveDereference(op.Type, operand, node);
			
			default:
			{
				if (op.Type is TokenType.OpMinus or TokenType.OpTilde &&
				    operand.Type is UntypedIntegerType { IsUnsigned: true })
					operand = MaterializeAsDefault(operand);
				
				if (FoldLiteral(node, operand) is { } folded)
					return folded;
				
				if (ResolveDeclaredUnary(node, operand) is { } declared)
					return declared;
				
				if (op.Type == TokenType.OpMinus && operand.Type is IntegerType { IsSigned: false })
				{
					var negation = new Diagnostic(DiagnosticSeverity.Error, node.SourceLocation,
						$"Operator '-' cannot be applied to '{operand.Type.Name}'")
					{
						Hints = [$"'{operand.Type.Name}' can't represent negative values"]
					};
					
					return Error(node, negation, CurrentTargetType);
				}
				
				var candidates = _operatorRegistry.GetUnaryCandidates(op.Type);
				var operandArray = new[] { operand };
				var resolutionSet = ResolveCallable(candidates, operandArray, MaterializationMode.Overload);
				
				if (resolutionSet.IsAmbiguous)
					return Error(node, $"Operation '{op.Text}' on '{operand.Type.Name}' is ambiguous",
						CurrentTargetType);
				
				if (!resolutionSet.HasResult)
					return Error(node, $"Operator '{op.Text}' cannot be applied to '{operand.Type.Name}'",
						CurrentTargetType);
				
				var resolution = resolutionSet[0];
				var resolvedOperand = ApplyArgumentResolution(operandArray, resolution);
				var operation = (OperationImpl)resolution.Callable;
				var result = new ResolvedUnaryOpExpressionNode(resolvedOperand[0], operation, node);
				
				return ApplyResultResolution(result, resolution);
			}
		}
	}
	
	private IResolvedExpressionNode ResolveDereference(TokenType opType, IResolvedExpressionNode operand,
		IExpressionNode node) => operand.Type switch
	{
		PointerType { BaseType: { } baseType } => baseType == NativeSymbols.Void
			? Error(node, "Cannot dereference untyped pointers", CurrentTargetType)
			: ReadPointee(operand, new ResolvedUnaryOpExpressionNode(operand, new NativeImpl(opType, baseType), node)),
		var type when (FindDereference(type, ParameterMode.Value) ?? FindDereference(type, ParameterMode.Mut)) is
			{ } dereference => IsAmbiguousOperator(type, dereference)
				? Error(node, DescribeAmbiguousOperator("*", type), CurrentTargetType)
				: AsPlace(CallOperator(operand, dereference, node, PlaceOperator.Dereference)),
		var type when GetOperators(type, TokenType.OpStar).Where(static method => method.HasReceiver).ToList() is
			{ Count: > 0 } hidden => Error(node, ReportHiddenMember(node.SourceLocation, "*",
			hidden.Select(static method => method.Function)), CurrentTargetType),
		_ => Error(node, $"Cannot dereference type '{operand.Type.Name}'", CurrentTargetType)
	};
	
	private IResolvedExpressionNode ResolveAddressOf(IResolvedExpressionNode operand, UnaryOpExpressionNode node)
	{
		if (HasAddress(operand))
			return TakeAddress(operand, node);
		
		if (!IsTemporary(operand))
			return Error(node.Operand, $"Cannot take the address of {TypeChecker.DescribeUnstored(operand)}",
				CurrentTargetType);
		
		var open = FindOpenPlace(operand) ??
		           DeclareIfOpen(node, new(node.Op.Type, node.Operand.SourceLocation), node.Operand, operand);
		
		operand = MaterializeAsDefault(operand);
		if (open is null && IsInvalid(operand))
			return new ResolvedInvalidExpressionNode(node, CurrentTargetType);
		
		var temporary = new ResolvedTemporaryExpressionNode(operand, node.Operand);
		if (open is not null)
			survey!.Bind(temporary, open);
		
		return TakeAddress(temporary, node);
	}
	
	private bool HasAddress(IResolvedExpressionNode place) =>
		IsAddressable(place) && !TypeChecker.IsConstantPlace(place);
	
	private static bool IsTemporary(IResolvedExpressionNode value) =>
		value.Type is not (NeverType or DynType) && !ReadsPlace(value);
	
	private static bool ReadsPlace(IResolvedExpressionNode value) => value switch
	{
		ResolvedPropertyExpressionNode or ResolvedPropertyAssignmentExpressionNode => true,
		ResolvedFunctionCallExpressionNode call => call.PlaceOperator is not null || TypeChecker.IsGetterCall(call),
		ResolvedAccessExpressionNode access => access.Member is not FieldSymbol || ReadsPlace(access.Target),
		ResolvedIndexerExpressionNode indexer => ReadsPlace(indexer.Target),
		ResolvedAssignmentExpressionNode assignment => ReadsPlace(assignment.Left),
		_ => false
	};
	
	private ResolvedUnaryOpExpressionNode TakeAddress(IResolvedExpressionNode place, IExpressionNode syntax)
	{
		if (!HasAddress(place))
			place = new ResolvedTemporaryExpressionNode(MaterializeAsDefault(place), place.Syntax);
		
		var isWritable = IsWritablePlace(place);
		if (isWritable)
			place = MakeWritable(place);
		
		var type = _typePool.GetPointerType(place.Type, !isWritable);
		return new ResolvedUnaryOpExpressionNode(place, new NativeImpl(TokenType.OpAt, type), syntax);
	}
	
	private bool IsWritablePlace(IResolvedExpressionNode place) => place switch
	{
		ResolvedVarExpressionNode { Symbol: var variable } => IsWritable(variable),
		ResolvedGlobalExpressionNode { Symbol: var global } => global.IsMutable &&
		                                                       (global.ContainingType is not { } owner ||
		                                                        CanAccess(owner, global.WriteVisibility)),
		ResolvedAccessExpressionNode { Member: LoopFieldSymbol { IsWritable: false } } => false,
		ResolvedAccessExpressionNode { Member: FieldSymbol field, Target: var target } =>
			CanAccess(target.Type is PointerType pointer ? pointer.BaseType : target.Type, field.WriteVisibility) &&
			(target.Type is PointerType through ? !through.IsReadOnly : IsWritablePlace(target)),
		ResolvedIndexerExpressionNode { Target: { Type: ArrayType } target } => IsWritablePlace(target),
		ResolvedIndexerExpressionNode { Target.Type: PointerType pointer } => !pointer.IsReadOnly,
		ResolvedIndexerExpressionNode { Target.Type: StringType } => false,
		ResolvedUnaryOpExpressionNode
		{
			Operation.Op: TokenType.OpStar,
			Operand: ResolvedFunctionCallExpressionNode { Type: PointerType { IsReadOnly: false } }
		} => true,
		ResolvedUnaryOpExpressionNode
			{
				Operation.Op: TokenType.OpStar, Operand: ResolvedFunctionCallExpressionNode call
			}
			when FindReader(call) is { } reader => CanWriteThrough(call, reader),
		ResolvedFunctionCallExpressionNode call when FindReader(call) is { } reader =>
			CanWriteThrough(call, reader),
		ResolvedUnaryOpExpressionNode
		{
			Operation.Op: TokenType.OpStar,
			Operand: ResolvedVarExpressionNode { Symbol: LocalVariableSymbol { IsAlias: true } binding }
		} => binding.IsMutBinding,
		ResolvedAssignmentExpressionNode assignment => IsWritablePlace(assignment.Left),
		ResolvedTemporaryExpressionNode => false,
		ResolvedUnaryOpExpressionNode { Operation.Op: TokenType.OpStar, Operand.Type: var pointer } =>
			pointer is PointerType { IsReadOnly: false },
		_ => true
	};
	
	private bool IsAddressable(IResolvedExpressionNode place) => place switch
	{
		ResolvedVarExpressionNode or ResolvedGlobalExpressionNode or ResolvedTemporaryExpressionNode => true,
		ResolvedAccessExpressionNode { Member: FieldSymbol } e => e.Target.Type is PointerType ||
		                                                          IsAddressable(e.Target),
		ResolvedIndexerExpressionNode { Target.Type: StringType or PointerType } => true,
		ResolvedIndexerExpressionNode e => IsAddressable(e.Target),
		ResolvedUnaryOpExpressionNode
		{
			Operation.Op: TokenType.OpStar,
			Operand: ResolvedConversionExpressionNode
			{
				Source: ResolvedImplicitAddressExpressionNode { Place: var erased }
			}
		} => IsAddressable(erased),
		ResolvedUnaryOpExpressionNode { Operation.Op: TokenType.OpStar } => true,
		ResolvedFunctionCallExpressionNode call when FindReader(call) is { } reader =>
			FindPlaceOperator(call.Arguments[0].Type, reader.GetOperator(), ParameterMode.Mut) is not null &&
			IsAddressableReceiver(call),
		ResolvedAssignmentExpressionNode e => IsAddressable(e.Left),
		ResolvedConversionExpressionNode { Source.Type: FunctionType { Shared: { } shared } } e when
			e.Type == shared => IsAddressable(e.Source),
		_ => false
	};
	
	private bool IsAddressableReceiver(ResolvedFunctionCallExpressionNode call) => call.Arguments switch
	{
		[ResolvedMutArgumentExpressionNode argument, ..] => IsAddressable(argument.Place),
		[{ Type: PointerType }, ..] => true,
		[var receiver, ..] => IsAddressable(receiver),
		_ => false
	};
	
	private bool CanWriteThrough(ResolvedFunctionCallExpressionNode call, PlaceOperator reader) =>
		FindPlaceOperator(call.Arguments[0].Type, reader.GetOperator(), ParameterMode.Mut) is not null &&
		IsWritablePlace(call.Arguments[0]);
	
	private static bool IsAssignment(TokenType op) => op is TokenType.OpEqual or TokenType.OpPlusEqual
		or TokenType.OpMinusEqual or TokenType.OpStarEqual or TokenType.OpSlashEqual or TokenType.OpPercentEqual
		or TokenType.OpPlusPercentEqual or TokenType.OpMinusPercentEqual or TokenType.OpStarPercentEqual
		or TokenType.OpAmpersandEqual or TokenType.OpBarEqual or TokenType.OpHatEqual or TokenType.OpLessLessEqual
		or TokenType.OpGreaterGreaterEqual or TokenType.OpLessLessLessEqual or TokenType.OpGreaterGreaterGreaterEqual;
	
	public IResolvedExpressionNode Visit(BinaryOpExpressionNode node)
	{
		var op = node.Op;
		if (IsAssignment(op.Type))
		{
			if (TryVisitPropertyStore(node) is { } propertyStore)
				return propertyStore;
			
			var isOwnStore = node.Left is OwnExpressionNode;
			var outerTarget = storeTarget;
			storeTarget = node.Left is OwnExpressionNode target ? target.Value : node.Left;
			var left = VisitNode(storeTarget, null);
			storeTarget = outerTarget;
			if (FindStoredLocals(left) is [_, ..] stored)
				return RecordStore(node, stored);
			
			if (op.Type == TokenType.OpEqual && FindOpenAddress(left) is var (pointee, _))
				return RecordRepointing(node, pointee);
			
			if (left is ResolvedPropertyExpressionNode property)
				return ResolvePropertyAssignment(node, property, isOwnStore);
			
			if (left is ResolvedFunctionGroupExpressionNode)
			{
				VisitNode(node.Right, null);
				return Error(node, "Cannot reassign functions", CurrentTargetType, node.Left);
			}
			
			left = MakeWritable(left);
			if (left.Type is DynType dyn)
			{
				VisitNode(node.Right, null);
				return Error(node, $"Cannot use '{dyn.Name}' by value", CurrentTargetType, node.Left);
			}
			
			if (op.Type != TokenType.OpEqual)
				return ResolveCompoundAssignment(node, AsPlace(MaterializeAsDefault(left)), isOwnStore);
			
			var right = VisitNode(node.Right, left.Type);
			return new ResolvedAssignmentExpressionNode(left.Type, left, op, right, null, node, isOwnStore);
		}
		else
		{
			if (op.Type is TokenType.OpEqualEqual or TokenType.OpBangEqual &&
			    ResolveTestedType(node.Left) is { } first && ResolveTestedType(node.Right) is { } second)
				return CompareTypes(node, op, first, second);
			
			var candidates = _operatorRegistry.GetBinaryCandidates(op.Type);
			var isConjunction = op.Type == TokenType.OpAmpersandAmpersand;
			var isDisjunction = op.Type == TokenType.OpBarBar;
			IResolvedExpressionNode left, right;
			var leftTrial = OpenCheckpoint();
			left = AsPlace(VisitOperand(node.Left, candidates, 0));
			if (!isConjunction && left is ResolvedInvalidExpressionNode { NeedsTargetType: true })
			{
				Rollback(leftTrial);
				right = AsPlace(VisitOperand(node.Right, candidates, 1));
				left = AsPlace(VisitPeerOperand(node.Left, () => VisitOperand(node.Left, candidates, 0), right.Type));
			}
			else
			{
				Commit(leftTrial);
				right = isConjunction || isDisjunction
					? AsPlace(WithNarrowings(left, isConjunction,
						() => VisitInScope(node.Right, GetBindings(left, isConjunction))))
					: VisitRightOperand(node.Right, op, left);
			}
			
			if (isConjunction)
				ReportRepeatedBindings(GetTrueBindings(left).Concat(GetTrueBindings(right)));
			
			if (isDisjunction)
				ReportRepeatedBindings(GetBindings(left, false).Concat(GetBindings(right, false)));
			
			var result = ResolveBinaryOperation(node, op, left, right);
			return isConjunction && result is ResolvedInvalidExpressionNode invalid
				? invalid.With(bindings: [..GetTrueBindings(left), ..GetTrueBindings(right)])
				: result;
		}
	}
	
	private IResolvedExpressionNode? CompareDescriptions(IExpressionNode node, Token op,
		IResolvedExpressionNode left, IResolvedExpressionNode right)
	{
		if (op.Type is not (TokenType.OpEqualEqual or TokenType.OpBangEqual) ||
		    (left.Type, right.Type) is not ((TypeInfoType, TypeInfoType) or (ModuleInfoType, ModuleInfoType)))
			return null;
		
		if (left.Syntax is TypeOfExpressionNode || right.Syntax is TypeOfExpressionNode)
			return RejectTypeOfTest(node, left.Syntax is TypeOfExpressionNode ? left.Syntax : right.Syntax);
		
		return CompareTypes(node, op, Describe(left.Type), Describe(right.Type));
		
		static TypeSymbol Describe(TypeSymbol description) => description switch
		{
			TypeInfoType info => info.Described,
			_ => ((ModuleInfoType)description).Described
		};
	}
	
	private static IResolvedExpressionNode CompareTypes(IExpressionNode node, Token op, TypeSymbol first,
		TypeSymbol second)
	{
		var test = new ResolvedMetadataExpressionNode(MetadataKind.SameType, NativeSymbols.Bool, node)
		{
			Described = first,
			Tested = second
		};
		
		return op.Type == TokenType.OpEqualEqual
			? test
			: new ResolvedUnaryOpExpressionNode(test, new NativeImpl(TokenType.OpBang, NativeSymbols.Bool), node);
	}
	
	private IResolvedExpressionNode PreferSymbol(IResolvedExpressionNode operand) =>
		operand is ResolvedCaseNameExpressionNode { Symbol: not null } caseName
			? AsPlace(GetFallback(caseName))
			: operand;
	
	private IResolvedExpressionNode VisitRightOperand(IExpressionNode syntax, Token op, IResolvedExpressionNode left)
	{
		if (FindOpenAddress(left) is not null)
			return AsPlace(VisitNode(syntax, null));
		
		var leftType = left.Type;
		var operators = _operatorRegistry.GetBinaryCandidates(op.Type);
		return AsPlace(VisitPeerOperand(syntax,
			() => VisitOperand(syntax, [..operators, ..FindOperatorCallables(leftType, op.Type)], 1, leftType),
			leftType));
	}
	
	private IResolvedExpressionNode ResolveBinaryOperation(IExpressionNode node, Token op, IResolvedExpressionNode left,
		IResolvedExpressionNode right)
	{
		_typePool.CompleteGenericInstance(left.Type);
		_typePool.CompleteGenericInstance(right.Type);
		var candidates = _operatorRegistry.GetBinaryCandidates(op.Type);
		if (AnyInvalid(left, right))
			return new ResolvedInvalidExpressionNode(node, CurrentTargetType);
		
		if (CompareDescriptions(node, op, left, right) is { } compared)
			return compared;
		
		if (left.Type is PointerType && right.Type is PointerType && RecordComparison(left, right))
			return new ResolvedLiteralExpressionNode(NativeSymbols.Bool, false, node);
		
		if (left.Type is NeverType)
			return left;
		
		if (right.Type is NeverType && left.Type is not UntypedType)
			right = MaterializeExpression(right, left.Type);
		
		if (left.Type is UntypedUndefType || right.Type is UntypedUndefType)
			(left, right) = (TypeUndef(left, right.Type), TypeUndef(right, left.Type));
		
		if (AnyInvalid(left, right))
			return new ResolvedInvalidExpressionNode(node, CurrentTargetType);
		
		if (FoldLiterals(node, op.Type, left, right) is { } folded)
			return folded;
		
		if (left is ResolvedCaseNameExpressionNode && right is ResolvedCaseNameExpressionNode)
		{
			left = PreferSymbol(left);
			right = PreferSymbol(right);
			if (AnyInvalid(left, right))
				return new ResolvedInvalidExpressionNode(node, CurrentTargetType);
		}
		
		if (survey is { } activeSurvey && left.Type is UntypedType && right.Type is UntypedType)
		{
			activeSurvey.MarkDefaulted(left);
			activeSurvey.MarkDefaulted(right);
		}
		
		if (ResolveDeclaredOperator(node, op, left, right) is { } declared)
			return declared;
		
		if (op.Type == TokenType.OpPlus && IsString(left.Type) && IsString(right.Type))
			return ConcatenateStrings(node, op, left, right);
		
		if (IsMixedSignComparison(op.Type, left.Type, right.Type))
		{
			var comparison = new NativeImpl(op.Type, NativeSymbols.Bool, left.Type, right.Type);
			return new ResolvedBinaryOpExpressionNode(left, right, comparison, node);
		}
		
		if (!IsShiftOrRotate(op.Type) &&
		    FindLossyMixedSign(left.Type, right.Type) is var (signedType, unsignedType))
		{
			if (FindMixedSignType(signedType, unsignedType) is not { } mixedType)
			{
				var hint = $"'{signedType.Name}' can't represent every '{unsignedType.Name}' value";
				if (CountBits(signedType) > CountBits(unsignedType))
					hint += signedType == NativeSymbols.IntSize ? " on 32-bit targets" : " on 64-bit targets";
				
				var mismatch = DiagnosticReporter.ReportBinaryOpMismatch(_operatorRegistry, left, op, right,
					node.SourceLocation);
				
				return Error(node, mismatch with { Hints = [hint] }, CurrentTargetType);
			}
			
			candidates = [..candidates.Where(candidate => candidate.ParameterTypes.All(type => type == mixedType))];
		}
		
		if (op.Type is TokenType.OpEqualEqual or TokenType.OpBangEqual &&
		    FindNullableOperand(left, right) is { } nullable)
			return new ResolvedBinaryOpExpressionNode(MaterializeExpression(left, nullable),
				MaterializeExpression(right, nullable),
				new NativeImpl(op.Type, NativeSymbols.Bool, nullable, nullable),
				node);
		
		var args = new[] { left, right };
		var resolutionSet = ResolveCallable(candidates, args, MaterializationMode.Overload);
		if (resolutionSet.IsAmbiguous)
			return Error(node,
				$"Operation '{op.Text}' between '{left.Type.Name}' and '{right.Type.Name}' is ambiguous",
				CurrentTargetType);
		
		if (!resolutionSet.HasResult)
		{
			if (left.Type is UntypedType || right.Type is UntypedType)
			{
				var defaultLeft = DefaultLiteral(left);
				var defaultRight = DefaultLiteral(right);
				if (AnyInvalid(defaultLeft, defaultRight))
					return new ResolvedInvalidExpressionNode(node, CurrentTargetType);
				
				if (ResolveDeclaredOperator(node, op, defaultLeft, defaultRight) is { } defaulted)
					return defaulted;
			}
			
			left = ResolveUnmatched(left, right.Type);
			right = ResolveUnmatched(right, left.Type);
			if (AnyInvalid(left, right))
				return new ResolvedInvalidExpressionNode(node, CurrentTargetType);
			
			var diagnostic = DiagnosticReporter.ReportBinaryOpMismatch(_operatorRegistry, left, op, right,
				node.SourceLocation);
			
			return Error(node, diagnostic, CurrentTargetType);
		}
		
		var resolution = resolutionSet[0];
		var resolvedArgs = ApplyArgumentResolution(args, resolution);
		var operation = (OperationImpl)resolution.Callable;
		
		if (FindShiftRangeError(op.Type, resolvedArgs[0].Type, resolvedArgs[1]) is { } rangeError)
			return Error(node, rangeError, CurrentTargetType);
		
		var result = new ResolvedBinaryOpExpressionNode(resolvedArgs[0], resolvedArgs[1], operation, node);
		return ApplyResultResolution(result, resolution);
	}
	
	private IEnumerable<(TypeSymbol Owner, MethodSymbol Method)> FindOperators(TypeSymbol type, TokenType op) =>
		GetOperators(type, op)
			.Where(static method => !method.HasReceiver)
			.Select(method => (type, method));
	
	private IEnumerable<ICallable> FindOperatorCallables(TypeSymbol type, TokenType op) => FindOperators(type, op)
		.Where(entry => CanAccess(entry.Owner, entry.Method.Function))
		.Select(entry => new FunctionCallable(GetFunctionInfo(entry.Method, entry.Owner)));
	
	private IResolvedExpressionNode? ResolveDeclaredOperator(IExpressionNode node, Token op,
		IResolvedExpressionNode left, IResolvedExpressionNode right)
	{
		var name = op.Text;
		var declared = FindOperators(left.Type, op.Type).ToList();
		if (right.Type != left.Type)
			declared.AddRange(FindOperators(right.Type, op.Type));
		
		if (declared.Count == 0)
			return null;
		
		var accessible = declared
			.Where(entry => CanAccess(entry.Owner, entry.Method.Function))
			.Select(entry => new FunctionCallable(GetFunctionInfo(entry.Method, entry.Owner)))
			.ToArray();
		
		if (accessible.Length == 0)
			return Error(node, ReportHiddenMember(op.SourceLocation, name,
				declared.Select(static entry => entry.Method.Function)), CurrentTargetType);
		
		var args = new[] { left, right };
		var violations = new List<Diagnostic>();
		ICallable[] candidates =
		[
			..accessible
				.Select(candidate => Specialize(candidate, name, args, null, op.SourceLocation, [], violations))
				.OfType<ICallable>()
		];
		
		var resolutionSet = ResolveCallable(candidates, args, MaterializationMode.Overload);
		if (resolutionSet.IsAmbiguous)
			return Error(node, $"Operation '{name}' between '{left.Type.Name}' and '{right.Type.Name}' is ambiguous",
				CurrentTargetType);
		
		if (!resolutionSet.HasResult && violations is [var violation])
			return Error(node, violation, CurrentTargetType);
		
		if (!resolutionSet.HasResult)
			return null;
		
		var resolution = resolutionSet[0];
		var info = ((FunctionCallable)resolution.Callable).Info;
		TrackFunctionUse(info, node);
		return new ResolvedFunctionCallExpressionNode(info, ApplyArgumentResolution(args, resolution), node);
	}
	
	private IResolvedExpressionNode? ResolveDeclaredUnary(UnaryOpExpressionNode node, IResolvedExpressionNode operand)
	{
		var name = node.Op.Text;
		var declared = GetOperators(operand.Type, node.Op.Type).Where(static method => method.HasReceiver).ToList();
		if (declared.Count == 0)
			return null;
		
		if (declared.FirstOrDefault(method => CanAccess(operand.Type, method.Function)) is not { } unary)
			return Error(node, ReportHiddenMember(node.Op.SourceLocation, name,
				declared.Select(static method => method.Function)), CurrentTargetType);
		
		var info = GetFunctionInfo(unary, operand.Type);
		TrackFunctionUse(info, node);
		return new ResolvedFunctionCallExpressionNode(info, [CreateReceiver(operand, info)], node);
	}
	
	private IResolvedExpressionNode? ResolveDeclaredCompound(BinaryOpExpressionNode node, IResolvedExpressionNode left)
	{
		var name = node.Op.Text;
		var declared = GetOperators(left.Type, node.Op.Type).Where(static method => method.HasReceiver).ToList();
		if (declared.Count == 0)
			return null;
		
		ICallable[] candidates =
		[
			..declared
				.Where(method => CanAccess(left.Type, method.Function))
				.Select(method => GetFunctionInfo(method, left.Type))
				.Select(static info => new ReceiverCallable(info, info.Signature.ReturnType))
		];
		
		if (candidates.Length == 0)
			return RejectAssignment(node, ReportHiddenMember(node.Op.SourceLocation, name,
				declared.Select(static method => method.Function)));
		
		var right = VisitArgument(node.Right, ParameterTypesAt(candidates, 0));
		if (IsInvalid(right))
			return new ResolvedInvalidExpressionNode(node, CurrentTargetType);
		
		candidates =
		[
			..candidates
				.Select(candidate => Specialize(candidate, name, [right], null, node.Op.SourceLocation, []))
				.OfType<ICallable>()
		];
		
		var resolutionSet = ResolveCallable(candidates, [right], MaterializationMode.Overload);
		if (resolutionSet.IsAmbiguous)
			return Error(node, $"Operation '{name}' between '{left.Type.Name}' and '{right.Type.Name}' is ambiguous",
				CurrentTargetType);
		
		if (!resolutionSet.HasResult)
			return Error(node,
				DiagnosticReporter.ReportBinaryOpMismatch(_operatorRegistry, left, node.Op, right, node.SourceLocation),
				CurrentTargetType);
		
		var resolution = resolutionSet[0];
		var info = ((ReceiverCallable)resolution.Callable).Info;
		TrackFunctionUse(info, node);
		var args = ApplyArgumentResolution([right], resolution);
		args.Insert(0, CreateReceiver(left, info));
		return new ResolvedFunctionCallExpressionNode(info, args, node);
	}
	
	public IResolvedExpressionNode Visit(ChainedExpressionNode node) => ResolveChainLinks(node, node.Ops,
		node.OperandLocations, VisitChainOperands(node.Operands, new IResolvedExpressionNode?[node.Operands.Length]));
	
	private List<IResolvedExpressionNode> VisitChainOperands(ImmutableArray<IExpressionNode> operands,
		IResolvedExpressionNode?[] visited)
	{
		// We push null to allow sub-expressions to resolve naturally; then, we attempt to implicit cast to actual type
		for (var i = 0; i < operands.Length; i++)
			visited[i] ??= IsCaseNameSyntax(operands[i]) ? null : AsPlace(VisitNode(operands[i], null));
		
		var peers = visited.OfType<IResolvedExpressionNode>().Select(static operand => operand.Type).ToList();
		return
		[
			..operands.Select((operand, i) =>
				visited[i] ?? VisitCaseName(operand, peers) ?? AsPlace(VisitNode(operand, null)))
		];
	}
	
	private IResolvedExpressionNode TypeUndef(IResolvedExpressionNode operand, TypeSymbol peerType) =>
		operand.Type is UntypedUndefType
			? MaterializeExpression(operand, peerType is UntypedType ? NativeSymbols.Int32 : peerType)
			: operand;
	
	private IResolvedExpressionNode DefaultLiteral(IResolvedExpressionNode operand) =>
		operand is ResolvedLiteralExpressionNode { Type: UntypedType } ? MaterializeAsDefault(operand) : operand;
	
	private IResolvedExpressionNode ResolveChainLinks(IExpressionNode node, ImmutableArray<Token> ops,
		ImmutableArray<SourceLocation> operandLocations, List<IResolvedExpressionNode> operands)
	{
		if (AnyInvalid([..operands]))
			return new ResolvedInvalidExpressionNode(node, CurrentTargetType);
		
		var links = new List<ChainLink>(ops.Length);
		for (var i = 0; i < ops.Length; i++)
		{
			var op = ops[i];
			var args = new[] { operands[i], operands[i + 1] };
			var (source, range) = operandLocations[i];
			var location = new SourceLocation(source, range.Join(operandLocations[i + 1].Range));
			if (IsMixedSignComparison(op.Type, args[0].Type, args[1].Type))
			{
				links.Add(new ChainLink(new NativeImpl(op.Type, NativeSymbols.Bool, args[0].Type, args[1].Type), null));
				continue;
			}
			
			var declared = FindOperators(args[0].Type, op.Type).ToList();
			if (args[1].Type != args[0].Type)
				declared.AddRange(FindOperators(args[1].Type, op.Type));
			
			ICallable[] visible =
			[
				..declared
					.Where(entry => CanAccess(entry.Owner, entry.Method.Function))
					.Select(entry => new FunctionCallable(GetFunctionInfo(entry.Method, entry.Owner)))
			];
			
			if (declared.Count > 0 && visible.Length == 0)
				return Error(node, ReportHiddenMember(op.SourceLocation, op.Text,
					declared.Select(static entry => entry.Method.Function)), CurrentTargetType);
			
			var resolutionSet = visible.Length > 0
				? ResolveCallable(visible, args, MaterializationMode.Overload)
				: default;
			
			if (visible.Length == 0 || !resolutionSet.HasResult && !resolutionSet.IsAmbiguous)
				resolutionSet = ResolveBuiltInLink(op, args);
			
			if (resolutionSet.IsAmbiguous)
				return Error(node,
					$"Operation '{op.Text}' between '{args[0].Type.Name}' and '{args[1].Type.Name}' is ambiguous",
					CurrentTargetType, location);
			
			if (!resolutionSet.HasResult)
				return Error(node,
					DiagnosticReporter.ReportBinaryOpMismatch(_operatorRegistry, args[0], op, args[1], location),
					CurrentTargetType);
			
			var resolution = resolutionSet[0];
			if (resolution.Callable.ReturnType != NativeSymbols.Bool)
				return Error(node, $"Cannot chain '{op.Text}' results of type '{resolution.Callable.ReturnType.Name}'",
					CurrentTargetType, location);
			
			for (var j = 0; j < 2; j++)
				operands[i + j] = MaterializeChainOperand(args[j], resolution.Callable.ParameterTypes[j]);
			
			var function = resolution.Callable is FunctionCallable callable ? callable.Info : (FunctionInfo?)null;
			if (FindSharedMove(operands, i, function, resolution.ArgumentConversions) is { } shared)
				return Error(node, "Cannot move operands shared by two comparisons", CurrentTargetType,
					shared.Syntax.SourceLocation);
			
			if (function is { } used)
				TrackFunctionUse(used, node);
			
			links.Add(new ChainLink(resolution.Callable as OperationImpl, function)
			{
				LeftConversion = resolution.ArgumentConversions[0],
				RightConversion = resolution.ArgumentConversions[1]
			});
		}
		
		return new ResolvedChainedExpressionNode(NativeSymbols.Bool, operands, links, node);
	}
	
	private ResolutionSet ResolveBuiltInLink(Token op, IResolvedExpressionNode[] args) =>
		ResolveCallable(_operatorRegistry.GetBinaryCandidates(op.Type), args, MaterializationMode.Overload,
			NativeSymbols.Bool);
	
	private IResolvedExpressionNode MaterializeChainOperand(IResolvedExpressionNode operand, TypeSymbol target)
	{
		if (operand.Type is not UntypedType)
			return operand;
		
		var materialized = MaterializeExpression(operand, target);
		return materialized.Type is UntypedType ? MaterializeAsDefault(materialized) : materialized;
	}
	
	private IResolvedExpressionNode? FindSharedMove(List<IResolvedExpressionNode> operands, int link,
		FunctionInfo? function, IReadOnlyList<Conversion?> conversions)
	{
		for (var j = 0; j < 2; j++)
		{
			var index = link + j;
			var moves = function?.Signature.GetMode(j) == ParameterMode.Value ||
			            conversions[j] is FunctionConversion { Function.Signature: var signature } &&
			            signature.GetMode(0) == ParameterMode.Value;
			
			if (index > 0 && index < operands.Count - 1 && moves && !_typePool.IsCopy(operands[index].Type))
				return operands[index];
		}
		
		return null;
	}
	
	private static TypeSymbol? FindNullableOperand(IResolvedExpressionNode left, IResolvedExpressionNode right) =>
		(left.Type, right.Type) switch
		{
			(TypeParameterSymbol { HasNull: true } type, UntypedNullType) => type,
			(UntypedNullType, TypeParameterSymbol { HasNull: true } type) => type,
			_ => null
		};
}