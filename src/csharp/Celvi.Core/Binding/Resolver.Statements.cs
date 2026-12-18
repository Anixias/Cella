using System.Collections.Immutable;
using Celvi.Core.Binding.Constants;
using Celvi.Core.Binding.Nodes;
using Celvi.Core.Collections;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;
using Celvi.Diagnostics;

namespace Celvi.Core.Binding;

public sealed partial class Resolver
{
	public IResolvedStatementNode Visit(BlockStatementNode node)
	{
		Diagnostics.AddRange(DiagnosticReporter.ReportDuplicates(
			node.StatementNodes.OfType<VarStatementNode>().Select(static v => v.Identifier),
			static name => $"'{name}' is declared more than once in this scope"));
		
		_resolutionContexts.Push(CurrentResolutionContext);
		var statements = VisitStatements(node, 0);
		_resolutionContexts.Pop();
		
		return new ResolvedBlockStatementNode(statements, node);
	}
	
	public IResolvedExpressionNode Visit(ReturnExpressionNode node)
	{
		if (CurrentResolutionContext.InlineReturn is { } inline)
			return ResolveInlineReturn(node, inline);
		
		if (CurrentResolutionContext.ContainingFunction is not { } function)
			return Error(node, "Cannot use 'ret' outside functions", null);
		
		if (function.Signature.ReturnType is NeverType)
		{
			var value = node.Value is { } returned ? VisitDiscarded(returned) : null;
			return value switch
			{
				{ Type: NeverType } => new ResolvedReturnExpressionNode(value, node),
				{ Type: InvalidType } => new ResolvedInvalidExpressionNode(node) { Parts = [value] },
				_ => Error(node, $"Cannot return from {DiagnosticReporter.DescribeFunction(function.Symbol)}", null)
			};
		}
		
		if (node.Value is not { } expression)
			return new ResolvedReturnExpressionNode(null, node);
		
		var returnType = function.Signature.ReturnType;
		if (returnType != NativeSymbols.Void)
			return new ResolvedReturnExpressionNode(VisitNode(expression, returnType), node);
		
		var discarded = VisitDiscarded(expression);
		if (IsInvalid(discarded))
			return new ResolvedInvalidExpressionNode(node) { Parts = [discarded] };
		
		if (discarded.Type is NeverType)
			return new ResolvedReturnExpressionNode(discarded, node);
		
		return Error(node, $"Cannot return a value from {DiagnosticReporter.DescribeFunction(function.Symbol)}", null,
			expression);
	}
	
	public IResolvedExpressionNode Visit(BreakExpressionNode node)
	{
		var (label, error) = ResolveLabel(node, node.Label);
		return error ?? (IResolvedExpressionNode)new ResolvedBreakExpressionNode(label, node);
	}
	
	public IResolvedExpressionNode Visit(ContinueExpressionNode node)
	{
		var (label, error) = ResolveLabel(node, node.Label);
		return error ?? (IResolvedExpressionNode)new ResolvedContinueExpressionNode(label, node);
	}
	
	private (LabelSymbol? Label, ResolvedInvalidExpressionNode? Error) ResolveLabel(IExpressionNode node,
		IExpressionNode? labelNode)
	{
		if (labelNode is null)
			return (null, null);
		
		if (labelNode is not VarExpressionNode varExpr)
			return (null, Error(node, "Expected a label", null, labelNode));
		
		var name = varExpr.Identifier.Text;
		if (Probe?.Covers(varExpr.Identifier) == true)
			Probe.Capture(CompletionPlace.Label, CurrentScope.Labels
				.FirstOfEach(static label => label.Name)
				.Select(static label => new CompletionCandidate(label)), null);
		
		if (CurrentScope.ResolveLabel(name) is { } label)
			return (label, null);
		
		if (CurrentResolutionContext.Resolve(name) is not null)
			return (null, Error(node, $"'{name}' is not a label", null, varExpr));
		
		var labels = CurrentScope.Labels.Select(static label => label.Name).ToOrderedSet();
		return (null, Error(node, DiagnosticReporter.ReportUndefinedSymbol(labelNode, name, [labels]), null));
	}
	
	public IResolvedStatementNode Visit(ExpressionStatementNode node) => new ResolvedExpressionStatementNode(
		node.DiscardsValue
			? MaterializeAsDefault(VisitDiscarded(node.ExpressionNode))
			: VisitDiscarded(node.ExpressionNode), node);
	
	public IResolvedStatementNode Visit(DropStatementNode node) =>
		new ResolvedDropStatementNode(VisitNode(node.Target, null), node);
	
	public IResolvedStatementNode Visit(DeferStatementNode node)
	{
		_resolutionContexts.Push(CurrentResolutionContext);
		ReportWholeBody(node.Body);
		var body = VisitNode(node.Body);
		_resolutionContexts.Pop();
		return new ResolvedDeferStatementNode(body, node);
	}
	
	public IResolvedExpressionNode Visit(CallExpressionNode node)
	{
		ProbeCall(node);
		_callArguments.Add(null);
		var result = VisitCall(node);
		var arguments = _callArguments[^1];
		_callArguments.RemoveAt(_callArguments.Count - 1);
		if (result is not ResolvedInvalidExpressionNode { Parts.IsEmpty: true } invalid)
			return result;
		
		var parts = ResolveAbandonedParts(node, arguments);
		return parts.Length > 0 ? invalid.With(parts) : result;
	}
	
	private ImmutableArray<IResolvedExpressionNode> ResolveAbandonedParts(CallExpressionNode node,
		IResolvedExpressionNode[]? arguments)
	{
		var trial = OpenCheckpoint();
		var parts = new List<IResolvedExpressionNode>();
		if (node.Target is AccessExpressionNode { Target: var receiver })
			parts.Add(VisitNode(receiver, null));
		
		parts.AddRange(arguments ?? node.Arguments.Select(argument => VisitNode(argument, NativeSymbols.Invalid)));
		Rollback(trial);
		return [..parts.Where(static part => part is not ResolvedInvalidExpressionNode { Parts.IsEmpty: true })];
	}
	
	private IResolvedExpressionNode VisitCall(CallExpressionNode node)
	{
		if (RejectOverloadedType(node) is { } overloaded)
			return overloaded;
		
		if (TryVisitFieldOf(node) is { } fieldOf)
			return fieldOf;
		
		if (TryVisitMethodCall(node) is { } methodCall)
			return methodCall;
		
		if (TryVisitPropertyRead(node) is { } propertyRead)
			return propertyRead;
		
		if (node.Target is IndexerExpressionNode indexer && ResolveInstantiation(indexer) is { } instantiated)
			return IsInvalid(instantiated) ? instantiated : VisitIndirectCall(node, instantiated);
		
		if (node.Target is VarExpressionNode callee && ResolveTargetCase(callee.Identifier, node) is { } targetCase)
			return targetCase;
		
		if (node.Target is AccessExpressionNode access && ResolveEnumType(access.Target) is { } enumType)
			return DeclaresNonCaseMember(enumType, access.Member.Text)
				? VisitStaticCall(node, access, ResolveStaticOwner(node, access, enumType))
				: VisitEnumCase(access, enumType, node);
		
		if (CurrentResolutionContext.TryResolveExpressionAsType(node.Target) is not { } targetType)
			return VisitFunctionCall(node);
		
		if (node.Target is not IndexerExpressionNode &&
		    targetType is RecordSymbol { IsGenericDefinition: true } generic)
			return VisitInferredConstruction(node, generic);
		
		return RequireTypeArguments(targetType, node.Target) is InvalidType
			? new ResolvedInvalidExpressionNode(node, CurrentTargetType)
			: VisitTypeCall(node, targetType);
	}
	
	public IResolvedStatementNode Visit(IfStatementNode node)
	{
		var condition = VisitNode(node.Condition, NativeSymbols.Bool);
		
		ReportWholeBody(node.Then);
		var then = WithNarrowings(condition, true, () => VisitInScope(node.Then, GetBindings(condition, true)));
		
		if (node.Else is { } elseNode)
			ReportWholeBody(elseNode);
		
		var @else = node.Else is null
			? null
			: WithNarrowings(condition, false, () => VisitInScope(node.Else, GetBindings(condition, false)));
		
		return new ResolvedIfStatementNode(condition, then, @else, node);
	}
	
	public IResolvedStatementNode Visit(BrokenStatementNode node)
	{
		if (node.Name is { } name)
			DeclareLocal(new(name, NativeSymbols.Invalid, node.IsMutable));
		
		return new ResolvedBlockStatementNode([], node);
	}
	
	private void DeclareLocal(LocalVariableSymbol symbol)
	{
		var context = CurrentResolutionContext with { LocalScope = CurrentScope.With(symbol) };
		_resolutionContexts.Pop();
		_resolutionContexts.Push(context);
	}
	
	public IResolvedStatementNode Visit(VarStatementNode node)
	{
		var expectation = node.Type is { } specifiedType
			? new(CurrentResolutionContext.ResolveType(specifiedType), false)
			: settledTypes?.GetValueOrDefault(node) ?? default;
		
		var type = expectation.IsHint ? null : expectation.Type;
		var rejectsUndef = RejectUndefValue(node);
		OpenLocal? open = null;
		IResolvedExpressionNode? initializer;
		if (node.ExpressionNode is not { } initializerNode || rejectsUndef)
			initializer = null;
		else if (type is not null)
			initializer = VisitNode(initializerNode, type);
		else if (survey is null && initializerNode is UndefExpressionNode { Type: null })
		{
			Diagnostics.Add(new(DiagnosticSeverity.Error, node.Identifier.SourceLocation,
				$"Cannot infer the type of '{node.Identifier.Text}'"));
			
			initializer = new ResolvedUndefExpressionNode(NativeSymbols.Invalid, initializerNode);
		}
		else
		{
			var value = VisitExpected(initializerNode, expectation);
			open = DeclareIfOpen(node, node.Identifier, initializerNode, value);
			
			initializer = MaterializeAsDefault(value);
		}
		
		if (type is null && initializer is null && !rejectsUndef)
			Diagnostics.Add(new(DiagnosticSeverity.Error, node.Identifier.SourceLocation,
				$"Cannot infer the type of '{node.Identifier.Text}'"));
		
		if (type is null && initializer?.Type is NeverType)
		{
			Diagnostics.Add(new(DiagnosticSeverity.Error, node.Identifier.SourceLocation,
				"'never' can only be a return type"));
			
			type = NativeSymbols.Invalid;
		}
		
		if (type is null && node.IsMutable && initializer is { Type: FunctionType { Shared: { } shared } })
		{
			initializer = CoerceToType(initializer, shared);
			type = shared;
		}
		
		type ??= initializer?.Type ?? NativeSymbols.Invalid;
		if (TypePool.FindValueDyn(type) is { } valueDyn)
		{
			var location = node.Type?.SourceLocation ?? node.ExpressionNode!.SourceLocation;
			Diagnostics.Add(new(DiagnosticSeverity.Error, location, $"Cannot use '{valueDyn.Name}' by value"));
			
			type = NativeSymbols.Invalid;
		}
		
		var constant = node.IsConstant && initializer is not null && type is not InvalidType &&
		               !_typePool.NeedsDrop(type)
			? _evaluator.EvaluateRequired(initializer) ??
			  (_signatures.IsParametric(initializer) ? new ParametricConstant(initializer) : null)
			: null;
		
		if (node.IsConstant)
			ReportConstant(node.Identifier, node.Type?.SourceLocation ?? node.Identifier.SourceLocation, type,
				initializer, constant);
		
		RejectBuiltInName(node.Identifier);
		var symbol = new LocalVariableSymbol(node.Identifier, type, node.IsMutable)
		{
			ConstantValue = constant,
			IsConstant = node.IsConstant,
			IsDeferred = !node.IsMutable && initializer is null,
			StartsZeroed = node.IsMutable && initializer is null && HasLocalDefault(type)
		};
		
		DeclareLocal(symbol);
		if (initializer is ResolvedMetadataExpressionNode { Kind: MetadataKind.CaseValue, Loop: { } caseLoop })
			NarrowCase(symbol, caseLoop);
		
		if (open is not null)
			survey!.Bind(symbol, open);
		else if (node.Type is null && initializer is not null && FindOpenAddress(initializer) is { } address)
			survey!.Bind(symbol, address);
		
		return new ResolvedVarStatementNode(symbol, initializer, node);
	}
	
	private bool RejectUndefValue(VarStatementNode node)
	{
		if (node is not { IsMutable: false, IsConstant: false, ExpressionNode: UndefExpressionNode undef })
			return false;
		
		Diagnostics.Add(new(DiagnosticSeverity.Error, undef.SourceLocation, "Cannot use 'undef' on local values"));
		return true;
	}
	
	private void ReportConstant(Token name, SourceLocation typeLocation, TypeSymbol type,
		IResolvedExpressionNode? initializer, Constant? value)
	{
		if (type is InvalidType || initializer is ResolvedInvalidExpressionNode)
			return;
		
		if (_typePool.NeedsDrop(type))
			Diagnostics.Add(new(DiagnosticSeverity.Error, typeLocation,
				"Cannot store values with destructors in constants"));
		else if (initializer is null)
			Diagnostics.Add(new(DiagnosticSeverity.Error, name.SourceLocation,
				"Cannot declare constants without values"));
		else if (value is null)
			Diagnostics.Add(new(DiagnosticSeverity.Error, initializer.Syntax.SourceLocation,
				$"The initial value of '{name.Text}' must be a constant"));
	}
	
	private static LabelSymbol? CreateLabel(Token? label) => label is { } name ? new(name) : null;
	
	public IResolvedStatementNode Visit(WhileStatementNode node)
	{
		var condition = VisitNode(node.Condition, NativeSymbols.Bool);
		
		var symbol = CreateLabel(node.Label);
		var scope = CurrentScope.With(GetTrueBindings(condition)).With(symbol);
		_resolutionContexts.Push(CurrentResolutionContext with { LocalScope = scope });
		ReportWholeBody(node.Body);
		var body = WithNarrowings(condition, true, () => InLoop(() => VisitNode(node.Body)));
		_resolutionContexts.Pop();
		
		return new ResolvedWhileStatementNode(condition, body, symbol, node);
	}
	
	public IResolvedStatementNode Visit(DoWhileStatementNode node)
	{
		var condition = VisitNode(node.Condition, NativeSymbols.Bool);
		
		var symbol = CreateLabel(node.Label);
		_resolutionContexts.Push(CurrentResolutionContext with { LocalScope = CurrentScope.With(symbol) });
		ReportWholeBody(node.Body);
		var body = InLoop(() => VisitNode(node.Body));
		_resolutionContexts.Pop();
		
		return new ResolvedDoWhileStatementNode(body, condition, symbol, node);
	}
	
	public IResolvedStatementNode Visit(ForStatementNode node)
	{
		RejectBuiltInName(node.Binding);
		var header = node.End is { } end ? ResolveRange(node, end) : ResolveIteration(node);
		_loopBindings[node.Binding] = header.ScopedType is not null;
		var index = node.Index is { } indexNode ? ResolveLoopIndex(indexNode, header.Loop) : null;
		if (header.Binding is { } binding && index is not null)
			ReportRepeatedBindings([binding, index]);
		
		var label = CreateLabel(node.Label);
		var scope = CurrentScope.With([header.Binding, index, label]);
		var context = CurrentResolutionContext;
		_resolutionContexts.Push(header.ScopedType is { } scoped
			? context with
			{
				LocalScope = scope,
				ScopedTypes = [..context.ScopedTypes.IsDefault ? [] : context.ScopedTypes, scoped],
				UntestedArguments = header.Loop?.Kind == MetadataListKind.TypeArguments
					? [..context.UntestedArguments.IsDefault ? [] : context.UntestedArguments, scoped]
					: context.UntestedArguments
			}
			: context with { LocalScope = scope });
		
		ReportWholeBody(node.Body);
		var body = InLoop(() => VisitNode(node.Body));
		_resolutionContexts.Pop();
		return header.Build(body, label, index);
	}
	
	public IResolvedStatementNode Visit(LoopStatementNode node)
	{
		var symbol = CreateLabel(node.Label);
		_resolutionContexts.Push(CurrentResolutionContext with { LocalScope = CurrentScope.With(symbol) });
		ReportWholeBody(node.Body);
		var body = InLoop(() => VisitNode(node.Body));
		_resolutionContexts.Pop();
		
		return new ResolvedLoopStatementNode(body, symbol, node);
	}
}