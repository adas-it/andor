using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Foundation.Api.Tests.Domain;

/// <summary>Minimal identifier for the entities the Foundation.Domain tests build.</summary>
public readonly record struct SampleId : IId<SampleId>
{
    public Guid Value { get; init; }

    public static SampleId Empty => new() { Value = Guid.Empty };

    public static SampleId New() => new() { Value = Guid.NewGuid() };

    public static SampleId Load(Guid value) => new() { Value = value };
}
