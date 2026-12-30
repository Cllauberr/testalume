using System.Runtime.CompilerServices;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

namespace Testalume.UnitTests;

/// <summary>
/// Lê o IL da API, inclusive o corpo dos métodos. Constantes de outro módulo não aparecem: o compilador as copia.
/// </summary>
public sealed class ArchitectureTests
{
    private const string Root = "(raiz de Modules)";
    private static readonly string[] Base = [Root, "Identity", "Authorization"];
    private static readonly string[] Core = [.. Base, "Catalog"];

    [Fact]
    public void Every_type_is_in_a_known_namespace()
    {
        using var assembly = AssemblyDefinition.ReadAssembly(typeof(Program).Assembly.Location);

        // Program monta a aplicação e pode usar tudo; <Module> existe em todo assembly.
        // Ignorar todo nome com "<" deixaria passar uma file class.
        var unknown = assembly.MainModule.Types
            .Where(t => t.FullName is not (nameof(Program) or "<Module>") && !IsCompilerGenerated(t) && Area(t.Namespace) is null)
            .Select(t => t.FullName)
            .ToList();
        Assert.True(unknown.Count == 0, $"Tipos fora dos namespaces conhecidos: {string.Join(", ", unknown)}");
    }

    [Fact]
    public void Modules_depend_only_on_what_is_allowed()
    {
        var dependencies = Dependencies();

        // Sem isto, um namespace renomeado faria o teste passar sem conferir nada.
        Assert.Contains(("Identity", "Authorization"), dependencies.Keys);
        Assert.Contains(("Authorization", Root), dependencies.Keys);
        Assert.Contains(("Catalog", "Identity"), dependencies.Keys);
        Assert.Contains(("TestCases", "Catalog"), dependencies.Keys);
        Assert.Contains(("Infrastructure", "Catalog"), dependencies.Keys);

        var violations = dependencies
            .Where(d => !Allowed(d.Key.From).Contains(d.Key.To))
            .Select(d => $"{d.Key.From} -> {d.Key.To}: {string.Join(", ", d.Value.Order())}")
            .ToList();
        Assert.True(violations.Count == 0, string.Join('\n', violations));
    }

    private static bool IsCompilerGenerated(TypeDefinition type) =>
        type.CustomAttributes.Any(a => a.AttributeType.FullName == typeof(CompilerGeneratedAttribute).FullName);

    // Fora da base, todos usam só o núcleo: nem ele nem um módulo de conteúdo conhece outro módulo.
    private static string[] Allowed(string from) => Base.Contains(from) ? Base : Core;

    private static string? Area(string typeNamespace) => typeNamespace.Split('.') switch
    {
        ["Testalume", "Modules"] => Root,
        ["Testalume", "Modules", var module, ..] => module,
        ["Testalume", "Infrastructure" or "Migrations", ..] => "Infrastructure",
        _ => null
    };

    private static Dictionary<(string From, string To), HashSet<string>> Dependencies()
    {
        using var assembly = AssemblyDefinition.ReadAssembly(typeof(Program).Assembly.Location);
        var found = new Dictionary<(string, string), HashSet<string>>();
        foreach (var type in assembly.MainModule.GetAllTypes())
        {
            if (Area(NamespaceOf(type)) is not { } from)
            {
                continue;
            }

            foreach (var used in Uses(type).SelectMany(Expand))
            {
                if (Area(NamespaceOf(used)) is { } to && to != from && to != "Infrastructure")
                {
                    if (!found.TryGetValue((from, to), out var origins))
                    {
                        found[(from, to)] = origins = [];
                    }

                    origins.Add($"{type.FullName} usa {used.FullName}");
                }
            }
        }

        return found;
    }

    private static string NamespaceOf(TypeReference type)
    {
        while (type.DeclaringType is not null)
        {
            type = type.DeclaringType;
        }

        return type.Namespace;
    }

    /// <summary>Tipos citados pela declaração, pelos membros e pelo corpo dos métodos.</summary>
    private static IEnumerable<TypeReference?> Uses(TypeDefinition type) =>
    [
        type.BaseType,
        .. type.Interfaces.Select(i => i.InterfaceType),
        .. Constraints(type),
        .. Attributes(type),
        .. type.Fields.Select(f => f.FieldType),
        .. type.Fields.SelectMany(Attributes),
        .. type.Properties.SelectMany(Attributes),
        .. type.Methods.SelectMany(Uses)
    ];

    private static IEnumerable<TypeReference?> Uses(MethodDefinition method)
    {
        IEnumerable<TypeReference?> declaration =
        [
            .. Signature(method), .. Constraints(method), .. Attributes(method), .. Attributes(method.MethodReturnType),
            .. method.Parameters.SelectMany(Attributes)
        ];
        return method.HasBody
            ?
            [
                .. declaration,
                .. method.Body.Variables.Select(v => v.VariableType),
                .. method.Body.ExceptionHandlers.Select(h => h.CatchType),
                .. method.Body.Instructions.SelectMany(Operand)
            ]
            : declaration;
    }

    private static IEnumerable<TypeReference?> Operand(Instruction instruction) => instruction.Operand switch
    {
        TypeReference type => [type],
        FieldReference field => [field.DeclaringType, field.FieldType],
        MethodReference method => Signature(method),
        _ => []
    };

    private static IEnumerable<TypeReference?> Signature(MethodReference method) =>
    [
        method.DeclaringType,
        method.ReturnType,
        .. method.Parameters.Select(p => p.ParameterType),
        .. method is GenericInstanceMethod generic ? generic.GenericArguments : []
    ];

    private static IEnumerable<TypeReference?> Constraints(IGenericParameterProvider provider) =>
        provider.GenericParameters.SelectMany(p => p.Constraints).Select(c => c.ConstraintType);

    private static IEnumerable<TypeReference?> Attributes(ICustomAttributeProvider provider) =>
        provider.CustomAttributes.SelectMany(a => a.ConstructorArguments
            .Concat(a.Properties.Concat(a.Fields).Select(named => named.Argument))
            .Select(argument => argument.Value as TypeReference)
            .Append(a.AttributeType));

    /// <summary>Abre genéricos, arrays e referências até os tipos nomeados.</summary>
    private static IEnumerable<TypeReference> Expand(TypeReference? type) => type switch
    {
        null or GenericParameter => [],
        GenericInstanceType generic => generic.GenericArguments.Append(generic.ElementType).SelectMany(Expand),
        TypeSpecification specification => Expand(specification.ElementType),
        _ => [type]
    };
}
