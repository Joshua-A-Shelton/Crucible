using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Crucible.Generators;

/// <summary>
/// Writes a JSON reader and writer into every <c>[Serialized]</c> type
/// (ADR 0021, 0038), as an implementation of <c>IJsonSerialized&lt;T&gt;</c>.
/// The code calls <c>Utf8JsonWriter</c> and <c>Utf8JsonReader</c> directly:
/// no reflection, so it runs the same under JIT, hot reload, and NativeAOT.
/// What it can't serialize is a compile error.
/// </summary>
/// <remarks>
/// Like the system registration generator, the per-type stage reduces
/// symbols to strings (<see cref="SerializedTypeModel"/>) so Roslyn can cache
/// it; each type gets its own file, so editing one type regenerates only it.
/// </remarks>
[Generator(LanguageNames.CSharp)]
public sealed class SerializerGenerator : IIncrementalGenerator
{
    private const string SerializedName = "Crucible.Serialization.SerializedAttribute";
    private const string ProjectSettingsName = "Crucible.Assets.ProjectSettingsAttribute";
    private const string NotSerializedName = "Crucible.Serialization.NotSerializedAttribute";
    private const string FormerlyNamedName = "Crucible.Serialization.FormerlyNamedAttribute";
    private const string RangeName = "Crucible.Serialization.RangeAttribute";
    private const string LimitsName = "Crucible.Serialization.LimitsAttribute";
    private const string YawPitchRollName = "Crucible.Serialization.YawPitchRollAttribute";
    private const string TooltipName = "Crucible.Serialization.TooltipAttribute";
    private const string HeaderName = "Crucible.Serialization.HeaderAttribute";
    private const string SectionName = "Crucible.Serialization.SectionAttribute";
    private const string LabelName = "Crucible.Serialization.LabelAttribute";
    private const string DrawerName = "Crucible.Serialization.DrawerAttribute";
    private const string AssetKindName = "Crucible.Serialization.AssetKindAttribute";
    private const string MaterialForName = "Crucible.Serialization.MaterialForAttribute";
    private const string SkinnedName = "Crucible.Serialization.SkinnedAttribute";
    private const string EntityWithName = "Crucible.Serialization.EntityWithAttribute";
    private const string MeshOfName = "Crucible.Serialization.MeshOfAttribute";
    private const string ColorName = "Crucible.Serialization.ColorAttribute";
    private const string LayersName = "Crucible.Serialization.LayersAttribute";
    private const string BoneNameName = "Crucible.Serialization.BoneNameAttribute";
    private const string AnimationWindowNameName = "Crucible.Serialization.AnimationWindowNameAttribute";
    private const string SortingLayerName = "Crucible.Serialization.SortingLayerAttribute";
    private const string ShownWhenName = "Crucible.Serialization.ShownWhenAttribute";
    private const string InterfaceName = "Crucible.Serialization.IJsonSerialized`1";
    private const string VersionProperty = "$version";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        IncrementalValuesProvider<SerializedTypeModel> types = context.SyntaxProvider.ForAttributeWithMetadataName(
            SerializedName,
            static (node, _) => node is ClassDeclarationSyntax or StructDeclarationSyntax or RecordDeclarationSyntax,
            static (attributeContext, _) => Describe(attributeContext));
        context.RegisterSourceOutput(types, static (output, type) => Emit(output, type));

        // Settings are serialized without saying so (ADR 0186); one that says so too is done above.
        IncrementalValuesProvider<SerializedTypeModel?> settings = context.SyntaxProvider.ForAttributeWithMetadataName(
            ProjectSettingsName,
            static (node, _) => node is StructDeclarationSyntax or RecordDeclarationSyntax,
            static (attributeContext, _) => HasAttribute(attributeContext.TargetSymbol, SerializedName) ? null : Describe(attributeContext));
        context.RegisterSourceOutput(settings, static (output, type) =>
        {
            if (type is not null)
            {
                Emit(output, type);
            }
        });

        // [Serialized] on a member only means something inside a [Serialized] type.
        IncrementalValuesProvider<DiagnosticInfo?> misplaced = context.SyntaxProvider.ForAttributeWithMetadataName(
            SerializedName,
            static (node, _) => node is VariableDeclaratorSyntax or PropertyDeclarationSyntax,
            static (attributeContext, _) => CheckMember(attributeContext));
        context.RegisterSourceOutput(misplaced, static (output, diagnostic) =>
        {
            if (diagnostic is not null)
            {
                output.ReportDiagnostic(diagnostic.ToDiagnostic());
            }
        });
    }

    private static DiagnosticInfo? CheckMember(GeneratorAttributeSyntaxContext context)
    {
        ISymbol member = context.TargetSymbol;
        if (member.ContainingType is { } type && (HasAttribute(type, SerializedName) || HasAttribute(type, ProjectSettingsName)))
        {
            return null;
        }
        return new DiagnosticInfo(Diagnostics.MisplacedAttribute, LocationInfo.From(member.Locations.FirstOrDefault()),
            new EquatableArray<string>([member.ToDisplayString(),
                "[Serialized] on a member only applies inside a [Serialized] type"]));
    }

    private static SerializedTypeModel Describe(GeneratorAttributeSyntaxContext context)
    {
        INamedTypeSymbol type = (INamedTypeSymbol)context.TargetSymbol;
        string display = type.ToDisplayString();
        LocationInfo? typeLocation = LocationInfo.From(type.Locations.FirstOrDefault());
        List<DiagnosticInfo> diagnostics = [];

        void Report(DiagnosticDescriptor descriptor, LocationInfo? location, params string[] arguments) =>
            diagnostics.Add(new DiagnosticInfo(descriptor, location, new EquatableArray<string>(arguments)));

        // The type itself.
        for (INamedTypeSymbol? current = type; current is not null; current = current.ContainingType)
        {
            if (!IsPartial(current))
            {
                Report(Diagnostics.NotPartial, typeLocation, display);
                break;
            }
        }
        string? problem = TypeProblem(type);
        if (problem is not null)
        {
            Report(Diagnostics.UnsupportedType, typeLocation, display, problem);
        }
        if (type.TypeKind == TypeKind.Class && !type.InstanceConstructors.Any(constructor => constructor.Parameters.Length == 0))
        {
            Report(Diagnostics.NoParameterlessConstructor, typeLocation, display);
        }

        // Its version and migration.
        int version = 1;
        foreach (KeyValuePair<string, TypedConstant> argument in context.Attributes[0].NamedArguments)
        {
            if (argument.Key == "Version" && argument.Value.Value is int value)
            {
                version = value;
            }
        }
        if (version < 1)
        {
            Report(Diagnostics.BadVersion, typeLocation, display, $"the version must be at least 1, not {version}");
        }
        else if (version > 1 && !type.GetMembers("Migrate").OfType<IMethodSymbol>().Any(IsMigration))
        {
            Report(Diagnostics.BadVersion, typeLocation, display,
                $"version {version} needs 'static void Migrate(System.Text.Json.Nodes.JsonObject data, int fromVersion)' " +
                "to upgrade older data");
        }

        // Its members, in declaration order.
        List<MemberModel> members = [];
        HashSet<string> names = new(StringComparer.Ordinal) { VersionProperty };
        foreach (ISymbol member in type.GetMembers())
        {
            if (member.IsStatic || member.IsImplicitlyDeclared)
            {
                continue;
            }
            bool marked = HasAttribute(member, SerializedName);
            bool skipped = HasAttribute(member, NotSerializedName);
            LocationInfo? location = LocationInfo.From(member.Locations.FirstOrDefault());
            if (marked && skipped)
            {
                Report(Diagnostics.MisplacedAttribute, location, $"{display}.{member.Name}",
                    "[Serialized] and [NotSerialized] contradict each other");
                continue;
            }
            if (skipped)
            {
                continue;
            }

            ITypeSymbol memberType;
            string? readOnlyProblem = null;
            switch (member)
            {
                case IFieldSymbol field when !field.IsConst:
                    if (field.DeclaredAccessibility != Accessibility.Public && !marked)
                    {
                        continue;
                    }
                    memberType = field.Type;
                    if (field.IsReadOnly)
                    {
                        readOnlyProblem = "is readonly";
                    }
                    break;
                case IPropertySymbol property when !property.IsIndexer:
                    bool publicGetSet = property.DeclaredAccessibility == Accessibility.Public &&
                                        property.GetMethod?.DeclaredAccessibility == Accessibility.Public &&
                                        property.SetMethod?.DeclaredAccessibility == Accessibility.Public;
                    if (!publicGetSet && !marked)
                    {
                        continue; // computed, or not meant to be set from outside
                    }
                    memberType = property.Type;
                    readOnlyProblem = property.GetMethod is null ? "has no getter"
                        : property.SetMethod is null ? "has no setter"
                        : property.SetMethod.IsInitOnly ? "is init-only"
                        : null;
                    break;
                default:
                    continue;
            }
            if (readOnlyProblem is not null)
            {
                Report(Diagnostics.NotWritable, location, display, member.Name, readOnlyProblem);
                continue;
            }
            TypeShape? shape = ShapeOf(memberType);
            if (shape is null)
            {
                Report(Diagnostics.UnsupportedMember, location, display, member.Name, memberType.ToDisplayString());
                continue;
            }
            string[] formerNames =
            [
                .. member.GetAttributes()
                    .Where(attribute => attribute.AttributeClass?.ToDisplayString() == FormerlyNamedName)
                    .Select(attribute => attribute.ConstructorArguments.FirstOrDefault().Value as string)
                    .OfType<string>(),
            ];
            foreach (string name in formerNames.Prepend(member.Name))
            {
                if (!names.Add(name))
                {
                    Report(Diagnostics.DuplicateName, location, display, name);
                }
            }
            HintModel hints = HintsOf(member, shape, $"{display}.{member.Name}", location, Report);
            members.Add(new MemberModel(member.Name, new EquatableArray<string>(formerNames), shape, hints));
        }

        List<string> containers = [];
        for (INamedTypeSymbol? current = type.ContainingType; current is not null; current = current.ContainingType)
        {
            containers.Insert(0, $"partial {Keyword(current)} {current.Name}");
        }
        return new SerializedTypeModel(
            type.ContainingNamespace.IsGlobalNamespace ? "" : type.ContainingNamespace.ToDisplayString(),
            new EquatableArray<string>([.. containers]),
            Keyword(type),
            type.Name,
            display,
            type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            type.IsReferenceType,
            version,
            new EquatableArray<MemberModel>([.. members]),
            new EquatableArray<DiagnosticInfo>([.. diagnostics]));
    }

    // A [ShownWhen] value as it's saved (ADR 0157): an enum's member name, a
    // bool's "true" or "false", anything else as its text.
    private static string SavedForm(TypedConstant value)
    {
        if (value.Type is INamedTypeSymbol { TypeKind: TypeKind.Enum } type)
        {
            return type.GetMembers().OfType<IFieldSymbol>()
                .FirstOrDefault(member => member.HasConstantValue && Equals(member.ConstantValue, value.Value))?.Name ?? "";
        }
        return value.Value switch
        {
            bool flag => flag ? "true" : "false",
            IFormattable number => number.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
            _ => value.Value?.ToString() ?? "",
        };
    }

    // The member's editor hints (ADR 0069), checked against what it holds.
    private static HintModel HintsOf(ISymbol member, TypeShape shape, string display, LocationInfo? location,
        Action<DiagnosticDescriptor, LocationInfo?, string[]> report)
    {
        float min = float.NaN, max = float.NaN;
        string? tooltip = null, header = null, section = null, label = null, meshOf = null, drawer = null;
        bool color = false, layers = false, skinned = false, boneName = false, windowName = false, sortingLayer = false;
        bool limits = false, yawPitchRoll = false;
        string[] assetKinds = [], entityWith = [], shownWhenValues = [];
        string? shownWhen = null;
        int? materialFor = null;
        foreach (AttributeData attribute in member.GetAttributes())
        {
            switch (attribute.AttributeClass?.ToDisplayString())
            {
                case RangeName or LimitsName when attribute.ConstructorArguments.Length == 2:
                    // [Limits] is [Range] without the slider.
                    limits = attribute.AttributeClass?.ToDisplayString() == LimitsName;
                    string bounds = limits ? "Limits" : "Range";
                    min = Convert.ToSingle(attribute.ConstructorArguments[0].Value, System.Globalization.CultureInfo.InvariantCulture);
                    max = Convert.ToSingle(attribute.ConstructorArguments[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                    if (shape.Kind is not (ShapeKind.Byte or ShapeKind.SByte or ShapeKind.Int16 or ShapeKind.UInt16
                        or ShapeKind.Int32 or ShapeKind.UInt32 or ShapeKind.Int64 or ShapeKind.UInt64 or ShapeKind.Single
                        or ShapeKind.Double or ShapeKind.Vector2 or ShapeKind.Vector3 or ShapeKind.Vector4) &&
                        (limits || shape.Type != "global::Crucible.Animation.SmallCurve")) // a curve's values
                    {
                        report(Diagnostics.MisplacedAttribute, location, [display, limits ? "[Limits] applies to numbers and vectors" : "[Range] applies to numbers, vectors, and curves"]);
                    }
                    else if (!(min <= max))
                    {
                        report(Diagnostics.MisplacedAttribute, location, [display, $"[{bounds}({min}, {max})] has its minimum above its maximum"]);
                    }
                    break;
                case TooltipName when attribute.ConstructorArguments.Length == 1:
                    tooltip = attribute.ConstructorArguments[0].Value as string;
                    break;
                case HeaderName when attribute.ConstructorArguments.Length == 1:
                    header = attribute.ConstructorArguments[0].Value as string;
                    break;
                case SectionName when attribute.ConstructorArguments.Length == 1:
                    section = attribute.ConstructorArguments[0].Value as string;
                    break;
                case LabelName when attribute.ConstructorArguments.Length == 1:
                    label = attribute.ConstructorArguments[0].Value as string;
                    break;
                case DrawerName when attribute.ConstructorArguments.Length == 1:
                    drawer = attribute.ConstructorArguments[0].Value as string;
                    break;
                case AssetKindName when attribute.ConstructorArguments.Length == 1:
                    assetKinds = [.. attribute.ConstructorArguments[0].Values.Select(value => value.Value as string ?? "")];
                    break;
                case MaterialForName when attribute.ConstructorArguments.Length == 1:
                    materialFor = attribute.ConstructorArguments[0].Value as int?;
                    break;
                case SkinnedName:
                    skinned = true;
                    break;
                case EntityWithName when attribute.ConstructorArguments.Length == 1:
                    entityWith = [.. attribute.ConstructorArguments[0].Values.Select(value => (value.Value as ITypeSymbol)?.ToDisplayString() ?? "")];
                    break;
                case ShownWhenName when attribute.ConstructorArguments.Length == 2:
                    shownWhen = attribute.ConstructorArguments[0].Value as string;
                    shownWhenValues = [.. attribute.ConstructorArguments[1].Values.Select(SavedForm)];
                    break;
                case MeshOfName when attribute.ConstructorArguments.Length == 1:
                    meshOf = attribute.ConstructorArguments[0].Value as string;
                    break;
                case ColorName:
                    color = true;
                    if (shape.Kind is not (ShapeKind.Vector3 or ShapeKind.Vector4))
                    {
                        report(Diagnostics.MisplacedAttribute, location, [display, "[Color] applies to a Vector3 or Vector4"]);
                    }
                    break;
                case LayersName:
                    layers = true;
                    if (shape.Kind is not ShapeKind.UInt32)
                    {
                        report(Diagnostics.MisplacedAttribute, location, [display, "[Layers] applies to a uint"]);
                    }
                    break;
                case BoneNameName:
                    boneName = true;
                    if (shape.Kind is not ShapeKind.UInt32)
                    {
                        report(Diagnostics.MisplacedAttribute, location, [display, "[BoneName] applies to a uint"]);
                    }
                    break;
                case AnimationWindowNameName:
                    windowName = true;
                    if (shape.Kind is not ShapeKind.UInt32)
                    {
                        report(Diagnostics.MisplacedAttribute, location, [display, "[AnimationWindowName] applies to a uint"]);
                    }
                    break;
                case YawPitchRollName:
                    yawPitchRoll = true;
                    if (shape.Kind is not ShapeKind.Quaternion)
                    {
                        report(Diagnostics.MisplacedAttribute, location, [display, "[YawPitchRoll] applies to a Quaternion"]);
                    }
                    break;
                case SortingLayerName:
                    sortingLayer = true;
                    if (shape.Kind is not ShapeKind.UInt32)
                    {
                        report(Diagnostics.MisplacedAttribute, location, [display, "[SortingLayer] applies to a uint"]);
                    }
                    break;
            }
        }
        return new HintModel(min, max, tooltip, header, color, layers, label)
        {
            Section = section,
            AssetKinds = new EquatableArray<string>(assetKinds),
            Skinned = skinned,
            MaterialFor = materialFor,
            EntityWith = new EquatableArray<string>(entityWith),
            MeshOf = meshOf,
            IsBoneName = boneName,
            IsAnimationWindowName = windowName,
            IsSortingLayer = sortingLayer,
            IsLimits = limits,
            IsYawPitchRoll = yawPitchRoll,
            Drawer = drawer,
            ShownWhen = shownWhen,
            ShownWhenValues = new EquatableArray<string>(shownWhenValues),
        };
    }

    // Why the type can't carry generated serialization, or null if it can.
    private static string? TypeProblem(INamedTypeSymbol type)
    {
        for (INamedTypeSymbol? current = type; current is not null; current = current.ContainingType)
        {
            if (current.Arity > 0)
            {
                return "generic types aren't supported yet";
            }
        }
        if (type.IsStatic || type.IsAbstract)
        {
            return "it is static or abstract, so it can't be created";
        }
        if (type.IsRefLikeType)
        {
            return "a ref struct can't be stored";
        }
        if (type.TypeKind == TypeKind.Class && type.BaseType is { SpecialType: not SpecialType.System_Object })
        {
            return "classes with a base class aren't supported yet";
        }
        return null;
    }

    private static bool IsMigration(IMethodSymbol method) =>
        method.IsStatic && method.ReturnsVoid && method.Parameters.Length == 2 &&
        method.Parameters[0].Type.ToDisplayString() == "System.Text.Json.Nodes.JsonObject" &&
        method.Parameters[1].Type.SpecialType == SpecialType.System_Int32;

    private static bool IsPartial(INamedTypeSymbol type) =>
        type.DeclaringSyntaxReferences.All(reference =>
            reference.GetSyntax() is TypeDeclarationSyntax declaration &&
            declaration.Modifiers.Any(SyntaxKind.PartialKeyword));

    private static string Keyword(INamedTypeSymbol type) =>
        type.IsRecord ? (type.TypeKind == TypeKind.Struct ? "record struct" : "record")
        : type.TypeKind == TypeKind.Struct ? "struct"
        : type.TypeKind == TypeKind.Interface ? "interface"
        : "class";

    private static bool HasAttribute(ISymbol symbol, string name) =>
        symbol.GetAttributes().Any(attribute => attribute.AttributeClass?.ToDisplayString() == name);

    // How a member type is written and read, or null if it can't be.
    private static TypeShape? ShapeOf(ITypeSymbol type)
    {
        string expression = type.WithNullableAnnotation(NullableAnnotation.NotAnnotated)
            .ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        ShapeKind? simple = type.SpecialType switch
        {
            SpecialType.System_Boolean => ShapeKind.Boolean,
            SpecialType.System_Byte => ShapeKind.Byte,
            SpecialType.System_SByte => ShapeKind.SByte,
            SpecialType.System_Int16 => ShapeKind.Int16,
            SpecialType.System_UInt16 => ShapeKind.UInt16,
            SpecialType.System_Int32 => ShapeKind.Int32,
            SpecialType.System_UInt32 => ShapeKind.UInt32,
            SpecialType.System_Int64 => ShapeKind.Int64,
            SpecialType.System_UInt64 => ShapeKind.UInt64,
            SpecialType.System_Single => ShapeKind.Single,
            SpecialType.System_Double => ShapeKind.Double,
            SpecialType.System_String => ShapeKind.String,
            _ => null,
        };
        if (simple is { } kind)
        {
            return new TypeShape(kind, expression, null);
        }
        if (type is IArrayTypeSymbol array)
        {
            return array.Rank == 1 && ShapeOf(array.ElementType) is { } element
                ? new TypeShape(ShapeKind.Array, expression, element)
                : null;
        }
        if (type is not INamedTypeSymbol named)
        {
            return null;
        }
        if (named.TypeKind == TypeKind.Enum)
        {
            IFieldSymbol[] fields = [.. named.GetMembers().OfType<IFieldSymbol>().Where(field => field.HasConstantValue)];
            string[] enumNames = [.. fields.Select(field => field.Name)];
            // Earlier names (ADR 0138), as "Old=New": saved data holding them still reads.
            string[] former = [.. fields.SelectMany(field => field.GetAttributes()
                .Where(attribute => attribute.AttributeClass?.ToDisplayString() == FormerlyNamedName)
                .Select(attribute => attribute.ConstructorArguments.FirstOrDefault().Value as string)
                .OfType<string>()
                .Select(old => $"{old}={field.Name}"))];
            return new TypeShape(ShapeKind.Enum, expression, null, new EquatableArray<string>(enumNames))
            {
                EnumFormerNames = new EquatableArray<string>(former),
            };
        }
        string definition = named.OriginalDefinition.ToDisplayString();
        switch (definition)
        {
            case "System.Guid":
                return new TypeShape(ShapeKind.Guid, expression, null);
            case "Crucible.Assets.AssetId":
                return new TypeShape(ShapeKind.AssetId, expression, null);
            case "Crucible.Ecs.Entity":
                return new TypeShape(ShapeKind.Entity, expression, null);
            case "System.Numerics.Vector2":
                return new TypeShape(ShapeKind.Vector2, expression, null);
            case "System.Numerics.Vector3":
                return new TypeShape(ShapeKind.Vector3, expression, null);
            case "System.Numerics.Vector4":
                return new TypeShape(ShapeKind.Vector4, expression, null);
            case "System.Numerics.Quaternion":
                return new TypeShape(ShapeKind.Quaternion, expression, null);
            case "System.Numerics.Matrix4x4":
                return new TypeShape(ShapeKind.Matrix4x4, expression, null);
            case "T?" or "System.Nullable<T>":
                return ShapeOf(named.TypeArguments[0]) is { } inner
                    ? new TypeShape(ShapeKind.Nullable, expression, inner)
                    : null;
            case "System.Collections.Generic.List<T>":
                return ShapeOf(named.TypeArguments[0]) is { } item
                    ? new TypeShape(ShapeKind.List, expression, item)
                    : null;
            case "System.Collections.Generic.Dictionary<TKey, TValue>":
                return named.TypeArguments[0].SpecialType == SpecialType.System_String &&
                       ShapeOf(named.TypeArguments[1]) is { } value
                    ? new TypeShape(ShapeKind.Dictionary, expression, value)
                    : null;
        }
        // An inline array (the binding generator's mirror of a C++ array, ADR
        // 0093): its one field's type, its length times.
        if (named.TypeKind == TypeKind.Struct && named.GetAttributes().FirstOrDefault(attribute =>
                attribute.AttributeClass?.ToDisplayString() == "System.Runtime.CompilerServices.InlineArrayAttribute") is
            { ConstructorArguments.Length: 1 } inline &&
            inline.ConstructorArguments[0].Value is int fixedLength &&
            named.GetMembers().OfType<IFieldSymbol>().FirstOrDefault(field => !field.IsStatic) is { } storage &&
            ShapeOf(storage.Type) is { } stored)
        {
            return new TypeShape(ShapeKind.FixedArray, expression, stored, default, fixedLength);
        }
        // A type with generated serialization: marked in this compilation, or
        // already implementing the interface (from another assembly).
        if (HasAttribute(named, SerializedName) ||
            named.AllInterfaces.Any(candidate => candidate.OriginalDefinition.ToDisplayString() == "Crucible.Serialization.IJsonSerialized<T>"))
        {
            return new TypeShape(ShapeKind.Serialized, expression, null);
        }
        return null;
    }

    private static void Emit(SourceProductionContext output, SerializedTypeModel type)
    {
        foreach (DiagnosticInfo diagnostic in type.Diagnostics)
        {
            output.ReportDiagnostic(diagnostic.ToDiagnostic());
        }
        if (type.Diagnostics.Length > 0)
        {
            return; // the type's own errors, and nothing generated to add more
        }

        CodeWriter code = new();
        code.Line("// <auto-generated/>");
        code.Line("// Crucible's JSON serialization for this type (ADR 0038).");
        code.Line("#nullable enable");
        code.Line("#pragma warning disable CS0618 // obsolete members are still saved");
        code.Line();
        if (type.Namespace.Length > 0)
        {
            code.Open($"namespace {type.Namespace}");
        }
        foreach (string container in type.Containers)
        {
            code.Open(container);
        }
        string self = type.TypeExpression;
        code.Open($"partial {type.Keyword} {type.Name} : global::Crucible.Serialization.IJsonSerialized<{self}>");
        EmitWrite(code, type);
        code.Line();
        EmitRead(code, type);
        code.Line();
        EmitFields(code, type);
        int depth = type.Containers.Length + 1 + (type.Namespace.Length > 0 ? 1 : 0);
        for (int i = 0; i < depth; ++i)
        {
            code.Close();
        }
        string hint = (type.Namespace.Length > 0 ? type.Namespace + "." : "") +
                      string.Join(".", type.Containers.Select(container => container.Split(' ').Last())) +
                      (type.Containers.Length > 0 ? "." : "") + type.Name;
        output.AddSource($"{hint}.Json.g.cs", code.ToString());
    }

    private static void EmitWrite(CodeWriter code, SerializedTypeModel type)
    {
        code.Line("/// <summary>Writes the value as a JSON object (generated, ADR 0038).</summary>");
        code.Open($"public static void WriteJson(global::System.Text.Json.Utf8JsonWriter writer, in {type.TypeExpression}{(type.IsClass ? "?" : "")} value)");
        if (type.IsClass)
        {
            code.Open("if (value is null)");
            code.Line("writer.WriteNullValue();");
            code.Line("return;");
            code.Close();
        }
        code.Line("writer.WriteStartObject();");
        if (type.Version > 1)
        {
            code.Line($"writer.WriteNumber({Literal(VersionProperty)}u8, {type.Version});");
        }
        int counter = 0;
        foreach (MemberModel member in type.Members)
        {
            code.Line($"writer.WritePropertyName({Literal(member.Name)}u8);");
            WriteValue(code, member.Shape, $"value.{member.Name}", ref counter);
        }
        code.Line("writer.WriteEndObject();");
        code.Close();
    }

    private static void EmitRead(CodeWriter code, SerializedTypeModel type)
    {
        string self = type.TypeExpression;
        code.Line("/// <summary>Reads a value from a JSON object (generated, ADR 0038).</summary>");
        code.Open($"public static {self} ReadJson(ref global::System.Text.Json.Utf8JsonReader reader)");
        if (type.IsClass)
        {
            code.Open("if (reader.TokenType == global::System.Text.Json.JsonTokenType.Null)");
            code.Line("return null!;");
            code.Close();
        }
        if (type.Version > 1)
        {
            code.Line("int version = global::Crucible.Serialization.JsonValues.PeekVersion(reader);");
            code.Open($"if (version != {type.Version})");
            code.Line($"byte[] upgraded = global::Crucible.Serialization.JsonValues.Migrate(ref reader, version, {type.Version}, Migrate, {Literal(type.DisplayName)});");
            code.Line("global::System.Text.Json.Utf8JsonReader migrated = new(upgraded);");
            code.Line("migrated.Read();");
            code.Line("return ReadJsonObject(ref migrated);");
            code.Close();
        }
        code.Line("return ReadJsonObject(ref reader);");
        code.Close();
        code.Line();

        code.Open($"private static {self} ReadJsonObject(ref global::System.Text.Json.Utf8JsonReader reader)");
        code.Line($"global::Crucible.Serialization.JsonValues.Expect(reader, global::System.Text.Json.JsonTokenType.StartObject, {Literal($"a {type.Name} object")});");
        code.Line($"{self} result = new();");
        code.Open("while (true)");
        code.Line("reader.Read();");
        code.Open("if (reader.TokenType == global::System.Text.Json.JsonTokenType.EndObject)");
        code.Line("break;");
        code.Close();
        int counter = 0;
        foreach (MemberModel member in type.Members)
        {
            string match = string.Join(" || ",
                member.FormerNames.Prepend(member.Name).Select(name => $"reader.ValueTextEquals({Literal(name)}u8)"));
            code.Open($"if ({match})");
            code.Line("reader.Read();");
            code.Open("try");
            string local = $"v{counter++}";
            code.Line($"{member.Shape.Type} {local};");
            ReadValue(code, member.Shape, local, ref counter);
            code.Line($"result.{member.Name} = {local};");
            code.Close();
            code.Open("catch (global::System.Text.Json.JsonException exception)");
            code.Line($"throw new global::System.Text.Json.JsonException({Literal(type.Name + "." + member.Name + ": ")} + exception.Message, exception);");
            code.Close();
            code.Line("continue;");
            code.Close();
        }
        code.Line("// Unknown members (removed ones, and the version) are skipped.");
        code.Line("reader.Read();");
        code.Line("reader.Skip();");
        code.Close();
        code.Line("return result;");
        code.Close();
    }

    private const string Field = "global::Crucible.Serialization.SerializedField";

    private static void EmitFields(CodeWriter code, SerializedTypeModel type)
    {
        code.Line("/// <summary>The members as the JSON shows them, with their editor hints (generated, ADR 0069).</summary>");
        code.Line($"public static global::System.Collections.Generic.IReadOnlyList<{Field}> SerializedFields {{ get; }} =");
        code.Line("[");
        foreach (MemberModel member in type.Members)
        {
            code.Line($"    {FieldExpression(member.Name, member.Shape, member.Hints)},");
        }
        code.Line("];");
    }

    // A SerializedField constructed for a member or a collection's items.
    private static string FieldExpression(string name, TypeShape shape, HintModel? hints)
    {
        List<string> arguments = [Literal(name), $"global::Crucible.Serialization.FieldKind.{shape.Kind}"];
        if (shape.Element is { } element)
        {
            // A list's items pick as the list says (a model's materials).
            arguments.Add($"element: {FieldExpression("", element, hints?.ForItems())}");
        }
        if (shape.EnumNames.Length > 0)
        {
            arguments.Add($"enumNames: [{string.Join(", ", shape.EnumNames.Select(Literal))}]");
        }
        if (shape.Kind == ShapeKind.Serialized)
        {
            // Read lazily, so a type can hold itself; '!' since its own table isn't set yet while it's built.
            arguments.Add($"fields: static () => {shape.Type}.SerializedFields!");
        }
        if (shape.Kind == ShapeKind.FixedArray)
        {
            arguments.Add($"fixedLength: {shape.Length}");
        }
        if (hints is not null)
        {
            if (!float.IsNaN(hints.Min))
            {
                arguments.Add($"min: {FloatLiteral(hints.Min)}, max: {FloatLiteral(hints.Max)}");
            }
            if (hints.Tooltip is { } tooltip)
            {
                arguments.Add($"tooltip: {Literal(tooltip)}");
            }
            if (hints.Header is { } header)
            {
                arguments.Add($"header: {Literal(header)}");
            }
            if (hints.Section is { } section)
            {
                arguments.Add($"section: {Literal(section)}");
            }
            if (hints.IsColor)
            {
                arguments.Add("isColor: true");
            }
            if (hints.IsLayers)
            {
                arguments.Add("isLayers: true");
            }
            if (hints.Label is { } label)
            {
                arguments.Add($"label: {Literal(label)}");
            }
            if (hints.AssetKinds.Length > 0)
            {
                arguments.Add($"assetKinds: [{string.Join(", ", hints.AssetKinds.Select(Literal))}]");
            }
            if (hints.Skinned)
            {
                arguments.Add("needsSkeleton: true");
            }
            if (hints.MaterialFor is { } use)
            {
                arguments.Add($"materialFor: (global::Crucible.Serialization.MaterialUse){use}");
            }
            if (hints.EntityWith.Length > 0)
            {
                arguments.Add($"entityComponents: [{string.Join(", ", hints.EntityWith.Select(Literal))}]");
            }
            if (hints.MeshOf is { } meshOf)
            {
                arguments.Add($"meshOf: {Literal(meshOf)}");
            }
            if (hints.IsBoneName)
            {
                arguments.Add("isBoneName: true");
            }
            if (hints.IsAnimationWindowName)
            {
                arguments.Add("isAnimationWindowName: true");
            }
            if (hints.IsSortingLayer)
            {
                arguments.Add("isSortingLayer: true");
            }
            if (hints.IsLimits)
            {
                arguments.Add("isLimits: true");
            }
            if (hints.IsYawPitchRoll)
            {
                arguments.Add("isYawPitchRoll: true");
            }
            if (hints.Drawer is { } drawer)
            {
                arguments.Add($"drawer: {Literal(drawer)}");
            }
            if (hints.ShownWhen is { } shownWhen)
            {
                arguments.Add($"shownWhen: {Literal(shownWhen)}, shownWhenValues: [{string.Join(", ", hints.ShownWhenValues.Select(Literal))}]");
            }
        }
        return $"new {Field}({string.Join(", ", arguments)})";
    }

    private static string FloatLiteral(float value) =>
        float.IsPositiveInfinity(value) ? "float.PositiveInfinity"
        : float.IsNegativeInfinity(value) ? "float.NegativeInfinity"
        : value.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "f";

    private const string Values = "global::Crucible.Serialization.JsonValues";

    private static void WriteValue(CodeWriter code, TypeShape shape, string value, ref int counter)
    {
        switch (shape.Kind)
        {
            case ShapeKind.Boolean:
                code.Line($"writer.WriteBooleanValue({value});");
                break;
            case ShapeKind.Byte or ShapeKind.SByte or ShapeKind.Int16 or ShapeKind.UInt16 or ShapeKind.Int32
                or ShapeKind.UInt32 or ShapeKind.Int64 or ShapeKind.UInt64:
                code.Line($"writer.WriteNumberValue({value});");
                break;
            case ShapeKind.Single or ShapeKind.Double or ShapeKind.Vector2 or ShapeKind.Vector3 or ShapeKind.Vector4
                or ShapeKind.Quaternion or ShapeKind.Matrix4x4 or ShapeKind.AssetId or ShapeKind.Entity:
                code.Line($"{Values}.Write{shape.Kind}(writer, {value});");
                break;
            case ShapeKind.Guid:
                code.Line($"writer.WriteStringValue({value});");
                break;
            case ShapeKind.Enum:
                code.Line($"{Values}.WriteEnum(writer, {value});");
                break;
            case ShapeKind.Serialized:
                code.Line($"{shape.Type}.WriteJson(writer, {value});");
                break;
            case ShapeKind.String:
                {
                    string local = $"s{counter++}";
                    code.Line($"string? {local} = {value};");
                    code.Open($"if ({local} is null)");
                    code.Line("writer.WriteNullValue();");
                    code.Close();
                    code.Open("else");
                    code.Line($"writer.WriteStringValue({local});");
                    code.Close();
                    break;
                }
            case ShapeKind.Nullable:
                {
                    string local = $"n{counter++}";
                    code.Line($"{shape.Type} {local} = {value};");
                    code.Open($"if ({local}.HasValue)");
                    WriteValue(code, shape.Element!, $"{local}.Value", ref counter);
                    code.Close();
                    code.Open("else");
                    code.Line("writer.WriteNullValue();");
                    code.Close();
                    break;
                }
            case ShapeKind.FixedArray:
                {
                    string index = $"i{counter++}";
                    code.Line("writer.WriteStartArray();");
                    code.Open($"for (int {index} = 0; {index} < {shape.Length}; ++{index})");
                    WriteValue(code, shape.Element!, $"{value}[{index}]", ref counter);
                    code.Close();
                    code.Line("writer.WriteEndArray();");
                    break;
                }
            case ShapeKind.Array or ShapeKind.List:
                {
                    string local = $"a{counter++}";
                    string item = $"e{counter++}";
                    code.Line($"{shape.Type}? {local} = {value};");
                    code.Open($"if ({local} is null)");
                    code.Line("writer.WriteNullValue();");
                    code.Close();
                    code.Open("else");
                    code.Line("writer.WriteStartArray();");
                    code.Open($"foreach ({shape.Element!.Type} {item} in {local})");
                    WriteValue(code, shape.Element, item, ref counter);
                    code.Close();
                    code.Line("writer.WriteEndArray();");
                    code.Close();
                    break;
                }
            case ShapeKind.Dictionary:
                {
                    string local = $"d{counter++}";
                    string key = $"k{counter++}";
                    code.Line($"{shape.Type}? {local} = {value};");
                    code.Open($"if ({local} is null)");
                    code.Line("writer.WriteNullValue();");
                    code.Close();
                    code.Open("else");
                    code.Line("writer.WriteStartObject();");
                    code.Open($"foreach (string {key} in {Values}.SortedKeys({local}))");
                    code.Line($"writer.WritePropertyName({key});");
                    WriteValue(code, shape.Element!, $"{local}[{key}]", ref counter);
                    code.Close();
                    code.Line("writer.WriteEndObject();");
                    code.Close();
                    break;
                }
        }
    }

    // Reads the value at the reader's current token into `target`, leaving
    // the reader on the value's last token.
    private static void ReadValue(CodeWriter code, TypeShape shape, string target, ref int counter)
    {
        switch (shape.Kind)
        {
            case ShapeKind.String:
                code.Line($"{target} = {Values}.ReadString(ref reader)!;");
                break;
            case ShapeKind.Enum when shape.EnumFormerNames.Length > 0:
                {
                    string cases = string.Join(", ", shape.EnumFormerNames.Select(pair =>
                    {
                        int split = pair.IndexOf('=');
                        return $"{Literal(pair.Substring(0, split))} => {shape.Type}.{pair.Substring(split + 1)}";
                    }));
                    code.Line($"{target} = {Values}.ReadEnum<{shape.Type}>(ref reader, static name => name switch {{ {cases}, _ => ({shape.Type}?)null }});");
                    break;
                }
            case ShapeKind.Enum:
                code.Line($"{target} = {Values}.ReadEnum<{shape.Type}>(ref reader);");
                break;
            case ShapeKind.Serialized:
                code.Line($"{target} = {shape.Type}.ReadJson(ref reader);");
                break;
            case ShapeKind.Nullable:
                {
                    string inner = $"n{counter++}";
                    code.Open("if (reader.TokenType == global::System.Text.Json.JsonTokenType.Null)");
                    code.Line($"{target} = null;");
                    code.Close();
                    code.Open("else");
                    code.Line($"{shape.Element!.Type} {inner};");
                    ReadValue(code, shape.Element, inner, ref counter);
                    code.Line($"{target} = {inner};");
                    code.Close();
                    break;
                }
            case ShapeKind.FixedArray:
                {
                    // As many as it holds; more are skipped, fewer stay at their defaults.
                    string index = $"i{counter++}";
                    string item = $"e{counter++}";
                    code.Line($"{target} = default;");
                    code.Line($"{Values}.Expect(reader, global::System.Text.Json.JsonTokenType.StartArray, \"an array\");");
                    code.Line($"int {index} = 0;");
                    code.Open("while (true)");
                    code.Line("reader.Read();");
                    code.Open("if (reader.TokenType == global::System.Text.Json.JsonTokenType.EndArray)");
                    code.Line("break;");
                    code.Close();
                    code.Open($"if ({index} >= {shape.Length})");
                    code.Line("reader.Skip();");
                    code.Line("continue;");
                    code.Close();
                    code.Line($"{shape.Element!.Type} {item};");
                    ReadValue(code, shape.Element, item, ref counter);
                    code.Line($"{target}[{index}++] = {item};");
                    code.Close();
                    break;
                }
            case ShapeKind.Array or ShapeKind.List:
                {
                    string list = $"l{counter++}";
                    string item = $"e{counter++}";
                    code.Open("if (reader.TokenType == global::System.Text.Json.JsonTokenType.Null)");
                    code.Line($"{target} = null!;");
                    code.Close();
                    code.Open("else");
                    code.Line($"{Values}.Expect(reader, global::System.Text.Json.JsonTokenType.StartArray, \"an array\");");
                    code.Line($"global::System.Collections.Generic.List<{shape.Element!.Type}> {list} = new();");
                    code.Open("while (true)");
                    code.Line("reader.Read();");
                    code.Open("if (reader.TokenType == global::System.Text.Json.JsonTokenType.EndArray)");
                    code.Line("break;");
                    code.Close();
                    code.Line($"{shape.Element.Type} {item};");
                    ReadValue(code, shape.Element, item, ref counter);
                    code.Line($"{list}.Add({item});");
                    code.Close();
                    code.Line(shape.Kind == ShapeKind.Array ? $"{target} = {list}.ToArray();" : $"{target} = {list};");
                    code.Close();
                    break;
                }
            case ShapeKind.Dictionary:
                {
                    string dictionary = $"d{counter++}";
                    string key = $"k{counter++}";
                    string item = $"e{counter++}";
                    code.Open("if (reader.TokenType == global::System.Text.Json.JsonTokenType.Null)");
                    code.Line($"{target} = null!;");
                    code.Close();
                    code.Open("else");
                    code.Line($"{Values}.Expect(reader, global::System.Text.Json.JsonTokenType.StartObject, \"an object\");");
                    code.Line($"{shape.Type} {dictionary} = new();");
                    code.Open("while (true)");
                    code.Line("reader.Read();");
                    code.Open("if (reader.TokenType == global::System.Text.Json.JsonTokenType.EndObject)");
                    code.Line("break;");
                    code.Close();
                    code.Line($"string {key} = reader.GetString()!;");
                    code.Line("reader.Read();");
                    code.Line($"{shape.Element!.Type} {item};");
                    ReadValue(code, shape.Element, item, ref counter);
                    code.Line($"{dictionary}[{key}] = {item};");
                    code.Close();
                    code.Line($"{target} = {dictionary};");
                    code.Close();
                    break;
                }
            default:
                // Booleans, numbers, GUIDs, and vectors: one helper each.
                code.Line($"{target} = {Values}.Read{shape.Kind}(ref reader);");
                break;
        }
    }

    private static string Literal(string value) => SymbolDisplay.FormatLiteral(value, quote: true);
}

internal enum ShapeKind
{
    Boolean,
    Byte,
    SByte,
    Int16,
    UInt16,
    Int32,
    UInt32,
    Int64,
    UInt64,
    Single,
    Double,
    String,
    Guid,
    AssetId,
    Entity,
    Vector2,
    Vector3,
    Vector4,
    Quaternion,
    Matrix4x4,
    Enum,
    Nullable,
    Array,
    List,
    Dictionary,
    Serialized,
    FixedArray,
}

// How one member type is written and read; Element is the inner type of a
// nullable, array, list, dictionary, or fixed array (Length its length).
internal sealed record TypeShape(ShapeKind Kind, string Type, TypeShape? Element,
    EquatableArray<string> EnumNames = default, int Length = 0)
{
    // An enum's earlier names, "Old=New" (ADR 0138).
    public EquatableArray<string> EnumFormerNames { get; init; } = new([]);
}

// A member's editor hints (ADR 0069); NaN for no range.
internal sealed record HintModel(float Min, float Max, string? Tooltip, string? Header, bool IsColor, bool IsLayers = false,
    string? Label = null)
{
    public string? Section { get; init; }
    public EquatableArray<string> AssetKinds { get; init; } = new([]);
    public bool Skinned { get; init; }
    public int? MaterialFor { get; init; } // MaterialUse's value
    public EquatableArray<string> EntityWith { get; init; } = new([]);
    public string? MeshOf { get; init; }
    public bool IsBoneName { get; init; }
    public bool IsAnimationWindowName { get; init; }
    public bool IsSortingLayer { get; init; }
    public bool IsLimits { get; init; }
    public bool IsYawPitchRoll { get; init; }
    public string? Drawer { get; init; }
    public string? ShownWhen { get; init; }
    public EquatableArray<string> ShownWhenValues { get; init; } = new([]);

    // What a collection's items keep: only what picks them.
    public HintModel? ForItems() => AssetKinds.Length == 0 && !Skinned && MaterialFor is null && EntityWith.Length == 0
        ? null
        : new HintModel(float.NaN, float.NaN, null, null, false) { AssetKinds = AssetKinds, Skinned = Skinned, MaterialFor = MaterialFor, EntityWith = EntityWith };
}

internal sealed record MemberModel(string Name, EquatableArray<string> FormerNames, TypeShape Shape, HintModel Hints);

// One [Serialized] type, reduced to strings so the incremental cache can compare it.
internal sealed record SerializedTypeModel(
    string Namespace,
    EquatableArray<string> Containers,
    string Keyword,
    string Name,
    string DisplayName,
    string TypeExpression,
    bool IsClass,
    int Version,
    EquatableArray<MemberModel> Members,
    EquatableArray<DiagnosticInfo> Diagnostics);

// Indented source text, four spaces per level.
internal sealed class CodeWriter
{
    private readonly StringBuilder _text = new();
    private int _depth;

    public void Line(string line = "")
    {
        if (line.Length > 0)
        {
            _text.Append(' ', _depth * 4).Append(line);
        }
        _text.Append('\n');
    }

    public void Open(string line)
    {
        Line(line);
        Line("{");
        ++_depth;
    }

    public void Close()
    {
        --_depth;
        Line("}");
    }

    public override string ToString() => _text.ToString();
}
