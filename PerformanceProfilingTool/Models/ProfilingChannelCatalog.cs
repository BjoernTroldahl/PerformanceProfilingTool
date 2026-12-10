using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace PerformanceProfilingTool.Models;

public sealed class ProfilingChannelCatalog
{
    public int SchemaVersion { get; set; }

    public List<ProfilingChannelCategoryDefinition> Categories { get; set; } = new();
}

public sealed class ProfilingChannelCategoryDefinition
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
        var json = File.ReadAllText(path);
        var catalog = JsonSerializer.Deserialize<ProfilingChannelCatalog>(json, JsonOptions)
            ?? throw new InvalidDataException("The channel catalog is empty.");

        Validate(catalog);
        return catalog;
    }

    private static void Validate(ProfilingChannelCatalog catalog)
    {
        if (catalog.SchemaVersion != 1)
        {
            throw new InvalidDataException(
                $"Unsupported channel catalog schema version: {catalog.SchemaVersion}.");
        }

        if (catalog.Categories is null || catalog.Categories.Count == 0)
        {
            throw new InvalidDataException("The channel catalog must contain at least one category.");
        }

        var channelIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var category in catalog.Categories)
        {
            if (category is null)
            {
                throw new InvalidDataException("The channel catalog contains an empty category.");
            }

            if (string.IsNullOrWhiteSpace(category.Name))
            {
                throw new InvalidDataException("Every channel category must have a name.");
            }

            if (category.Channels is null || category.Channels.Count == 0)
            {
                throw new InvalidDataException(
                    $"Category '{category.Name}' must contain at least one channel.");
            }

            foreach (var channel in category.Channels)
            {
                if (channel is null)
                {
                    throw new InvalidDataException(
                        $"Category '{category.Name}' contains an empty channel entry.");
                }

                if (!IsValidId(channel.Id))
                {
                    throw new InvalidDataException(
                        $"Channel ID '{channel.Id}' must contain only letters, digits, or underscores.");
                }

                if (string.IsNullOrWhiteSpace(channel.Name))
                {
                    throw new InvalidDataException($"Channel '{channel.Id}' must have a display name.");
                }

                if (!channelIds.Add(channel.Id))
                {
                    throw new InvalidDataException($"Duplicate channel ID '{channel.Id}'.");
                }
            }
        }
    }

    private static bool IsValidId(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        return id.All(character =>
            character is >= 'a' and <= 'z'
                or >= 'A' and <= 'Z'
                or >= '0' and <= '9'
                or '_');
    }
}
