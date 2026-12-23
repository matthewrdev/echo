using System.Text;
using System.Text.Json;
using Echo.Infrastructure;
using Echo.Models;
using Echo.Storage.Journals;

namespace Echo.Projects;

public sealed class ProjectSnapshotCodec
{
    private const uint Magic = 0x44525045; // EPRD
    private readonly PhotoRecordCodec photos = new();

    public ProjectData Read(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        using var reader = new BinaryReader(stream);
        if (reader.ReadUInt32() != Magic)
        {
            throw new InvalidDataException("Unsupported project snapshot.");
        }

        var project = new ProjectData
        {
            SchemaVersion = reader.ReadInt32(),
            Id = reader.ReadString(),
            Name = reader.ReadString(),
            Revision = reader.ReadInt32(),
            Settings = ProjectModelCodec.ReadSettings(reader),
            Images = reader.ReadArray(() => photos.Read(reader)).ToList(),
            Hints = reader.ReadArray(() => ProjectModelCodec.ReadHint(reader)).ToList()
        };
        var stages = reader.ReadCount();
        for (var index = 0; index < stages; index++)
        {
            project.StageRevisions.Add(reader.ReadString(), reader.ReadString());
        }

        project.Settings.GpsPolygons = GpsPolygonCodec.Read(reader);
        var accuracyCount = reader.ReadCount();
        var hints = project.Hints.ToDictionary(hint => hint.Id, StringComparer.Ordinal);
        for (var index = 0; index < accuracyCount; index++)
        {
            var id = reader.ReadString();
            hints[id].VerticalUncertaintyMetres = reader.ReadDouble();
        }

        var settings = project.Settings;
        settings.ProcessingKind = reader.ReadBoolean() ? ProcessingKind.Lod : ProcessingKind.Model;
        settings.LodDepth = reader.ReadInt32();
        settings.LodTextureSize = reader.ReadInt32();
        if (reader.ReadBoolean())
        {
            var count = reader.ReadInt32();
            if (count is < 0 or > 5)
            {
                throw new InvalidDataException("Invalid LOD level budget count.");
            }

            settings.LodTriangleBudgets = Enumerable.Range(0, count).Select(_ => reader.ReadInt32()).ToList();
        }

        settings.TextureCorrectLensFlare = reader.ReadBoolean();
        settings.TextureRestoration = reader.ReadBoolean() ? TextureRestorationCodec.Read(reader) : null;
        settings.TextureReuseIslands = reader.ReadBoolean();
        settings.TextureReuseColourTolerance = reader.ReadInt32();
        settings.TextureReuseVariationTolerance = reader.ReadInt32();
        settings.TexturePackingDivisor = reader.ReadInt32();
        project.Catalog = JsonSerializer.Deserialize(reader.ReadString(), CoreJsonReadContext.Default.ProjectCatalog)
            ?? throw new InvalidDataException("Missing project catalogue.");
        ProjectCatalogValidation.Validate(project.Catalog);
        settings.TextureJointSolve = reader.ReadBoolean();
        settings.MeshCloseInteriorHoles = reader.ReadBoolean();
        settings.MeshMaximumHoleRadius = reader.ReadDouble();
        settings.SemanticResolutionDivisor = reader.ReadInt32();
        settings.SemanticMode = (SemanticMode)reader.ReadByte();
        if (!Enum.IsDefined(settings.SemanticMode))
        {
            throw new InvalidDataException("Unsupported photo classification mode.");
        }

        // Earlier snapshots end at SemanticMode. Preserve their original perimeter.
        settings.MeshBoundaryTrim = stream.Position == stream.Length ? BoundaryTrimMode.Off : (BoundaryTrimMode)reader.ReadByte();
        if (!Enum.IsDefined(settings.MeshBoundaryTrim))
        {
            throw new InvalidDataException("Unsupported boundary trim mode.");
        }

        if (stream.Position != stream.Length)
        {
            throw new InvalidDataException("Unexpected project snapshot data.");
        }

        return project;
    }

    public void Write(Stream stream, ProjectData project)
    {
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        ProjectCatalogValidation.Validate(project.Catalog);
        var settings = project.Settings;
        writer.Write(Magic);
        writer.Write(project.SchemaVersion);
        writer.Write(project.Id);
        writer.Write(project.Name);
        writer.Write(project.Revision);
        ProjectModelCodec.WriteSettings(writer, project.Settings);
        writer.WriteCollection(project.Images, photo => photos.Write(writer, photo));
        writer.WriteCollection(project.Hints, hint => ProjectModelCodec.WriteHint(writer, hint));
        writer.Write(project.StageRevisions.Count);
        foreach (var pair in project.StageRevisions)
        {
            writer.Write(pair.Key);
            writer.Write(pair.Value);
        }

        GpsPolygonCodec.Write(writer, settings.GpsPolygons ?? []);
        var accuracyHints = project.Hints.Where(hint => hint.VerticalUncertaintyMetres.HasValue).ToArray();
        writer.WriteCollection(accuracyHints, hint =>
        {
            writer.Write(hint.Id);
            writer.Write(hint.VerticalUncertaintyMetres!.Value);
        });

        writer.Write(settings.ProcessingKind == ProcessingKind.Lod);
        writer.Write(settings.LodDepth);
        writer.Write(settings.LodTextureSize);
        writer.Write(settings.LodTriangleBudgets != null);
        if (settings.LodTriangleBudgets is { } budgets)
        {
            writer.WriteCollection(budgets, budget => writer.Write(budget));
        }

        writer.Write(settings.TextureCorrectLensFlare);
        writer.Write(settings.TextureRestoration != null);
        if (settings.TextureRestoration is { } restoration)
        {
            TextureRestorationCodec.Write(writer, restoration);
        }

        writer.Write(settings.TextureReuseIslands);
        writer.Write(settings.TextureReuseColourTolerance);
        writer.Write(settings.TextureReuseVariationTolerance);
        writer.Write(settings.TexturePackingDivisor);
        writer.Write(JsonSerializer.Serialize(project.Catalog, CoreJsonReadContext.Default.ProjectCatalog));
        writer.Write(settings.TextureJointSolve);
        writer.Write(settings.MeshCloseInteriorHoles);
        writer.Write(settings.MeshMaximumHoleRadius);
        writer.Write(settings.SemanticResolutionDivisor);
        writer.Write((byte)settings.SemanticMode);
        if (settings.MeshBoundaryTrim != BoundaryTrimMode.Off)
        {
            writer.Write((byte)settings.MeshBoundaryTrim);
        }
    }
}
