using System.Collections.Immutable;
using Celvi.Core.Binding.Nodes;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;

namespace Celvi.Core.Binding;

public sealed partial class TypePool
{
	private readonly Dictionary<TypeSymbol, TypeInfoType> _typeInfoTypes = [];
	private readonly Dictionary<(TypeSymbol, MetadataListKind), MetadataListType> _metadataListTypes = [];
	private readonly Dictionary<ModulePathSymbol, ModuleType> _moduleTypes = [];
	private readonly Dictionary<TypeSymbol, ModuleInfoType> _moduleInfoTypes = [];
	
	private readonly Dictionary<object, ImmutableArray<AttributeValue>> _attributes =
		new(ReferenceEqualityComparer.Instance);
	
	public TypeInfoType GetTypeInfoType(TypeSymbol described, string? name = null)
	{
		if (_typeInfoTypes.TryGetValue(described, out var existing))
			return existing;
		
		var type = new TypeInfoType(described, name ?? $"typeOf[{described.Name}]");
		_typeInfoTypes[described] = type;
		RegisterNativeMember(type, "name", NativeMemberIntrinsic.TypeName, NativeSymbols.Str);
		RegisterNativeMember(type, "fields", NativeMemberIntrinsic.TypeFields,
			GetMetadataListType(type, MetadataListKind.Fields, "fields"));
		
		RegisterNativeMember(type, "cases", NativeMemberIntrinsic.TypeCases,
			GetMetadataListType(type, MetadataListKind.Cases, "cases"));
		
		RegisterNativeMember(type, "typeArguments", NativeMemberIntrinsic.TypeArguments,
			GetMetadataListType(type, MetadataListKind.TypeArguments, "typeArguments"));
		
		RegisterNativeMember(type, "functions", NativeMemberIntrinsic.TypeFunctions,
			GetMetadataListType(type, MetadataListKind.Functions, "functions"));
		
		RegisterNativeMember(type, "methods", NativeMemberIntrinsic.TypeMethods,
			GetMetadataListType(type, MetadataListKind.Methods, "methods"));
		
		RegisterNativeMember(type, "constants", NativeMemberIntrinsic.TypeConstants,
			GetMetadataListType(type, MetadataListKind.Constants, "constants"));
		
		RegisterNativeMember(type, "properties", NativeMemberIntrinsic.TypeProperties,
			GetMetadataListType(type, MetadataListKind.Properties, "properties"));
		
		return type;
	}
	
	public ModuleType GetModuleType(ModulePathSymbol path, ModuleIndex index)
	{
		if (!_moduleTypes.TryGetValue(path, out var type))
			_moduleTypes[path] = type = new(path, index);
		
		return type;
	}
	
	public ModuleInfoType GetModuleInfoType(TypeSymbol described, string? name = null)
	{
		if (_moduleInfoTypes.TryGetValue(described, out var existing))
			return existing;
		
		var type = new ModuleInfoType(described, name ?? $"modOf[{described.Name}]");
		_moduleInfoTypes[described] = type;
		RegisterNativeMember(type, "name", NativeMemberIntrinsic.TypeName, NativeSymbols.Str);
		RegisterNativeMember(type, "functions", NativeMemberIntrinsic.ModuleFunctions,
			GetMetadataListType(described, MetadataListKind.Functions, "functions"));
		
		RegisterNativeMember(type, "constants", NativeMemberIntrinsic.ModuleConstants,
			GetMetadataListType(described, MetadataListKind.Constants, "constants"));
		
		RegisterNativeMember(type, "variables", NativeMemberIntrinsic.ModuleVariables,
			GetMetadataListType(described, MetadataListKind.Variables, "variables"));
		
		RegisterNativeMember(type, "types", NativeMemberIntrinsic.ModuleTypes,
			GetMetadataListType(described, MetadataListKind.Types, "types"));
		
		RegisterNativeMember(type, "modules", NativeMemberIntrinsic.ModuleModules,
			GetMetadataListType(described, MetadataListKind.Modules, "modules"));
		
		return type;
	}
	
	private MetadataListType GetMetadataListType(TypeInfoType info, MetadataListKind kind, string member) =>
		GetMetadataListType(info.Described, kind, member);
	
	private MetadataListType GetMetadataListType(TypeSymbol described, MetadataListKind kind, string member)
	{
		if (_metadataListTypes.TryGetValue((described, kind), out var existing))
			return existing;
		
		var type = new MetadataListType(described, kind,
			$"{ModuleType.DescribeForm(described)}[{described.Name}].{member}");
		
		_metadataListTypes[(described, kind)] = type;
		RegisterNativeMember(type, "length", NativeMemberIntrinsic.ListLength, NativeSymbols.UIntSize);
		return type;
	}
	
	public MetadataListType GetPayloadListType(MetadataLoop caseLoop)
	{
		if (caseLoop.PayloadList is { } existing)
			return existing;
		
		var type = new MetadataListType(caseLoop.Described, MetadataListKind.Payload,
			$"typeOf[{caseLoop.Described.Name}].case.fields")
		{
			CaseLoop = caseLoop
		};
		
		RegisterNativeMember(type, "length", NativeMemberIntrinsic.ListLength, NativeSymbols.UIntSize);
		caseLoop.PayloadList = type;
		return type;
	}
	
	public MetadataListType GetParameterListType(MetadataLoop functionLoop)
	{
		if (functionLoop.ParameterList is { } existing)
			return existing;
		
		var owner = functionLoop.Kind == MetadataListKind.Methods ? "method" : "function";
		var type = new MetadataListType(functionLoop.Described, MetadataListKind.Parameters,
			$"typeOf[{functionLoop.Described.Name}].{owner}.parameters")
		{
			FunctionLoop = functionLoop
		};
		
		RegisterNativeMember(type, "length", NativeMemberIntrinsic.ListLength, NativeSymbols.UIntSize);
		functionLoop.ParameterList = type;
		return type;
	}
	
	public static int CountParameters(FunctionInfo function) =>
		function.Signature.ParameterTypes.Length - (function.Symbol.Kind == FunctionKind.Method ? 1 : 0);
	
	public static int CountFunctionItems(FunctionInfo function, MetadataListKind kind) =>
		kind == MetadataListKind.TypeParameters
			? function.Symbol.DeclaredTypeParameters.Length
			: CountParameters(function);
	
	public TypeSymbol CreateLoopVariableType(MetadataLoop loop)
	{
		if (loop.Kind == MetadataListKind.Types)
			return GetTypeInfoType(loop.ItemType, loop.ItemName);
		
		if (loop.Kind == MetadataListKind.Modules)
			return GetModuleInfoType(loop.ItemType, loop.ItemName);
		
		if (loop.Kind is MetadataListKind.TypeArguments or MetadataListKind.TypeParameters)
		{
			var argument = GetTypeInfoType(loop.ItemType, loop.ItemName);
			RegisterNativeMember(argument, "isValue", NativeMemberIntrinsic.ArgumentIsValue, NativeSymbols.Bool);
			if (loop.Kind == MetadataListKind.TypeArguments)
				RegisterNativeMember(argument, "value", NativeMemberIntrinsic.ArgumentValue,
					NativeSymbols.UntypedInteger);
			
			RegisterNativeMember(argument, "type", NativeMemberIntrinsic.ArgumentType, GetTypeInfoType(loop.ValueType));
			return argument;
		}
		
		var type = new LoopItemType(loop);
		RegisterNativeMember(type, "name", NativeMemberIntrinsic.ItemName, NativeSymbols.Str);
		if (loop.Kind is MetadataListKind.Constants or MetadataListKind.Properties or MetadataListKind.Parameters
		    or MetadataListKind.Variables)
		{
			RegisterNativeMember(type, "type", NativeMemberIntrinsic.FieldType, GetTypeInfoType(loop.ItemType));
			if (loop.Kind == MetadataListKind.Constants)
				RegisterNativeMember(type, "value", NativeMemberIntrinsic.ConstantValue, loop.ItemType);
			else if (loop.Kind == MetadataListKind.Variables)
			{
				RegisterNativeMember(type, "value", NativeMemberIntrinsic.VariableValue, loop.ItemType);
				RegisterNativeMember(type, "isWritable", NativeMemberIntrinsic.FieldIsWritable, NativeSymbols.Bool);
			}
			else if (loop.Kind == MetadataListKind.Properties)
			{
				RegisterNativeMember(type, "of", NativeMemberIntrinsic.PropertyOf, loop.ItemType);
				RegisterNativeMember(type, "isWritable", NativeMemberIntrinsic.FieldIsWritable, NativeSymbols.Bool);
			}
			
			return type;
		}
		
		if (loop.Kind is MetadataListKind.Functions or MetadataListKind.Methods)
		{
			RegisterNativeMember(type, "type", NativeMemberIntrinsic.FieldType, GetTypeInfoType(loop.ItemType));
			RegisterNativeMember(type, "parameters", NativeMemberIntrinsic.FunctionParameters,
				GetParameterListType(loop));
			
			RegisterNativeMember(type, "typeParameters", NativeMemberIntrinsic.FunctionTypeParameters,
				GetTypeParameterListType(loop));
			
			RegisterNativeMember(type, "isGeneric", NativeMemberIntrinsic.FunctionIsGeneric, NativeSymbols.Bool);
			
			if (loop.Kind == MetadataListKind.Functions)
				RegisterNativeMember(type, "value", NativeMemberIntrinsic.FunctionValue, loop.ItemType);
			else
			{
				RegisterNativeMember(type, "of", NativeMemberIntrinsic.MethodOf, loop.ItemType);
				RegisterNativeMember(type, "isMut", NativeMemberIntrinsic.MethodIsMut, NativeSymbols.Bool);
			}
			
			return type;
		}
		
		if (loop.Kind == MetadataListKind.Cases)
		{
			RegisterNativeMember(type, "value", NativeMemberIntrinsic.CaseValue, loop.Described);
			RegisterNativeMember(type, "fields", NativeMemberIntrinsic.CaseFields, GetPayloadListType(loop));
			RegisterNativeMember(type, "hasDefault", NativeMemberIntrinsic.CaseHasDefault, NativeSymbols.Bool);
			return type;
		}
		
		RegisterNativeMember(type, "of", NativeMemberIntrinsic.FieldOf, loop.ItemType);
		RegisterNativeMember(type, "type", NativeMemberIntrinsic.FieldType, GetTypeInfoType(loop.ItemType));
		
		RegisterNativeMember(type, "isWritable", NativeMemberIntrinsic.FieldIsWritable, NativeSymbols.Bool);
		
		_memberTypes[loop.Member] = loop.ItemType;
		_memberTypes[loop.WritableMember] = loop.ItemType;
		return type;
	}
	
	private void RegisterNativeMember(TypeSymbol type, string name, NativeMemberIntrinsic intrinsic,
		TypeSymbol memberType)
	{
		var member = new PropertySymbol(name) { Getter = new NativeAccessor(intrinsic) };
		_members.GetOrAdd(type)[member.Name] = member;
		_memberTypes[member] = memberType;
	}
	
	public void SetAttributes(object node, ImmutableArray<AttributeValue> attributes) => _attributes[node] = attributes;
	
	public ImmutableArray<AttributeValue> GetAttributes(FieldSymbol field) => GetAttributes(field.Node);
	
	public ImmutableArray<AttributeValue> GetAttributes(EnumCaseSymbol enumCase) => GetAttributes(enumCase.Node);
	
	public ImmutableArray<AttributeValue> GetAttributes(TypeSymbol type) => type switch
	{
		RecordSymbol record => GetAttributes(record.Node),
		EnumSymbol enumType => GetAttributes(enumType.Node),
		_ => []
	};
	
	public Action<object>? ResolveAttributes { get; set; }
	
	private ImmutableArray<AttributeValue> GetAttributes(object? node)
	{
		if (node is null)
			return [];
		
		if (!_attributes.ContainsKey(node))
			ResolveAttributes?.Invoke(node);
		
		return _attributes.TryGetValue(node, out var attributes) ? attributes : [];
	}
	
	public IEnumerable<FieldSymbol> GetRecordFields(TypeSymbol type, FieldView view) =>
		type is RecordSymbol { IsUnion: false }
			? GetMembers(type).OfType<FieldSymbol>().Where(field => view.CanRead(type, field))
			: [];
	
	public int CountItems(TypeSymbol type, MetadataListKind kind, FieldView view) => type is ModuleType module
		? CountModuleItems(module, kind, view)
		: CountTypeItems(type, kind, view);
	
	private int CountTypeItems(TypeSymbol type, MetadataListKind kind, FieldView view) => kind switch
	{
		MetadataListKind.Fields => GetRecordFields(type, view).Count(),
		MetadataListKind.Cases => type is EnumSymbol enumType ? enumType.Cases.Length : 0,
		MetadataListKind.TypeArguments => GetTypeArguments(type).Length,
		MetadataListKind.Functions or MetadataListKind.Methods => GetListedFunctions(type, kind, view).Count(),
		MetadataListKind.Constants => GetListedConstants(type, view).Count(),
		MetadataListKind.Properties => GetListedProperties(type, view).Count(),
		_ => throw new InvalidOperationException()
	};
	
	public Func<FunctionSymbol, FunctionInfo?>? FunctionInfos { get; set; }
	public Func<GlobalSymbol, GlobalInfo?>? GlobalInfos { get; set; }
	
	private IEnumerable<GlobalInfo> GetListedConstants(TypeSymbol type, FieldView view) =>
		type is NamedTypeSymbol named
			? named.StaticFields
				.Where(global => global.IsConstant && view.CanUse(type, global.Visibility, global.Syntax))
				.Select(global => GlobalInfos?.Invoke(global))
				.OfType<GlobalInfo>()
			: [];
	
	private IEnumerable<(PropertySymbol Property, FunctionInfo Getter, FunctionInfo? Setter)> GetListedProperties(
		TypeSymbol type, FieldView view) => type is NamedTypeSymbol named
		? named.Properties
			.Where(property => !property.IsStatic && view.CanUse(type, property.Visibility, property.Node))
			.Select(property => (Property: property, Getter: FindAccessor(type, property.Getter, view, property.Node),
				Setter: FindAccessor(type, property.Setter, view, property.Node)))
			.Where(static found => found.Getter is not null &&
			                       found.Getter.Value.DeclaredSignature.GetMode(0) != ParameterMode.Value)
			.Select(static found => (found.Property, found.Getter!.Value, found.Setter))
		: [];
	
	private FunctionInfo? FindAccessor(TypeSymbol type, AccessorImpl? accessor, FieldView view, object? property) =>
		accessor is FunctionAccessor { Function: var function } && view.CanUse(type, function.Visibility, property) &&
		FunctionInfos?.Invoke(function) is { } info
			? InstantiateFunction(info, GetWitnessArguments(type, function, default, []))
			: null;
	
	private IEnumerable<FunctionInfo> GetListedFunctions(TypeSymbol type, MetadataListKind kind, FieldView view) =>
		type.Methods
			.Select(static method => method.Function)
			.Where(function => function is { Syntax: FunctionNode { Identifier.Type: TokenType.Identifier } } &&
			                   function.Kind == (kind == MetadataListKind.Methods
				                   ? FunctionKind.Method
				                   : FunctionKind.Free) &&
			                   view.CanUse(type, function.Visibility, function.Syntax))
			.Select(function => FunctionInfos?.Invoke(function) is { } info
				? InstantiateFunction(info,
					GetWitnessArguments(type, function, default, function.DeclaredTypeParameters))
				: (FunctionInfo?)null)
			.OfType<FunctionInfo>()
			.Where(static info => info.Symbol.Kind == FunctionKind.Free ||
			                      info.DeclaredSignature.GetMode(0) != ParameterMode.Value);
	
	public FunctionInfo? InstantiateItem(TypeSymbol owner, FunctionInfo item, ImmutableArray<TypeSymbol> arguments)
	{
		var symbol = item.Symbol;
		var declared = symbol.DeclaredTypeParameters;
		if (declared.Length == 0 || declared.Length != arguments.Length ||
		    arguments.Any(ContainsTypeParameters) || FunctionInfos?.Invoke(symbol) is not { } definition)
			return null;
		
		var all = GetWitnessArguments(owner, symbol, default, arguments);
		var map = CreateMap(definition.Symbol.TypeParameters, all);
		for (var i = 0; i < declared.Length; i++)
		{
			if (FindConstraintViolation(declared[i], arguments[i], map) is not null)
				return null;
		}
		
		return InstantiateFunction(definition, all);
	}
	
	public MetadataListType GetTypeParameterListType(MetadataLoop functionLoop)
	{
		if (functionLoop.TypeParameterList is { } existing)
			return existing;
		
		var owner = functionLoop.Kind == MetadataListKind.Methods ? "method" : "function";
		var type = new MetadataListType(functionLoop.Described, MetadataListKind.TypeParameters,
			$"typeOf[{functionLoop.Described.Name}].{owner}.typeParameters")
		{
			FunctionLoop = functionLoop
		};
		
		RegisterNativeMember(type, "length", NativeMemberIntrinsic.ListLength, NativeSymbols.UIntSize);
		functionLoop.TypeParameterList = type;
		return type;
	}
	
	public TypeSymbol GetListedFunctionType(FunctionInfo function)
	{
		var signature = function.Signature;
		var receivers = function.Symbol.Kind == FunctionKind.Method ? 1 : 0;
		var type = GetFunctionType(false, [..signature.ParameterTypes.Skip(receivers)], signature.ReturnType,
			signature.IsVariadic, signature.HasVariadicParameter);
		
		return receivers == 0 && FunctionInfos?.Invoke(function.Symbol)?.MangledName is { } name
			? GetLambdaType(type, function, name)
			: type;
	}
	
	public List<MetadataItem> FindItems(MetadataLoop loop, TypeSymbol described,
		IReadOnlyDictionary<MetadataLoop, MetadataItem> active) => described is ModuleType module
		? FindModuleItems(loop, module, active)
		: FindTypeItems(loop, described, active);
	
	private List<MetadataItem> FindTypeItems(MetadataLoop loop, TypeSymbol described,
		IReadOnlyDictionary<MetadataLoop, MetadataItem> active) => loop.Kind switch
	{
		MetadataListKind.Fields =>
		[
			..GetRecordFields(described, loop.View).Select((field, k) =>
				new MetadataItem(k, field.Name, field, null, GetTypeOfMember(field)))
		],
		MetadataListKind.Cases => described is EnumSymbol enumType
			?
			[
				..enumType.Cases.Select(static (enumCase, k) =>
					new MetadataItem(k, enumCase.Name, null, enumCase, null))
			]
			: [],
		MetadataListKind.TypeArguments => FindTypeArgumentItems(described),
		MetadataListKind.Functions or MetadataListKind.Methods =>
		[
			..GetListedFunctions(described, loop.Kind, loop.View).Select((function, k) =>
				new MetadataItem(k, function.Symbol.DeclaredName, null, null, GetListedFunctionType(function))
				{
					Function = function,
					Declaration = function.Symbol.Syntax
				})
		],
		MetadataListKind.Constants =>
		[
			..GetListedConstants(described, loop.View).Select(static (constant, k) =>
				new MetadataItem(k, constant.Symbol.Name, null, null, constant.Type)
				{
					Global = constant,
					Declaration = constant.Symbol.Syntax
				})
		],
		MetadataListKind.Properties =>
		[
			..GetListedProperties(described, loop.View).Select(static (found, k) =>
				new MetadataItem(k, found.Property.Name, null, null, found.Getter.Signature.ReturnType)
				{
					Function = found.Getter,
					Setter = found.Setter,
					Declaration = found.Property.Node
				})
		],
		MetadataListKind.Parameters => FindParameterItems(active[loop.FunctionLoop!].Function!.Value),
		MetadataListKind.TypeParameters =>
		[
			..active[loop.FunctionLoop!].Function!.Value.Symbol.DeclaredTypeParameters
				.OfType<TypeParameterSymbol>()
				.Select(static (parameter, k) => new MetadataItem(k, parameter.Name, null, null, parameter)
				{
					ValueType = parameter.ValueType
				})
		],
		_ => FindPayloadItems((EnumSymbol)described, active[loop.CaseLoop!].Case!)
	};
	
	public ImmutableArray<TypeSymbol> GetTypeArguments(TypeSymbol type) => type switch
	{
		ArrayType { LengthParameter: { } length } array => [array.ElementType, length],
		ArrayType array => [array.ElementType, GetValueArgument(array.Length)],
		PointerType pointer => [pointer.BaseType],
		_ => type.TypeArguments
	};
	
	private static TypeSymbol? GetValueParameterType(TypeSymbol type, int index) => type switch
	{
		ArrayType => index == 1 ? NativeSymbols.UIntSize : null,
		NamedTypeSymbol named when index < named.Definition.TypeParameters.Length =>
			named.Definition.TypeParameters[index].ValueType,
		_ => null
	};
	
	private List<MetadataItem> FindTypeArgumentItems(TypeSymbol described) =>
	[
		..GetTypeArguments(described).Select((argument, k) => new MetadataItem(k, argument.Name, null, null, argument)
		{
			ValueType = argument is ValueArgumentType ? GetValueParameterType(described, k) : null
		})
	];
	
	private static List<MetadataItem> FindParameterItems(FunctionInfo function)
	{
		var receivers = function.Symbol.Kind == FunctionKind.Method ? 1 : 0;
		var nodes = function.Symbol.Syntax is FunctionNode node ? node.Parameters : [];
		return
		[
			..Enumerable.Range(0, CountParameters(function)).Select(k =>
				new MetadataItem(k, k < nodes.Length ? nodes[k].Identifier.Text : "", null, null,
					function.Signature.ParameterTypes[k + receivers])
				{
					Function = function,
					Declaration = k < nodes.Length ? nodes[k] : null
				})
		];
	}
	
	private List<MetadataItem> FindPayloadItems(EnumSymbol enumType, EnumCaseSymbol enumCase)
	{
		var types = GetPayloadTypes(enumType, enumCase);
		return [..enumCase.Fields.Select((field, k) => new MetadataItem(k, field.Name, field, null, types[k]))];
	}
	
	public AttributeValue? FindAttribute(MetadataItem? item, TypeSymbol? owner, TypeSymbol tested) =>
		GetItemAttributes(item, owner).FirstOrDefault(attribute => attribute.Type == tested);
	
	public bool? FoldMetadataTest(MetadataKind kind, MetadataLoop? loop, MetadataItem? item,
		IReadOnlyDictionary<TypeParameterSymbol, TypeSymbol>? substitution, TypeSymbol? tested, TypeSymbol? owner,
		bool requiresConstant)
	{
		substitution ??= _known;
		var result = FoldTest(kind, loop, item, substitution, tested, owner, requiresConstant);
		return result == true && !HoldsDerived(tested, substitution) ? false : result;
	}
	
	private bool? FoldTest(MetadataKind kind, MetadataLoop? loop, MetadataItem? item,
		IReadOnlyDictionary<TypeParameterSymbol, TypeSymbol> substitution, TypeSymbol? tested, TypeSymbol? owner,
		bool requiresConstant)
	{
		if (kind == MetadataKind.SameType)
			return CompareTypes(RemoveNarrowing(Concrete(owner!)), RemoveNarrowing(Concrete(tested!)));
		
		if (kind == MetadataKind.ConstraintTest && loop is null)
			return Concrete(owner!) is var concrete && !ContainsTypeParameters(concrete)
				? FindConstraintViolation((TypeParameterSymbol)tested!, concrete, substitution) is null
				: null;
		
		if (kind == MetadataKind.AttributeTest && loop is null && owner is not null)
			return Concrete(owner) is var described && !ContainsTypeParameters(described)
				? FindAttribute(null, described, Concrete(tested!)) is not null
				: null;
		
		if (loop is null || item is null ||
		    loop.Kind is not (MetadataListKind.TypeParameters or MetadataListKind.Functions
			    or MetadataListKind.Methods) && item.Function?.Symbol.DeclaredTypeParameters.IsEmpty != false &&
		    item.Type is { } type && ContainsTypeParameters(type) ||
		    ContainsTypeParameters(Concrete(loop.Described)))
			return null;
		
		if (kind == MetadataKind.ConstraintTest && owner is not null &&
		    loop.FindInstantiation(owner) is { } instantiation)
			return InstantiateItem(Concrete(loop.Described), item.Function!.Value,
				       [..instantiation.Arguments.Select(Concrete)]) is { } instance &&
			       FindConstraintViolation((TypeParameterSymbol)tested!, GetListedFunctionType(instance),
				       substitution) is null;
		
		return kind switch
		{
			MetadataKind.HasItem => true,
			MetadataKind.CaseHasDefault => GetPayloadTypes((EnumSymbol)Concrete(loop.Described), item.Case!)
				.All(HasDefault),
			MetadataKind.FieldIsWritable => item switch
			{
				{ Field: { } field } => loop.View.CanWrite(Concrete(loop.Described), field),
				{ Global: { Symbol: var global } } => global.IsMutable && loop.View.CanWrite(global),
				_ => item.Setter is not null
			},
			MetadataKind.AttributeTest => FindAttribute(item, null, Concrete(tested!)) is not null,
			MetadataKind.TraitTest => item.Function is not { Symbol.DeclaredTypeParameters.IsEmpty: false } &&
			                          Concrete(tested!) is TraitType trait && (requiresConstant
				                          ? IsConstantConformance(item.Type!, trait)
				                          : Conforms(item.Type!, trait)),
			MetadataKind.ConstraintTest => item.Function is not { Symbol.DeclaredTypeParameters.IsEmpty: false } &&
			                               FindConstraintViolation((TypeParameterSymbol)tested!, item.Type!,
				                               substitution) is null,
			MetadataKind.FunctionIsGeneric => item.Function?.Symbol.DeclaredTypeParameters.IsEmpty == false,
			MetadataKind.MethodIsMut => item.Function?.DeclaredSignature.GetMode(0) == ParameterMode.Mut,
			MetadataKind.ArgumentIsValue => item.Type is ValueArgumentType or TypeParameterSymbol { IsValue: true },
			_ => null
		};
		
		TypeSymbol Concrete(TypeSymbol type) => Substitute(type, substitution);
	}
	
	private static bool? CompareTypes(TypeSymbol first, TypeSymbol second) =>
		first == second ? true : ContainsTypeParameters(first) || ContainsTypeParameters(second) ? null : false;
	
	public static bool IsMetadataType(TypeSymbol type) =>
		type is TypeInfoType or ModuleInfoType or MetadataListType or LoopItemType or FixedItemType;
	
	public FixedItemType CreateFixedItemType(MetadataLoop loop, MetadataItem item)
	{
		var type = new FixedItemType(loop, item);
		RegisterNativeMember(type, "name", NativeMemberIntrinsic.ItemName, NativeSymbols.Str);
		if (item.Type is { } itemType)
		{
			RegisterNativeMember(type, "type", NativeMemberIntrinsic.FieldType, GetTypeInfoType(itemType));
			RegisterNativeMember(type, "of", NativeMemberIntrinsic.FieldOf, itemType);
			RegisterNativeMember(type, "isWritable", NativeMemberIntrinsic.FieldIsWritable, NativeSymbols.Bool);
		}
		
		return type;
	}
	
	private List<MetadataItem> FindModuleItems(MetadataLoop loop, ModuleType module,
		IReadOnlyDictionary<MetadataLoop, MetadataItem> active) => loop.Kind switch
	{
		MetadataListKind.Functions =>
		[
			..GetModuleFunctions(module, loop.View).Select((function, k) =>
				new MetadataItem(k, function.Symbol.DeclaredName, null, null, GetListedFunctionType(function))
				{
					Function = function,
					Declaration = function.Symbol.Syntax
				})
		],
		MetadataListKind.Constants or MetadataListKind.Variables =>
		[
			..GetModuleGlobals(module, loop.View, loop.Kind == MetadataListKind.Constants).Select(static (global, k) =>
				new MetadataItem(k, global.Symbol.Name, null, null, global.Type)
				{
					Global = global,
					Declaration = global.Symbol.Syntax
				})
		],
		MetadataListKind.Types =>
		[
			..GetModuleTypes(module, loop.View)
				.Select(static (type, k) => new MetadataItem(k, type.Name, null, null, type))
		],
		MetadataListKind.Modules =>
		[
			..GetNestedModules(module).Select((nested, k) =>
				new MetadataItem(k, nested.Path.Name, null, null, nested))
		],
		_ => FindTypeItems(loop, module, active)
	};
	
	private int CountModuleItems(ModuleType module, MetadataListKind kind, FieldView view) => kind switch
	{
		MetadataListKind.Functions => GetModuleFunctions(module, view).Count(),
		MetadataListKind.Constants or MetadataListKind.Variables =>
			GetModuleGlobals(module, view, kind == MetadataListKind.Constants).Count(),
		MetadataListKind.Types => GetModuleTypes(module, view).Count(),
		MetadataListKind.Modules => GetNestedModules(module).Count(),
		_ => 0
	};
	
	private static IEnumerable<Symbol> GetModuleMembers(ModuleType module, FieldView view) => module.Path.Members.Values
		.Concat(module.Path.PrivateMembers.Values)
		.SelectMany(static members => members)
		.Where(view.CanSee)
		.OrderBy(module.Index.GetDeclarationOrder);
	
	private IEnumerable<FunctionInfo> GetModuleFunctions(ModuleType module, FieldView view) =>
		GetModuleMembers(module, view)
			.OfType<FunctionSymbol>()
			.Where(static function => function is
			{
				Kind: FunctionKind.Free, Syntax: FunctionNode { Identifier.Type: TokenType.Identifier }
			})
			.Select(function => FunctionInfos?.Invoke(function))
			.OfType<FunctionInfo>();
	
	private IEnumerable<GlobalInfo> GetModuleGlobals(ModuleType module, FieldView view, bool constants) =>
		GetModuleMembers(module, view)
			.OfType<GlobalSymbol>()
			.Where(global => global.IsConstant == constants && !global.IsImport)
			.Select(global => GlobalInfos?.Invoke(global))
			.OfType<GlobalInfo>();
	
	private static IEnumerable<NamedTypeSymbol> GetModuleTypes(ModuleType module, FieldView view) =>
		GetModuleMembers(module, view)
			.OfType<NamedTypeSymbol>()
			.Where(static type => type is RecordSymbol or EnumSymbol && type.TypeParameters.IsEmpty);
	
	private IEnumerable<ModuleType> GetNestedModules(ModuleType module) => module.Path.Children.Values
		.OrderBy(static nested => nested.Name, StringComparer.Ordinal)
		.Select(nested => GetModuleType(nested, module.Index));
}