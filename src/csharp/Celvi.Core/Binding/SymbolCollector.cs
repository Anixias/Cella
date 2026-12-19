using System.Collections.Immutable;
using Celvi.Core.Collections;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;

namespace Celvi.Core.Binding;

public sealed class SymbolCollector : IDeclarationNodeVisitor<Symbol>
{
	private readonly SymbolTable.Builder _builder = new();
	private readonly List<Symbol> _symbolsInFile = [];
	private readonly Stack<string> _typeStack = [];
	private readonly Stack<Visibility> _typeVisibilities = [];
	private readonly Stack<PropertyNode> _properties = [];
	private readonly Stack<ImmutableArray<TypeParameterSymbol>> _typeParameters = [];
	private readonly Stack<ImmutableArray<TypeParameterSymbol>> _freeParameters = [];
	
	private ImmutableArray<TypeParameterSymbol> CurrentTypeParameters =>
		_typeParameters.TryPeek(out var parameters) ? parameters : [];
	
	public SymbolTable Build() => _builder.Build();
	
	public static ImmutableArray<TypeParameterSymbol> CreateTypeParameters(
		ImmutableArray<TypeParameterNode> parameters, string owner, bool isDerived = false) => parameters
		.Select(parameter => new TypeParameterSymbol(parameter.Identifier.Text, GetConstraintKeywords(parameter))
		{
			IsValue = parameter.ValueType is not null,
			DeclaresDefault = parameter.DefaultType is not null || parameter.DefaultValue is not null,
			IsDerived = isDerived,
			Owner = owner,
			Definition = parameter.Identifier
		})
		.ToImmutableArray();
	
	private static ImmutableArray<TypeParameterSymbol> CreateDerivedParameters(
		ImmutableArray<TypeParameterNode> nodes, string owner, IEnumerable<string> outer)
	{
		ImmutableArray<TypeParameterNode> declared = [..TypeParameterNode.CollectDeclared(nodes)];
		var known = nodes.Concat(declared)
			.Select(static node => node.Identifier.Text)
			.Concat(outer)
			.ToHashSet();
		
		return
		[
			..CreateTypeParameters(declared, owner, true),
			..TypeParameterNode.CollectBareNames(nodes)
				.Where(name => !known.Contains(name.Text))
				.FirstOfEach(static name => name.Text)
				.Select(name => new TypeParameterSymbol(name.Text, [])
				{
					IsDerived = true,
					IsImplicit = true,
					Owner = owner,
					Definition = name
				})
		];
	}
	
	public static ImmutableArray<TypeParameterSymbol> CreateAllTypeParameters(ImmutableArray<TypeParameterNode> nodes,
		string owner, IEnumerable<string> outer) =>
		CreateTypeParameters(nodes, owner).AddRange(CreateDerivedParameters(nodes, owner, outer));
	
	internal static IEnumerable<Token> GetConstraintKeywords(TypeParameterNode parameter) => parameter.Keywords.Concat(
		parameter.Constructors.Where(static constructor => constructor.Types.IsEmpty)
			.Select(static constructor => constructor.Keyword));
	
	private static string GetImplOwner(ITypeNode target) => target switch
	{
		GenericTypeNode generic => generic.Identifier.Text,
		IdentifierTypeNode identifier => identifier.Token.Text,
		_ => target.SourceLocation.GetText().ToString()
	};
	
	public void Collect(IDeclarationNode root) => VisitNode(root);
	
	private Symbol VisitNode(IDeclarationNode node) => ((IDeclarationNodeVisitor<Symbol>)this).Visit(node);
	
	public Symbol Visit(FileNode node)
	{
		var moduleName = node.ModuleName;
		
		if (_builder.ModuleSymbols.GetValueOrDefault(moduleName) is not { } module)
		{
			module = new(moduleName);
			_builder.ModuleSymbols[moduleName] = module;
		}
		
		foreach (var child in node.Declarations)
			VisitNode(child);
		
		var symbol = new FileSymbol(node, module, _symbolsInFile);
		module.Files.Add(symbol);
		_builder.DeclarationSymbols[node] = symbol;
		_builder.SymbolsByModule.GetOrAdd(module).UnionWith(_symbolsInFile);
		_symbolsInFile.Clear();
		return symbol;
	}
	
	public Symbol Visit(ConstructorNode node)
	{
		var parameters = new List<ParameterSymbol>(node.Parameters.Length + 1)
		{
			new("self", node.SourceLocation) { Mode = ParameterMode.Mut, IsReceiver = true }
		};
		
		foreach (var param in node.Parameters)
		{
			var paramSymbol = new ParameterSymbol(param.Identifier);
			parameters.Add(paramSymbol);
			_builder.DeclarationSymbols[param] = paramSymbol;
		}
		
		var name = $"{_typeStack.Peek()}.new";
		
		// Do not add to file symbols
		var function = new FunctionSymbol(name, node, GetMemberVisibility(node.Visibility), null, parameters,
			FunctionKind.Constructor)
		{
			DeclaredName = "new",
			TypeParameters = CurrentTypeParameters
		};
		
		_builder.DeclarationSymbols[node] = function;
		return function;
	}
	
	public Symbol Visit(DestructorNode node)
	{
		var self = new ParameterSymbol("self", node.SourceLocation)
			{ Mode = ParameterMode.Mut, IsReceiver = true, IsDestructorSelf = true };
		
		var name = $"{_typeStack.Peek()}.drop";
		
		var function = new FunctionSymbol(name, node, GetMemberVisibility(null), null, [self], FunctionKind.Destructor)
		{
			DeclaredName = "drop",
			TypeParameters = CurrentTypeParameters
		};
		
		_builder.DeclarationSymbols[node] = function;
		return function;
	}
	
	public Symbol Visit(FunctionNode node)
	{
		var parameters = new List<ParameterSymbol>(node.Parameters.Length + 1);
		if (node.Receiver is { } receiver)
			parameters.Add(new(receiver.Self) { Mode = GetReceiverMode(receiver.Mode) });
		
		var takesOperands = node.Receiver is null && node.Identifier.Type.IsOperator;
		foreach (var param in node.Parameters)
		{
			var paramSymbol = new ParameterSymbol(param.Identifier)
			{
				Mode = takesOperands ? ParameterMode.Imm : ParameterMode.Value
			};
			
			parameters.Add(paramSymbol);
			_builder.DeclarationSymbols[param] = paramSymbol;
		}
		
		var isMember = _typeStack.TryPeek(out var typeName);
		var isAccessor = _properties.TryPeek(out var property);
		var name = isAccessor ? $"{typeName}.{property!.Identifier.Text}.{node.Identifier.Text}"
			: isMember ? $"{typeName}.{node.Identifier.Text}"
			: node.Identifier.Text;
		
		var kind = node.Receiver is null ? FunctionKind.Free : FunctionKind.Method;
		var visibility = isMember
			? GetMemberVisibility(node.Visibility ?? property?.Visibility)
			: Visibility.FromKeyword(node.Visibility);
		
		var typeParameters = CreateAllTypeParameters(node.TypeParameters, node.Identifier.Text,
				CurrentTypeParameters.Select(static parameter => parameter.Name))
			.AddRange(_freeParameters.TryPeek(out var free) ? free : []);
		
		var function = new FunctionSymbol(name, node, visibility, null, parameters, kind)
		{
			DeclaredName = isAccessor ? $"{property!.Identifier.Text}.{node.Identifier.Text}" : node.Identifier.Text,
			TypeParameters = CurrentTypeParameters.AddRange(typeParameters),
			DeclaredTypeParameters = typeParameters
		};
		
		_builder.DeclarationSymbols[node] = function;
		if (!isMember)
			_symbolsInFile.Add(function);
		
		return function;
	}
	
	public Symbol Visit(ExternalFunctionNode node)
	{
		var parameters = new List<ParameterSymbol>(node.Parameters.Length);
		foreach (var param in node.Parameters)
		{
			var paramSymbol = new ParameterSymbol(param.Identifier);
			parameters.Add(paramSymbol);
			_builder.DeclarationSymbols[param] = paramSymbol;
		}
		
		var name = node.Identifier.Text;
		var function = new FunctionSymbol(name, node, Visibility.FromKeyword(node.Visibility), null, parameters,
			FunctionKind.External);
		
		_builder.DeclarationSymbols[node] = function;
		_symbolsInFile.Add(function);
		return function;
	}
	
	public Symbol Visit(ParameterNode node) => throw new InvalidOperationException();
	
	public Symbol Visit(TemplateNode node) => NativeSymbols.Invalid;
	
	public Symbol Visit(NativeConstructorNode node) => throw new InvalidOperationException();
	
	public Symbol Visit(NativeFStrPartNode node) => throw new InvalidOperationException();
	
	public Symbol Visit(ConstructorConstraintNode node) => throw new InvalidOperationException();
	
	public Symbol Visit(PropertyNode node)
	{
		_properties.Push(node);
		var accessors = node.Accessors.Select(accessor => (FunctionSymbol)VisitNode(accessor)).ToList();
		_properties.Pop();
		
		var property = new PropertySymbol(node.Identifier.Text)
		{
			Node = node,
			Getter = FindAccessor(accessors, TokenType.KeywordGet),
			Setter = FindAccessor(accessors, TokenType.KeywordSet),
			Visibility = GetMemberVisibility(node.Visibility)
		};
		
		foreach (var accessor in accessors)
			accessor.Property = property;
		
		_builder.DeclarationSymbols[node] = property;
		return property;
	}
	
	private static FunctionAccessor? FindAccessor(IEnumerable<FunctionSymbol> accessors, TokenType keyword) =>
		accessors.FirstOrDefault(accessor => ((FunctionNode)accessor.Syntax).Identifier.Type == keyword) is { } function
			? new(function)
			: null;
	
	private Visibility GetMemberVisibility(Token? keyword) => keyword is null && _typeVisibilities.TryPeek(out var type)
		? type switch
		{
			Visibility.Public => Visibility.Public,
			Visibility.Project => Visibility.Project,
			_ => Visibility.Module
		}
		: Visibility.FromKeyword(keyword);
	
	public Symbol Visit(LambdaDeclarationNode node) => throw new InvalidOperationException();
	
	public static ParameterMode GetReceiverMode(Token? keyword) => keyword?.Type switch
	{
		TokenType.KeywordMut => ParameterMode.Mut,
		TokenType.KeywordOwn => ParameterMode.Value,
		_ => ParameterMode.Imm
	};
	
	public Symbol Visit(RecordNode node)
	{
		_typeStack.Push(node.Identifier.Text);
		_typeVisibilities.Push(Visibility.FromKeyword(node.Visibility));
		var typeParameters = CreateAllTypeParameters(node.TypeParameters, node.Identifier.Text, []);
		_typeParameters.Push(typeParameters);
		var members = new List<MemberSymbol>(node.Members.Length);
		var statics = new List<GlobalSymbol>();
		var properties = new List<PropertySymbol>();
		
		foreach (var member in node.Members)
		{
			var m = VisitNode(member);
			switch (m)
			{
				case FieldSymbol s:
					members.Add(s);
					break;
				
				case FunctionSymbol s:
					members.Add(new MethodSymbol(GetMemberName(member), s));
					break;
				
				case GlobalSymbol s:
					statics.Add(s);
					break;
				
				case PropertySymbol s:
					properties.Add(s);
					break;
			}
		}
		
		var name = node.Identifier.Text;
		var record = new RecordSymbol(name, node, members, typeParameters)
		{
			StaticFields = [..statics],
			Properties = [..properties]
		};
		
		foreach (var field in statics)
			field.ContainingType = record;
		
		foreach (var property in properties)
			property.ContainingType = record;
		
		_builder.DeclarationSymbols[node] = record;
		_symbolsInFile.Add(record);
		_typeStack.Pop();
		_typeVisibilities.Pop();
		_typeParameters.Pop();
		
		return record;
	}
	
	private static string GetMemberName(IDeclarationNode member) => member switch
	{
		FunctionNode function => function.Identifier.Text,
		ConstructorNode constructor => constructor.Keyword.Text,
		DestructorNode destructor => destructor.Keyword.Text,
		_ => throw new InvalidOperationException()
	};
	
	public Symbol Visit(EnumNode node)
	{
		var cases = node.Cases.Select((e, i) =>
			new EnumCaseSymbol(e, i, e.Payload.Select(f => (FieldSymbol)VisitNode(f))));
		
		_typeStack.Push(node.Identifier.Text);
		_typeVisibilities.Push(Visibility.FromKeyword(node.Visibility));
		var typeParameters = CreateAllTypeParameters(node.TypeParameters, node.Identifier.Text, []);
		_typeParameters.Push(typeParameters);
		var functions = new List<MethodSymbol>();
		var statics = new List<GlobalSymbol>();
		var properties = new List<PropertySymbol>();
		foreach (var member in node.Members)
		{
			switch (VisitNode(member))
			{
				case FunctionSymbol function:
					functions.Add(new MethodSymbol(GetMemberName(member), function));
					break;
				
				case GlobalSymbol global:
					statics.Add(global);
					break;
				
				case PropertySymbol property:
					properties.Add(property);
					break;
			}
		}
		
		_typeStack.Pop();
		_typeVisibilities.Pop();
		_typeParameters.Pop();
		var symbol = new EnumSymbol(node, cases, functions, typeParameters)
		{
			StaticFields = [..statics],
			Properties = [..properties]
		};
		
		foreach (var field in statics)
			field.ContainingType = symbol;
		
		foreach (var property in properties)
			property.ContainingType = symbol;
		
		_builder.DeclarationSymbols[node] = symbol;
		_symbolsInFile.Add(symbol);
		return symbol;
	}
	
	public Symbol Visit(TraitNode node)
	{
		var self = new TypeParameterSymbol(NativeSymbols.SelfName, GetConstraintKeywords(node.Requirements)
			.Where(static keyword => keyword.Type != TokenType.KeywordTrait)) { IsSelf = true };
		
		var typeParameters = CreateAllTypeParameters(node.TypeParameters, node.Identifier.Text, [self.Name]);
		_typeStack.Push(node.Identifier.Text);
		_typeVisibilities.Push(Visibility.FromKeyword(node.Visibility));
		_typeParameters.Push([self, ..typeParameters]);
		var (functions, properties, constructors) = CollectMembers(node.Members);
		_typeStack.Pop();
		_typeVisibilities.Pop();
		_typeParameters.Pop();
		
		var trait = new TraitSymbol(node, self, functions, properties, constructors)
		{
			TypeParameters = typeParameters,
			Constants = [..GetConstants(node.Members)]
		};
		
		foreach (var constant in trait.Constants)
			constant.Trait = trait;
		
		foreach (var function in GetMemberFunctions(functions, properties).Concat(constructors))
			function.Trait = trait;
		
		foreach (var property in properties)
		{
			property.ContainingType = self;
			property.Trait = trait;
		}
		
		_builder.DeclarationSymbols[node] = trait;
		_symbolsInFile.Add(trait);
		return trait;
	}
	
	public Symbol Visit(ImplNode node)
	{
		var owner = GetImplOwner(node.Target);
		var slots = CreateTypeParameters(node.TypeParameters, owner);
		var nested = CreateTypeParameters([..TypeParameterNode.CollectNestedLeaves(node.TypeParameters)], owner);
		var typeParameters = slots.AddRange(nested);
		ImmutableArray<TypeParameterNode> declared = [..TypeParameterNode.CollectDeclared(node.TypeParameters)];
		var free = CreateTypeParameters(declared, owner);
		ImmutableArray<TypeParameterSymbol> candidates =
		[
			..TypeParameterNode.CollectBareNames(node.TypeParameters)
				.Where(name => declared.All(parameter => parameter.Identifier.Text != name.Text))
				.FirstOfEach(static name => name.Text)
				.Select(name => new TypeParameterSymbol(name.Text, []) { Owner = owner, Definition = name })
		];
		
		var target = node.IsBlanket
			? $"[{node.Target.SourceLocation.GetText()}]"
			: node.Target.SourceLocation.GetText().ToString();
		
		var traits = string.Join("+", node.Traits.Select(static trait => trait.SourceLocation.GetText().ToString()));
		_typeStack.Push(node.Traits.IsEmpty ? target : $"{target}.{traits}");
		_typeVisibilities.Push(Visibility.Public);
		_typeParameters.Push(node.Traits.IsEmpty ? typeParameters : typeParameters.AddRange(free).AddRange(candidates));
		_freeParameters.Push(node.Traits.IsEmpty ? free.AddRange(candidates) : []);
		var (functions, properties, constructors) = CollectMembers(node.Members);
		_typeStack.Pop();
		_typeVisibilities.Pop();
		_typeParameters.Pop();
		_freeParameters.Pop();
		
		var impl = new ImplSymbol(node, typeParameters, functions, properties)
		{
			Constants = [..GetConstants(node.Members)],
			Constructors = [..constructors],
			TargetArguments = [..slots],
			NestedParameters = nested,
			NestedArguments = [..nested],
			FreeParameters = free,
			FreeCandidates = candidates
		};
		
		foreach (var constant in impl.Constants)
			constant.Impl = impl;
		
		foreach (var function in GetMemberFunctions(functions, properties).Concat(constructors))
			function.Impl = impl;
		
		foreach (var property in properties)
			property.Impl = impl;
		
		_builder.DeclarationSymbols[node] = impl;
		return impl;
	}
	
	private (List<MethodSymbol> Functions, List<PropertySymbol> Properties, List<FunctionSymbol> Constructors)
		CollectMembers(IEnumerable<IDeclarationNode> members)
	{
		var functions = new List<MethodSymbol>();
		var properties = new List<PropertySymbol>();
		var constructors = new List<FunctionSymbol>();
		foreach (var member in members)
		{
			switch (VisitNode(member))
			{
				case FunctionSymbol { Kind: FunctionKind.Constructor } constructor:
					constructors.Add(constructor);
					break;
				
				case FunctionSymbol function:
					functions.Add(new MethodSymbol(GetMemberName(member), function));
					break;
				
				case PropertySymbol property:
					properties.Add(property);
					break;
			}
		}
		
		return (functions, properties, constructors);
	}
	
	private static IEnumerable<FunctionSymbol> GetMemberFunctions(IEnumerable<MethodSymbol> functions,
		IEnumerable<PropertySymbol> properties) =>
	[
		..functions.Select(static method => method.Function),
		..properties.SelectMany(static property => new[] { property.Getter, property.Setter })
			.OfType<FunctionAccessor>()
			.Select(static accessor => accessor.Function)
	];
	
	private IEnumerable<GlobalSymbol> GetConstants(IEnumerable<IDeclarationNode> members) => members
		.OfType<GlobalNode>()
		.Select(member => _builder.DeclarationSymbols.GetValueOrDefault(member))
		.OfType<GlobalSymbol>()
		.Where(static global => global.IsConstant);
	
	public Symbol Visit(GlobalNode node)
	{
		var isMember = _typeStack.Count > 0;
		var visibility = isMember ? GetMemberVisibility(node.Visibility) : Visibility.FromKeyword(node.Visibility);
		var global = new GlobalSymbol(node, visibility);
		_builder.DeclarationSymbols[node] = global;
		if (!isMember)
			_symbolsInFile.Add(global);
		
		return global;
	}
	
	public Symbol Visit(FieldNode node)
	{
		var name = node.Identifier.Text;
		var field = new FieldSymbol(name, node, true);
		_builder.DeclarationSymbols[node] = field;
		return field;
	}
}