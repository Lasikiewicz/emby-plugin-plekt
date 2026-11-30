using System;
using System.Collections.Generic;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Model.Entities;
using Xunit;

namespace Emby.Plugin.Plekt.Tests;

public class LibraryContextResolverTests
{
    private sealed class TestLibraryFolder : Folder, IHasCollectionType
    {
        public string? CollectionType { get; set; }
    }

    private static Folder Library(long id, string name, string? collectionType) => new TestLibraryFolder
    {
        InternalId = id,
        Name = name,
        CollectionType = collectionType,
    };

    [Fact]
    public void Resolve_Movie_Episode_Series_Season_Produces_Api_Matching_Numeric_Ids()
    {
        var moviesLib = Library(3, "Movies", "movies");
        var tvLib = Library(46425, "Plekt Test TV Aired", "tvshows");
        var resolver = new LibraryContextResolver(
            item => item is MediaBrowser.Controller.Entities.Movies.Movie ? new Folder[] { moviesLib } : new Folder[] { tvLib },
            () => "cde8a91ca6504c4eb43abcb297cf0d8b");

        var movie = Samples.Movie();
        var movieCtx = resolver.Resolve(movie);
        Assert.Equal(1, movieCtx.Version);
        Assert.Equal("cde8a91ca6504c4eb43abcb297cf0d8b", movieCtx.ServerId);
        Assert.Equal("40945", movieCtx.ItemId);
        Assert.Equal("3", movieCtx.LibraryId);
        Assert.Equal(new[] { "3" }, movieCtx.LibraryIds);
        Assert.Equal("Movies", movieCtx.LibraryName);
        Assert.Equal("movies", movieCtx.CollectionType);
        Assert.Equal("resolved", movieCtx.ResolutionStatus);

        var episodeCtx = resolver.Resolve(Samples.Episode());
        Assert.Equal("46425", episodeCtx.LibraryId);
        Assert.Equal("tvshows", episodeCtx.CollectionType);
        Assert.Equal("resolved", episodeCtx.ResolutionStatus);

        var seriesCtx = resolver.Resolve(Samples.Series());
        Assert.Equal("51200", seriesCtx.ItemId);
        Assert.Equal("46425", seriesCtx.LibraryId);
        Assert.Equal("resolved", seriesCtx.ResolutionStatus);

        var season = new Season { InternalId = 51210, Name = "Season 1", ParentId = 51200 };
        var seasonCtx = resolver.Resolve(season);
        Assert.Equal("51210", seasonCtx.ItemId);
        Assert.Equal("46425", seasonCtx.LibraryId);
        Assert.Equal("resolved", seasonCtx.ResolutionStatus);
    }

    [Fact]
    public void Resolve_Deduplicates_Repeated_Root_And_Marks_Multiple_Distinct_Roots_Ambiguous()
    {
        var moviesLib = Library(3, "Movies", "movies");
        var otherLib = Library(99, "Home Videos", "homevideos");

        var dedupResolver = new LibraryContextResolver(
            _ => new Folder[] { moviesLib, Library(3, "Movies", "movies") },
            () => "emby-srv");
        var dedup = dedupResolver.Resolve(Samples.Movie());
        Assert.Equal("resolved", dedup.ResolutionStatus);
        Assert.Equal("3", dedup.LibraryId);

        var ambiguousResolver = new LibraryContextResolver(
            _ => new Folder[] { moviesLib, otherLib },
            () => "emby-srv");
        var ambiguous = ambiguousResolver.Resolve(Samples.Movie());
        Assert.Equal("ambiguous", ambiguous.ResolutionStatus);
        Assert.Null(ambiguous.LibraryId);
        Assert.Equal(new[] { "3", "99" }, ambiguous.LibraryIds);
    }

    [Fact]
    public void Resolve_Zero_Or_Invalid_Roots_Is_Explicitly_Unresolved_Without_Guessing()
    {
        var invalidRoot = Library(0, "Invalid", "movies");
        var resolver = new LibraryContextResolver(
            _ => new Folder[] { invalidRoot },
            () => "emby-srv");
        var ctx = resolver.Resolve(Samples.Movie());
        Assert.Equal("unresolved", ctx.ResolutionStatus);
        Assert.Null(ctx.LibraryId);
        Assert.Empty(ctx.LibraryIds);
    }

    [Fact]
    public void Resolve_Exception_Returns_Unresolved_Without_Throwing_Or_Caching()
    {
        var calls = 0;
        var moviesLib = Library(3, "Movies", "movies");
        var resolver = new LibraryContextResolver(
            _ =>
            {
                calls++;
                if (calls == 1) throw new InvalidOperationException("transient");
                return new Folder[] { moviesLib };
            },
            () => "emby-srv");

        var first = resolver.Resolve(Samples.Movie());
        Assert.Equal("unresolved", first.ResolutionStatus);

        var second = resolver.Resolve(Samples.Movie());
        Assert.Equal("resolved", second.ResolutionStatus);
        Assert.Equal("3", second.LibraryId);
        Assert.Equal(2, calls);
    }

    [Fact]
    public void Resolve_Caches_Within_Ttl_And_Refreshes_On_Move_Or_Invalidation()
    {
        var now = Samples.Now;
        var currentRoot = Library(3, "Movies", "movies");
        var calls = 0;
        var resolver = new LibraryContextResolver(
            _ =>
            {
                calls++;
                return new Folder[] { currentRoot };
            },
            () => "emby-srv",
            () => now,
            TimeSpan.FromSeconds(60));

        var movie = Samples.Movie();
        movie.ParentId = 100;
        Assert.Equal("3", resolver.Resolve(movie).LibraryId);
        Assert.Equal("3", resolver.Resolve(movie).LibraryId);
        Assert.Equal(1, calls);

        // Moving the item changes ParentId -> immediate cache miss.
        currentRoot = Library(9, "Home Videos", "homevideos");
        movie.ParentId = 200;
        Assert.Equal("9", resolver.Resolve(movie).LibraryId);
        Assert.Equal(2, calls);

        // Library/folder change invalidates cache even when ParentId stays the same.
        currentRoot = Library(12, "Archive", "movies");
        resolver.Invalidate(Library(12, "Archive", "movies"));
        Assert.Equal("12", resolver.Resolve(movie).LibraryId);
        Assert.Equal(3, calls);

        // TTL expiry refreshes as well.
        currentRoot = Library(15, "Movies 4K", "movies");
        now = now.AddSeconds(61);
        Assert.Equal("15", resolver.Resolve(movie).LibraryId);
        Assert.Equal(4, calls);
    }
}
