namespace Praxis.Infrastructure.Persistence.Recovery;

public sealed record RecordExportManifest(int FormatVersion, int CatalogVersion, string CatalogSha256, IReadOnlyList<RecordExportFile> Files);
