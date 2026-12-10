using System.Text.Json;

namespace PerformanceProfilingTool.Models;

public sealed class ProfilingChannelCatalog
{
    public List<ProfilingChannelCategory> Categories { get; set; } = new();
}

public sealed class ProfilingChannelCategory
{
    public string Name { get; set; } = string.Empty;

    public List<ProfilingChannelDefinition> Channels { get; set; } = new();
}

public sealed class ProfilingChannelDefinition
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public bool RequiresLaunch { get; set; }

    public bool AlreadyEnabled { get; set; }
}

public static class ProfilingChannelCatalogLoader
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static ProfilingChannelCatalog Load(string path)
    {
        using var stream = File.OpenRead(path);
        var catalog = JsonSerializer.Deserialize<ProfilingChannelCatalog>(stream, JsonOptions)
            ?? throw new InvalidDataException("The channel catalog is empty.");

        if (catalog.Categories.Count == 0)
        {
            throw new InvalidDataException("The channel catalog must contain at least one category.");
        }

        var channelIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var category in catalog.Categories)
        {
            if (string.IsNullOrWhiteSpace(category.Name))
            {
                throw new InvalidDataException("Every channel category must have a name.");
            }

            foreach (var channel in category.Channels)
            {
                if (string.IsNullOrWhiteSpace(channel.Id) || string.IsNullOrWhiteSpace(channel.Name))
                {
                    throw new InvalidDataException("Every channel must have an ID and a name.");
                }

                if (!channelIds.Add(channel.Id))
                {
                    throw new InvalidDataException($"The channel ID '{channel.Id}' appears more than once.");
                }
            }
        }

        return catalog;
    }
}
