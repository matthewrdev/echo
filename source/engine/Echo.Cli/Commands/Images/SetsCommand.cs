using Echo.Models;
using Echo.Projects;

namespace Echo.Cli.Commands.Images;

public sealed class SetsCommand : ICliCommand
{
    private readonly IProjectStoreFactory storeFactory;
    private readonly ICommandOutput output;

    public SetsCommand(IProjectStoreFactory storeFactory, ICommandOutput output)
    {
        this.storeFactory = storeFactory;
        this.output = output;
    }

    public IReadOnlyCollection<string> Names => ["sets"];

    public IReadOnlyList<CommandUsage> Usage =>
    [
        new("sets list",
            "--project PATH sets list",
            "List image sets."),
        new("sets assign",
            "--project PATH sets assign IMAGE_ID --set NAME",
            "Assign a photo to an image set."),
        new("sets rename",
            "--project PATH sets rename OLD_NAME --name NEW_NAME",
            "Rename an image set and preserve its photo membership and artefact filters."),
        new("sets remove",
            "--project PATH sets remove NAME",
            "Remove an image set, keeping photos and saved runs. Filters retain the name and no longer match that set."),
    ];

    public int Execute(Arguments args)
    {
        var action = args.Word(1, "");
        var store = storeFactory.Open(args.Get("project", null) ?? throw new EchoException("--project PATH is required.", 2));
        store.Load();
        switch (action)
        {
            case "list":
                output.Write(store.Load().Images.SelectMany(i => i.Sets).Distinct().Select(s => new
                {
                    name = s,
                    count = store.Load().Images.Count(i => i.Sets.Contains(s))
                }));
                return 0;
            case "assign":
                WriteReceipt(store.Edit(p =>
                {
                    var image = FindImage(p, args.RequiredWord(2));
                    var set = args.Get("set", null) ?? throw new EchoException("--set is required.", 2);
                    if (!image.Sets.Contains(set))
                    {
                        image.Sets.Add(set);
                    }
                }));
                return 0;
            case "rename":
                Rename(store, args.RequiredWord(2), args.Get("name", null) ?? throw new EchoException("--name is required.", 2));
                return 0;
            case "remove":
                Remove(store, args.RequiredWord(2));
                return 0;
            default:
                throw new EchoException("Unknown sets action. Use --help.", 2);
        }
    }

    private void Rename(IProjectStore store, string oldName, string newName)
    {
        newName = newName.Trim();
        var invalidName = string.IsNullOrWhiteSpace(newName) || newName.Any(char.IsControl)
            || newName is "All sets" or "Ungrouped";
        if (invalidName)
        {
            throw new EchoException("Enter a set name other than All sets or Ungrouped, without control characters.", 2);
        }

        using var lease = store.Lock("run");
        WriteReceipt(store.Edit(project =>
        {
            if (!project.Images.Any(photo => photo.Sets.Contains(oldName)))
            {
                throw new EchoException($"Unknown image set: {oldName}", 2);
            }

            if (newName != oldName && project.Images.Any(photo => photo.Sets.Contains(newName)))
            {
                throw new EchoException($"An image set named '{newName}' already exists. Choose a different name.", 2);
            }

            foreach (var photo in project.Images)
            {
                photo.Sets = photo.Sets.Select(name => name == oldName ? newName : name).ToList();
            }

            foreach (var filter in project.Catalog.Artifacts.SelectMany(artifact => artifact.Filters))
            {
                filter.ImageSets = filter.ImageSets.Select(name => name == oldName ? newName : name)
                    .Distinct(StringComparer.Ordinal).ToList();
            }
        }));
    }

    private void Remove(IProjectStore store, string name)
    {
        using var lease = store.Lock("run");
        WriteReceipt(store.Edit(project =>
        {
            if (!project.Images.Any(photo => photo.Sets.Contains(name)))
            {
                throw new EchoException($"Unknown image set: {name}", 2);
            }

            foreach (var photo in project.Images)
            {
                photo.Sets.RemoveAll(set => set == name);
            }
        }));
    }

    private Photo FindImage(ProjectData project, string id)
    {
        return project.Images.Find(image => image.Id == id) ?? throw new EchoException("Unknown image ID.", 2);
    }

    private void WriteReceipt(ProjectData project)
    {
        output.Write(new
        {
            project.Id,
            project.Revision
        });
    }
}
