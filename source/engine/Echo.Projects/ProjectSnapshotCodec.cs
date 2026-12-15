using System.Text;
using System.Text.Json;
using Echo.Infrastructure;
using Echo.Models;
using Echo.Storage.Journals;

namespace Echo.Projects;

public sealed class ProjectSnapshotCodec
{
    private const uint Magic = 0x31525045; // EPR1
    private const uint GpsPolygonMagic = 0x32525045; // EPR2
    private const uint CameraAccuracyMagic = 0x33525045; // EPR3
    private const uint LodMagic = 0x34525045; // EPR4
    private const uint LodBudgetMagic = 0x35525045; // EPR5
    private const uint PhotoRestorationMagic = 0x36525045; // EPR6
    private const uint IslandReuseMagic = 0x37525045; // EPR7
    private const uint PackingResolutionMagic = 0x38525045; // EPR8
    private const uint CatalogMagic = 0x39525045; // EPR9
    private const uint JointSolveMagic = 0x41525045; // EPRA (version 10)
    private const uint HoleRepairMagic = 0x42525045; // EPRB (version 11)
    private const uint SemanticResolutionMagic = 0x43525045; // EPRC (version 12)
    private const uint SemanticModeMagic = 0x44525045; // EPRD (version 13)
    private readonly PhotoRecordCodec photos = new();

    public ProjectData Read(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        using var reader = new BinaryReader(stream);
        var magic = reader.ReadUInt32();
        var hasSemanticMode = magic == SemanticModeMagic;
        if (hasSemanticMode)
        {
            // EPRD extends EPRC with one trailing mode byte.
            magic = SemanticResolutionMagic;
        }

        if (magic is not (Magic or GpsPolygonMagic or CameraAccuracyMagic or LodMagic or LodBudgetMagic or PhotoRestorationMagic or IslandReuseMagic or PackingResolutionMagic or CatalogMagic or JointSolveMagic or HoleRepairMagic or SemanticResolutionMagic))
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

        if (magic is GpsPolygonMagic or CameraAccuracyMagic or LodMagic or LodBudgetMagic or PhotoRestorationMagic or IslandReuseMagic or PackingResolutionMagic or CatalogMagic or JointSolveMagic or HoleRepairMagic or SemanticResolutionMagic)
        {
            project.Settings.GpsPolygons = GpsPolygonCodec.Read(reader);
        }

        if (magic is CameraAccuracyMagic or LodMagic or LodBudgetMagic or PhotoRestorationMagic or IslandReuseMagic or PackingResolutionMagic or CatalogMagic or JointSolveMagic or HoleRepairMagic or SemanticResolutionMagic)
        {
            var count = reader.ReadCount();
            var hints = project.Hints.ToDictionary(hint => hint.Id, StringComparer.Ordinal);
            for (var index = 0; index < count; index++)
            {
                var id = reader.ReadString();
                hints[id].VerticalUncertaintyMetres = reader.ReadDouble();
            }
        }

        if (magic is LodMagic or LodBudgetMagic or PhotoRestorationMagic or IslandReuseMagic or PackingResolutionMagic or CatalogMagic or JointSolveMagic or HoleRepairMagic or SemanticResolutionMagic)
        {
            project.Settings.ProcessingKind = reader.ReadBoolean() ? ProcessingKind.Lod : ProcessingKind.Model;
            project.Settings.LodDepth = reader.ReadInt32();
            project.Settings.LodTextureSize = reader.ReadInt32();
        }

        var hasBudgets = magic is PhotoRestorationMagic or IslandReuseMagic or PackingResolutionMagic or CatalogMagic or JointSolveMagic or HoleRepairMagic or SemanticResolutionMagic ? reader.ReadBoolean() : magic == LodBudgetMagic;
        if (hasBudgets)
        {
            var count = reader.ReadInt32();
            if (count is < 0 or > 5)
            {
                throw new InvalidDataException("Invalid LOD level budget count.");
            }

            project.Settings.LodTriangleBudgets = Enumerable.Range(0, count).Select(_ => reader.ReadInt32()).ToList();
        }

        if (magic is PhotoRestorationMagic or IslandReuseMagic or PackingResolutionMagic or CatalogMagic or JointSolveMagic or HoleRepairMagic or SemanticResolutionMagic)
        {
            project.Settings.TextureCorrectLensFlare = reader.ReadBoolean();
            project.Settings.TextureRestoration = reader.ReadBoolean() ? TextureRestorationCodec.Read(reader) : null;
        }

        if (magic is IslandReuseMagic or PackingResolutionMagic or CatalogMagic or JointSolveMagic or HoleRepairMagic or SemanticResolutionMagic)
        {
            project.Settings.TextureReuseIslands = reader.ReadBoolean();
            project.Settings.TextureReuseColourTolerance = reader.ReadInt32();
            project.Settings.TextureReuseVariationTolerance = reader.ReadInt32();
        }

        if (magic is PackingResolutionMagic or CatalogMagic or JointSolveMagic or HoleRepairMagic or SemanticResolutionMagic)
        {
            project.Settings.TexturePackingDivisor = reader.ReadInt32();
        }
        else
        {
            // Earlier snapshots used automatic packing, regardless of new-project defaults.
            project.Settings.TexturePackingDivisor = 0;
        }

        if (magic is CatalogMagic or JointSolveMagic or HoleRepairMagic or SemanticResolutionMagic)
        {
            project.Catalog = JsonSerializer.Deserialize(reader.ReadString(), CoreJsonReadContext.Default.ProjectCatalog)
                ?? throw new InvalidDataException("Missing project catalogue.");
            ProjectCatalogValidation.Validate(project.Catalog);
        }

        // Old projects and immutable run snapshots retain their original solver.
        project.Settings.TextureJointSolve = (magic is JointSolveMagic or HoleRepairMagic or SemanticResolutionMagic) && reader.ReadBoolean();

        if (magic is HoleRepairMagic or SemanticResolutionMagic)
        {
            project.Settings.MeshCloseInteriorHoles = reader.ReadBoolean();
            project.Settings.MeshMaximumHoleRadius = reader.ReadDouble();
        }

        // Earlier snapshots segmented photographs at the legacy fixed size.
        project.Settings.SemanticResolutionDivisor = magic == SemanticResolutionMagic ? reader.ReadInt32() : 0;

        if (hasSemanticMode)
        {
            project.Settings.SemanticMode = (SemanticMode)reader.ReadByte();
            if (!Enum.IsDefined(project.Settings.SemanticMode))
            {
                throw new InvalidDataException("Unsupported photo classification mode.");
            }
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
        var polygons = project.Settings.GpsPolygons;
        var hasPolygons = polygons is { Count: > 0 };
        var accuracyHints = project.Hints.Where(hint => hint.VerticalUncertaintyMetres.HasValue).ToArray();
        // Only fixed-size Lightweight projects can use the pre-resolution formats.
        // Always write the mode for scaled projects and for explicit Full.
        var hasSemanticMode = project.Settings.SemanticMode != SemanticMode.Lightweight || project.Settings.SemanticResolutionDivisor != 0;
        var hasHoleRepair = hasSemanticMode || !project.Settings.MeshCloseInteriorHoles
            || project.Settings.MeshMaximumHoleRadius != 0;
        var hasJointSolve = hasHoleRepair || project.Settings.TextureJointSolve
            || project.Catalog.Artifacts.Any(artifact => artifact.Settings?.TextureJointSolve == true);
        var hasSelections = project.Catalog.Artifacts[0].ImageIds != null || project.Catalog.Artifacts[0].GeoPolygonIds != null;
        hasSelections |= project.Catalog.Artifacts[0].Filters.Count > 0 || project.Catalog.DemSources.Count > 0;
        var hasCatalog = hasJointSolve || hasSelections || project.Catalog.ActiveArtifactId != null || project.Catalog.GeoPolygons.Count > 0
            || project.Catalog.TerrainLayers.Count > 0 || project.Catalog.Artifacts.Count != 1
            || project.Catalog.Artifacts[0].Name != "Default" || project.Catalog.Artifacts[0].Settings != null
            || project.Catalog.Artifacts[0].GeoPolygonId != null || project.Catalog.Artifacts[0].Metadata.Count > 0;
        var hasPackingResolution = hasCatalog || project.Settings.TexturePackingDivisor != 0;
        var changedReuse = !project.Settings.TextureReuseIslands || project.Settings.TextureReuseColourTolerance != 3
            || project.Settings.TextureReuseVariationTolerance != 6;
        var hasReuseSettings = hasPackingResolution || changedReuse;
        var hasRestoration = hasReuseSettings || project.Settings.TextureCorrectLensFlare || project.Settings.TextureRestoration != null;
        var hasLodBudgets = project.Settings.LodTriangleBudgets != null;
        var hasLodSettings = hasRestoration || hasLodBudgets || project.Settings.ProcessingKind == ProcessingKind.Lod || project.Settings.LodDepth != 2
            || project.Settings.LodTextureSize != 2048;
        writer.Write(hasSemanticMode ? SemanticModeMagic : hasHoleRepair ? HoleRepairMagic : hasJointSolve ? JointSolveMagic : hasCatalog ? CatalogMagic : hasPackingResolution ? PackingResolutionMagic : hasReuseSettings ? IslandReuseMagic : hasRestoration ? PhotoRestorationMagic : hasLodBudgets ? LodBudgetMagic : hasLodSettings ? LodMagic : accuracyHints.Length > 0 ? CameraAccuracyMagic : hasPolygons ? GpsPolygonMagic : Magic);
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

        var needsPolygons = hasPolygons || accuracyHints.Length > 0 || hasLodSettings;
        if (needsPolygons)
        {
            GpsPolygonCodec.Write(writer, polygons ?? []);
        }

        if (accuracyHints.Length > 0 || hasLodSettings)
        {
            writer.WriteCollection(accuracyHints, hint =>
            {
                writer.Write(hint.Id);
                writer.Write(hint.VerticalUncertaintyMetres!.Value);
            });
        }

        if (hasLodSettings)
        {
            writer.Write(project.Settings.ProcessingKind == ProcessingKind.Lod);
            writer.Write(project.Settings.LodDepth);
            writer.Write(project.Settings.LodTextureSize);
        }

        if (hasRestoration)
        {
            writer.Write(hasLodBudgets);
        }

        if (hasLodBudgets)
        {
            writer.WriteCollection(project.Settings.LodTriangleBudgets!, budget => writer.Write(budget));
        }

        if (hasRestoration)
        {
            writer.Write(project.Settings.TextureCorrectLensFlare);
            writer.Write(project.Settings.TextureRestoration != null);
            if (project.Settings.TextureRestoration is { } restoration)
            {
                TextureRestorationCodec.Write(writer, restoration);
            }
        }

        if (hasReuseSettings)
        {
            writer.Write(project.Settings.TextureReuseIslands);
            writer.Write(project.Settings.TextureReuseColourTolerance);
            writer.Write(project.Settings.TextureReuseVariationTolerance);
        }

        if (hasPackingResolution)
        {
            writer.Write(project.Settings.TexturePackingDivisor);
        }

        if (hasCatalog)
        {
            writer.Write(JsonSerializer.Serialize(project.Catalog, CoreJsonReadContext.Default.ProjectCatalog));
        }

        if (hasJointSolve)
        {
            writer.Write(project.Settings.TextureJointSolve);
        }

        if (hasHoleRepair)
        {
            writer.Write(project.Settings.MeshCloseInteriorHoles);
            writer.Write(project.Settings.MeshMaximumHoleRadius);
        }

        if (hasSemanticMode)
        {
            writer.Write(project.Settings.SemanticResolutionDivisor);
            writer.Write((byte)project.Settings.SemanticMode);
        }
    }
}
