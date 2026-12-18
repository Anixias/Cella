using Celvi.Core.Binding;
using Celvi.Core.Binding.Constants;
using Celvi.Core.Binding.Nodes;
using Celvi.Core.Binding.Operations;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;

namespace Celvi.Core.Lowering;

public sealed partial class Lowerer
(
	ConstantEvaluator evaluator,
	TypePool typePool,
	Func<GlobalSymbol, GlobalInfo> getGlobalInfo,
	ErrorContainment containment,
	IReadOnlySet<FunctionSymbol> functionValues
) : IResolvedDeclarationNodeVisitor
{
	public IReadOnlyCollection<LoweredModule> Modules => _modules.Values;
	
	private readonly OrderedDictionary<ModuleSymbol, LoweredModule> _modules = [];
	
	private readonly Lazy<HashSet<FunctionSymbol>> _witnesses = new(() => typePool.Conformances
		.SelectMany(static conformance => conformance.Witnesses.Values.OfType<FunctionWitness>())
		.Select(static witness => witness.Function)
		.ToHashSet());
	
	private LoweredFile? currentFile;
	
	public void Lower(IResolvedDeclarationNode root) => VisitNode(root);
	
	private void VisitNode(IResolvedDeclarationNode node) => ((IResolvedDeclarationNodeVisitor)this).Visit(node);
	
	public void Visit(ResolvedFileNode node)
	{
		var moduleSymbol = node.Symbol.Module;
		if (!_modules.TryGetValue(moduleSymbol, out var loweredModule))
		{
			loweredModule = new(moduleSymbol);
			_modules[moduleSymbol] = loweredModule;
		}
		
		currentFile = new LoweredFile(node.Symbol);
		loweredModule.Files.Add(currentFile);
		currentFile.ImportedFunctions.AddRange(node.ImportedFunctions);
		
		foreach (var declaration in node.Declarations)
			VisitNode(declaration);
		
		currentFile = null;
	}
	
	public void Visit(ResolvedFunctionNode node)
	{
		if (!containment.IsSkipped(node))
			currentFile?.Functions.Add(FunctionLowerer.Lower(node, evaluator, typePool, getGlobalInfo, containment,
				node.IsInline || IsFoldedOnly(node.FunctionInfo.Symbol)));
	}
	
	private bool IsFoldedOnly(FunctionSymbol function) =>
		TypePool.FoldsAsConstant(function) && function.Visibility != Visibility.Public &&
		!functionValues.Contains(function) && !evaluator.FunctionValues.Contains(function) &&
		!_witnesses.Value.Contains(function);
	
	public void Visit(ResolvedRecordNode node)
	{
		foreach (var member in node.Members)
			VisitNode(member);
		
		currentFile?.Types.Add(node.Symbol);
	}
	
	public void Visit(ResolvedEnumNode node)
	{
		foreach (var member in node.Members)
			VisitNode(member);
		
		currentFile?.Types.Add(node.Symbol);
	}
	
	public void Visit(ResolvedFieldNode node)
	{
	}
	
	public void Visit(ResolvedTraitNode node)
	{
		foreach (var member in node.Members)
			VisitNode(member);
	}
	
	public void Visit(ResolvedImplNode node)
	{
		foreach (var member in node.Members)
			VisitNode(member);
	}
	
	public void Visit(ResolvedExternalFunctionNode node) => currentFile?.ExternalFunctions.Add(node.FunctionInfo);
	
	public void Visit(ResolvedGlobalNode node) => currentFile?.Globals.Add(node.Info);
	
	private sealed partial class FunctionLowerer : IResolvedStatementNodeVisitor, IResolvedExpressionNodeVisitor<Value>
	{
		private readonly record struct LoopContext
		(
			BasicBlock BreakTarget,
			BasicBlock ContinueTarget,
			int BreakDepth,
			int ContinueDepth
		);
		
		private readonly LoweredFunction _function;
		private readonly ErrorContainment _containment;
		private readonly ConstantEvaluator _evaluator;
		private readonly TypePool _typePool;
		private readonly PatternCoverage _coverage;
		private readonly Func<GlobalSymbol, GlobalInfo> _getGlobalInfo;
		private readonly Stack<LoopContext> _loopStack = [];
		private readonly Dictionary<LabelSymbol, LoopContext> _loopsByLabel = [];
		private readonly Stack<ActiveScope> _activeScopes = [];
		private readonly HashSet<int> _prunableScopes = [];
		private readonly HashSet<int> _holdingScopes = [];
		private readonly Dictionary<int, List<ScopeExit>> _scopeExits = [];
		private readonly HashSet<LocalVariableSymbol> _temporaries = [];
		private readonly HashSet<ResolvedPattern> _heldSlots = new(ReferenceEqualityComparer.Instance);
		private BasicBlock? currentBlock;
		private ulong nextLoopId;
		private ulong nextTempId;
		private int nextScopeId;
		private int CurrentScopeId => _activeScopes.TryPeek(out var scope) ? scope.Id : 0;
		
		private int BlockScopeId => _activeScopes
			.FirstOrDefault(static scope => scope.Kind is ScopeKind.Block or ScopeKind.Body or ScopeKind.Arm).Id;
		
		private int HoldingScopeId => _activeScopes
			.FirstOrDefault(static scope => scope.Kind is ScopeKind.Block or ScopeKind.Body or ScopeKind.Condition).Id;
		
		private enum ScopeKind
		{
			Block,
			Body,
			Arm,
			Condition,
			Statement
		}
		
		private readonly record struct ActiveScope(int Id, SourceLocation Location, ScopeKind Kind);
		
		private readonly record struct ScopeExit(VariableInfo? Dropped, IResolvedStatementNode? Deferred);
		
		private FunctionLowerer(LoweredFunction function, ConstantEvaluator evaluator, TypePool typePool,
			Func<GlobalSymbol, GlobalInfo> getGlobalInfo, ErrorContainment containment)
		{
			_function = function;
			_containment = containment;
			_evaluator = evaluator;
			_typePool = typePool;
			_coverage = new PatternCoverage(typePool, evaluator);
			_getGlobalInfo = getGlobalInfo;
			currentBlock = CreateBlock("entry");
		}
		
		private ulong NextLoopId() => nextLoopId++;
		private ulong NextTempId() => nextTempId++;
		
		private StatementStart? currentStatement;
		
		private BasicBlock GetOrMakeBlock() => currentBlock ??= CreateBlock("block");
		
		private BasicBlock CreateBlock(string hint)
		{
			var block = new BasicBlock($"{hint}_{_function.Blocks.Count}", _function.Blocks);
			_function.Blocks.Add(block);
			return block;
		}
		
		private LoopContext GetLoopContext(LabelSymbol? label) => label is null
			? _loopStack.Peek()
			: _loopsByLabel[label];
		
		public static LoweredFunction Lower(ResolvedFunctionNode node, ConstantEvaluator evaluator, TypePool typePool,
			Func<GlobalSymbol, GlobalInfo> getGlobalInfo, ErrorContainment containment, bool isCheckOnly)
		{
			var function = new LoweredFunction(node.FunctionInfo) { IsCheckOnly = isCheckOnly };
			var lower = new FunctionLowerer(function, evaluator, typePool, getGlobalInfo, containment);
			
			if (node.Body is IResolvedStatementNode statement)
			{
				function.ExitLocation = GetClosingBrace(statement);
				lower.LowerBody(node, statement);
				lower.PruneEmptyScopes();
			}
			
			AddDestructorFieldDrops(function, typePool);
			return function;
		}
		
		private static void AddDestructorFieldDrops(LoweredFunction function, TypePool typePool)
		{
			if (function.Info.Symbol is not { Kind: FunctionKind.Destructor, Parameters: [var self] } ||
			    function.Info.Signature.GetDeclaredType(0) is not RecordSymbol record)
				return;
			
			var fields = typePool.GetMembers(record).OfType<FieldSymbol>().Reverse().ToList();
			var selfValue =
				new VariableValue(new(self, function.Info.Signature.ParameterTypes[0]), SourceLocation.None);
			
			var target = new UnaryOpValue(record, selfValue, UnaryOperation.Dereference, SourceLocation.None);
			foreach (var block in function.Blocks.Where(static block =>
				         block.Terminator is UndefinedTerminator or ReturnTerminator))
			{
				block.Instructions.AddRange(fields.Select(field => new DropInstruction(
					new AccessValue(typePool.GetTypeOfMember(field), target, field, SourceLocation.None),
					SourceLocation.None)));
			}
		}
		
		private static SourceLocation GetClosingBrace(IResolvedStatementNode body) =>
			body.Syntax is BlockStatementNode { SourceLocation: var location } && location.Range.Length > 0
				? location with { Range = new TextRange(location.Range.End - 1, location.Range.End) }
				: SourceLocation.None;
		
		private void LowerBody(ResolvedFunctionNode node, IResolvedStatementNode body)
		{
			var captures = node.FunctionInfo.Symbol.Captures;
			var location = node.Syntax.SourceLocation;
			var fields = captures.Select(static capture => ((PointerType)capture.Type).BaseType).ToArray();
			
			for (var i = 0; i < captures.Length; i++)
				Declare(GetOrMakeBlock(), new LocalVarInstruction(captures[i],
					new ClosureFieldValue(i, fields, captures[i].Type), location));
			
			var signature = node.FunctionInfo.Signature;
			var parameters = node.FunctionInfo.Symbol.Parameters
				.Select((p, i) => new VariableInfo(p, signature.ParameterTypes[i]))
				.Where((p, i) => signature.GetMode(i) == ParameterMode.Value && _typePool.NeedsDrop(p.Type))
				.ToArray();
			
			if (parameters.Length == 0)
			{
				VisitBody(body);
				return;
			}
			
			var scope = BeginScope(node.Syntax.SourceLocation);
			_scopeExits[scope.Id].AddRange(parameters.Select(static parameter => new ScopeExit(parameter, null)));
			VisitNode(body);
			EndCurrentScope();
		}
		
		private void VisitBody(IResolvedStatementNode body)
		{
			if (body is ResolvedBlockStatementNode)
			{
				VisitNode(body);
				return;
			}
			
			BeginScope(body.Syntax.SourceLocation, ScopeKind.Body);
			VisitNode(body);
			EndCurrentScope();
		}
		
		private void VisitNode(IResolvedStatementNode node)
		{
			if (_containment.IsBroken(node.Syntax))
				_function.SkippedCode.Add(node.Syntax.SourceLocation);
			else
				((IResolvedStatementNodeVisitor)this).Visit(node);
		}
		
		private Value VisitNode(IResolvedExpressionNode node) =>
			LowerConstant(_evaluator.EvaluateWithoutDrops(node), node.Syntax.SourceLocation) ?? VisitPlace(node);
		
		private Value VisitPlace(IResolvedExpressionNode node) =>
			((IResolvedExpressionNodeVisitor<Value>)this).Visit(node);
		
		private Value? LowerConstant(Constant? constant, SourceLocation location) => constant switch
		{
			IntegerConstant { Type: IntegerStorageType } c => MakeConstant(c.Type, c.Value),
			FloatConstant { Type: FloatType } c => new ConstantValue(c.Type, c.Value) { FloatBits = c.Bits },
			BoolConstant c => c.Value ? ConstantValue.True : ConstantValue.False,
			NullConstant { Type: not UntypedType } c => new ConstantValue(c.Type, null),
			StringConstant { Type: StringType } c => new ConstantValue(c.Type, c.Value),
			FunctionConstant c => new FunctionReferenceValue(c.Function, c.Type, location),
			_ => null
		};
		
		private ActiveScope BeginScope(SourceLocation location, ScopeKind kind = ScopeKind.Block)
		{
			var scope = new ActiveScope(++nextScopeId, location, kind);
			GetOrMakeBlock().Instructions.Add(new BeginScopeInstruction(scope.Id, location));
			_activeScopes.Push(scope);
			_scopeExits[scope.Id] = [];
			if (kind is ScopeKind.Body or ScopeKind.Condition or ScopeKind.Statement)
				_prunableScopes.Add(scope.Id);
			
			return scope;
		}
		
		private void ExitScope(BasicBlock block, ActiveScope scope, BasicBlock target)
		{
			EndScope(block, scope);
			block.SetTerminator(new BranchTerminator(target, scope.Location));
		}
		
		private void EndScope(BasicBlock block, ActiveScope scope)
		{
			var location = scope.Location.End;
			foreach (var exit in Enumerable.Reverse(_scopeExits[scope.Id]).ToList())
			{
				if (exit.Dropped is { } variable)
				{
					block.Instructions.Add(new DropInstruction(new VariableValue(variable, location), location));
					continue;
				}
				
				currentBlock = block;
				LowerDeferred(exit.Deferred!);
				if (currentBlock is not { } next)
					return;
				
				block = next;
			}
			
			block.Instructions.Add(new EndScopeInstruction(scope.Id, location));
		}
		
		private void LowerDeferred(IResolvedStatementNode body)
		{
			var statement = currentStatement;
			currentStatement = null;
			BeginScope(body.Syntax.SourceLocation);
			VisitNode(body);
			EndCurrentScope();
			currentStatement = statement;
		}
		
		private void Declare(BasicBlock block, LocalVarInstruction declaration)
		{
			block.Instructions.Add(declaration);
			var symbol = declaration.Symbol;
			if (_typePool.NeedsDrop(symbol.Type) && _scopeExits.TryGetValue(declaration.ScopeId, out var exits))
				exits.Add(new(new VariableInfo(symbol, symbol.Type), null));
		}
		
		private void PruneEmptyScopes()
		{
			var used = _function.Blocks
				.SelectMany(static block => block.Instructions)
				.OfType<LocalVarInstruction>()
				.Select(static instruction => instruction.ScopeId)
				.ToHashSet();
			
			foreach (var block in _function.Blocks)
				block.Instructions.RemoveAll(instruction => instruction switch
				{
					BeginScopeInstruction i => IsEmptyTemporary(i.ScopeId),
					EndScopeInstruction i => IsEmptyTemporary(i.ScopeId),
					_ => false
				});
			
			return;
			
			bool IsEmptyTemporary(int scopeId) => _prunableScopes.Contains(scopeId) && !used.Contains(scopeId);
		}
		
		private void EndCurrentScope()
		{
			var scope = _activeScopes.Pop();
			
			if (currentBlock is { Terminator: UndefinedTerminator } block)
				EndScope(block, scope);
		}
		
		private void EmitScopeEndsToDepth(int targetDepth)
		{
			foreach (var scope in _activeScopes.Take(Math.Max(0, _activeScopes.Count - targetDepth)).ToList())
				EndScope(GetOrMakeBlock(), scope);
		}
		
		public void Visit(ResolvedBlockStatementNode node)
		{
			BeginScope(node.Syntax.SourceLocation);
			var parent = currentStatement;
			StatementStart? previous = null;
			foreach (var statement in node.Statements)
			{
				currentStatement = previous =
					new StatementStart(statement.Syntax.SourceLocation, GetOrMakeBlock(), parent, previous);
				
				_function.Statements.Add(currentStatement);
				VisitNode(statement);
			}
			
			currentStatement = parent;
			EndCurrentScope();
		}
		
		public Value Visit(ResolvedBreakExpressionNode node)
		{
			var context = GetLoopContext(node.Label);
			EmitScopeEndsToDepth(context.BreakDepth);
			GetOrMakeBlock().SetTerminator(new BranchTerminator(context.BreakTarget, node.Syntax.SourceLocation));
			currentBlock = null;
			return new UndefValue(node.Type);
		}
		
		public Value Visit(ResolvedContinueExpressionNode node)
		{
			var context = GetLoopContext(node.Label);
			EmitScopeEndsToDepth(context.ContinueDepth);
			GetOrMakeBlock().SetTerminator(new BranchTerminator(context.ContinueTarget, node.Syntax.SourceLocation));
			currentBlock = null;
			return new UndefValue(node.Type);
		}
		
		public void Visit(ResolvedExpressionStatementNode node)
		{
			if (node.Expression is ResolvedErasedCallExpressionNode erased)
			{
				LowerErasedCall(erased);
				return;
			}
			
			BeginScope(node.Syntax.SourceLocation, ScopeKind.Statement);
			var expression = node.Expression switch
			{
				ResolvedAssignmentExpressionNode assignment => LowerAssignment(assignment, false),
				ResolvedAtomicExpressionNode atomic => LowerAtomic(atomic, true),
				_ => VisitNode(node.Expression)
			};
			
			if (currentBlock is not null && !IsPlaceValue(expression) && expression is not UndefValue)
			{
				if (expression is CallValue or IndirectCallValue && _typePool.NeedsDrop(expression.Type))
					StoreTemporary(expression, "discard");
				else
					currentBlock.Instructions.Add(new ExpressionInstruction(expression));
			}
			
			EndCurrentScope();
		}
		
		public void Visit(ResolvedDeferStatementNode node) => _scopeExits[BlockScopeId].Add(new(null, node.Body));
		
		public void Visit(ResolvedDropStatementNode node)
		{
			BeginScope(node.Syntax.SourceLocation, ScopeKind.Statement);
			var target = VisitPlace(node.Target);
			currentBlock?.Instructions.Add(new DropInstruction(target, node.Syntax.SourceLocation));
			EndCurrentScope();
		}
		
		public void Visit(ResolvedIfStatementNode node)
		{
			var scope = BeginScope(node.Syntax.SourceLocation, ScopeKind.Statement);
			var thenBlock = CreateBlock("then");
			var elseBlock = node.Else is null ? null : CreateBlock("else");
			var mergeBlock = CreateBlock("merge");
			var endsEarly = !BindsNames(node.Condition);
			var skipBlock = endsEarly && elseBlock is null ? CreateBlock("skip") : null;
			
			LowerBranch(node.Condition, thenBlock, elseBlock ?? skipBlock ?? mergeBlock);
			if (endsEarly)
			{
				_activeScopes.Pop();
				EndScope(thenBlock, scope);
				if (elseBlock is not null)
					EndScope(elseBlock, scope);
				
				if (skipBlock is not null)
					ExitScope(skipBlock, scope, mergeBlock);
			}
			
			// Then block
			currentBlock = thenBlock;
			VisitBody(node.Then);
			currentBlock?.FillTerminator(new BranchTerminator(mergeBlock, node.Syntax.SourceLocation));
			
			// Else block
			if (node.Else is { } @else)
			{
				currentBlock = elseBlock!;
				VisitBody(@else);
				currentBlock?.FillTerminator(new BranchTerminator(mergeBlock, node.Syntax.SourceLocation));
			}
			
			// Finish
			ContinueWith(mergeBlock);
			if (!endsEarly)
				EndCurrentScope();
		}
		
		private static bool BindsNames(IResolvedExpressionNode condition) => condition switch
		{
			ResolvedIsExpressionNode node => node.Pattern.AllBindings.Any(),
			ResolvedBinaryOpExpressionNode
			{
				Operation: NativeImpl { Op: TokenType.OpAmpersandAmpersand or TokenType.OpBarBar }
			} node => BindsNames(node.Left) || BindsNames(node.Right),
			ResolvedUnaryOpExpressionNode { Operation: NativeImpl { Op: TokenType.OpBang } } node =>
				BindsNames(node.Operand),
			_ => false
		};
		
		public void Visit(ResolvedInvalidStatementNode node) =>
			throw new InvalidOperationException();
		
		public void Visit(ResolvedMatchStatementNode node)
		{
			BeginScope(node.Syntax.SourceLocation, ScopeKind.Statement);
			LowerMatch(node.Value,
				[
					..node.Arms.Select(static arm =>
						new LoweredArm(arm.Patterns, arm.Guard, arm.Body.Syntax.SourceLocation))
				],
				node.Syntax.SourceLocation, node.OwnsValue, ScopeKind.Block, index => VisitNode(node.Arms[index].Body));
			
			EndCurrentScope();
		}
		
		public Value Visit(ResolvedMatchExpressionNode node)
		{
			var location = node.Syntax.SourceLocation;
			VariableValue? result = null;
			if (node.Type is not NeverType)
			{
				var symbol = CreateTempSymbol(node.Type, "match_result");
				Declare(GetOrMakeBlock(), new LocalVarInstruction(symbol, new UndefValue(node.Type), location,
					CurrentScopeId));
				
				result = new VariableValue(new(symbol, node.Type), location);
			}
			
			BeginScope(location, ScopeKind.Statement);
			LowerMatch(node.Value,
				[
					..node.Arms.Select(static arm =>
						new LoweredArm(arm.Patterns, arm.Guard, arm.Value.Syntax.SourceLocation))
				],
				location, node.OwnsValue, ScopeKind.Arm, index =>
				{
					var arm = node.Arms[index].Value;
					var value = Consume(VisitNode(arm));
					if (result is not null)
						currentBlock?.Instructions.Add(new ExpressionInstruction(
							new AssignValue(node.Type, result, value, arm.Syntax.SourceLocation)));
				});
			
			EndCurrentScope();
			return result ?? (Value)new UndefValue(node.Type);
		}
	}
}