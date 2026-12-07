using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace Torpor.Generators.Tests.Domain;

/// <summary>The generated <c>LazyRef&lt;T, TId&gt;</c> (ADR-0008, Decision 2) and TORP0032.</summary>
public sealed class LazyRefTests
{
    private const string Customer = """
        namespace Shop;

        public sealed class Customer { }
        """;

    [Test]
    public async Task IsGeneratedIntoTheRootNamespaceBeforeLazyLoading()
    {
        var (output, _) = LazyRefHarness.Generate("Shop.Domain", "Shop.Root", Customer);
        var assembly = LazyRefHarness.Load(output);

        await Assert.That(assembly.GetType("Shop.Root.LazyLoading.LazyRef`2")).IsNotNull();
    }

    [Test]
    public async Task FallsBackToTheAssemblyNameWithoutARootNamespace()
    {
        var (output, _) = LazyRefHarness.Generate("Shop.Domain", null, Customer);
        var assembly = LazyRefHarness.Load(output);

        await Assert.That(assembly.GetType("Shop.Domain.LazyLoading.LazyRef`2")).IsNotNull();
    }

    [Test]
    public async Task IsPublicAndHiddenFromEditors()
    {
        var reference = Reference();
        var hidden = reference
            .GetCustomAttributesData()
            .Any(data => data.AttributeType.Name == "EditorBrowsableAttribute");

        await Assert.That(reference.IsPublic).IsTrue();
        await Assert.That(reference.IsValueType).IsTrue();
        await Assert.That(hidden).IsTrue();
    }

    [Test]
    public async Task DefaultIsTheEmptyReference()
    {
        var reference = Activator.CreateInstance(Reference())!;

        await Assert.That(Read<bool>(reference, "HasValue")).IsFalse();
        await Assert.That(Read<bool>(reference, "IsLoaded")).IsFalse();
        await Assert.That(Read<object?>(reference, "Value")).IsNull();
        await Assert.That(() => Read<int>(reference, "Id")).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task IdIsReadableWithoutLoadingTheTarget()
    {
        var reference = Activator.CreateInstance(Reference())!;

        Call(reference, "SetId", 7);

        await Assert.That(Read<bool>(reference, "HasValue")).IsTrue();
        await Assert.That(Read<int>(reference, "Id")).IsEqualTo(7);
        await Assert.That(Read<bool>(reference, "IsLoaded")).IsFalse();
    }

    [Test]
    public async Task ValueLoadsOnFirstAccessAndCaches()
    {
        var calls = 0;
        var reference = Activator.CreateInstance(Reference())!;

        Field(reference, "_loader", (Func<int, string>)(id => $"customer {id} #{++calls}"));
        Call(reference, "SetId", 7);

        await Assert.That(Read<string>(reference, "Value")).IsEqualTo("customer 7 #1");
        await Assert.That(Read<string>(reference, "Value")).IsEqualTo("customer 7 #1");
        await Assert.That(calls).IsEqualTo(1);
        await Assert.That(Read<bool>(reference, "IsLoaded")).IsTrue();
    }

    [Test]
    public async Task SetHoldsTheInstanceAndNeverCallsTheLoader()
    {
        var reference = Activator.CreateInstance(Reference())!;

        Field(
            reference,
            "_loader",
            (Func<int, string>)(_ => throw new InvalidOperationException("loaded"))
        );
        Call(reference, "Set", "held", 3);

        await Assert.That(Read<string>(reference, "Value")).IsEqualTo("held");
        await Assert.That(Read<int>(reference, "Id")).IsEqualTo(3);
    }

    [Test]
    public async Task SetSetIdAndClearKeepTheLoader()
    {
        var reference = Activator.CreateInstance(Reference())!;
        var loader = (Func<int, string>)(id => $"loaded {id}");

        Field(reference, "_loader", loader);
        Call(reference, "Set", "held", 3);
        Call(reference, "Clear");
        Call(reference, "SetId", 9);

        await Assert.That(Read<string>(reference, "Value")).IsEqualTo("loaded 9");
        await Assert.That(ReadField(reference, "_loader")).IsEqualTo(loader);
    }

    [Test]
    public async Task ClearEmptiesTheReference()
    {
        var reference = Activator.CreateInstance(Reference())!;

        Call(reference, "Set", "held", 3);
        Call(reference, "Clear");

        await Assert.That(Read<bool>(reference, "HasValue")).IsFalse();
        await Assert.That(Read<object?>(reference, "Value")).IsNull();
    }

    [Test]
    public async Task ValueWithoutALoaderExplainsWhy()
    {
        var reference = Activator.CreateInstance(Reference())!;

        Call(reference, "SetId", 1);

        await Assert
            .That(() => Read<string>(reference, "Value"))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("not tracked by a session");
    }

    [Test]
    public async Task ReadonlyFieldIsReportedAsTorp0032()
    {
        var (output, _) = LazyRefHarness.Generate(
            "Shop",
            null,
            Customer,
            Order("private readonly")
        );

        await Assert.That(await LazyRefHarness.AnalyzerIds(output)).IsEquivalentTo(["TORP0032"]);
    }

    [Test]
    public async Task PlainFieldIsNotReported()
    {
        var (output, _) = LazyRefHarness.Generate("Shop", null, Customer, Order("private"));

        await Assert.That(await LazyRefHarness.AnalyzerIds(output)).IsEmpty();
    }

    [Test]
    [Arguments("public LazyRef<Customer, int> Customer { get; set; }")]
    [Arguments("public LazyRef<Customer, int> Customer { get; private set; }")]
    [Arguments("public LazyRef<Customer, int> Customer { get; }")]
    public async Task AutoPropertyIsReportedAsTorp0032(string property)
    {
        var (output, _) = LazyRefHarness.Generate("Shop", null, Customer, Order(property));

        await Assert.That(await LazyRefHarness.AnalyzerIds(output)).IsEquivalentTo(["TORP0032"]);
    }

    [Test]
    public async Task APropertyThatIsNotAnAutoPropertyOrNotALazyRefIsNotReported()
    {
        var (output, _) = LazyRefHarness.Generate(
            "Shop",
            null,
            Customer,
            Order(
                """
                private LazyRef<Customer, int> _held;

                    public Customer Held => _held.Value!;

                    public int HeldId => _held.Id;

                    public string Label { get; set; } = "";
                """
            )
        );

        await Assert.That(await LazyRefHarness.AnalyzerIds(output)).IsEmpty();
    }

    private static string Order(string modifiers) => $$"""
        using Shop.LazyLoading;

        namespace Shop;

        public sealed class Order
        {
            {{Member(modifiers)}}
        }
        """;

    /// <summary>A field when only modifiers are given, otherwise the member declarations as written.</summary>
    private static string Member(string declaration) =>
        declaration.Contains("LazyRef<")
            ? declaration
            : $"{declaration} LazyRef<Customer, int> _customer;";

    /// <summary>The closed generated struct over (string, int), from an assembly of its own.</summary>
    private static Type Reference()
    {
        var (output, _) = LazyRefHarness.Generate($"Shop{Guid.NewGuid():N}", "Shop", Customer);

        var assembly = LazyRefHarness.Load(output);

        return assembly
            .GetType("Shop.LazyLoading.LazyRef`2")!
            .MakeGenericType(typeof(string), typeof(int));
    }

    private static T Read<T>(object reference, string property)
    {
        try
        {
            return (T)reference.GetType().GetProperty(property)!.GetValue(reference)!;
        }
        catch (TargetInvocationException failure)
        {
            throw failure.InnerException!;
        }
    }

    private static void Call(object reference, string method, params object[] arguments) =>
        reference.GetType().GetMethod(method)!.Invoke(reference, arguments);

    private static void Field(object reference, string name, object value) =>
        reference
            .GetType()
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(reference, value);

    private static object? ReadField(object reference, string name) =>
        reference
            .GetType()
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(reference);
}
