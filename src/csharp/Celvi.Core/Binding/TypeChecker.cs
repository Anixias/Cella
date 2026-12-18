using System.Numerics;
using Celvi.Core.Binding.Constants;
using Celvi.Core.Binding.Conversions;
using Celvi.Core.Binding.Nodes;
using Celvi.Core.Binding.Operations;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;
using Celvi.Diagnostics;

namespace Celvi.Core.Binding;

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
	private const int LargeCopyBytes = 256;
	
	public DiagnosticList Diagnostics { get; } = new();
	public IReadOnlySet<FunctionSymbol> FunctionValues => _functionValues;
	
	private readonly HashSet<FunctionSymbol> _functionValues = [];
	private readonly Stack<(TypeSymbol? Type, FunctionSymbol Function)> _returns = [];
	private readonly List<(IResolvedDeclarationNode Node, List<Diagnostic> Diagnostics, bool IsInvalid)> _checked = [];
	private readonly Dictionary<FunctionSymbol, ResolvedFunctionNode> _inlineDeclarations = [];
	private readonly List<InlinedUse> _inlinedUses = [];
	private readonly KeptAddresses _keptAddresses = new();
	private readonly List<(IResolvedExpressionNode Value, List<Diagnostic> Diagnostics)> _returnedValues = [];
	private IResolvedDeclarationNode? currentDeclaration;
	private List<Diagnostic> currentDiagnostics = [];
	private List<Diagnostic> declarationDiagnostics = [];
	private IResolvedStatementNode? currentStatement;
	private bool isStatementBroken;
	private bool isLeftover;
	private readonly List<LocalVariableSymbol> _vars = [];
	private readonly List<(LocalVariableSymbol Local, List<Diagnostic> Diagnostics)> _declaredVars = [];
	private readonly Dictionary<LocalVariableSymbol, Token> _varKeywords = [];
	private readonly HashSet<LocalVariableSymbol> _changedVars = [];
	private readonly List<LocalVariableSymbol> _locals = [];
	private readonly List<(LocalVariableSymbol Local, List<Diagnostic> Diagnostics)> _declaredLocals = [];
	private readonly List<CheckedStatement> _statements = [];
	private bool sawInvalid;
	private bool isInWhenCall;
	private int continueDepth;
	private int breakDepth;
	private HashSet<LabelSymbol>? deferLabels;
	private FileSymbol currentFile = null!;
	private TypeSymbol? currentType;
	
	public void Check(ResolvedFileNode root) => VisitNode(root);
	
	public void Complete()
	{
		ReportKeptAddresses();
		foreach (var (node, _, isInvalid) in _checked)
		{
			if (isInvalid)
				containment.Skip(node);
		}
		
		var brokenUsers = AttachInlinedUses();
		foreach (var (syntax, _, found, target) in _statements)
		{
			target.AddRange(found);
			if (found.Any(IsError))
				containment.Mark(syntax);
		}
		
		ReportUnchangedVars();
		var failed = new List<IResolvedDeclarationNode>();
		foreach (var (node, diagnostics, _) in _checked)
		{
			if (containment.IsSkipped(node))
				continue;
			
			Diagnostics.AddRange(diagnostics);
			if (diagnostics.Any(IsError))
				failed.Add(node);
		}
		
		foreach (var node in failed)
			containment.Mark(node);
		
		foreach (var node in brokenUsers)
			containment.Skip(node);
		
		_statements.Clear();
		_checked.Clear();
		_inlineDeclarations.Clear();
		_inlinedUses.Clear();
	}
	
	private void ReportKeptAddresses()
	{
		_keptAddresses.Complete();
		foreach (var (value, diagnostics) in _returnedValues)
		{
			diagnostics.AddRange(_keptAddresses.FindLocals(value)
				.Select(static address => new Diagnostic(DiagnosticSeverity.Error, address.Syntax.SourceLocation,
					$"Cannot return {DescribeKept(address)}")));
		}
		
		_returnedValues.Clear();
		foreach (var (address, diagnostics) in _keptAddresses.FindStoredLocals())
			diagnostics.Add(new(DiagnosticSeverity.Error, address.Syntax.SourceLocation,
				$"Cannot keep {DescribeKept(address)}"));
	}
	
	private static string DescribeKept(IResolvedExpressionNode address) => address switch
	{
		ResolvedFStrExpressionNode { Text: null } => "templates with holes",
		ResolvedFStrExpressionNode => "templates of locals",
		ResolvedUnaryOpExpressionNode { Operand: ResolvedTemporaryExpressionNode { Value: var value } } when
			IsConstantPlace(value) => "addresses of constants",
		_ => "addresses of locals"
	};
	
	private HashSet<IResolvedDeclarationNode> AttachInlinedUses()
	{
		var errors = _statements.Where(static entry => entry.Found.Any(IsError))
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
	
	private readonly record struct CheckedStatement
	(
		IStatementNode Syntax,
		IResolvedDeclarationNode Node,
		List<Diagnostic> Found,
		List<Diagnostic> Target
	);
	
	private readonly record struct InlinedUse
	(
		IResolvedDeclarationNode User,
		List<Diagnostic> UserDiagnostics,
		FunctionSymbol Operator,
		List<Diagnostic> Diagnostics
	);
	
	private void Contain(IResolvedDeclarationNode node, Action check)
	{
		if (containment.IsSkipped(node))
			return;
		
		var diagnostics = declarationDiagnostics = new List<Diagnostic>();
		var previous = Diagnostics.Redirect(diagnostics);
		var firstVar = _vars.Count;
		var firstLocal = _locals.Count;
		sawInvalid = false;
		var (outerDeclaration, outerDiagnostics) = (currentDeclaration, currentDiagnostics);
		(currentDeclaration, currentDiagnostics) = (node, diagnostics);
		check();
		(currentDeclaration, currentDiagnostics) = (outerDeclaration, outerDiagnostics);
		Diagnostics.Redirect(previous);
		if (!containment.IsBroken(node))
		{
			_declaredVars.AddRange(_vars.Skip(firstVar).Select(local => (local, diagnostics)));
			_declaredLocals.AddRange(_locals.Skip(firstLocal).Select(local => (local, diagnostics)));
		}
		
		_vars.RemoveRange(firstVar, _vars.Count - firstVar);
		_locals.RemoveRange(firstLocal, _locals.Count - firstLocal);
		_checked.Add((node, diagnostics, sawInvalid && node is ResolvedGlobalNode));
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
	
	private void RecordWritable(IResolvedExpressionNode place)
	{
		MarkChanged(place);
		if (_returns.TryPeek(out var lender))
			_keptAddresses.RecordWritable(lender.Function, place);
	}
	
	private void MarkChanged(IResolvedExpressionNode place)
	{
		if (FindWrittenLocal(place) is not { } written)
			return;
		
		var local = written;
		while (local.Captured is { } captured)
		{
			local.FirstWrite ??= place.Syntax.SourceLocation;
			if (captured is not LocalVariableSymbol outer)
				return;
			
			local = outer;
		}
		
		_changedVars.Add(local);
	}
	
	private static LocalVariableSymbol? FindWrittenLocal(IResolvedExpressionNode place) => place switch
	{
		ResolvedVarExpressionNode { Symbol: LocalVariableSymbol local } => local,
		ResolvedAccessExpressionNode { Member: FieldSymbol } e => FindWrittenLocal(e.Target),
		ResolvedIndexerExpressionNode { Target.Type: ArrayType } e => FindWrittenLocal(e.Target),
		ResolvedAssignmentExpressionNode e => FindWrittenLocal(e.Left),
		ResolvedUnaryOpExpressionNode
		{
			Operation.Op: TokenType.OpStar,
			Operand: ResolvedVarExpressionNode { Symbol: LocalVariableSymbol { Captured: not null } local }
		} => local,
		_ => null
	};
	
	private void VisitNode(IResolvedStatementNode node)
	{
		var outer = (currentStatement, currentDiagnostics, isStatementBroken, isLeftover);
		var found = new List<Diagnostic>();
		isLeftover |= currentStatement is not null && containment.HasSyntaxErrors(currentStatement.Syntax);
		(currentStatement, currentDiagnostics) = (node, found);
		isStatementBroken = containment.IsBroken(node.Syntax) || containment.IsDiscarded(node.Syntax);
		var previous = Diagnostics.Redirect(found);
		((IResolvedStatementNodeVisitor)this).Visit(node);
		Diagnostics.Redirect(previous);
		if (!isStatementBroken)
			_statements.Add(new(node.Syntax, currentDeclaration!, found, declarationDiagnostics));
		else if (!containment.IsBroken(node.Syntax))
			containment.Mark(node.Syntax);
		
		if (isStatementBroken)
			containment.Mark(currentDeclaration!);
		
		(currentStatement, currentDiagnostics, isStatementBroken, isLeftover) = outer;
	}
	
	private void VisitNode(IResolvedDeclarationNode node) => ((IResolvedDeclarationNodeVisitor)this).Visit(node);
	
	private void VisitNode(IResolvedExpressionNode node)
	{
		if (TypePool.ContainsInvalid(node.Type))
			sawInvalid = isStatementBroken = true;
		
		((IResolvedExpressionNodeVisitor)this).Visit(node);
	}
	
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
			_keptAddresses.RecordBody(node.FunctionInfo.Symbol, statement);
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
		
		Diagnostics.Add(new(DiagnosticSeverity.Error, blocking.Syntax.SourceLocation,
			$"The initial value of '{node.Info.Symbol.Name}' must be a constant"));
	}
	
	public void Visit(ResolvedBlockStatementNode node)
	{
		for (var i = 0; i < node.Statements.Length; i++)
		{
			isLeftover = i > 0 && containment.HasSyntaxErrors(node.Statements[i - 1].Syntax);
			VisitNode(node.Statements[i]);
		}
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
		if (node.Syntax is not ExpressionStatementNode { DiscardsValue: true } &&
		    !IsAllowedAsStatement(node.Expression))
		{
			if (isLeftover)
				isStatementBroken = true;
			else
				Diagnostics.Add(new(DiagnosticSeverity.Error, node.Syntax.SourceLocation,
					"Cannot use values as statements"));
		}
		
		// ^Need to check for purity of expressions. Pure expressions as statements is either an error or a warning
		VisitNode(node.Expression);
	}
	
	public void Visit(ResolvedDropStatementNode node)
	{
		var target = node.Target;
		if (!IsThroughPointer(target) || FindPlaceOwner(target) is not null)
			Diagnostics.Add(new(DiagnosticSeverity.Error, target.Syntax.SourceLocation,
				"Cannot use 'drop' except through pointers"));
		else if (IsThroughReadOnlyPointer(target))
			Diagnostics.Add(new(DiagnosticSeverity.Error, target.Syntax.SourceLocation,
				"Cannot move through read-only pointers"));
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
	
	public void Visit(ResolvedInvalidStatementNode node) => isStatementBroken = true;
	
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
		{
			if (node.Value is { } discarded and not ResolvedInvalidExpressionNode)
				VisitUnreported(discarded);
			
			return;
		}
		
		if (deferLabels is not null)
			Diagnostics.Add(new(DiagnosticSeverity.Error, node.Syntax.SourceLocation, "Cannot use 'ret' in 'defer'"));
		
		var (expected, function) = _returns.Peek();
		var actual = node.Value?.Type ?? NativeSymbols.Void;
		_keptAddresses.RecordReturn(function, node.Value);
		
		if (actual is not NeverType && !AreTypesCompatible(expected, actual))
			Diagnostics.Add(new(DiagnosticSeverity.Error, node.Syntax.SourceLocation, node.Value is null
				? $"{DiagnosticReporter.DescribeFunction(function, true)} must return a value"
				: $"Cannot return value of type '{actual.Name}': Expected type '{expected?.Name ?? "void"}'"));
		
		if (node.Value is not { } value)
			return;
		
		_returnedValues.Add((value, currentDiagnostics));
		VisitNode(value);
		CheckConsumed(value);
	}
	
	private void VisitUnreported(IResolvedExpressionNode node)
	{
		var outer = currentDiagnostics;
		currentDiagnostics = [];
		var previous = Diagnostics.Redirect(currentDiagnostics);
		VisitNode(node);
		Diagnostics.Redirect(previous);
		currentDiagnostics = outer;
	}
	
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
		ResolvedVarExpressionNode { Symbol: LocalVariableSymbol { IsAlias: false } } or
			ResolvedVarExpressionNode { Symbol: ParameterSymbol { Mode: ParameterMode.Value } } => true,
		_ => false
	};
	
	public void Visit(ResolvedVarStatementNode node)
	{
		if (node.Symbol is { IsSynthesized: false, IsNamed: true })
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
	
	public void Visit(ResolvedMetadataLoopStatementNode node) => VisitLoopBody(node.Body, node.Label);
	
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
		ResolvedQuestionExpressionNode => true,
		_ => false
	};
	
	internal static bool IsGetterCall(IResolvedExpressionNode node) => node is ResolvedFunctionCallExpressionNode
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
				Symbol: LocalVariableSymbol { IsAlias: true, IsMutBinding: false } local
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
			LocalVariableSymbol { IsDeferred: true } when place is not ResolvedVarExpressionNode =>
				"Cannot assign parts of values",
			_ => $"Cannot reassign {DescribeImmutable(binding)}"
		};
	
	private static string DescribeImmutable(VariableSymbol binding) => binding switch
	{
		LocalVariableSymbol { Captured: ParameterSymbol { Mode: ParameterMode.Mut } self } =>
			$"captured copies of '{self.Name}'",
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
		if (node.Access is not (AtomicAccess.Load or AtomicAccess.Fence) && FindAtomicWriteError(node) is { } error)
			Diagnostics.Add(error);
		
		if (node.Pointer is { } pointer)
			VisitNode(pointer);
		
		if (node.Expected is { } expected)
			VisitNode(expected);
		
		if (node.Value is { } value)
			VisitNode(value);
	}
	
	private Diagnostic? FindAtomicWriteError(ResolvedAtomicExpressionNode node)
	{
		if (node is not { Pointer: { } pointer, Syntax: AtomicExpressionNode { Place: { } place } })
			return null;
		
		if (pointer is ResolvedUnaryOpExpressionNode { Operation.Op: TokenType.OpAt, Operand: var target } &&
		    pointer.Syntax == place)
			return FindWriteError(target, false);
		
		return pointer.Type is PointerType { IsReadOnly: true }
			? WriteError(place, "Cannot write through read-only pointers")
			: null;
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
		if (_returns.TryPeek(out var writer))
			_keptAddresses.RecordStore(writer.Function, node, currentDiagnostics);
		
		if (FindWriteError(node.Left, IsDeferredWrite(node)) is { } error)
			Diagnostics.Add(error);
		else if (node.IsOwnStore)
			CheckOwnStore(node);
		
		if (node.Op.Type is TokenType.OpSlashEqual or TokenType.OpPercentEqual)
			ReportZeroDivisor(node.Right);
		
		VisitNode(node.Left);
		VisitNode(node.Right);
		if (node.Operation is not null)
			return;
		
		CheckConsumed(node.Right);
	}
	
	private Diagnostic? FindWriteError(IResolvedExpressionNode place, bool isDeferredWrite)
	{
		if (place is ResolvedAccessExpressionNode { Member: PropertySymbol { Setter: null } })
			return WriteError(place.Syntax, "Cannot reassign read-only properties");
		
		if (!IsLValue(place))
			return WriteError(place.Syntax, $"Cannot assign to {DescribeUnstored(place)}");
		
		if (ReportUnwritable(place) is { } unwritable)
			return unwritable;
		
		if (IsThroughReadOnlyPointer(place))
			return WriteError(place.Syntax, "Cannot write through read-only pointers");
		
		if (FindIndexedString(place) is { } text)
			return WriteError(place.Syntax, $"Cannot write through '{text.Name}'");
		
		return !isDeferredWrite && FindImmutableBinding(place) is { } binding
			? WriteError(place.Syntax, DescribeImmutableWrite(place, binding))
			: null;
	}
	
	private static Diagnostic WriteError(IExpressionNode place, string message) =>
		new(DiagnosticSeverity.Error, place.SourceLocation, message);
	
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
		else if (!IsThroughPointer(node.Left) || FindPlaceOwner(node.Left) is not null)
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
		
		if (node is
		    {
			    Type: PointerType { IsReadOnly: true },
			    Source: ResolvedUnaryOpExpressionNode { Operation.Op: TokenType.OpAt } address
		    })
			VisitUnary(address, false);
		else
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
		var wasInWhenCall = isInWhenCall;
		isInWhenCall |= node.Function.Symbol.Syntax is FunctionNode { When: not null };
		for (var i = 0; i < args.Length; i++)
		{
			var arg = args[i];
			VisitNode(arg);
			if (i >= signature.ParameterTypes.Length)
				continue;
			
			if (i > 0 || node.Function.Symbol.Kind != FunctionKind.Method)
				CheckOwnArgument(node.Syntax, arg, signature, i, node.Function.Symbol.Parameters);
			
			if (signature.GetMode(i) == ParameterMode.Value)
				CheckConsumed(arg);
		}
		
		isInWhenCall = wasInWhenCall;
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
		foreach (var capture in node.Captures)
		{
			if (!typePool.IsCopy(capture.Type) && capture is not ResolvedVarExpressionNode
			    {
				    Symbol: LocalVariableSymbol or ParameterSymbol { Mode: ParameterMode.Value }
			    })
				Diagnostics.Add(new(DiagnosticSeverity.Error, capture.Syntax.SourceLocation,
					$"Cannot copy '{capture.Type.Name}'"));
		}
	}
	
	public void Visit(ResolvedOwnExpressionNode node)
	{
		var location = node.Value.Syntax.SourceLocation;
		var place = SkipAssignment(node.Value);
		if (!IsLValue(place))
			Diagnostics.Add(new(DiagnosticSeverity.Error, location, $"Cannot move {DescribeUnstored(place)}"));
		else if (FindGlobal(place) is { } global)
			Diagnostics.Add(new(DiagnosticSeverity.Error, location, $"Cannot move {DescribeGlobals(global)}"));
		else if (!typePool.IsCopy(node.Value.Type) && (FindLoopFieldOwner(place) ?? FindPlaceOwner(place)) is { } owner)
			Diagnostics.Add(new(DiagnosticSeverity.Error, location, $"Cannot move values out of '{owner.Name}'"));
		else if (!typePool.IsCopy(node.Value.Type) && IsThroughReadOnlyPointer(place))
			Diagnostics.Add(new(DiagnosticSeverity.Error, location, "Cannot move through read-only pointers"));
		else if (isInWhenCall && !typePool.IsCopy(node.Value.Type) && IsThroughPointer(place))
			Diagnostics.Add(new(DiagnosticSeverity.Error, location,
				"Cannot move through pointers in calls to 'when' functions"));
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
		else if ((FindLoopFieldOwner(place) ?? FindPlaceOwner(place)) is { } owner)
			Diagnostics.Add(new(DiagnosticSeverity.Error, value.Syntax.SourceLocation,
				$"Cannot move values out of '{owner.Name}'"));
		else if (IsThroughPointer(place))
			Diagnostics.Add(new(DiagnosticSeverity.Error, value.Syntax.SourceLocation,
				$"Cannot move '{value.Type.Name}' values implicitly"));
		else if (ReportUnwritable(place) is { } unwritable)
			Diagnostics.Add(unwritable);
	}
	
	private Diagnostic? ReportUnwritable(IResolvedExpressionNode place) => place switch
	{
		ResolvedAccessExpressionNode { Member: LoopFieldSymbol { IsWritable: false } } or
			ResolvedUnaryOpExpressionNode
			{
				Operand: ResolvedMetadataExpressionNode { Type: PointerType { IsReadOnly: true } }
			} =>
			new Diagnostic(DiagnosticSeverity.Error, place.Syntax.SourceLocation,
				$"Cannot change '{place.Syntax.SourceLocation.GetText().ToString()}'"),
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
	
	private static IResolvedExpressionNode SkipAssignment(IResolvedExpressionNode value) =>
		value is ResolvedAssignmentExpressionNode assignment ? assignment.Left : value;
	
	private static bool IsThroughPointer(IResolvedExpressionNode place) => place switch
	{
		ResolvedAccessExpressionNode n => IsThroughPointer(n.Target),
		ResolvedIndexerExpressionNode n => IsThroughPointer(n.Target),
		ResolvedUnaryOpExpressionNode { Operation.Op: TokenType.OpStar } n => n.Operand is not ResolvedVarExpressionNode
		{
			Symbol: ParameterSymbol { Mode: ParameterMode.Mut } or LocalVariableSymbol { IsAlias: true }
		},
		_ => false
	};
	
	private static TypeSymbol? FindLoopFieldOwner(IResolvedExpressionNode place) =>
		place is ResolvedAccessExpressionNode { Member: LoopFieldSymbol, Target: var target } &&
		!IsThroughPointer(target)
			? target.Type
			: null;
	
	private static TypeSymbol? FindPlaceOwner(IResolvedExpressionNode place) => place switch
	{
		ResolvedAccessExpressionNode n => FindPlaceOwner(n.Target),
		ResolvedIndexerExpressionNode n => FindPlaceOwner(n.Target),
		ResolvedUnaryOpExpressionNode
		{
			Operand: ResolvedFunctionCallExpressionNode { PlaceOperator: not null } call
		} => call.Function.Signature.GetDeclaredType(0),
		_ => null
	};
	
	private static TypeSymbol? FindIndexedString(IResolvedExpressionNode place) =>
		place is ResolvedIndexerExpressionNode { Target.Type: StringType type } ? type : null;
	
	internal static bool IsConstantPlace(IResolvedExpressionNode place) => place switch
	{
		ResolvedVarExpressionNode { Symbol: LocalVariableSymbol { IsConstant: true } } => true,
		ResolvedGlobalExpressionNode { Symbol.IsConstant: true } => true,
		ResolvedAccessExpressionNode { Member: FieldSymbol } n => IsConstantPlace(n.Target),
		ResolvedIndexerExpressionNode { Target.Type: ArrayType } n => IsConstantPlace(n.Target),
		_ => false
	};
	
	private static bool IsThroughReadOnlyPointer(IResolvedExpressionNode place) => place switch
	{
		ResolvedAccessExpressionNode { Member: FieldSymbol } n => IsThroughReadOnlyPointer(n.Target),
		ResolvedIndexerExpressionNode { Target.Type: ArrayType } n => IsThroughReadOnlyPointer(n.Target),
		ResolvedIndexerExpressionNode { Target.Type: PointerType { IsReadOnly: true } } => true,
		ResolvedUnaryOpExpressionNode { Operation.Op: TokenType.OpStar, Operand.Type: var pointer } =>
			pointer is PointerType { IsReadOnly: true },
		_ => false
	};
	
	public void Visit(ResolvedMutArgumentExpressionNode node)
	{
		RecordWritable(node.Place);
		
		if (FindMutPlaceError(node.Place) is { } error)
			Diagnostics.Add(node.OnlyMutOperator is { } name
				? new(DiagnosticSeverity.Error, error.SourceLocation,
					$"'{node.Place.Type.Name}' has no read-only '{name}'")
				: error);
		
		VisitNode(node.Place);
	}
	
	public void Visit(ResolvedImplicitAddressExpressionNode node) => VisitNode(node.Place);
	
	public void Visit(ResolvedTemporaryExpressionNode node)
	{
		VisitNode(node.Value);
		if (IsConstantPlace(node.Value))
			ReportLargeCopy(node);
		else
			CheckConsumed(node.Value);
	}
	
	private void ReportLargeCopy(ResolvedTemporaryExpressionNode node)
	{
		if (evaluator.FindSmallestByteSize(node.Type) is not { } size || size <= LargeCopyBytes)
			return;
		
		var message = TypePool.ContainsTypeParameters(node.Type)
			? $"May copy {size} bytes or more"
			: $"Copies {size} bytes";
		
		Diagnostics.Add(new(DiagnosticSeverity.Warning, node.Syntax.SourceLocation, message)
		{
			Lint = Lints.LargeConstantCopy
		});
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
					? $"Cannot modify {DescribeImmutable(deferred)}"
					: null,
			ResolvedTemporaryExpressionNode => null,
			_ when !IsLValue(place) => $"Cannot modify {DescribeUnstored(place)}",
			ResolvedUnaryOpExpressionNode
				{
					Operand: ResolvedMetadataExpressionNode { Type: PointerType { IsReadOnly: true } }
				} => $"Cannot change '{place.Syntax.SourceLocation.GetText().ToString()}'",
			_ when IsThroughReadOnlyPointer(place) => "Cannot write through read-only pointers",
			_ when FindIndexedString(place) is { } text => $"Cannot modify through '{text.Name}'",
			_ when FindImmutableBinding(place) is { } binding => $"Cannot modify {DescribeImmutable(binding)}",
			_ => null
		};
		
		return message is null ? null : new Diagnostic(DiagnosticSeverity.Error, place.Syntax.SourceLocation, message);
	}
	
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
			if (i >= node.FunctionType.ParameterTypes.Length)
				continue;
			
			CheckOwnArgument(node.Syntax, node.Arguments[i], ParameterMode.Value, null,
				node.FunctionType.HasVariadicParameter && i == node.FunctionType.ParameterTypes.Length - 1);
			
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
	
	public void Visit(ResolvedInvalidExpressionNode node) => sawInvalid = isStatementBroken = true;
	
	public void Visit(ResolvedLiteralExpressionNode node)
	{
	}
	
	public void Visit(ResolvedSizeOfExpressionNode node)
	{
	}
	
	public void Visit(ResolvedMetadataExpressionNode node)
	{
		if (node.Subject is { } subject)
			VisitNode(subject);
	}
	
	public void Visit(ResolvedTypeOfExpressionNode node) => ReportRunTimeMetadata(node);
	
	private void ReportRunTimeMetadata(IResolvedExpressionNode node) => Diagnostics.Add(
		new(DiagnosticSeverity.Error, node.Syntax.SourceLocation, $"Cannot use '{node.Type.Name}' at run time"));
	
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
	
	public void Visit(ResolvedUnaryOpExpressionNode node) => VisitUnary(node, true);
	
	private void VisitUnary(ResolvedUnaryOpExpressionNode node, bool isWritten)
	{
		var isWritable = node.Operation?.Op == TokenType.OpAt && node.Type is not PointerType { IsReadOnly: true };
		if (isWritable && isWritten)
			RecordWritable(node.Operand);
		
		if (isWritable && ReportUnwritable(SkipAssignment(node.Operand)) is { } unwritable)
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
		if (TypePool.IsMetadataType(node.Type))
			ReportRunTimeMetadata(node);
	}
	
	public void Visit(ResolvedGlobalExpressionNode node)
	{
	}
}