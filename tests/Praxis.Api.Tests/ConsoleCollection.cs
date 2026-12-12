using Xunit;

namespace Praxis.Api.Tests;

/// <summary>
/// Console redirection is process-global. These tests must not overlap any other collection,
/// including health-host fixtures whose asynchronous console logging can corrupt a captured JSON reply.
/// Other collections retain their normal parallelism.
/// </summary>
[CollectionDefinition("Console", DisableParallelization = true)]
public sealed class ConsoleCollection
{
}
