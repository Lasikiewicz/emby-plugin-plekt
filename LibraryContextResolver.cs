using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Model.Entities;

namespace Emby.Plugin.Plekt;

/// <summary>
/// Resolves an Emby item's actual library root(s) into a versioned
/// <see cref="LibraryContextDetails"/> with short-lived caching and library-change invalidation.
/// </summary>
internal sealed class LibraryContextResolver
{
    private static readonly TimeSpan DefaultCacheTtl = TimeSpan.FromSeconds(60);
    private readonly Func<BaseItem, IEnumerable<Folder>?> _getCollectionFolders;
    private readonly Func<string?> _getServerId;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly TimeSpan _cacheTtl;
    private readonly ConcurrentDictionary<string, (LibraryContextDetails Context, DateTimeOffset ExpiresAt)> _cache = new();

    public LibraryContextResolver(
        Func<BaseItem, IEnumerable<Folder>?> getCollectionFolders,
        Func<string?> getServerId,
        Func<DateTimeOffset>? utcNow = null,
        TimeSpan? cacheTtl = null)
    {
        _getCollectionFolders = getCollectionFolders;
        _getServerId = getServerId;
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        _cacheTtl = cacheTtl ?? DefaultCacheTtl;
    }

    public LibraryContextDetails Resolve(BaseItem item)
    {
        var serverId = _getServerId();
        var itemId = PlektPayloadBuilder.ItemId(item);
        var seriesId = item is Episode episode ? episode.SeriesId : 0;
        var cacheKey = $"{itemId}|{item.ParentId}|{seriesId}";
        var now = _utcNow();
        if (_cache.TryGetValue(cacheKey, out var cached) && cached.ExpiresAt > now)
        {
            return cached.Context;
        }

        LibraryContextDetails resolved;
        var shouldCache = true;
        try
        {
            var folders = _getCollectionFolders(item) ?? Array.Empty<Folder>();
            var distinct = folders
                .Where(f => f is not null && f.InternalId > 0)
                .GroupBy(PlektPayloadBuilder.ItemId)
                .Select(g => g.First())
                .ToList();

            if (distinct.Count == 1)
            {
                var root = distinct[0];
                var rootId = PlektPayloadBuilder.ItemId(root);
                resolved = new LibraryContextDetails
                {
                    Version = 1,
                    ServerId = serverId,
                    ItemId = itemId,
                    LibraryId = rootId,
                    LibraryIds = new[] { rootId },
                    LibraryName = root.Name,
                    CollectionType = (root as IHasCollectionType)?.CollectionType,
                    ResolutionStatus = "resolved",
                };
            }
            else if (distinct.Count > 1)
            {
                var ids = distinct.Select(PlektPayloadBuilder.ItemId).ToArray();
                resolved = new LibraryContextDetails
                {
                    Version = 1,
                    ServerId = serverId,
                    ItemId = itemId,
                    LibraryIds = ids,
                    ResolutionStatus = "ambiguous",
                };
            }
            else
            {
                resolved = new LibraryContextDetails
                {
                    Version = 1,
                    ServerId = serverId,
                    ItemId = itemId,
                    ResolutionStatus = "unresolved",
                };
            }
        }
        catch (Exception)
        {
            // Never throw into Emby's playback/save callbacks, and never cache transient errors.
            shouldCache = false;
            resolved = new LibraryContextDetails
            {
                Version = 1,
                ServerId = serverId,
                ItemId = itemId,
                ResolutionStatus = "unresolved",
            };
        }

        if (shouldCache)
        {
            if (_cache.Count > 500)
            {
                foreach (var entry in _cache)
                {
                    if (entry.Value.ExpiresAt <= now) _cache.TryRemove(entry.Key, out _);
                }
            }
            _cache[cacheKey] = (resolved, now.Add(_cacheTtl));
        }
        return resolved;
    }

    public void Invalidate(BaseItem? item = null)
    {
        if (item is null || item is Folder || item is Series || item is Season)
        {
            _cache.Clear();
            return;
        }
        var prefix = PlektPayloadBuilder.ItemId(item) + "|";
        foreach (var key in _cache.Keys)
        {
            if (key.StartsWith(prefix, StringComparison.Ordinal))
            {
                _cache.TryRemove(key, out _);
            }
        }
    }
}
