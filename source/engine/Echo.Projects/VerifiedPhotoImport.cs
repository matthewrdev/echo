using Echo.Models;

namespace Echo.Projects;

/// <summary>A private staged file whose checksum was verified while writing its contents.</summary>
public sealed record VerifiedPhotoImport(PhotoImportEntry Entry, string Sha256);
