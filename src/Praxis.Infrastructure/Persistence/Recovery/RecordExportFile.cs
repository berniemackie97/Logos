namespace Praxis.Infrastructure.Persistence.Recovery;

public sealed record RecordExportFile(string Name, long Rows, long Bytes, string Sha256);
