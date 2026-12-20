using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using NetArchTest.Rules;

namespace AccessAudit.Architecture.Tests;

/// <summary>
/// Architectural fitness functions FF-01..FF-05 from docs/architecture/fitness-functions.md.
/// Each rule also asserts that it inspected something, so it cannot pass vacuously.
/// </summary>
public class CleanArchitectureGuardTests
{
    private const string ProjectManagement = "ProjectManagement";
    private const string AuditAndCompliance = "AuditAndCompliance";
    private const string AccountAndBilling = "AccountAndBilling";

    private static readonly Dictionary<string, string> SchemaOwners = new()
    {
        [ProjectManagement] = "projectmanagement",
        [AuditAndCompliance] = "auditandcompliance",
        [AccountAndBilling] = "accountandbilling"
    };

    private static readonly string[] ForbiddenInDomain =
    [
        "Microsoft.EntityFrameworkCore", "Dapper", "NHibernate", "Microsoft.AspNetCore", "System.Net.Http",
        "RestSharp", "MassTransit", "RabbitMQ.Client", "Confluent.Kafka", "StackExchange.Redis", "Stripe", "OpenAI"
    ];

    public static TheoryData<string> Services => new(SchemaOwners.Keys);

    [Theory, MemberData(nameof(Services))]
    public void FF01_DomainHasNoTechnologyDependencies(string service)
    {
        var domain = Load(service, "Domain");
        Assert.NotEmpty(domain.GetTypes());

        var result = Types.InAssembly(domain).ShouldNot().HaveDependencyOnAny(
            [.. ForbiddenInDomain, $"AccessAudit.{service}.Application", $"AccessAudit.{service}.Infrastructure",
                $"AccessAudit.{service}.Presentation"]).GetResult();
        AssertPassed("FF-01", result);

        var references = XDocument.Load(ProjectFile(service, "Domain")).Descendants()
            .Where(e => e.Name.LocalName is "PackageReference" or "ProjectReference" or "FrameworkReference")
            .Select(e => (string?)e.Attribute("Include"));
        AssertNone("FF-01", references);
    }

    [Theory, MemberData(nameof(Services))]
    public void FF02_DomainStateIsEncapsulated(string service)
    {
        var types = Load(service, "Domain").GetTypes().Where(t => !t.IsInterface && !t.IsNestedPrivate && !IsCompilerGenerated(t)
            && t.Namespace?.Split('.').Last() is "Aggregates" or "Entities" or "ValueObjects").ToList();
        Assert.NotEmpty(types);

        const BindingFlags instance = BindingFlags.Public | BindingFlags.Instance;
        var properties = types.SelectMany(t => t.GetProperties(instance)).ToList();

        // Exception: positional readonly record structs (typed identifiers) are immutable and carry no validation to bypass.
        AssertNone("FF-02 public setter", properties
            .Where(p => p.SetMethod is { IsPublic: true } && !(p.DeclaringType!.IsValueType && IsInitOnly(p)))
            .Select(Name));
        AssertNone("FF-02 mutable public field", types.SelectMany(t => t.GetFields(instance))
            .Where(f => !f.IsInitOnly && !f.IsLiteral).Select(Name));
        AssertNone("FF-02 mutable collection", properties
            .Where(p => p.PropertyType != typeof(string) && typeof(IEnumerable).IsAssignableFrom(p.PropertyType)
                && !IsReadOnlyCollection(p.PropertyType)).Select(Name));
    }

    [Theory, MemberData(nameof(Services))]
    public void FF02_DomainExceptionsInheritServiceBaseAndAreSealed(string service)
    {
        // Services may not share assemblies (FF-05), so each one owns its DomainException base class.
        var exceptions = Load(service, "Domain").GetTypes().Where(t => typeof(Exception).IsAssignableFrom(t)).ToList();
        var root = Assert.Single(exceptions, t => t.IsAbstract);
        Assert.EndsWith("DomainException", root.Name);
        Assert.Equal(typeof(string), root.GetProperty("Code")?.PropertyType);

        var concrete = exceptions.Where(t => !t.IsAbstract).ToList();
        Assert.NotEmpty(concrete);
        AssertNone("FF-02 exception", concrete.Where(t => !t.IsSubclassOf(root) || !t.IsSealed
            || t.Namespace != $"AccessAudit.{service}.Domain.Exceptions").Select(t => t.FullName));
    }

    [Theory, MemberData(nameof(Services))]
    public void FF03_ApplicationAndHandlersAreIsolated(string service)
    {
        var application = Load(service, "Application");
        AssertPassed("FF-03", Types.InAssembly(application).ShouldNot().HaveDependencyOnAny(
            $"AccessAudit.{service}.Infrastructure", $"AccessAudit.{service}.Presentation",
            "Microsoft.EntityFrameworkCore", "Microsoft.AspNetCore").GetResult());

        var handlers = application.GetTypes().Where(t => t is { IsClass: true, IsAbstract: false }
            && (t.Name.EndsWith("CommandHandler") || t.Name.EndsWith("QueryHandler"))).ToList();
        if (service != AccountAndBilling) Assert.NotEmpty(handlers); // Billing exposes only its ACL port so far.
        AssertNone("FF-03 handler", handlers.Where(t => t.IsPublic || t.IsNested || !t.IsSealed).Select(t => t.FullName));
    }

    [Theory, MemberData(nameof(Services))]
    public void FF04_InfrastructureDetailsAreNotPublic(string service)
    {
        var details = Load(service, "Infrastructure").GetTypes().Where(t => !IsCompilerGenerated(t)
            && (t.Name.EndsWith("Repository") || t.Name.EndsWith("DbContext") || t.Name.EndsWith("Store")
                || t.Namespace?.Contains(".Infrastructure.Acl") == true)).ToList();
        Assert.NotEmpty(details);
        AssertNone("FF-04 public detail", details.Where(t => t.IsVisible || t is { IsClass: true, IsSealed: false })
            .Select(t => t.FullName));
    }

    [Fact]
    public void FF04_PaymentGatewayTypesStayInsideAcl()
    {
        var domain = Load(AccountAndBilling, "Domain");
        var application = Load(AccountAndBilling, "Application");

        // The foreign contract really exists in the ACL...
        Assert.Contains(Load(AccountAndBilling, "Infrastructure").GetTypes(), IsForeignDto);
        // ...and nowhere else.
        AssertNone("FF-04 foreign DTO", new[] { domain, application }.SelectMany(a => a.GetTypes())
            .Where(IsForeignDto).Select(t => t.FullName));

        var ports = application.GetTypes().Where(t => t.Name.EndsWith("Port")).ToList();
        Assert.NotEmpty(ports);
        Assert.All(ports, p => Assert.True(p.IsInterface, $"[FF-04] {p.FullName} must be an interface."));
        AssertNone("FF-04 port signature", ports.SelectMany(p => p.GetMethods())
            .SelectMany(m => m.GetParameters().Select(p => p.ParameterType).Append(m.ReturnType)
                .SelectMany(Unwrap).Where(t => t.Assembly != domain && t.Namespace?.StartsWith("System") != true)
                .Select(t => $"{m.DeclaringType!.Name}.{m.Name}: {t.FullName}")));
    }

    [Theory, MemberData(nameof(Services))]
    public void FF05_ServicesAndSchemasAreIsolated(string service)
    {
        var others = SchemaOwners.Keys.Where(s => s != service).ToList();

        string[] layers = ["Domain", "Application", "Infrastructure", "Presentation"];
        AssertNone("FF-05 compiled reference", layers.Select(l => Load(service, l))
            .SelectMany(a => a.GetReferencedAssemblies().Select(r => $"{a.GetName().Name} -> {r.Name}"))
            .Where(r => others.Any(o => r.Contains($"-> AccessAudit.{o}."))));

        var root = Path.Combine(SolutionRoot, "src", "Services", service);
        var projects = Directory.GetFiles(root, "*.csproj", SearchOption.AllDirectories);
        Assert.Equal(layers.Length, projects.Length);
        AssertNone("FF-05 project reference", projects.SelectMany(p => XDocument.Load(p).Descendants()
                .Where(e => e.Name.LocalName == "ProjectReference")
                .Select(e => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(p)!, ((string)e.Attribute("Include")!).Replace('\\', '/')))))
            .Where(p => !p.StartsWith(root + Path.DirectorySeparatorChar)));

        var infrastructure = Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(f => f.Contains($"{service}.Infrastructure{Path.DirectorySeparatorChar}")
                && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")).ToList();
        Assert.NotEmpty(infrastructure);
        AssertNone("FF-05 foreign schema", infrastructure.Where(f => others.Any(o =>
            File.ReadAllText(f).Contains($"\"{SchemaOwners[o]}\"", StringComparison.OrdinalIgnoreCase))));

        var contexts = infrastructure.Where(f => f.EndsWith("DbContext.cs")).ToList();
        if (service != AccountAndBilling) Assert.NotEmpty(contexts); // Billing has no persistence yet.
        Assert.All(contexts, f => Assert.Contains($"HasDefaultSchema(\"{SchemaOwners[service]}\")", File.ReadAllText(f)));
    }

    private static Assembly Load(string service, string layer) => Assembly.Load($"AccessAudit.{service}.{layer}");

    private static string SolutionRoot { get; } = FindSolutionRoot();

    private static string FindSolutionRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AccessAudit.sln")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("AccessAudit.sln was not found.");
    }

    // Project folders keep legacy names, so projects are located by file name.
    private static string ProjectFile(string service, string layer) => Assert.Single(Directory.GetFiles(
        Path.Combine(SolutionRoot, "src", "Services"), $"AccessAudit.{service}.{layer}.csproj", SearchOption.AllDirectories));

    private static bool IsForeignDto(Type type) => type.Name.EndsWith("_DTO", StringComparison.Ordinal)
        || (type.Name.StartsWith("Gateway") && type.Name.EndsWith("Dto"));

    private static bool IsCompilerGenerated(Type type)
        => type.IsDefined(typeof(CompilerGeneratedAttribute)) || type.Name.Contains('<');

    private static bool IsInitOnly(PropertyInfo property)
        => property.SetMethod!.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit));

    private static bool IsReadOnlyCollection(Type type) => type.IsGenericType && (type.GetGenericTypeDefinition() is var d
        && (d == typeof(IReadOnlyCollection<>) || d == typeof(IReadOnlyList<>) || d == typeof(IReadOnlySet<>)));

    private static IEnumerable<Type> Unwrap(Type type)
        => type.IsGenericType ? type.GetGenericArguments().SelectMany(Unwrap).Append(type.GetGenericTypeDefinition()) : [type];

    private static string Name(MemberInfo member) => $"{member.DeclaringType!.FullName}.{member.Name}";

    private static void AssertPassed(string rule, TestResult result)
        => AssertNone(rule, result.IsSuccessful ? [] : result.FailingTypeNames ?? ["(unknown type)"]);

    private static void AssertNone(string rule, IEnumerable<string?> offenders)
    {
        var list = offenders.ToList();
        Assert.True(list.Count == 0, $"[{rule}] Violations: {string.Join(", ", list)}");
    }
}
