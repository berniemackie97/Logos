using Praxis.Application.Integration;

namespace Praxis.Infrastructure.Persistence.Integration;

/// <summary>A visible source and its row in the text index, if it has one.</summary>
internal sealed record ScopedRow(EffectiveSource Source, long? IndexRow);
