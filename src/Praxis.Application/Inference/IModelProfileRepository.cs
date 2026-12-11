using Praxis.Domain.Models;

namespace Praxis.Application.Inference;

/// <summary>The local models the owner chose for knowledge processing, kept in the catalog so they travel with backups.</summary>
public interface IModelProfileRepository
{
    ModelProfile? Get(string role);

    /// <summary>Validates, normalizes and stores a profile; returns the stored form.</summary>
    ModelProfile Save(ModelProfile profile);
}
