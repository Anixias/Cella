using System.Collections.Immutable;
using System.Numerics;
using Celvi.Core.Binding;
using Celvi.Core.Binding.Constants;
using Celvi.Core.Binding.Nodes;
using Celvi.Core.Collections;
using Celvi.Core.Syntax;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;

namespace Celvi.Core.Symbols;

public enum Visibility
{
	/// <summary>
	/// Only visible within the containing symbol
	/// </summary>
	Private,
	
	Module,
	Project,
	
	/// <summary>
	/// Visible to other assemblies, exported
	/// </summary>
	Public
}

public interface IExportable
{
	Visibility Visibility { get; }
}

public static class VisibilityExtensions
{
	extension(Visibility)
	{
		public static Visibility FromKeyword(Token? keyword) => keyword?.Type switch
		{
			TokenType.KeywordPub => Visibility.Public,
			TokenType.KeywordMod => Visibility.Module,
			TokenType.KeywordPvt => Visibility.Private,
			_ => Visibility.Project
		};
	}
}

public abstract class Symbol(string name)
{
	public string Name { get; } = name;
}

public sealed class AssemblySymbol
(
	string name,
	SymbolTable symbolTable,
	SignatureTable signatureTable,
	FunctionInfo? entryPoint
) : Symbol(name)
{
	public SymbolTable SymbolTable { get; } = symbolTable;
	public SignatureTable SignatureTable { get; } = signatureTable;
	public FunctionInfo? EntryPoint { get; } = entryPoint;
	public Documentation? Documentation { get; set; }
}

public sealed class ModuleSymbol
(
	ModuleName moduleName
) : Symbol(moduleName.Text)
{
	public ModuleName ModuleName { get; } = moduleName;
	public List<FileSymbol> Files { get; } = [];
}

public sealed class ModulePathSymbol(string name, string path, ModulePathSymbol? parent) : Symbol(name)
{
	public string Path { get; } = path;
	public ModulePathSymbol? Parent { get; } = parent;
	public OrderedDictionary<string, List<Symbol>> Members { get; } = [];
	public OrderedDictionary<string, List<Symbol>> PrivateMembers { get; } = [];
	public OrderedDictionary<string, ModulePathSymbol> Children { get; } = [];
}

public sealed class FileSymbol(FileNode syntax, ModuleSymbol module, IEnumerable<Symbol> symbols)
	: Symbol(syntax.FileName)
{
	public FileNode Syntax { get; } = syntax;
	public string FullPath { get; } = syntax.FullPath;
	public ModuleSymbol Module { get; } = module;
	
	public OrderedTable<string, ImmutableArray<Symbol>> Symbols { get; } = symbols
		.ToOrderedSet()
		.GroupBy(static s => s.Name)
		.Select(static g => KeyValuePair.Create(g.Key, g.ToImmutableArray()))
		.ToOrderedTable();
}

public enum FunctionKind
{
	Free,
	Method,
	Constructor,
	Destructor,
	External
}

public sealed class FunctionSymbol
(
	string name,
	IDeclarationNode syntax,
	Visibility visibility,
	FunctionInfo? containingFunction,
	IEnumerable<ParameterSymbol> parameters,
	FunctionKind kind
)
	: Symbol(name), IExportable
{
	public IDeclarationNode Syntax { get; } = syntax;
	public string DeclaredName { get; init; } = name;
	public Visibility Visibility { get; internal set; } = visibility;
	public FunctionInfo? ContainingFunction { get; } = containingFunction;
	public ImmutableArray<ParameterSymbol> Parameters { get; } = parameters.ToImmutableArray();
	public FunctionKind Kind { get; } = kind;
	public SourceLocation Definition { get; } = syntax.SourceLocation;
	public bool IsExternal => Kind == FunctionKind.External || Syntax is FunctionNode { IsExternal: true };
	public bool IsWeak => Syntax is FunctionNode { IsExternal: true, Weak: not null };
	
	public string? ExternalName => Syntax switch
	{
		ExternalFunctionNode node => node.ExternalName?.Text ?? Name,
		FunctionNode { IsExternal: true } node =>
			node.ExternalName?.Text ?? (Visibility == Visibility.Public ? Name : null),
		_ => null
	};
	
	public TokenType? Operator { get; } =
		syntax is FunctionNode { Identifier.Type: not TokenType.Identifier and var type } ? type : null;
	
	public bool IsConversion => Operator is TokenType.KeywordAs or TokenType.KeywordNew;
	
	public bool IsConstant => Syntax switch
	{
		FunctionNode node => node.Modifiers.Any(static token => token.Type == TokenType.KeywordConst) ||
		                     Property?.Node?.Modifiers.Any(static token => token.Type == TokenType.KeywordConst) ==
		                     true,
		ConstructorNode node => node.Default is not null ||
		                        node.Modifiers.Any(static token => token.Type == TokenType.KeywordConst),
		_ => false
	};
	
	public PropertySymbol? Property { get; internal set; }
	public TraitSymbol? Trait { get; internal set; }
	public FunctionSymbol? Refines { get; internal set; }
	public ImmutableArray<TypeSymbol> RefinedArguments { get; internal set; } = [];
	public ImplSymbol? Impl { get; internal set; }
	public ImmutableArray<TypeParameterSymbol> TypeParameters { get; internal set; } = [];
	public ImmutableArray<TypeParameterSymbol> DeclaredTypeParameters { get; internal set; } = [];
	public ImmutableArray<NamePart> QualifiedName { get; internal set; } = [];
	public ImmutableArray<LocalVariableSymbol> Captures { get; internal set; } = [];
	public ImmutableArray<ParameterSymbol> KeptParameters { get; internal set; } = [];
}

public abstract class TypeSymbol(string name, TypeSymbol? containingType = null, params IEnumerable<Symbol> children)
	: Symbol(name)
{
	public TypeSymbol? ContainingType { get; } = containingType;
	
	public OrderedTable<string, Symbol> Children { get; private protected set; } =
		children.Select(static s => KeyValuePair.Create(s.Name, s)).ToOrderedTable();
	
	public virtual ImmutableArray<TypeSymbol> TypeArguments => [];
	public virtual TypeSymbol OriginalDefinition => this;
	
	public virtual IEnumerable<MethodSymbol> Methods => [];
	
	public IEnumerable<MethodSymbol> GetFunctions(string name) => Methods.Where(method => method.Name == name);
	public virtual GlobalSymbol? GetStaticField(string name) => null;
	public virtual PropertySymbol? GetProperty(string name) => null;
}

public sealed class TypeParameterSymbol(string name, IEnumerable<Token> keywords) : TypeSymbol(name)
{
	public ImmutableArray<Token> Keywords { get; } = keywords.ToImmutableArray();
	public bool HasNull => Has(TokenType.KeywordNull);
	public bool IsCopy => Has(TokenType.KeywordCopy) || IsAtomic || IsExt || IsEnum;
	public bool IsAtomic => Has(TokenType.KeywordAtomic);
	public bool IsExt => Has(TokenType.KeywordExt);
	public bool HasDrop => Has(TokenType.KeywordDrop);
	public bool HasNew => Has(TokenType.KeywordNew);
	public bool HasDefault => Has(TokenType.KeywordDefault) || IsEnum;
	public bool IsEnum => Has(TokenType.KeywordEnum);
	public bool IsTrait => Has(TokenType.KeywordTrait);
	public bool IsValue { get; init; }
	public bool IsSelf { get; init; }
	public bool IsDerived { get; init; }
	public bool IsImplicit { get; init; }
	
	public bool IsModule
	{
		get => field || Has(TokenType.KeywordMod);
		init;
	}
	
	public bool DeclaresDefault { get; init; }
	public TypeSymbol? DefaultArgument { get; internal set; }
	public Token? Definition { get; init; }
	public TypeSymbol? ConstantOwner { get; init; }
	public TraitType? ConstantTrait { get; init; }
	public GlobalSymbol? Constant { get; init; }
	public string? Owner { get; init; }
	public TypeParameterSymbol? Origin { get; init; }
	public TypeDerivation? Derivation { get; internal set; }
	public ImmutableArray<TypeSymbol> Shapes { get; internal set; } = [];
	public TypeSymbol? ValueType { get; internal set; }
	public ImmutableArray<TokenType> InheritedConstraints { get; internal set; } = [];
	
	public IEnumerable<TokenType> DeclaredConstraints => Keywords.Select(static token => token.Type);
	
	public bool Declares(TokenType keyword) => Keywords.Any(token => token.Type == keyword);
	
	private bool Has(TokenType keyword) => Declares(keyword) || InheritedConstraints.Contains(keyword);
}

public sealed class InvalidType : TypeSymbol
{
	public static InvalidType Instance { get; } = new();
	
	private InvalidType() : base("??")
	{
	}
}

public interface IPrimitiveType
{
	PrimitiveTypeKind Kind { get; }
}

public class PrimitiveType(string name, PrimitiveTypeKind kind) : TypeSymbol(name), IPrimitiveType
{
	public PrimitiveTypeKind Kind { get; } = kind;
}

public abstract class IntegerStorageType(string name, PrimitiveTypeKind kind) : PrimitiveType(name, kind)
{
	public abstract bool IsSigned { get; }
}

public sealed class IntegerType(string name, PrimitiveTypeKind kind, bool isSigned)
	: IntegerStorageType(name, kind)
{
	public override bool IsSigned { get; } = isSigned;
}

public sealed class CharType() : IntegerStorageType("char", PrimitiveTypeKind.Char)
{
	public override bool IsSigned => false;
}

public sealed class FloatType(string name, PrimitiveTypeKind kind) : PrimitiveType(name, kind);
public sealed class StringType(string name, PrimitiveTypeKind kind) : PrimitiveType(name, kind);

public enum MaterializationMode
{
	Default,
	Overload
}

public abstract class UntypedType(string name) : TypeSymbol(name)
{
	public abstract int MaterializationCost(TypeSymbol target, MaterializationMode mode);
}

public sealed class NeverType() : UntypedType("never")
{
	public static NeverType Instance { get; } = new();
	
	public override int MaterializationCost(TypeSymbol target, MaterializationMode mode) => 0;
}

public sealed class UntypedIntegerType(bool isUnsigned = false)
	: UntypedType(isUnsigned ? "unsigned integer literal" : "integer literal")
{
	public static UntypedIntegerType Instance { get; } = new();
	public static UntypedIntegerType Unsigned { get; } = new(true);
	
	public bool IsUnsigned { get; } = isUnsigned;
	
	public override int MaterializationCost(TypeSymbol target, MaterializationMode mode)
	{
		if (IsUnsigned)
			return UnsignedCost(target, mode);
		
		if (target == NativeSymbols.Int32)
			return 0;
		
		switch (mode)
		{
			case MaterializationMode.Overload:
				if (target == NativeSymbols.Int8)
					return 1;
				
				if (target == NativeSymbols.UInt8)
					return 2;
				
				if (target == NativeSymbols.Int16)
					return 3;
				
				if (target == NativeSymbols.UInt16)
					return 4;
				
				if (target == NativeSymbols.UInt32)
					return 5;
				
				if (target == NativeSymbols.Int64)
					return 6;
				
				if (target == NativeSymbols.UInt64)
					return 7;
				
				if (target == NativeSymbols.Int128)
					return 8;
				
				if (target == NativeSymbols.UInt128)
					return 9;
				
				if (target == NativeSymbols.IntSize)
					return 10;
				
				if (target == NativeSymbols.UIntSize)
					return 11;
				
				if (target == NativeSymbols.Float64)
					return 12;
				
				if (target == NativeSymbols.Float32)
					return 13;
				
				return int.MaxValue;
			
			default:
				if (target == NativeSymbols.Int64)
					return 1;
				
				if (target == NativeSymbols.Int128)
					return 2;
				
				return int.MaxValue;
		}
	}
	
	private static int UnsignedCost(TypeSymbol target, MaterializationMode mode)
	{
		TypeSymbol[] order = mode == MaterializationMode.Overload
			?
			[
				NativeSymbols.UInt32, NativeSymbols.UInt8, NativeSymbols.UInt16, NativeSymbols.UInt64,
				NativeSymbols.UInt128, NativeSymbols.UIntSize
			]
			: [NativeSymbols.UInt32, NativeSymbols.UInt64, NativeSymbols.UInt128];
		
		var index = Array.IndexOf(order, target);
		return index < 0 ? int.MaxValue : index;
	}
}

public sealed class UntypedFloatType() : UntypedType("float literal")
{
	public static UntypedFloatType Instance { get; } = new();
	
	public override int MaterializationCost(TypeSymbol target, MaterializationMode mode)
	{
		if (target == NativeSymbols.Float64)
			return 0;
		
		return mode == MaterializationMode.Overload && target == NativeSymbols.Float32 ? 1 : int.MaxValue;
	}
}

public sealed class UntypedNullType() : UntypedType("null")
{
	public static UntypedNullType Instance { get; } = new();
	
	public override int MaterializationCost(TypeSymbol target, MaterializationMode mode) => mode switch
	{
		MaterializationMode.Overload =>
			TypePool.HasNull(target) ? 0 : int.MaxValue,
		_ => target == NativeSymbols.VoidPtr ? 0 : int.MaxValue
	};
}

public sealed class UntypedUndefType() : UntypedType("undef")
{
	public static UntypedUndefType Instance { get; } = new();
	
	public override int MaterializationCost(TypeSymbol target, MaterializationMode mode) =>
		mode == MaterializationMode.Overload ? 0 : int.MaxValue;
}

public sealed class UntypedStringType() : UntypedType("string literal")
{
	public static UntypedStringType Instance { get; } = new();
	
	public override int MaterializationCost(TypeSymbol target, MaterializationMode mode)
	{
		if (target == NativeSymbols.Str)
			return 0;
		
		switch (mode)
		{
			case MaterializationMode.Overload:
				if (target == NativeSymbols.CStr)
					return 1;
				
				return target is FStrType ? 2 : int.MaxValue;
			
			default:
				return int.MaxValue;
		}
	}
}

public sealed class InterpolatedStringType() : UntypedType("interpolated string")
{
	public static InterpolatedStringType Instance { get; } = new();
	
	public override int MaterializationCost(TypeSymbol target, MaterializationMode mode)
	{
		if (mode == MaterializationMode.Default)
			return target == NativeSymbols.Str ? 0 : int.MaxValue;
		
		if (target is FStrType)
			return 0;
		
		if (target == NativeSymbols.Str)
			return 1;
		
		return target == NativeSymbols.CStr ? 2 : int.MaxValue;
	}
}

public sealed class CaseNameType() : UntypedType("case name")
{
	public static CaseNameType Instance { get; } = new();
	
	public override int MaterializationCost(TypeSymbol target, MaterializationMode mode) => int.MaxValue;
}

public sealed class FunctionGroupType(string functionName, IEnumerable<FunctionInfo> functions, string name)
	: UntypedType(name)
{
	public string FunctionName { get; } = functionName;
	public ImmutableArray<FunctionInfo> Functions { get; } = functions.ToImmutableArray();
	
	public FunctionInfo? Find(FunctionType type) => Find(type, false) ?? Find(type, true);
	
	private FunctionInfo? Find(FunctionType type, bool allowsStandIns)
	{
		foreach (var function in Functions)
		{
			if (Matches(function, type, allowsStandIns))
				return function;
		}
		
		return null;
	}
	
	public static bool Matches(FunctionInfo function, FunctionType type, bool allowsStandIns = false)
	{
		var signature = function.Signature;
		var adapts = allowsStandIns && !type.IsExternal;
		return signature.IsVariadic == type.IsVariadic &&
		       signature.HasVariadicParameter == type.HasVariadicParameter &&
		       signature.ParameterTypes.Length == type.ParameterTypes.Length &&
		       (signature.ReturnType == type.ReturnType ||
		        adapts && (signature.ReturnType is NeverType || type.ReturnType == NativeSymbols.Void ||
		                   FunctionType.CanAdapt(signature.ReturnType, type.ReturnType))) &&
		       Enumerable.Range(0, type.ParameterTypes.Length).All(i => ParameterMatches(signature, type, i, adapts));
	}
	
	private static bool ParameterMatches(FunctionSignature signature, FunctionType type, int index, bool adapts)
	{
		var parameter = signature.ParameterTypes[index];
		return parameter == type.ParameterTypes[index] ||
		       adapts && FunctionType.CanAdapt(type.ParameterTypes[index], parameter);
	}
	
	public bool Discards(FunctionType type) =>
		Find(type) is { Signature.ReturnType: var returned } && FunctionType.DiscardsResult(returned, type);
	
	public override int MaterializationCost(TypeSymbol target, MaterializationMode mode) =>
		target is FunctionType type && Find(type) is { } function
			? (function.Symbol.IsExternal == type.IsExternal ? 0 : 1) +
			  (Matches(function, type) ? 0 : 1)
			: int.MaxValue;
}

public sealed class FunctionType : TypeSymbol
{
	public bool IsExternal { get; }
	public ImmutableArray<TypeSymbol> ParameterTypes { get; }
	public TypeSymbol ReturnType { get; }
	public bool IsVariadic { get; }
	public bool HasVariadicParameter { get; }
	public FunctionInfo? Lambda { get; init; }
	public FunctionType? Shared { get; init; }
	public string? LambdaName { get; init; }
	
	public FunctionType(bool isExternal, ImmutableArray<TypeSymbol> parameterTypes, TypeSymbol returnType,
		bool isVariadic = false, bool hasVariadicParameter = false)
		: base(BuildName(isExternal, parameterTypes, returnType, isVariadic, hasVariadicParameter))
	{
		IsExternal = isExternal;
		ParameterTypes = parameterTypes;
		ReturnType = returnType;
		IsVariadic = isVariadic;
		HasVariadicParameter = hasVariadicParameter;
	}
	
	public static bool CanStandIn(FunctionType source, FunctionType target) =>
		!source.IsExternal && !target.IsExternal && SignatureStandsIn(source, target);
	
	public static bool CanAdapt(TypeSymbol source, TypeSymbol target) =>
		source is FunctionType { IsExternal: true } external && target is FunctionType { IsExternal: false } function &&
		SignatureStandsIn(external, function);
	
	public static bool SignatureStandsIn(FunctionType source, FunctionType target) =>
		source.IsVariadic == target.IsVariadic && source.HasVariadicParameter == target.HasVariadicParameter &&
		ReturnStandsIn(source, target) && source.ParameterTypes.SequenceEqual(target.ParameterTypes);
	
	public static bool ReturnStandsIn(FunctionType source, FunctionType target) =>
		source.ReturnType == target.ReturnType || !target.IsExternal &&
		(source.ReturnType is NeverType || target.ReturnType == NativeSymbols.Void);
	
	public static bool DiscardsResult(FunctionType source, FunctionType target) =>
		SignatureStandsIn(source, target) && DiscardsResult(source.ReturnType, target);
	
	public static bool DiscardsResult(TypeSymbol returned, FunctionType target) =>
		!target.IsExternal && target.ReturnType == NativeSymbols.Void && returned != NativeSymbols.Void &&
		returned is not NeverType;
	
	public static bool ReturnFits(FunctionType expected, FunctionType actual) =>
		expected.ReturnType == NativeSymbols.Void || actual.ReturnType != NativeSymbols.Void;
	
	private static string BuildName(bool isExternal, ImmutableArray<TypeSymbol> parameterTypes, TypeSymbol returnType,
		bool isVariadic, bool hasVariadicParameter)
	{
		var last = hasVariadicParameter ? parameterTypes.Length - 1 : -1;
		var parameters = string.Join(", ", parameterTypes
			.Select((type, i) => (i == last ? "..." : "") + type.Name)
			.Concat(isVariadic ? ["..."] : []));
		
		var signature = returnType == NativeSymbols.Void ? parameters
			: parameters.Length == 0 ? $"-> {returnType.Name}"
			: $"{parameters} -> {returnType.Name}";
		
		return $"{(isExternal ? "ext fun" : "fun")}[{signature}]";
	}
}

public sealed class ClosureType
(
	FunctionInfo function,
	ImmutableArray<TypeSymbol> captureTypes,
	FunctionType signature,
	string definitionName
) : TypeSymbol(signature.Name)
{
	public FunctionInfo Function { get; } = function;
	public ImmutableArray<TypeSymbol> CaptureTypes { get; } = captureTypes;
	public FunctionType Signature { get; } = signature;
	public string DefinitionName { get; } = definitionName;
}

public sealed class PointerType : TypeSymbol, IPrimitiveType
{
	public static PointerType VoidPtr { get; } = new("ptr", NativeSymbols.Void, false);
	public static PointerType ReadOnlyVoidPtr { get; } = new("imm", NativeSymbols.Void, true);
	
	private PointerType(string name, TypeSymbol baseType, bool isReadOnly) : base(name)
	{
		BaseType = baseType;
		IsReadOnly = isReadOnly;
	}
	
	public PointerType(TypeSymbol baseType, bool isReadOnly) : this(Describe(baseType, isReadOnly), baseType,
		isReadOnly)
	{
	}
	
	private static string Describe(TypeSymbol baseType, bool isReadOnly) => baseType switch
	{
		DynType dyn => isReadOnly ? dyn.PointerName : $"dyn[mut {dyn.TraitName}]",
		_ => $"{(isReadOnly ? "imm" : "ptr")}[{baseType.Name}]"
	};
	
	public TypeSymbol BaseType { get; }
	public bool IsReadOnly { get; }
	public PrimitiveTypeKind Kind { get; } = PrimitiveTypeKind.Pointer;
}

public sealed class DynType : TypeSymbol
{
	public DynType(TraitType instance) : base($"*dyn[{instance.Name}]")
	{
		Instance = instance;
		TraitName = instance.Name;
	}
	
	public DynType(TypeParameterSymbol parameter) : base($"*dyn[{parameter.Name}]")
	{
		Parameter = parameter;
		TraitName = parameter.Name;
	}
	
	public DynType(FunctionType function) : base($"*dyn[{function.Name}]")
	{
		Function = function;
		TraitName = function.Name;
	}
	
	public TraitType? Instance { get; }
	public FunctionType? Function { get; }
	public TraitSymbol? Trait => Instance?.Trait;
	public ImmutableArray<TypeSymbol> TraitArguments => Instance?.Arguments ?? [];
	public TypeParameterSymbol? Parameter { get; }
	public string TraitName { get; }
	public string PointerName => $"dyn[{TraitName}]";
}

public sealed class TraitType(TraitSymbol trait, ImmutableArray<TypeSymbol> arguments, int shownArguments)
	: TypeSymbol(NamedTypeSymbol.DescribeInstance(trait.Name, arguments, shownArguments))
{
	public TraitSymbol Trait { get; } = trait;
	public ImmutableArray<TypeSymbol> Arguments { get; } = arguments;
}

public sealed class FStrType(DynType value) : TypeSymbol($"fstr[{value.TraitName}]")
{
	public DynType Value { get; } = value;
	public ImmutableArray<MethodSymbol> Parts { get; internal set; } = [];
	
	public override IEnumerable<MethodSymbol> Methods => Parts;
}

public sealed class ArrayType(TypeSymbol elementType, BigInteger length, TypeParameterSymbol? lengthParameter = null)
	: TypeSymbol(lengthParameter is not null
		? $"array[{elementType.Name}, {lengthParameter.Name}]"
		: $"array[{elementType.Name}, {length}]"), IPrimitiveType
{
	public TypeSymbol ElementType { get; } = elementType;
	public BigInteger Length { get; } = length;
	public TypeParameterSymbol? LengthParameter { get; } = lengthParameter;
	public PrimitiveTypeKind Kind { get; } = PrimitiveTypeKind.Array;
}

public sealed class ValueArgumentType(BigInteger value) : TypeSymbol(value.ToString())
{
	public BigInteger Value { get; } = value;
}

public abstract class VariableSymbol(string name, bool isNamed = true) : Symbol(name)
{
	public bool IsNamed { get; init; } = isNamed;
}

public sealed class LocalVariableSymbol(Token identifier, TypeSymbol type, bool isMutable)
	: VariableSymbol(identifier.Text, !identifier.IsDiscard)
{
	public Token Identifier { get; } = identifier;
	public TypeSymbol Type { get; } = type;
	public bool IsMutable { get; } = isMutable;
	public bool IsSynthesized { get; init; }
	public bool IsPatternBinding { get; init; }
	public bool IsAlias { get; init; }
	public bool IsPointerBinding { get; init; }
	public bool IsMutBinding { get; init; }
	public SourceLocation? FirstWrite { get; set; }
	public bool IsLoopBinding { get; init; }
	public bool StartsZeroed { get; init; }
	public bool IsFilledInPlace { get; init; }
	public bool IsDeferred { get; init; }
	public bool IsConstant { get; init; }
	public VariableSymbol? Captured { get; init; }
	public Constant? ConstantValue { get; init; }
}

public sealed class GlobalSymbol(GlobalNode syntax, Visibility visibility)
	: VariableSymbol(syntax.Identifier.Text), IExportable
{
	public GlobalNode Syntax { get; } = syntax;
	public bool IsMutable => Syntax.IsMutable;
	public bool IsConstant => Syntax.IsConstant;
	public Visibility Visibility { get; internal set; } = visibility;
	
	public Visibility WriteVisibility { get; } =
		syntax.WriteVisibility is { } write ? Visibility.FromKeyword(write) : visibility;
	
	public TypeSymbol? ContainingType { get; internal set; }
	public TraitSymbol? Trait { get; set; }
	public ImplSymbol? Impl { get; set; }
	public bool IsExternal => Syntax.IsExternal;
	public bool IsImport => Syntax is { IsExternal: true, Initializer: null };
	
	public string? ExternalName => Syntax.IsExternal
		? Syntax.ExternalName?.Text ?? (IsImport || Visibility == Visibility.Public ? Name : null)
		: null;
}

public enum ParameterMode
{
	Value,
	Mut,
	Imm
}

public static class ParameterModeExtensions
{
	public static TypeSymbol GetDeclaredType(this ParameterMode mode, TypeSymbol passedType) =>
		mode == ParameterMode.Mut && passedType is PointerType pointer ? pointer.BaseType : passedType;
	
	public static bool CanStandInOrAdapt(this ParameterMode mode, TypeSymbol type, ParameterMode expectedMode,
		TypeSymbol expectedType) =>
		mode == expectedMode && type == expectedType || mode != ParameterMode.Mut &&
		expectedMode != ParameterMode.Mut && FunctionType.CanAdapt(expectedType, type);
	
	public static bool IsReadOnly(this ParameterMode mode) => mode is ParameterMode.Value or ParameterMode.Imm;
	
	public static string Describe(this ParameterMode mode, TypeSymbol passedType) => mode switch
	{
		ParameterMode.Mut => $"mut {mode.GetDeclaredType(passedType).Name}",
		ParameterMode.Imm => $"imm {passedType.Name}",
		_ => passedType.Name
	};
}

public sealed class ParameterSymbol : VariableSymbol
{
	public SourceLocation Definition { get; }
	public ParameterMode Mode { get; init; }
	public bool IsDestructorSelf { get; init; }
	public bool IsReceiver { get; init; }
	public bool IsWritten { get; }
	public string? WrittenName => IsNamed ? Name : null;
	
	public ParameterSymbol(Token identifier) : base(identifier.Text, !identifier.IsDiscard)
	{
		Definition = identifier.SourceLocation;
		IsReceiver = identifier.Type == TokenType.KeywordSelf;
		IsWritten = true;
	}
	
	public ParameterSymbol(string name, SourceLocation definition) : base(name)
	{
		Definition = definition;
	}
}

public sealed class LabelSymbol(Token identifier) : Symbol(identifier.Text)
{
	public Token Identifier { get; } = identifier;
}

public abstract class NamedTypeSymbol : TypeSymbol, IExportable
{
	private ImmutableArray<TypeSymbol> typeArguments;
	
	public ImmutableArray<TypeParameterSymbol> TypeParameters { get; private set; }
	public NamedTypeSymbol Definition { get; }
	public override ImmutableArray<TypeSymbol> TypeArguments => typeArguments;
	public override TypeSymbol OriginalDefinition => Definition;
	public bool IsGenericDefinition => !TypeParameters.IsEmpty;
	public bool IsGenericInstance => Definition != this;
	public ImmutableArray<GlobalSymbol> StaticFields { get; init; } = [];
	public ImmutableArray<PropertySymbol> Properties { get; init; } = [];
	public Visibility Visibility { get; }
	public abstract bool IsOwn { get; }
	
	public override GlobalSymbol? GetStaticField(string name) => StaticFields.FirstOrDefault(f => f.Name == name);
	public override PropertySymbol? GetProperty(string name) => Properties.FirstOrDefault(p => p.Name == name);
	
	protected NamedTypeSymbol(string name, Token? visibility, ImmutableArray<TypeParameterSymbol> typeParameters)
		: base(name, null, typeParameters.FirstOfEach(static p => p.Name))
	{
		TypeParameters = typeParameters;
		Definition = this;
		typeArguments = [..typeParameters];
		Visibility = Visibility.FromKeyword(visibility);
	}
	
	internal void RemoveTypeParameters(IReadOnlySet<TypeParameterSymbol> removed)
	{
		TypeParameters = [..TypeParameters.Where(parameter => !removed.Contains(parameter))];
		typeArguments = [..TypeParameters];
		Children = Children
			.Where(child => child.Value is not TypeParameterSymbol parameter || !removed.Contains(parameter))
			.ToOrderedTable();
	}
	
	protected NamedTypeSymbol(NamedTypeSymbol definition, ImmutableArray<TypeSymbol> typeArguments, int shownArguments)
		: base(DescribeInstance(definition.Name, typeArguments, shownArguments))
	{
		TypeParameters = [];
		Definition = definition;
		this.typeArguments = typeArguments;
		Visibility = definition.Visibility;
		Properties = definition.Properties;
	}
	
	public static string DescribeInstance(string name, ImmutableArray<TypeSymbol> arguments, int shownArguments) =>
		shownArguments == 0
			? name
			: $"{name}[{string.Join(", ", arguments.Take(shownArguments).Select(static a => a.Name))}]";
}

public sealed class RecordSymbol : NamedTypeSymbol
{
	public RecordNode Node { get; }
	public ImmutableArray<MemberSymbol> Members { get; }
	public bool HasDestructor => Members.Any(static m => m is MethodSymbol { Function.Kind: FunctionKind.Destructor });
	public bool IsUnion => Node.IsUnion;
	public override bool IsOwn => Node.IsOwn;
	
	public override IEnumerable<MethodSymbol> Methods => Members
		.OfType<MethodSymbol>()
		.Where(static method => method.Function.Kind is FunctionKind.Method or FunctionKind.Free);
	
	public RecordSymbol(string name, RecordNode node, IEnumerable<MemberSymbol> members,
		ImmutableArray<TypeParameterSymbol> typeParameters)
		: base(name, node.Visibility, typeParameters)
	{
		Node = node;
		Members = members.ToImmutableArray();
	}
	
	public RecordSymbol(RecordSymbol definition, ImmutableArray<TypeSymbol> typeArguments,
		IEnumerable<MemberSymbol> members, int shownArguments)
		: base(definition, typeArguments, shownArguments)
	{
		Node = definition.Node;
		Members = members.ToImmutableArray();
	}
}

public sealed class EnumSymbol : NamedTypeSymbol
{
	public EnumNode Node { get; }
	public ImmutableArray<EnumCaseSymbol> Cases { get; }
	public ImmutableArray<MethodSymbol> Functions { get; }
	public bool HasPayload => Cases.Any(static c => c.Fields.Length > 0);
	public bool IsExternal => Node.IsExternal;
	public bool IsMatch => Node.IsMatch;
	public override bool IsOwn => Node.IsOwn;
	
	public EnumSymbol(EnumNode node, IEnumerable<EnumCaseSymbol> cases, IEnumerable<MethodSymbol> functions,
		ImmutableArray<TypeParameterSymbol> typeParameters)
		: base(node.Identifier.Text, node.Visibility, typeParameters)
	{
		Node = node;
		Cases = cases.ToImmutableArray();
		Functions = functions.ToImmutableArray();
		foreach (var enumCase in Cases)
			enumCase.Type = this;
	}
	
	public EnumSymbol(EnumSymbol definition, ImmutableArray<TypeSymbol> typeArguments,
		IEnumerable<EnumCaseSymbol> cases, int shownArguments)
		: base(definition, typeArguments, shownArguments)
	{
		Node = definition.Node;
		Cases = cases.ToImmutableArray();
		Functions = definition.Functions;
	}
	
	public override IEnumerable<MethodSymbol> Methods => Functions;
}

public sealed class EnumCaseSymbol(EnumCaseNode node, int index, IEnumerable<FieldSymbol> fields)
	: Symbol(node.Identifier.Text)
{
	public EnumCaseNode Node { get; } = node;
	public EnumSymbol? Type { get; internal set; }
	public int Index { get; } = index;
	public ImmutableArray<FieldSymbol> Fields { get; } = fields.ToImmutableArray();
}

public abstract class MemberSymbol(string name) : Symbol(name);
public abstract class TypedMemberSymbol(string name) : MemberSymbol(name);

public class FieldSymbol(string name, FieldNode? node, bool isMutable) : TypedMemberSymbol(name)
{
	public FieldNode? Node { get; } = node;
	public bool IsMutable { get; } = isMutable;
	public bool IsRequired { get; } = node?.Modifiers.Any(static m => m.Type == TokenType.KeywordReq) ?? false;
	public Visibility Visibility { get; } = Visibility.FromKeyword(node?.Visibility);
	public Visibility WriteVisibility { get; } = Visibility.FromKeyword(node?.WriteVisibility ?? node?.Visibility);
}

public sealed class PropertySymbol(string name) : TypedMemberSymbol(name)
{
	public FieldSymbol? BackingField { get; init; }
	public AccessorImpl? Getter { get; init; }
	public AccessorImpl? Setter { get; init; }
	public PropertyNode? Node { get; init; }
	public Visibility Visibility { get; internal set; } = Visibility.Public;
	public TypeSymbol? ContainingType { get; internal set; }
	public TraitSymbol? Trait { get; internal set; }
	public ImmutableArray<TypeSymbol> TraitArguments { get; init; }
	public ImplSymbol? Impl { get; internal set; }
	public bool IsStatic => (Getter ?? Setter) is FunctionAccessor { Function.Kind: FunctionKind.Free };
}

public sealed class TraitSymbol
(
	TraitNode node,
	TypeParameterSymbol self,
	IEnumerable<MethodSymbol> functions,
	IEnumerable<PropertySymbol> properties,
	IEnumerable<FunctionSymbol> constructors
) : Symbol(node.Identifier.Text), IExportable
{
	public TraitNode Node { get; } = node;
	public TypeParameterSymbol Self { get; } = self;
	public ImmutableArray<TypeParameterSymbol> TypeParameters { get; internal set; } = [];
	public ImmutableArray<MethodSymbol> Functions { get; } = functions.ToImmutableArray();
	public ImmutableArray<PropertySymbol> Properties { get; } = properties.ToImmutableArray();
	public ImmutableArray<FunctionSymbol> Constructors { get; } = constructors.ToImmutableArray();
	public ImmutableArray<GlobalSymbol> Constants { get; init; } = [];
	public Visibility Visibility { get; } = Visibility.FromKeyword(node.Visibility);
	
	public GlobalSymbol? GetConstant(string name) => Constants.FirstOrDefault(c => c.Name == name);
	
	public IEnumerable<MethodSymbol> GetFunctions(string name) => Functions.Where(f => f.Name == name);
	public PropertySymbol? GetProperty(string name) => Properties.FirstOrDefault(p => p.Name == name);
}

public sealed class ImplSymbol
(
	ImplNode node,
	ImmutableArray<TypeParameterSymbol> typeParameters,
	IEnumerable<MethodSymbol> functions,
	IEnumerable<PropertySymbol> properties
) : Symbol("impl")
{
	public ImplNode Node { get; } = node;
	public ImmutableArray<TraitType> Traits { get; set; } = [];
	public ImmutableArray<TypeParameterSymbol> TypeParameters { get; set; } = typeParameters;
	public ImmutableArray<TypeSymbol> TargetArguments { get; set; } = [..typeParameters];
	public ImmutableArray<MethodSymbol> Functions { get; } = functions.ToImmutableArray();
	public ImmutableArray<PropertySymbol> Properties { get; } = properties.ToImmutableArray();
	public ImmutableArray<GlobalSymbol> Constants { get; init; } = [];
	public ImmutableArray<FunctionSymbol> Constructors { get; init; } = [];
	public ImmutableArray<TypeParameterSymbol> NestedParameters { get; init; } = [];
	public ImmutableArray<TypeSymbol> NestedArguments { get; set; } = [];
	public ImmutableArray<TypeParameterSymbol> FreeParameters { get; set; } = [];
	public ImmutableArray<TypeParameterSymbol> FreeCandidates { get; init; } = [];
	public ImmutableArray<TypeParameterSymbol> TargetFreeParameters { get; set; } = [];
	
	public bool Declares(TypeParameterSymbol parameter) =>
		TargetArguments.Contains(parameter) || NestedArguments.Contains(parameter) ||
		TargetFreeParameters.Contains(parameter);
	
	public FileSymbol? ExtensionFile { get; set; }
	public string? ExtensionAssembly { get; set; }
	public bool IsExtension => ExtensionFile is not null;
}

public sealed class MethodSymbol(string name, FunctionSymbol function) : MemberSymbol(name)
{
	public FunctionSymbol Function { get; } = function;
	public ImmutableArray<TypeSymbol> TraitArguments { get; init; }
	public bool HasReceiver => Function.Kind is not FunctionKind.Free;
}

public abstract record AccessorImpl;
public sealed record NativeAccessor(NativeMemberIntrinsic Intrinsic) : AccessorImpl;
public sealed record FunctionAccessor(FunctionSymbol Function) : AccessorImpl;

public sealed class NativeConstructorNode(NativeMemberIntrinsic intrinsic) : IDeclarationNode
{
	public NativeMemberIntrinsic Intrinsic { get; } = intrinsic;
	public SourceLocation SourceLocation => SourceLocation.None;
}

public sealed class NativeFStrPartNode(FStrPart part) : IDeclarationNode
{
	public FStrPart Part { get; } = part;
	public SourceLocation SourceLocation => SourceLocation.None;
}

public sealed class AmbiguousSymbol(string name, IEnumerable<Symbol> candidates) : Symbol(name)
{
	public ImmutableArray<Symbol> Candidates { get; } = candidates.ToImmutableArray();
}

public enum NativeMemberIntrinsic
{
	ArrayLength,
	TypeName,
	TypeFields,
	TypeCases,
	TypeArguments,
	TypeFunctions,
	TypeMethods,
	TypeConstants,
	TypeProperties,
	ListLength,
	ItemName,
	FieldOf,
	FieldType,
	FieldIsWritable,
	FunctionValue,
	MethodOf,
	MethodIsMut,
	ConstantValue,
	PropertyOf,
	FunctionParameters,
	ArgumentIsValue,
	ArgumentValue,
	ArgumentType,
	FunctionIsGeneric,
	FunctionTypeParameters,
	CaseValue,
	CaseFields,
	CaseHasDefault,
	ModuleFunctions,
	ModuleConstants,
	ModuleVariables,
	ModuleTypes,
	ModuleModules,
	VariableValue,
	StrByteLength,
	StrData,
	StrNew,
	FStrHoles
}