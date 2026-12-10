using System.Numerics;
using Cella.Core.Binding.Constants;
using Cella.Core.Binding.Conversions;
using Cella.Core.Binding.Nodes;
using Cella.Core.Binding.Operations;
using Cella.Core.Symbols;
using Cella.Core.Syntax.Nodes;
using Cella.Core.Text;
using Cella.Diagnostics;

namespace Cella.Core.Binding;

public sealed class TypeChecker
(
	ConstantEvaluator evaluator,
	TypePool typePool,
	ModuleIndex modules,
	ErrorContainment containment,
	IReadOnlySet<LocalVariableSymbol> usedLocals
)
	: IResolvedStatementNodeVisitor, IResolvedDeclarationNodeVisitor, IResolvedExpressionNodeVisitor
{
	public DiagnosticList Diagnostics { get; } = new();
	public IReadOnlySet<FunctionSymbol> FunctionValues => _functionValues;
	
	private readonly HashSet<FunctionSymbol> _functionValues = [];
	private readonly Stack<(TypeSymbol? Type, FunctionSymbol Function)> _returns = [];
	private readonly List<(IResolvedDeclarationNode Node, List<Diagnostic> Diagnostics, bool IsInvalid)> _checked = [];
	private readonly Dictionary<FunctionSymbol, ResolvedFunctionNode> _inlineDeclarations = [];
	private readonly List<InlinedUse> _inlinedUses = [];
	private IResolvedDeclarationNode? currentDeclaration;
	private List<Diagnostic> currentDiagnostics = [];
	private readonly List<LocalVariableSymbol> _vars = [];
	private readonly List<(LocalVariableSymbol Local, List<Diagnostic> Diagnostics)> _declaredVars = [];
	private readonly Dictionary<LocalVariableSymbol, Token> _varKeywords = [];
	private readonly HashSet<LocalVariableSymbol> _changedVars = [];
	private readonly List<LocalVariableSymbol> _locals = [];
	private readonly List<(LocalVariableSymbol Local, List<Diagnostic> Diagnostics)> _declaredLocals = [];
	private bool sawInvalid;
	private int continueDepth;
	private int breakDepth;
	private HashSet<LabelSymbol>? deferLabels;
	private FileSymbol currentFile = null!;
	private TypeSymbol? currentType;
	
	public void Check(ResolvedFileNode root) => VisitNode(root);
	
	public void Complete()
	{
		ReportUnchangedVars();
		foreach (var (node, _, isInvalid) in _checked)
		{
			if (isInvalid)
				containment.Mark(node);
		}
		
		var brokenUsers = AttachInlinedUses();
		var failed = new List<IResolvedDeclarationNode>();
		foreach (var (node, diagnostics, _) in _checked)
		{
			if (containment.IsBroken(node))
				continue;
			
			Diagnostics.AddRange(diagnostics);
			if (diagnostics.Any(IsError))
				failed.Add(node);
		}
		
		foreach (var node in brokenUsers.Concat(failed))
			containment.Mark(node);
		
		_checked.Clear();
		_inlineDeclarations.Clear();
		_inlinedUses.Clear();
	}
	
	private HashSet<IResolvedDeclarationNode> AttachInlinedUses()
	{
		var errors = _checked.Where(static entry => entry.Diagnostics.Any(IsError))
			.Select(static entry => entry.Node)
			.ToHashSet();
		
		var broken = _inlineDeclarations
			.Where(entry => containment.IsBroken(entry.Value) || errors.Contains(entry.Value))
			.Select(static entry => entry.Key)
			.ToHashSet();
		
		var changed = true;
		while (changed)
		{
			changed = false;
			foreach (var use in _inlinedUses)
			{
				if (use.User is ResolvedFunctionNode { IsInline: true } user && broken.Contains(use.Operator))
					changed |= broken.Add(user.FunctionInfo.Symbol);
			}
		}
		
		var users = new HashSet<IResolvedDeclarationNode>();
		foreach (var use in _inlinedUses)
		{
			if (broken.Contains(use.Operator))
			{
				users.Add(use.User);
				continue;
			}
			
			use.UserDiagnostics.AddRange(use.Diagnostics);
			if (use.Diagnostics.Any(IsError))
				users.Add(use.User);
		}
		
		return users;
	}
	
	private static bool IsError(Diagnostic diagnostic) => diagnostic.Severity == DiagnosticSeverity.Error;
	
	private readonly record struct InlinedUse
	(
		IResolvedDeclarationNode User,
		List<Diagnostic> UserDiagnostics,
		FunctionSymbol Operator,
		List<Diagnostic> Diagnostics
	);
	
	private void Contain(IResolvedDeclarationNode node, Action check)
	{
		if (containment.IsBroken(node))
			return;
		
		var diagnostics = new List<Diagnostic>();
		var previous = Diagnostics.Redirect(diagnostics);
		var firstVar = _vars.Count;
		var firstLocal = _locals.Count;
		sawInvalid = false;
		var (outerDeclaration, outerDiagnostics) = (currentDeclaration, currentDiagnostics);
		(currentDeclaration, currentDiagnostics) = (node, diagnostics);
		check();
		(currentDeclaration, currentDiagnostics) = (outerDeclaration, outerDiagnostics);
		Diagnostics.Redirect(previous);
		_declaredVars.AddRange(_vars.Skip(firstVar).Select(local => (local, diagnostics)));
		_vars.RemoveRange(firstVar, _vars.Count - firstVar);
		_declaredLocals.AddRange(_locals.Skip(firstLocal).Select(local => (local, diagnostics)));
		_locals.RemoveRange(firstLocal, _locals.Count - firstLocal);
		_checked.Add((node, diagnostics, sawInvalid));
	}
	
	private void ReportUnchangedVars()
	{
		foreach (var (local, diagnostics) in _declaredLocals)
		{
			if (!usedLocals.Contains(local) && !typePool.NeedsDrop(local.Type) &&
			    diagnostics.All(static diagnostic => diagnostic.Severity != DiagnosticSeverity.Error))
				diagnostics.Add(new(DiagnosticSeverity.Hint, local.Identifier.SourceLocation,
					$"'{local.Name}' is never used")
				{
					Lint = Lints.UnusedLocal
				});
		}
		
		foreach (var (local, diagnostics) in _declaredVars)
		{
			if (!_changedVars.Contains(local) && (usedLocals.Contains(local) || typePool.NeedsDrop(local.Type)) &&
			    diagnostics.All(static diagnostic => diagnostic.Severity != DiagnosticSeverity.Error))
				diagnostics.Add(new(DiagnosticSeverity.Hint, local.Identifier.SourceLocation,
					$"'{local.Name}' is never changed")
				{
					Fixes = _varKeywords.TryGetValue(local, out var keyword)
						? [DiagnosticFix.Replace("Change to 'val'", keyword.SourceLocation, "val")]
						: [],
					Lint = Lints.NeverChanged
				});
		}
		
		_declaredVars.Clear();
		_changedVars.Clear();
		_varKeywords.Clear();
		_declaredLocals.Clear();
	}
	
	private void MarkChanged(IResolvedExpressionNode place)
	{
		if (FindWrittenLocal(place) is { } local)
			_changedVars.Add(local);
	}
	
	private static LocalVariableSymbol? FindWrittenLocal(IResolvedExpressionNode place) => place switch
	{
		ResolvedVarExpressionNode { Symbol: LocalVariableSymbol local } => FindCapturedLocal(local),
		ResolvedAccessExpressionNode { Member: FieldSymbol } e => FindWrittenLocal(e.Target),
		ResolvedIndexerExpressionNode { Target.Type: ArrayType } e => FindWrittenLocal(e.Target),
		ResolvedAssignmentExpressionNode e => FindWrittenLocal(e.Left),
		ResolvedUnaryOpExpressionNode
		{
			Operation.Op: TokenType.OpStar,
			Operand: ResolvedVarExpressionNode { Symbol: LocalVariableSymbol { Captured: LocalVariableSymbol } local }
		} => FindCapturedLocal(local),
		_ => null
	};
	
	private static LocalVariableSymbol FindCapturedLocal(LocalVariableSymbol local) =>
		local.Captured is LocalVariableSymbol captured ? FindCapturedLocal(captured) : local;
	
	private void VisitNode(IResolvedStatementNode node) => ((IResolvedStatementNodeVisitor)this).Visit(node);
	private void VisitNode(IResolvedDeclarationNode node) => ((IResolvedDeclarationNodeVisitor)this).Visit(node);
	private void VisitNode(IResolvedExpressionNode node) => ((IResolvedExpressionNodeVisitor)this).Visit(node);
	
	public void Visit(ResolvedFileNode node)
	{
		currentFile = node.Symbol;
		foreach (var declaration in node.Declarations)
			VisitNode(declaration);
	}
	
	public void Visit(ResolvedFunctionNode node)
	{
		if (node.Body is not IResolvedStatementNode statement)
			return;
		
		if (node.IsInline)
			_inlineDeclarations[node.FunctionInfo.Symbol] = node;
		
		Contain(node, () =>
		{
			_returns.Push((node.FunctionInfo.Signature.ReturnType, node.FunctionInfo.Symbol));
			VisitNode(statement);
			_returns.Pop();
			if (TypePool.FoldsAsConstant(node.FunctionInfo.Symbol))
				evaluator.FoldFunction(node.FunctionInfo.Symbol);
		});
	}
	
	public void Visit(ResolvedRecordNode node)
	{
		currentType = node.Symbol;
		foreach (var member in node.Members)
			VisitNode(member);
		
		currentType = null;
	}
	
	public void Visit(ResolvedFieldNode node)
	{
	}
	
	public void Visit(ResolvedTraitNode node)
	{
		currentType = node.Symbol.Self;
		foreach (var member in node.Members)
			VisitNode(member);
		
		currentType = null;
	}
	
	public void Visit(ResolvedImplNode node)
	{
		currentType = node.Target;
		foreach (var member in node.Members)
			VisitNode(member);
		
		currentType = null;
	}
	
	public void Visit(ResolvedEnumNode node)
	{
		currentType = node.Symbol;
		foreach (var member in node.Members)
			VisitNode(member);
		
		currentType = null;
	}
	
	public void Visit(ResolvedExternalFunctionNode node)
	{
	}
	
	public void Visit(ResolvedGlobalNode node)
	{
		if (node.Info.Initializer is { } initializer)
			Contain(node, () => CheckGlobal(node, initializer));
	}
	
	private void CheckGlobal(ResolvedGlobalNode node, IResolvedExpressionNode initializer)
	{
		if (initializer is ResolvedUndefExpressionNode)
		{
			Diagnostics.Add(new(DiagnosticSeverity.Error, initializer.Syntax.SourceLocation,
				$"Cannot use 'undef' on {DescribeGlobals(node.Info.Symbol)}"));
			
			return;
		}
		
		VisitNode(initializer);
		if (node.Info.Value is not null || FindNonConstant(initializer) is not { } blocking)
			return;
		
		if (typePool.HoldsBorrows(node.Info.Type))
			Diagnostics.Add(new(DiagnosticSeverity.Error,
				node.Syntax is GlobalNode global ? global.Type.SourceLocation : blocking.Syntax.SourceLocation,
				$"Cannot store borrows in {(node.Info.Symbol.ContainingType is null ? "module" : "static")} values"));
		else
			Diagnostics.Add(new(DiagnosticSeverity.Error, blocking.Syntax.SourceLocation,
				$"The initial value of '{node.Info.Symbol.Name}' must be a constant"));
	}
	
	public void Visit(ResolvedBlockStatementNode node)
	{
		foreach (var statement in node.Statements)
			VisitNode(statement);
	}
	
	public void Visit(ResolvedDeferStatementNode node)
	{
		var outer = (breakDepth, continueDepth, deferLabels);
		(breakDepth, continueDepth, deferLabels) = (0, 0, []);
		VisitNode(node.Body);
		(breakDepth, continueDepth, deferLabels) = outer;
	}
	
	public void Visit(ResolvedBreakExpressionNode node) => CheckJump(node, node.Label, breakDepth, "break");
	
	public void Visit(ResolvedContinueExpressionNode node) => CheckJump(node, node.Label, continueDepth, "cont");
	
	private void CheckJump(IResolvedExpressionNode node, LabelSymbol? label, int depth, string keyword)
	{
		var leavesDefer = deferLabels is not null && (label is null ? depth <= 0 : !deferLabels.Contains(label));
		if (leavesDefer)
			Diagnostics.Add(new(DiagnosticSeverity.Error, node.Syntax.SourceLocation,
				$"Cannot use '{keyword}' to leave 'defer'"));
		else if (depth <= 0)
			Diagnostics.Add(new(DiagnosticSeverity.Error, node.Syntax.SourceLocation,
				$"Cannot use '{keyword}' outside loops"));
	}
	
	public void Visit(ResolvedExpressionStatementNode node)
	{
		if (!IsAllowedAsStatement(node.Expression))
			Diagnostics.Add(new(DiagnosticSeverity.Error, node.Syntax.SourceLocation,
				"Cannot use values as statements"));
		
		// ^Need to check for purity of expressions. Pure expressions as statements is either an error or a warning
		VisitNode(node.Expression);
	}
	
	public void Visit(ResolvedDropStatementNode node)
	{
		var target = node.Target;
		if (target is ResolvedInvalidExpressionNode)
			return;
		
		if (!IsThroughPointer(target))
			Diagnostics.Add(new(DiagnosticSeverity.Error, target.Syntax.SourceLocation,
				"Cannot use 'drop' except through pointers"));
		else if (target.Type is not DynType && !typePool.NeedsDrop(target.Type))
			Diagnostics.Add(new(DiagnosticSeverity.Error, target.Syntax.SourceLocation,
				$"'{target.Type.Name}' has no destructor"));
		
		VisitNode(target);
	}
	
	public void Visit(ResolvedIfStatementNode node)
	{
		VisitNode(node.Condition);
		VisitNode(node.Then);
		
		if (node.Else is { } @else)
			VisitNode(@else);
	}
	
	public void Visit(ResolvedInvalidStatementNode node) => sawInvalid = true;
	
	public void Visit(ResolvedMatchStatementNode node)
	{
		if (node.IsMut)
			CheckMutPlace(node.Value);
		
		ReportRedundantOwn(node.Value);
		VisitNode(node.Value);
		foreach (var arm in node.Arms)
		{
			VisitPatterns(arm.Patterns, arm.Guard);
			VisitNode(arm.Body);
		}
	}
	
	private void VisitPatterns(IEnumerable<ResolvedPattern> patterns, IResolvedExpressionNode? guard)
	{
		foreach (var pattern in patterns)
			VisitPattern(pattern);
		
		if (guard is not null)
			VisitNode(guard);
	}
	
	private void VisitPattern(ResolvedPattern pattern)
	{
		if (pattern.Test is { } test)
			VisitNode(test);
		
		foreach (var element in pattern.Elements.OfType<ResolvedPattern>())
			VisitPattern(element);
	}
	
	public void Visit(ResolvedMatchExpressionNode node)
	{
		if (node.IsMut)
			CheckMutPlace(node.Value);
		
		ReportRedundantOwn(node.Value);
		VisitNode(node.Value);
		foreach (var arm in node.Arms)
		{
			VisitPatterns(arm.Patterns, arm.Guard);
			VisitNode(arm.Value);
			CheckConsumed(arm.Value);
		}
	}
	
	public void Visit(ResolvedQuestionExpressionNode node)
	{
		VisitNode(node.Operand);
		CheckConsumed(node.Operand);
		if (deferLabels is not null)
		{
			Diagnostics.Add(new(DiagnosticSeverity.Error, node.Syntax.SourceLocation, "Cannot use '?' in 'defer'"));
			return;
		}
		
		var (breaks, continues) = (breakDepth, continueDepth);
		(breakDepth, continueDepth) = (0, 0);
		var captured = new List<Diagnostic>();
		var previous = Diagnostics.Redirect(captured);
		if (node.Body is { } body)
			VisitNode(body);
		else if (node.Statement is { } statement)
			VisitNode(statement);
		
		Diagnostics.Redirect(previous);
		(breakDepth, continueDepth) = (breaks, continues);
		if (currentDeclaration is { } user)
			_inlinedUses.Add(new(user, currentDiagnostics, node.Operator, captured));
	}
	
	public void Visit(ResolvedReturnExpressionNode node)
	{
		if (node.HasUnknownTarget)
			return;
		
		if (deferLabels is not null)
			Diagnostics.Add(new(DiagnosticSeverity.Error, node.Syntax.SourceLocation, "Cannot use 'ret' in 'defer'"));
		
		var (expected, function) = _returns.Peek();
		var actual = node.Value?.Type ?? NativeSymbols.Void;
		
		if (actual is not NeverType && !AreTypesCompatible(expected, actual))
			Diagnostics.Add(new(DiagnosticSeverity.Error, node.Syntax.SourceLocation, node.Value is null
				? $"{DiagnosticReporter.DescribeFunction(function, true)} must return a value"
				: $"Cannot return value of type '{actual.Name}': Expected type '{expected?.Name ?? "void"}'"));
		
		if (node.Value is not { } value)
			return;
		
		if (AddressesLocal(value))
			Diagnostics.Add(new(DiagnosticSeverity.Error, value.Syntax.SourceLocation,
				"Cannot return addresses of locals"));
		
		VisitNode(value);
		CheckConsumed(value);
		CheckBorrowedTemporary(value);
	}
	
	private static bool AddressesLocal(IResolvedExpressionNode value) => value switch
	{
		ResolvedConversionExpressionNode { Source.Type: PointerType } conversion => AddressesLocal(conversion.Source),
		ResolvedUnaryOpExpressionNode { Operation.Op: TokenType.OpAt } address => IsLocalStorage(address.Operand),
		_ => false
	};
	
	private static bool IsLocalStorage(IResolvedExpressionNode place) => place switch
	{
		ResolvedVarExpressionNode { Symbol: LocalVariableSymbol local } => local is
			{ IsBorrowBinding: false, IsMutBinding: false, IsConstant: false },
		ResolvedVarExpressionNode { Symbol: ParameterSymbol parameter } => parameter is
			{ Mode: ParameterMode.Value, IsDestructorSelf: false },
		ResolvedAccessExpressionNode { Member: FieldSymbol, Target: var target } => target.Type is not
			(PointerType or BorrowType) && IsLocalStorage(target),
		ResolvedIndexerExpressionNode { Target: { Type: ArrayType } target } => IsLocalStorage(target),
		_ => false
	};
	
	private void ReportRedundantOwn(IResolvedExpressionNode value)
	{
		if (value is ResolvedOwnExpressionNode { Syntax: OwnExpressionNode syntax } owned &&
		    IsOwnedLocally(owned.Value))
			Diagnostics.Add(DiagnosticFix.Redundant(syntax.Keyword.SourceLocation));
	}
	
	private static bool IsOwnedLocally(IResolvedExpressionNode place) => place switch
	{
		ResolvedAccessExpressionNode { Member: FieldSymbol } node =>
			node.Target.Type is not RecordSymbol { HasDestructor: true } && IsOwnedLocally(node.Target),
		ResolvedIndexerExpressionNode { Target.Type: ArrayType } node => IsOwnedLocally(node.Target),
		ResolvedVarExpressionNode { Symbol: LocalVariableSymbol { IsBorrowBinding: false } } or
			ResolvedVarExpressionNode { Symbol: ParameterSymbol { Mode: ParameterMode.Value } } => true,
		_ => false
	};
	
	public void Visit(ResolvedVarStatementNode node)
	{
		if (node.Symbol is { IsSynthesized: false, Name: not "_" })
			_locals.Add(node.Symbol);
		
		if (node.Initializer is { } initializer)
		{
			if (node.Symbol.IsMutable)
			{
				_vars.Add(node.Symbol);
				if (node.Syntax is VarStatementNode { Keyword: { } keyword })
					_varKeywords[node.Symbol] = keyword;
			}
			
			// Special case: If undef, don't check (it will throw an error)
			if (initializer is not ResolvedUndefExpressionNode)
			{
				VisitNode(initializer);
				CheckConsumed(initializer);
				CheckBorrowedTemporary(initializer);
			}
		}
	}
	
	public void Visit(ResolvedWhileStatementNode node)
	{
		VisitNode(node.Condition);
		VisitLoopBody(node.Body, node.Label);
	}
	
	public void Visit(ResolvedDoWhileStatementNode node)
	{
		VisitNode(node.Condition);
		VisitLoopBody(node.Body, node.Label);
	}
	
	public void Visit(ResolvedLoopStatementNode node) => VisitLoopBody(node.Body, node.Label);
	
	public void Visit(ResolvedRangeForStatementNode node)
	{
		VisitNode(node.Start);
		VisitNode(node.End);
		if (node.Source is { } source)
			VisitNode(source.Value);
		
		if (node.Element is { } element)
			VisitNode(element.Value);
		
		VisitLoopBody(node.Body, node.Label);
	}
	
	public void Visit(ResolvedCursorForStatementNode node)
	{
		VisitNode(node.Cursor.Value);
		CheckConsumed(node.Cursor.Value);
		VisitNode(node.Step);
		if (node.Element is { } element)
			VisitNode(element.Value);
		
		VisitLoopBody(node.Body, node.Label);
	}
	
	private void VisitLoopBody(IResolvedStatementNode body, LabelSymbol? label)
	{
		if (label is not null)
			deferLabels?.Add(label);
		
		continueDepth++;
		breakDepth++;
		VisitNode(body);
		breakDepth--;
		continueDepth--;
	}
	
	private bool AreTypesCompatible(TypeSymbol? expected, TypeSymbol? actual) => expected == actual;
	
	internal static bool IsLValue(IResolvedExpressionNode expression) => expression switch
	{
		ResolvedVarExpressionNode => true,
		ResolvedGlobalExpressionNode => true,
		ResolvedAccessExpressionNode { Member: FieldSymbol } e => IsLValue(e.Target),
		ResolvedIndexerExpressionNode { Target.Type: StringType } => true,
		ResolvedIndexerExpressionNode e => IsLValue(e.Target),
		ResolvedUnaryOpExpressionNode { Operation.Op: TokenType.OpStar } => true,
		ResolvedAssignmentExpressionNode e => IsLValue(e.Left),
		ResolvedConversionExpressionNode { Source.Type: FunctionType { Shared: { } shared } } e when
			e.Type == shared => IsLValue(e.Source),
		_ => false
	};
	
	private bool IsAllowedAsStatement(IResolvedExpressionNode expression) => expression switch
	{
		ResolvedFunctionCallExpressionNode call => !IsGetterCall(call),
		ResolvedIndirectCallExpressionNode => true,
		ResolvedConstructorCallExpressionNode => true,
		ResolvedAssignmentExpressionNode => true,
		ResolvedPropertyAssignmentExpressionNode => true,
		ResolvedReturnExpressionNode or ResolvedBreakExpressionNode or ResolvedContinueExpressionNode => true,
		ResolvedAtomicExpressionNode => true,
		ResolvedErasedCallExpressionNode => true,
		ResolvedTrapExpressionNode => true,
		ResolvedQuestionExpressionNode { Body: null } => true,
		_ => false
	};
	
	private static bool IsGetterCall(IResolvedExpressionNode node) => node is ResolvedFunctionCallExpressionNode
	{
		Function.Symbol: { Property.Getter: FunctionAccessor { Function: var getter } } function
	} && getter == function;
	
	private void ReportZeroDivisor(IResolvedExpressionNode divisor)
	{
		if (evaluator.IsZero(divisor))
			Diagnostics.Add(new(DiagnosticSeverity.Error, divisor.Syntax.SourceLocation, "Division by zero"));
	}
	
	private static VariableSymbol? FindImmutableBinding(IResolvedExpressionNode place) => place switch
	{
		ResolvedVarExpressionNode { Symbol: LocalVariableSymbol { IsMutable: false } local } => local,
		ResolvedUnaryOpExpressionNode
		{
			Operation.Op: TokenType.OpStar,
			Operand: ResolvedVarExpressionNode
			{
				Symbol: LocalVariableSymbol { IsBorrowBinding: true, IsMutBinding: false } local
			}
		} => local,
		ResolvedVarExpressionNode { Symbol: ParameterSymbol { Mode: ParameterMode.Imm } parameter } => parameter,
		ResolvedGlobalExpressionNode { Symbol: { IsMutable: false } global } => global,
		ResolvedAccessExpressionNode { Member: FieldSymbol } e => FindImmutableBinding(e.Target),
		ResolvedIndexerExpressionNode { Target.Type: ArrayType } e => FindImmutableBinding(e.Target),
		_ => null
	};
	
	private static bool IsDeferredWrite(ResolvedAssignmentExpressionNode node) =>
		node is { Left: ResolvedVarExpressionNode { Symbol: LocalVariableSymbol { IsDeferred: true } } };
	
	private static string DescribeImmutableWrite(IResolvedExpressionNode place, VariableSymbol binding) =>
		binding switch
		{
			LocalVariableSymbol { Captured: LocalVariableSymbol { IsDeferred: true } } =>
				"Cannot assign values in closures",
			LocalVariableSymbol { IsDeferred: true } when place is not ResolvedVarExpressionNode =>
				"Cannot assign parts of values",
			_ => $"Cannot reassign {DescribeImmutable(binding)}"
		};
	
	private static string DescribeImmutable(VariableSymbol binding) => binding switch
	{
		LocalVariableSymbol { Captured: { } captured } => DescribeImmutable(captured),
		LocalVariableSymbol { IsLoopBinding: true } => "read-only loop variables",
		LocalVariableSymbol { IsPatternBinding: true } => "read-only pattern bindings",
		ParameterSymbol => "read-only parameters",
		_ => "values"
	};
	
	private IResolvedExpressionNode? FindNonConstant(IResolvedExpressionNode node)
	{
		if (evaluator.EvaluateRequired(node) is not null)
			return null;
		
		if (!CanFold(node))
			return node;
		
		return ConstantEvaluator.GetOperands(node).Select(FindNonConstant).FirstOrDefault(static n => n is not null) ??
		       (evaluator.FindConstantError(node) is null ? node : null);
	}
	
	private static bool CanFold(IResolvedExpressionNode node) => node switch
	{
		ResolvedUnaryOpExpressionNode { Operation: NativeImpl { Op: not (TokenType.OpAt or TokenType.OpStar) } } =>
			true,
		ResolvedUnaryOpExpressionNode => false,
		ResolvedBinaryOpExpressionNode { Operation: NativeImpl } => true,
		ResolvedBinaryOpExpressionNode => false,
		ResolvedChainedExpressionNode n => n.Links.All(static link => link.Function is null),
		_ => true
	};
	
	public void Visit(ResolvedAccessExpressionNode node)
	{
		VisitNode(node.Target);
	}
	
	public void Visit(ResolvedArrayExpressionNode node)
	{
		foreach (var value in node.Values)
		{
			VisitNode(value);
			CheckConsumed(value);
		}
	}
	
	public void Visit(ResolvedArrayBuildExpressionNode node)
	{
		VisitNode(node.Make);
		VisitNode(node.Length);
	}
	
	public void Visit(ResolvedPackExpressionNode node)
	{
		foreach (var value in node.Values)
		{
			VisitNode(value);
			CheckConsumed(value);
		}
	}
	
	public void Visit(ResolvedAtomicExpressionNode node)
	{
		if (node.Pointer is { } pointer)
			VisitNode(pointer);
		
		if (node.Expected is { } expected)
			VisitNode(expected);
		
		if (node.Value is { } value)
			VisitNode(value);
	}
	
	public void Visit(ResolvedInterpolatedStringExpressionNode node)
	{
		foreach (var value in node.Values)
			VisitNode(value);
	}
	
	public void Visit(ResolvedFStrExpressionNode node)
	{
		if (node.Text is { } text)
			VisitNode(text);
		
		foreach (var value in node.Values)
			VisitNode(value);
	}
	
	public void Visit(ResolvedFStrPartExpressionNode node)
	{
		VisitNode(node.Target);
		VisitNode(node.Index);
	}
	
	public void Visit(ResolvedAssignmentExpressionNode node)
	{
		MarkChanged(node.Left);
		if (node.Left is ResolvedAccessExpressionNode { Member: PropertySymbol { Setter: null } })
			Diagnostics.Add(new(DiagnosticSeverity.Error, node.Left.Syntax.SourceLocation,
				"Cannot reassign read-only properties"));
		else if (!IsLValue(node.Left))
			Diagnostics.Add(new(DiagnosticSeverity.Error, node.Left.Syntax.SourceLocation,
				$"Cannot assign to {DescribeUnstored(node.Left)}"));
		else if (ReportUnwritable(node.Left) is { } unwritable)
			Diagnostics.Add(unwritable);
		else if (FindReadOnlyOperator(node.Left) is var (owner, name))
			Diagnostics.Add(new(DiagnosticSeverity.Error, node.Left.Syntax.SourceLocation,
				$"'{owner.Name}' has no writable '{name}'"));
		else if (IsThroughReadOnlyBorrow(node.Left))
			Diagnostics.Add(new(DiagnosticSeverity.Error, node.Left.Syntax.SourceLocation,
				"Cannot write through read-only borrows"));
		else if (FindIndexedString(node.Left) is { } text)
			Diagnostics.Add(new(DiagnosticSeverity.Error, node.Left.Syntax.SourceLocation,
				$"Cannot write through '{text.Name}'"));
		else if (!IsDeferredWrite(node) && FindImmutableBinding(node.Left) is { } binding)
			Diagnostics.Add(new(DiagnosticSeverity.Error, node.Left.Syntax.SourceLocation,
				DescribeImmutableWrite(node.Left, binding)));
		else if (node.IsOwnStore)
			CheckOwnStore(node);
		
		if (node.Op.Type is TokenType.OpSlashEqual or TokenType.OpPercentEqual)
			ReportZeroDivisor(node.Right);
		
		VisitNode(node.Left);
		VisitNode(node.Right);
		if (node.Operation is not null)
			return;
		
		CheckConsumed(node.Right);
		CheckBorrowedTemporary(node.Right);
	}
	
	public void Visit(ResolvedPropertyExpressionNode node) => throw new InvalidOperationException();
	
	public void Visit(ResolvedPropertyAssignmentExpressionNode node)
	{
		if (node.Receiver is { } receiver)
		{
			if (node.Getter.Signature.GetMode(0) == ParameterMode.Mut ||
			    node.Setter.Signature.GetMode(0) == ParameterMode.Mut)
				CheckMutPlace(receiver);
			
			VisitNode(receiver);
		}
		
		if (node.Operation is not null && node.Op.Type is TokenType.OpSlashEqual or TokenType.OpPercentEqual)
			ReportZeroDivisor(node.Right);
		
		VisitNode(node.Right);
	}
	
	private void CheckOwnStore(ResolvedAssignmentExpressionNode node)
	{
		var own = (OwnExpressionNode)((BinaryOpExpressionNode)node.Syntax).Left;
		if (node.Operation is not null)
			Diagnostics.Add(new(DiagnosticSeverity.Error, own.Keyword.SourceLocation,
				"Cannot use 'own' on compound assignments"));
		else if (!IsThroughPointer(node.Left))
			Diagnostics.Add(new(DiagnosticSeverity.Error, own.SourceLocation,
				"Cannot assign with 'own' except through pointers"));
		else if (node.Type is not InvalidType && !typePool.NeedsDrop(node.Type))
			Diagnostics.Add(DiagnosticFix.Redundant(own.Keyword.SourceLocation));
	}
	
	public void Visit(ResolvedBinaryOpExpressionNode node)
	{
		if (node.Operation is NativeImpl { Op: TokenType.OpSlash or TokenType.OpPercent })
			ReportZeroDivisor(node.Right);
		
		if (node.Operation is PointerDifferenceImpl { PointerType.BaseType: var element } &&
		    element != NativeSymbols.Void && element != NativeSymbols.Invalid && evaluator.HasNoSize(element))
			Diagnostics.Add(new(DiagnosticSeverity.Error, node.Syntax.SourceLocation,
				$"Cannot subtract pointers to zero-size type '{element.Name}'"));
		
		VisitNode(node.Left);
		VisitNode(node.Right);
		if (evaluator.FindOverflowingOperation(node) is { } operation)
			ReportOverflow(node, operation);
	}
	
	private void ReportOverflow(IResolvedExpressionNode node, string operation) =>
		Diagnostics.Add(new(DiagnosticSeverity.Error, node.Syntax.SourceLocation,
			$"{operation} overflows '{node.Type.Name}'"));
	
	public void Visit(ResolvedChainedExpressionNode node)
	{
		foreach (var operand in node.Operands)
			VisitNode(operand);
		
		for (var i = 0; i < node.Links.Length; i++)
		{
			if (node.Links[i].Function is not { } function)
				continue;
			
			for (var j = 0; j < 2; j++)
			{
				if (function.Signature.GetMode(j) == ParameterMode.Value)
					CheckConsumed(node.Operands[i + j]);
			}
		}
	}
	
	public void Visit(ResolvedConstructorCallExpressionNode node)
	{
		var args = node.Arguments;
		for (var i = 0; i < args.Length; i++)
		{
			var arg = args[i];
			VisitNode(arg);
			CheckOwnArgument(node.Syntax, arg, node.Function.Signature, i + 1, node.Function.Symbol.Parameters);
			
			if (node.Function.Signature.GetMode(i + 1) == ParameterMode.Value)
				CheckConsumed(arg);
		}
	}
	
	public void Visit(ResolvedConversionExpressionNode node)
	{
		if (node.Conversion is EnumConversion { To: EnumSymbol { IsExternal: false } enumType } &&
		    evaluator.Evaluate(node.Source) is IntegerConstant { Value: var value } && evaluator.Evaluate(node) is null)
			Diagnostics.Add(new(DiagnosticSeverity.Error, node.Source.Syntax.SourceLocation,
				$"'{enumType.Name}' has no case with the value {value}"));
		
		VisitNode(node.Source);
		if (evaluator.FindLostConstant(node) is not var (lost, target))
			return;
		
		Diagnostics.Add(new(DiagnosticSeverity.Error, node.Syntax.SourceLocation,
			$"'{lost}' doesn't fit in '{target.Name}'"));
	}
	
	private static string DescribeMatchValue(Constant constant) => constant switch
	{
		IntegerConstant integer => integer.Value.ToString(),
		BoolConstant flag => flag.Value ? "true" : "false",
		ZeroConstant { Type: IntegerType } => "0",
		ZeroConstant { Type: var type } when type == NativeSymbols.Bool => "false",
		_ => "null"
	};
	
	public void Visit(ResolvedFunctionCallExpressionNode node)
	{
		var args = node.Arguments;
		var signature = node.Function.Signature;
		for (var i = 0; i < args.Length; i++)
		{
			var arg = args[i];
			VisitNode(arg);
			if (i >= signature.ParameterTypes.Length)
				continue;
			
			CheckImmArgument(node.Syntax, arg, signature.GetMode(i),
				i == 0 && node.Function.Symbol.Kind == FunctionKind.Method);
			
			if (i > 0 || node.Function.Symbol.Kind != FunctionKind.Method)
				CheckOwnArgument(node.Syntax, arg, signature, i, node.Function.Symbol.Parameters);
			
			if (signature.GetMode(i) == ParameterMode.Value)
				CheckConsumed(arg);
		}
	}
	
	private static bool NamesPlace(IExpressionNode syntax) => syntax is VarExpressionNode or AccessExpressionNode
		or IndexerExpressionNode or UnaryOpExpressionNode { Op.Type: TokenType.OpStar };
	
	private void CheckImmArgument(IExpressionNode call, IResolvedExpressionNode arg, ParameterMode mode,
		bool isReceiver)
	{
		if (mode == ParameterMode.Imm && !isReceiver && call is CallExpressionNode { Arguments: var written } &&
		    written.Contains(arg.Syntax) && NamesPlace(arg.Syntax) && IsLValue(arg))
			Diagnostics.Add(new(DiagnosticSeverity.Error, arg.Syntax.SourceLocation,
				"Cannot borrow arguments implicitly"));
	}
	
	private void CheckOwnArgument(IExpressionNode call, IResolvedExpressionNode arg, FunctionSignature signature,
		int index, IReadOnlyList<ParameterSymbol> parameters) =>
		CheckOwnArgument(call, arg, signature.GetMode(index), index < parameters.Count ? parameters[index].Name : null,
			signature.HasVariadicParameter && index >= signature.FixedCount);
	
	private void CheckOwnArgument(IExpressionNode call, IResolvedExpressionNode arg, ParameterMode mode, string? name,
		bool isPacked)
	{
		if (mode != ParameterMode.Value && !isPacked && arg.Syntax is OwnExpressionNode own &&
		    IsWrittenArgument(call, own))
			Diagnostics.Add(new(DiagnosticSeverity.Error, own.Keyword.SourceLocation, name is null
				? "Only an argument to a by-value parameter can be marked 'own'"
				: $"'{name}' isn't a by-value parameter"));
	}
	
	private static bool IsWrittenArgument(IExpressionNode call, IExpressionNode argument) => call switch
	{
		CallExpressionNode node => node.Arguments.Contains(argument),
		IndexerExpressionNode node => node.Arguments.Contains(argument),
		BinaryOpExpressionNode node => node.Left == argument || node.Right == argument,
		UnaryOpExpressionNode node => node.Operand == argument,
		_ => false
	};
	
	public void Visit(ResolvedFunctionReferenceExpressionNode node) => _functionValues.Add(node.Function.Symbol);
	
	public void Visit(ResolvedClosureExpressionNode node)
	{
	}
	
	public void Visit(ResolvedOwnExpressionNode node)
	{
		var location = node.Value.Syntax.SourceLocation;
		var place = SkipAssignment(node.Value);
		if (!IsLValue(place))
			Diagnostics.Add(new(DiagnosticSeverity.Error, location, $"Cannot move {DescribeUnstored(place)}"));
		else if (FindGlobal(place) is { } global)
			Diagnostics.Add(new(DiagnosticSeverity.Error, location, $"Cannot move {DescribeGlobals(global)}"));
		else if (IsThroughBorrow(place))
			Diagnostics.Add(new(DiagnosticSeverity.Error, location, "Cannot move borrowed values"));
		else if (!typePool.IsCopy(node.Value.Type) && ReportUnwritable(place) is { } unwritable)
			Diagnostics.Add(unwritable);
		
		VisitNode(node.Value);
	}
	
	private void CheckConsumed(IResolvedExpressionNode value)
	{
		ReportRedundantOwn(value);
		var place = SkipAssignment(value);
		if (value is ResolvedOwnExpressionNode || !IsLValue(place) || typePool.IsCopy(value.Type))
			return;
		
		if (FindGlobal(place) is { } global)
			Diagnostics.Add(new(DiagnosticSeverity.Error, value.Syntax.SourceLocation,
				$"Cannot move {DescribeGlobals(global)}"));
		else if (IsThroughBorrow(place))
			Diagnostics.Add(new(DiagnosticSeverity.Error, value.Syntax.SourceLocation, "Cannot move borrowed values"));
		else if (IsThroughPointer(place))
			Diagnostics.Add(new(DiagnosticSeverity.Error, value.Syntax.SourceLocation,
				$"Cannot move '{value.Type.Name}' values implicitly"));
		else if (ReportUnwritable(place) is { } unwritable)
			Diagnostics.Add(unwritable);
	}
	
	private Diagnostic? ReportUnwritable(IResolvedExpressionNode place) => place switch
	{
		ResolvedAccessExpressionNode { Member: FieldSymbol field } node =>
			ReportUnwritable(node.Target.Type, field, GetMemberLocation(node.Syntax)) ?? ReportUnwritable(node.Target),
		ResolvedIndexerExpressionNode { Target.Type: ArrayType } node => ReportUnwritable(node.Target),
		ResolvedGlobalExpressionNode { Symbol: { ContainingType: { } owner } global } node =>
			modules.IsAccessible(owner, global.WriteVisibility, currentFile, currentType)
				? null
				: DiagnosticReporter.ReportReadOnly(GetMemberLocation(node.Syntax), global.Name,
					global.WriteVisibility),
		_ => null
	};
	
	private Diagnostic? ReportUnwritable(TypeSymbol owner, FieldSymbol field, SourceLocation location)
	{
		if (!modules.IsAccessible(owner, field.Visibility, currentFile, currentType))
			return DiagnosticReporter.ReportHidden(location, field.Name, field.Visibility, true);
		
		return modules.IsAccessible(owner, field.WriteVisibility, currentFile, currentType)
			? null
			: DiagnosticReporter.ReportReadOnly(location, field.Name, field.WriteVisibility);
	}
	
	private static SourceLocation GetMemberLocation(IExpressionNode syntax) =>
		syntax is AccessExpressionNode access ? access.Member.SourceLocation : syntax.SourceLocation;
	
	internal static string DescribeUnstored(IResolvedExpressionNode place) =>
		IsGetterCall(place) ? "properties" : "unstored values";
	
	private static GlobalSymbol? FindGlobal(IResolvedExpressionNode place) => place switch
	{
		ResolvedGlobalExpressionNode node => node.Symbol,
		ResolvedAccessExpressionNode { Member: FieldSymbol } node => FindGlobal(node.Target),
		ResolvedIndexerExpressionNode { Target.Type: ArrayType } node => FindGlobal(node.Target),
		_ => null
	};
	
	private static string DescribeGlobals(GlobalSymbol global) =>
		$"{(global.ContainingType is null ? "module" : "static")} {(global.IsMutable ? "variables" : "values")}";
	
	private void CheckBorrowedTemporary(IResolvedExpressionNode value)
	{
		if (value is ResolvedBorrowExpressionNode { IsImplicit: true } borrow &&
		    !IsLValue(SkipAssignment(borrow.Place)))
			Diagnostics.Add(new(DiagnosticSeverity.Error, value.Syntax.SourceLocation,
				$"Cannot borrow {DescribeUnstored(borrow.Place)}"));
	}
	
	private static IResolvedExpressionNode SkipAssignment(IResolvedExpressionNode value) =>
		value is ResolvedAssignmentExpressionNode assignment ? assignment.Left : value;
	
	private static bool IsThroughPointer(IResolvedExpressionNode place) => place switch
	{
		ResolvedAccessExpressionNode n => IsThroughPointer(n.Target),
		ResolvedIndexerExpressionNode n => IsThroughPointer(n.Target),
		ResolvedUnaryOpExpressionNode { Operation.Op: TokenType.OpStar } n => n.Operand is not ResolvedVarExpressionNode
		{
			Symbol: ParameterSymbol { Mode: ParameterMode.Mut } or LocalVariableSymbol { IsBorrowBinding: true }
		} && n.Operand.Type is not BorrowType,
		_ => false
	};
	
	private static bool IsThroughBorrow(IResolvedExpressionNode place) => place switch
	{
		ResolvedAccessExpressionNode n => IsThroughBorrow(n.Target),
		ResolvedIndexerExpressionNode n => IsThroughBorrow(n.Target),
		ResolvedUnaryOpExpressionNode { Operation.Op: TokenType.OpStar } n => n.Operand.Type is BorrowType,
		_ => false
	};
	
	private static TypeSymbol? FindIndexedString(IResolvedExpressionNode place) =>
		place is ResolvedIndexerExpressionNode { Target.Type: StringType type } ? type : null;
	
	private static bool IsConstantPlace(IResolvedExpressionNode place) => place switch
	{
		ResolvedVarExpressionNode { Symbol: LocalVariableSymbol { IsConstant: true } } => true,
		ResolvedGlobalExpressionNode { Symbol.IsConstant: true } => true,
		ResolvedAccessExpressionNode { Member: FieldSymbol } n => IsConstantPlace(n.Target),
		ResolvedIndexerExpressionNode { Target.Type: ArrayType } n => IsConstantPlace(n.Target),
		_ => false
	};
	
	private static bool IsThroughReadOnlyBorrow(IResolvedExpressionNode place) => place switch
	{
		ResolvedAccessExpressionNode { Member: FieldSymbol } n => IsThroughReadOnlyBorrow(n.Target),
		ResolvedIndexerExpressionNode { Target.Type: ArrayType } n => IsThroughReadOnlyBorrow(n.Target),
		ResolvedUnaryOpExpressionNode { Operation.Op: TokenType.OpStar, Operand.Type: BorrowType borrow } =>
			!borrow.IsMutable,
		_ => false
	};
	
	public void Visit(ResolvedMutArgumentExpressionNode node)
	{
		MarkChanged(node.Place);
		if (FindMutPlaceError(node.Place) is { } error)
			Diagnostics.Add(node.OnlyMutOperator is { } name
				? new(DiagnosticSeverity.Error, error.SourceLocation,
					$"'{node.Place.Type.Name}' has no read-only '{name}'")
				: error);
		
		VisitNode(node.Place);
	}
	
	public void Visit(ResolvedBorrowExpressionNode node)
	{
		if (node.IsMutable)
			CheckMutPlace(node.Place);
		else if (!node.IsImplicit || IsLValue(node.Place))
			CheckBorrowedPlace(node.Place);
		
		VisitNode(node.Place);
	}
	
	private void CheckBorrowedPlace(IResolvedExpressionNode place)
	{
		var location = place.Syntax.SourceLocation;
		if (!IsLValue(SkipAssignment(place)))
			Diagnostics.Add(new(DiagnosticSeverity.Error, location, $"Cannot borrow {DescribeUnstored(place)}"));
	}
	
	private void CheckMutPlace(IResolvedExpressionNode place)
	{
		MarkChanged(place);
		if (FindMutPlaceError(place) is { } error)
			Diagnostics.Add(error);
	}
	
	private Diagnostic? FindMutPlaceError(IResolvedExpressionNode place)
	{
		if (place is not ResolvedAssignmentExpressionNode && IsLValue(place) &&
		    ReportUnwritable(place) is { } unwritable)
			return unwritable;
		
		var message = place switch
		{
			ResolvedAssignmentExpressionNode assignment =>
				IsDeferredWrite(assignment) && FindImmutableBinding(assignment.Left) is { } deferred
					? $"Cannot mutably borrow {DescribeImmutable(deferred)}"
					: null,
			_ when !IsLValue(place) => $"Cannot mutably borrow {DescribeUnstored(place)}",
			_ when FindReadOnlyOperator(place) is var (owner, name) => $"'{owner.Name}' has no writable '{name}'",
			_ when IsThroughReadOnlyBorrow(place) => "Cannot mutably borrow through read-only borrows",
			_ when FindIndexedString(place) is { } text => $"Cannot mutably borrow through '{text.Name}'",
			_ when FindImmutableBinding(place) is { } binding => $"Cannot mutably borrow {DescribeImmutable(binding)}",
			_ => null
		};
		
		return message is null ? null : new Diagnostic(DiagnosticSeverity.Error, place.Syntax.SourceLocation, message);
	}
	
	private static (TypeSymbol Owner, string Name)? FindReadOnlyOperator(IResolvedExpressionNode place) => place switch
	{
		ResolvedAccessExpressionNode { Member: FieldSymbol } n => FindReadOnlyOperator(n.Target),
		ResolvedIndexerExpressionNode { Target.Type: ArrayType } n => FindReadOnlyOperator(n.Target),
		ResolvedUnaryOpExpressionNode
		{
			Operation.Op: TokenType.OpStar, Operand: ResolvedFunctionCallExpressionNode
			{
				Type: BorrowType { IsMutable: false },
				PlaceOperator: { } op,
				Arguments: [var receiver, ..]
			}
		} => (receiver.Type is BorrowType borrow ? borrow.Target : receiver.Type, op.GetName()),
		_ => null
	};
	
	public void Visit(ResolvedFunctionGroupExpressionNode node)
	{
	}
	
	public void Visit(ResolvedCaseNameExpressionNode node) => throw new InvalidOperationException();
	
	public void Visit(ResolvedEnumCaseExpressionNode node)
	{
		if (node.Type is EnumSymbol { IsMatch: true } enumType && node.Payload is [var payload] &&
		    evaluator.Evaluate(payload) is { } constant and not InvalidConstant)
		{
			var holder = ConstantEvaluator.GetMatchValue(constant) is { } value
				? typePool.FindCase(enumType, value)
				: TypePool.GetElseCase(enumType);
			
			if (holder != node.Case)
				Diagnostics.Add(new(DiagnosticSeverity.Error, payload.Syntax.SourceLocation,
					$"'{enumType.Name}.{node.Case.Name}' can't hold {DescribeMatchValue(constant)}"));
		}
		
		foreach (var value in node.Payload)
		{
			VisitNode(value);
			CheckConsumed(value);
		}
	}
	
	public void Visit(ResolvedIsExpressionNode node)
	{
		if (node.IsMut)
			CheckMutPlace(node.Value);
		
		ReportRedundantOwn(node.Value);
		VisitNode(node.Value);
		VisitPattern(node.Pattern);
	}
	
	public void Visit(ResolvedIndirectCallExpressionNode node)
	{
		VisitNode(node.Target);
		for (var i = 0; i < node.Arguments.Length; i++)
		{
			VisitNode(node.Arguments[i]);
			if (i >= node.FunctionType.ParameterModes.Length)
				continue;
			
			CheckImmArgument(node.Syntax, node.Arguments[i], node.FunctionType.ParameterModes[i], false);
			CheckOwnArgument(node.Syntax, node.Arguments[i], node.FunctionType.ParameterModes[i], null,
				node.FunctionType.HasVariadicParameter && i == node.FunctionType.ParameterTypes.Length - 1);
			
			if (node.FunctionType.ParameterModes[i] == ParameterMode.Value)
				CheckConsumed(node.Arguments[i]);
		}
	}
	
	public void Visit(ResolvedIndexerExpressionNode node)
	{
		if (FindIndexLimit(node.Target) is { } limit &&
		    evaluator.Evaluate(node.Index) is IntegerConstant { Value: var index } && index >= limit)
			Diagnostics.Add(new(DiagnosticSeverity.Error, node.Index.Syntax.SourceLocation,
				$"Index {index} is out of range for '{node.Target.Type.Name}'"));
		
		VisitNode(node.Target);
		VisitNode(node.Index);
	}
	
	private BigInteger? FindIndexLimit(IResolvedExpressionNode target) => target.Type switch
	{
		ArrayType { Length.Sign: >= 0 } array => array.Length,
		StringType when evaluator.Evaluate(target) is StringConstant { Value: var text } &&
		                ConstantEvaluator.GetBytes(text) is { } bytes => bytes.Length,
		_ => null
	};
	
	public void Visit(ResolvedInvalidExpressionNode node) => sawInvalid = true;
	
	public void Visit(ResolvedLiteralExpressionNode node)
	{
	}
	
	public void Visit(ResolvedSizeOfExpressionNode node)
	{
	}
	
	public void Visit(ResolvedValueParameterExpressionNode node)
	{
	}
	
	public void Visit(ResolvedTypeConstantExpressionNode node)
	{
	}
	
	public void Visit(ResolvedAlignOfExpressionNode node)
	{
	}
	
	public void Visit(ResolvedNewExpressionNode node)
	{
	}
	
	public void Visit(ResolvedErasedCallExpressionNode node) => VisitNode(node.Call);
	
	public void Visit(ResolvedTrapExpressionNode node)
	{
	}
	
	public void Visit(ResolvedRecordExpressionNode node)
	{
		foreach (var (field, value) in node.Fields)
		{
			if (ReportUnwritable(node.Type, field, value.Syntax.SourceLocation) is { } unwritable)
				Diagnostics.Add(unwritable);
			
			VisitNode(value);
			CheckConsumed(value);
		}
	}
	
	public void Visit(ResolvedUnaryOpExpressionNode node)
	{
		if (node.Operation?.Op == TokenType.OpAt)
			MarkChanged(node.Operand);
		
		if (node.Operation?.Op == TokenType.OpAt && !IsLValue(SkipAssignment(node.Operand)))
			Diagnostics.Add(new(DiagnosticSeverity.Error, node.Operand.Syntax.SourceLocation,
				$"Cannot take the address of {DescribeUnstored(node.Operand)}"));
		else if (node.Operation?.Op == TokenType.OpAt && IsConstantPlace(SkipAssignment(node.Operand)))
			Diagnostics.Add(new(DiagnosticSeverity.Error, node.Operand.Syntax.SourceLocation,
				"Cannot take the address of constants"));
		else if (node.Operation?.Op == TokenType.OpAt &&
		         ReportUnwritable(SkipAssignment(node.Operand)) is { } unwritable)
			Diagnostics.Add(unwritable);
		
		VisitNode(node.Operand);
		if (evaluator.OverflowsNegation(node))
			ReportOverflow(node, "Negation");
	}
	
	public void Visit(ResolvedUndefExpressionNode node)
	{
		Diagnostics.Add(new(DiagnosticSeverity.Error, node.Syntax.SourceLocation,
			"Cannot use 'undef' outside variable initializers"));
	}
	
	public void Visit(ResolvedVarExpressionNode node)
	{
	}
	
	public void Visit(ResolvedGlobalExpressionNode node)
	{
	}
}