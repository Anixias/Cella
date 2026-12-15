using System.Collections.Immutable;
using System.Numerics;
using Celvi.Core.Binding.Nodes;
using Celvi.Core.Collections;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;
using Celvi.Diagnostics;

namespace Celvi.Core.Binding;

public sealed partial class Resolver
{
	private T InferLocals<T>(Func<T> resolve)
	{
		if (survey is not null || settledTypes is not null)
			return resolve();
		
		var checkpoint = OpenCheckpoint();
		var activeSurvey = survey = new LocalSurvey();
		var surveyed = resolve();
		survey = null;
		if (activeSurvey.IsSettled)
		{
			Commit(checkpoint);
			return surveyed;
		}
		
		var settlement = activeSurvey.Settle(ConvertsInOneStep, CastsInOneStep, AcceptsType);
		Rollback(checkpoint);
		
		foreach (var (local, types) in settlement.Conflicts)
			Diagnostics.Add(new(DiagnosticSeverity.Error, local.Identifier.SourceLocation,
				$"Cannot infer the type of '{local.Identifier.Text}' from {JoinNames(types)}"));
		
		settledTypes = settlement.Types.ToDictionary();
		settledSurvey = activeSurvey;
		var result = resolve();
		settledTypes = null;
		settledSurvey = null;
		return result;
	}
	
	private bool AcceptsType(OpenLocal local, TypeSymbol type) =>
		local.Value?.Type is not UntypedType || CanResolveAs(local, type);
	
	private bool ConvertsInOneStep(TypeSymbol from, TypeSymbol to) =>
		from == to || _conversionTable.FindImplicit(from, to) is not null ||
		FindUserConversion(from, null, ParameterMode.Value, to) is { IsAmbiguous: false };
	
	private bool CastsInOneStep(TypeSymbol from, TypeSymbol to) =>
		from == to || _conversionTable.FindExplicit(from, to) is not null ||
		FindUserConversion(from, null, ParameterMode.Value, to, true) is { IsAmbiguous: false } ||
		_typePool.GetConstructors(to).Any(constructor => constructor.Signature.ParameterTypes is [var parameter] &&
		                                                 parameter == from);
	
	private OpenLocal DeclareOpen(OpenLocal local, IEnumerable<IResolvedExpressionNode> values)
	{
		var activeSurvey = survey!;
		local = activeSurvey.Declare(local);
		var linked = values
			.SelectMany(value => activeSurvey.GetTracked(value))
			.Where(static tracked => tracked.IsWhole)
			.Select(static tracked => tracked.Local)
			.ToOrderedSet();
		
		foreach (var other in linked)
			Link(local, other);
		
		return local;
	}
	
	private OpenLocal? DeclareIfOpen(ISyntaxNode declaration, Token name, IExpressionNode initializer,
		IResolvedExpressionNode value)
	{
		if (survey is null || !IsOpenValue(value) && !IsOpenSyntax(initializer))
			return null;
		
		var isCaseName = IsCaseNameSyntax(initializer);
		return DeclareOpen(new(declaration, name, initializer, CurrentResolutionContext)
		{
			Value = isCaseName ? CreateCaseName(GetCaseToken(initializer)!.Value, initializer) : value,
			IsCaseName = isCaseName,
			NeedsTarget = NeedsTarget(value),
			Lambda = FindLambda(initializer)
		}, [value]);
	}
	
	private T ResolveIn<T>(ResolutionContext context, Func<T> resolve)
	{
		_resolutionContexts.Push(context);
		var result = resolve();
		_resolutionContexts.Pop();
		return result;
	}
	
	private void MarkCaseRow(ArrayExpressionNode row, bool isOpen)
	{
		if (survey is { } activeSurvey && activeSurvey.MarkRow(row, isOpen))
			Journal(() => activeSurvey.MarkRow(row, !isOpen));
	}
	
	private bool IsUndecided(IExpressionNode syntax, IResolvedExpressionNode value) =>
		survey is not null && (IsCaseNameSyntax(syntax) || syntax is LambdaExpressionNode ||
		                       FindOpenPlace(value) is not null);
	
	private void Link(OpenLocal local, OpenLocal other)
	{
		if (survey is not { } activeSurvey || local == other)
			return;
		
		activeSurvey.Add(new(local, LocalUseKind.Link, null, other));
		Journal(activeSurvey.RemoveLast);
	}
	
	private void RecordUse(OpenLocal local, TypeSymbol type, LocalUseKind kind)
	{
		if (survey is not { } activeSurvey || IsInvalid(type) || ContainsUntyped(type))
			return;
		
		activeSurvey.Add(new(local, kind, GetLambdaSignature(type), null));
		Journal(activeSurvey.RemoveLast);
	}
	
	private TypeSymbol GetLambdaSignature(TypeSymbol type) => type switch
	{
		FunctionType { Shared: { } shared } => shared,
		ClosureType closure => closure.Signature,
		ArrayType { LengthParameter: null } array =>
			_typePool.GetArrayType(GetLambdaSignature(array.ElementType), array.Length),
		_ => type
	};
	
	private static bool ContainsUntyped(TypeSymbol type) => type switch
	{
		UntypedType => true,
		PointerType pointer => ContainsUntyped(pointer.BaseType),
		ArrayType array => ContainsUntyped(array.ElementType),
		FunctionType function => function.ParameterTypes.Append(function.ReturnType).Any(ContainsUntyped),
		_ => type.TypeArguments.Any(ContainsUntyped)
	};
	
	private void RecordMaterialization(IResolvedExpressionNode node, TypeSymbol target)
	{
		if (survey is not { } activeSurvey || activeSurvey.IsDefaulted(node))
			return;
		
		if (node is ResolvedUnaryOpExpressionNode { Operation.Op: TokenType.OpAt } address &&
		    target is PointerType { BaseType: var pointee })
		{
			RecordMaterialization(address.Operand, pointee);
			return;
		}
		
		var type = target;
		if (!CouldBecome(node, type))
			return;
		
		foreach (var tracked in activeSurvey.GetTracked(node))
			RecordUse(tracked.Local, Wrap(type, tracked.Lengths), LocalUseKind.Read);
	}
	
	private void RecordCast(IResolvedExpressionNode node, TypeSymbol target)
	{
		if (survey is not { } activeSurvey)
			return;
		
		activeSurvey.MarkDefaulted(node);
		foreach (var tracked in activeSurvey.GetTracked(node).Where(static tracked => tracked.IsWhole))
			RecordUse(tracked.Local, target, LocalUseKind.Cast);
	}
	
	private TypeSymbol Wrap(TypeSymbol type, ImmutableArray<BigInteger> lengths)
	{
		for (var i = lengths.Length - 1; i >= 0; i--)
			type = _typePool.GetArrayType(type, lengths[i]);
		
		return type;
	}
	
	private OpenLocal? FindElement(IResolvedExpressionNode array) => FindElement(FindStoredLocals(array));
	
	private OpenLocal? FindElement(IEnumerable<TrackedLocal> arrays)
	{
		foreach (var tracked in arrays)
		{
			var depth = tracked.Lengths.Length;
			if (tracked.Local.Elements.TryGetValue(depth, out var known))
				return known;
			
			var syntax = tracked.Local.Initializer as ArrayExpressionNode;
			for (var i = 0; i < depth && syntax is not null; i++)
				syntax = syntax.Values is [ArrayExpressionNode inner, ..] ? inner : null;
			
			if (syntax is { Values: [var element, ..] })
				return tracked.Local.Elements[depth] = ResolveIn(tracked.Local.Context,
					() => CreateElement(tracked, element, syntax.Values.Length));
		}
		
		return null;
	}
	
	private OpenLocal CreateElement(TrackedLocal tracked, IExpressionNode element, int length)
	{
		var checkpoint = OpenCheckpoint();
		var value = VisitNode(element, null);
		Rollback(checkpoint);
		return new(tracked.Local.Declaration, tracked.Local.Identifier, element, CurrentResolutionContext)
		{
			Owner = tracked.Local,
			Value = value,
			Lengths = [..tracked.Lengths, length],
			IsCaseName = IsCaseNameSyntax(element),
			NeedsTarget = NeedsTarget(value),
			Lambda = FindLambda(element)
		};
	}
	
	private bool CouldBecome(IResolvedExpressionNode node, TypeSymbol type) => node switch
	{
		ResolvedCaseNameExpressionNode => type is EnumSymbol,
		{ Type: FunctionGroupType group } => type is FunctionType function && FindFunction(group, function) is not null,
		_ => node.Type is UntypedType untyped &&
		     untyped.MaterializationCost(type, MaterializationMode.Overload) != int.MaxValue
	};
	
	private bool IsOpenValue(IResolvedExpressionNode value) =>
		!IsInvalid(value) &&
		value.Type is UntypedType and not (NeverType or FunctionGroupType { Functions.Length: 1 }) ||
		value.Type is FunctionGroupType { Functions: [var only] } && !GetOpenTypeParameters(only).IsEmpty ||
		!survey!.GetTracked(value).IsEmpty;
	
	private bool IsOpenSyntax(IExpressionNode node) => node switch
	{
		LiteralExpressionNode { Token: { Suffix: null, Type: var type } } => type is TokenType.IntegerLiteral
			or TokenType.FloatLiteral or TokenType.StringLiteral or TokenType.KeywordNull,
		InterpolatedStringExpressionNode or UndefExpressionNode { Type: null } => true,
		ArrayExpressionNode array => !array.Values.IsEmpty && array.Values.All(IsOpenSyntax) || HoldsOpenLambda(array),
		MatchExpressionNode match => match.Arms.All(IsOpenArm) || HoldsOpenLambda(match),
		LambdaExpressionNode lambda => HoldsOpenLambda(lambda),
		UnaryOpExpressionNode { Op.Type: TokenType.OpMinus } unary => IsOpenSyntax(unary.Operand),
		_ => FindOpenLocal(node) is not null || IsCaseNameSyntax(node)
	};
	
	private bool HoldsOpenLambda(IExpressionNode node) => node switch
	{
		LambdaExpressionNode lambda => lambda.Parameters.Any(static parameter => parameter.Type is null),
		ArrayExpressionNode array => array.Values.Any(HoldsOpenLambda),
		MatchExpressionNode match => match.Arms.Any(arm =>
			arm.Value is { } value && InArm(arm, () => HoldsOpenLambda(value))),
		_ => FindOpenLocal(node) is { } local ? local.Lambda is not null : IsOpenFunction(node)
	};
	
	private static bool IsName(IExpressionNode node) => node switch
	{
		VarExpressionNode => true,
		AccessExpressionNode access => IsName(access.Target),
		_ => false
	};
	
	private bool IsOpenFunction(IExpressionNode node)
	{
		if (!IsName(node))
			return false;
		
		var checkpoint = OpenCheckpoint();
		var value = VisitNode(node, null);
		Rollback(checkpoint);
		return value.Type is FunctionGroupType { Functions: [_, _, ..] } ||
		       value.Type is FunctionGroupType { Functions: [var only] } && !GetOpenTypeParameters(only).IsEmpty;
	}
	
	private bool IsOpenArm(MatchExpressionArmNode arm) =>
		arm.Value is { } value && InArm(arm, () => IsOpenSyntax(value));
	
	private bool IsBareArm(MatchExpressionArmNode arm) => arm.Value is { } value && InArm(arm, () => IsBareCase(value));
	
	private T InArm<T>(MatchExpressionArmNode arm, Func<T> resolve)
	{
		var bindings = arm.Patterns
			.SelectMany(static pattern => pattern.BoundNames)
			.Select(static name => new LocalVariableSymbol(name, NativeSymbols.Invalid, false));
		
		return ResolveIn(CurrentResolutionContext with { LocalScope = CurrentScope.With(bindings) }, resolve);
	}
	
	private OpenLocal? FindOpenLocal(IExpressionNode node)
	{
		switch (node)
		{
			case VarExpressionNode name:
				return FindLocal(name) is { } local ? survey?.Find(local) : null;
			
			case UnaryOpExpressionNode { Op.Type: TokenType.OpStar, Operand: VarExpressionNode name }:
				return FindLocal(name) is { } pointer ? survey?.FindAddress(pointer)?.Local : null;
			
			case IndexerExpressionNode { Target: var target, Arguments.Length: 1 } when
				FindOpenLocal(target) is { } array:
				return FindElement([array.Tracked, ..array.Value is { } value ? survey!.GetTracked(value) : []]);
			
			default:
				return null;
		}
	}
	
	private LocalVariableSymbol? FindLocal(VarExpressionNode name) =>
		CurrentResolutionContext.Resolve(name.Identifier.Text) switch
		{
			CapturedSymbol captured => FindCapturedLocal(captured),
			var symbol => symbol as LocalVariableSymbol
		};
	
	private bool IsCaseNameSyntax(IExpressionNode node) => GetCaseToken(node) is { } name &&
	                                                       CurrentResolutionContext.Resolve(name.Text) is null;
	
	private static Token? GetCaseToken(IExpressionNode node) => node switch
	{
		VarExpressionNode variable => variable.Identifier,
		CallExpressionNode { Target: VarExpressionNode callee } => callee.Identifier,
		_ => null
	};
	
	private static bool NeedsTarget(IResolvedExpressionNode value) => value.Type is not UntypedType or CaseNameType;
	
	private OpenLocal? FindOpenPlace(IResolvedExpressionNode node) => survey?.Find(node);
	
	private IResolvedExpressionNode ReadPointee(IResolvedExpressionNode pointer, IResolvedExpressionNode place)
	{
		if (FindOpenAddress(pointer) is not var (open, _))
			return place;
		
		if (place.Syntax != storeTarget && place.Syntax != placeTarget)
			return Substitute(open);
		
		survey!.Bind(place, open);
		return place;
	}
	
	private ResolvedInvalidExpressionNode RecordRepointing(BinaryOpExpressionNode node, OpenLocal pointee)
	{
		RecordPointee(pointee, VisitNode(node.Right, null));
		return new(node, CurrentTargetType);
	}
	
	private bool RecordComparison(IResolvedExpressionNode left, IResolvedExpressionNode right)
	{
		if (FindOpenAddress(left) is var (first, _))
			RecordPointee(first, right);
		else if (FindOpenAddress(right) is var (second, _))
			RecordPointee(second, left);
		else
			return false;
		
		return true;
	}
	
	private void RecordPointee(OpenLocal pointee, IResolvedExpressionNode pointer)
	{
		if (FindOpenAddress(pointer) is var (other, _))
		{
			if (pointee.Tracked.IsWhole && other.Tracked.IsWhole)
				Link(pointee, other);
		}
		else if (pointer.Type is PointerType { BaseType: var type } && type != NativeSymbols.Void)
			RecordPlaceUse(pointee, type);
	}
	
	private void RecordPlaceUse(OpenLocal open, TypeSymbol type)
	{
		var (local, lengths) = open.Tracked;
		RecordUse(local, Wrap(type, lengths), LocalUseKind.Read);
		RecordUse(local, Wrap(type, lengths), LocalUseKind.Write);
	}
	
	private bool CouldStillBecome(IResolvedExpressionNode place, TypeSymbol type) =>
		place is ResolvedVarExpressionNode { Symbol: LocalVariableSymbol { Identifier: var name } } &&
		settledSurvey?.Find(name) is { } open && settledTypes?.ContainsKey(open.Declaration) == false &&
		CanResolveAs(open, type);
	
	private bool CanResolveAs(OpenLocal open, TypeSymbol type) =>
		ResolveIn(open.Context, () => CanResolveAs(open.Initializer, type));
	
	private bool CanResolveAs(IExpressionNode syntax, TypeSymbol type)
	{
		var checkpoint = OpenCheckpoint();
		var value = VisitNode(syntax, type);
		var fits = !checkpoint.HasErrors && value.Type == type;
		Rollback(checkpoint);
		return fits;
	}
	
	private IResolvedExpressionNode Substitute(OpenLocal local)
	{
		return survey!.Copy(ResolveOnce(local.Reads, CurrentExpectation, () => ResolveRead(local, CurrentExpectation)));
	}
	
	private IResolvedExpressionNode ResolveOnce<TKey>(Dictionary<TKey, Resolution> resolutions, TKey key,
		Func<IResolvedExpressionNode> resolve) where TKey : notnull
	{
		if (resolutions.TryGetValue(key, out var known))
		{
			if (known.Error is { } error)
				Diagnostics.Add(error);
			
			return known.Value;
		}
		
		var checkpoint = OpenCheckpoint();
		var value = resolve();
		Commit(checkpoint);
		resolutions[key] = new(value, checkpoint.FindError());
		Journal(() => resolutions.Remove(key));
		return value;
	}
	
	private IResolvedExpressionNode ResolveRead(OpenLocal local, Expectation expectation)
	{
		var (expected, _) = expectation;
		var value = ResolveIn(local.Context, () => local switch
		{
			{ IsCaseName: true } => CreateCaseName(GetCaseToken(local.Initializer)!.Value, local.Initializer),
			{ Initializer: LambdaExpressionNode lambda } => ResolveLambda(lambda, expected as FunctionType,
				open: expectation.Open),
			_ => ((IExpressionNodeVisitor<IResolvedExpressionNode>)this).Visit(local.Initializer)
		});
		
		var tracked = local.Tracked;
		if (local.Initializer is LambdaExpressionNode && expected is FunctionType && !IsInvalid(value))
			RecordUse(tracked.Local, Wrap(expectation.Open.IsEmpty ? expected : FindSignature(value), tracked.Lengths),
				LocalUseKind.Read);
		else if (expected is not null && !IsInvalid(value) && value.Type is not UntypedType &&
		         GuidesType(local.Initializer, expected))
			RecordUse(tracked.Local, Wrap(value.Type, tracked.Lengths), LocalUseKind.Read);
		
		survey!.Track(value, [tracked]);
		return value;
	}
	
	private TypeSymbol FindSignature(IResolvedExpressionNode lambda) =>
		lambda is ResolvedFunctionGroupExpressionNode { Group.Functions: [var function] }
			? GetNaturalType(function)
			: GetLambdaSignature(lambda.Type);
	
	private bool GuidesType(IExpressionNode initializer, TypeSymbol expected) =>
		initializer is not ArrayExpressionNode array || expected is ArrayType ||
		FindConvertedElementType(expected, array.Values.Length) is not null;
	
	private ImmutableArray<TrackedLocal> FindStoredLocals(IResolvedExpressionNode node) =>
		FindOpenPlace(node) is { } open ? [open.Tracked] : survey?.GetTracked(node) ?? [];
	
	private IResolvedExpressionNode RecordStore(BinaryOpExpressionNode node, ImmutableArray<TrackedLocal> places)
	{
		var value = VisitNode(node.Right, null);
		var linked = survey!.GetTracked(value);
		foreach (var place in places.Where(static place => place.IsWhole))
		{
			foreach (var other in linked.Where(static other => other.IsWhole))
				Link(place.Local, other.Local);
		}
		
		if (linked.IsEmpty && !IsInvalid(value))
		{
			var isLiteral = value.Type is UntypedType and not NeverType;
			foreach (var place in places)
				RecordUse(place.Local, Wrap(isLiteral ? GetDefaultType(value) : AsPlace(value).Type, place.Lengths),
					isLiteral ? LocalUseKind.Literal : LocalUseKind.Write);
		}
		
		return new ResolvedInvalidExpressionNode(node, CurrentTargetType);
	}
}