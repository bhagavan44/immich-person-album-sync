using System.Net;
using System.Net.Http.Json;
using ImmichAlbumSync.Models;
using ImmichAlbumSync.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace ImmichAlbumSync.Tests;

public class AlbumSyncServiceTests
{
    private const string AlbumPath = "/api/albums/album-1";
    private static readonly SyncRule Rule = new("person-1", "album-1", "Family album");

    [Fact]
    public async Task RunAsync_AddsOnlyDistinctMissingAssetsInBatches()
    {
        var handler = new ImmichHandler(
            personAssets: ["existing", "asset-1", "asset-2", "asset-1", "asset-3"],
            albumAssets: ["existing"]);
        using var http = CreateHttpClient(handler);
        var service = new AlbumSyncService(new ImmichClient(http), NullLogger.Instance, new SyncOptions { BatchSize = 2 });

        await service.RunAsync([Rule]);

        Assert.Collection(
            handler.Batches,
            batch => Assert.Equal(["asset-1", "asset-2"], batch),
            batch => Assert.Equal(["asset-3"], batch));
    }

    [Fact]
    public async Task RunAsync_DryRun_SkipsAddingMissingAssets()
    {
        var handler = new ImmichHandler(personAssets: ["asset-1"], albumAssets: []);
        using var http = CreateHttpClient(handler);
        var service = new AlbumSyncService(new ImmichClient(http), NullLogger.Instance, new SyncOptions { DryRun = true });

        await service.RunAsync([Rule]);

        Assert.Empty(handler.Batches);
    }

    [Fact]
    public async Task RunAsync_AlbumAlreadyContainsAllMatches_SkipsAddingAssets()
    {
        var handler = new ImmichHandler(personAssets: ["asset-1"], albumAssets: ["asset-1", "unrelated"]);
        using var http = CreateHttpClient(handler);
        var service = new AlbumSyncService(new ImmichClient(http), NullLogger.Instance, new SyncOptions());

        await service.RunAsync([Rule]);

        Assert.Empty(handler.Batches);
    }

    private static HttpClient CreateHttpClient(ImmichHandler handler) =>
        new(handler) { BaseAddress = new Uri("https://immich.example") };

    private sealed class ImmichHandler(string[] personAssets, string[] albumAssets) : HttpMessageHandler
    {
        public List<string[]> Batches { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            switch (request.Method.Method, request.RequestUri?.AbsolutePath)
            {
                case ("POST", "/api/search/metadata"):
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = JsonContent.Create(new { assets = new { items = personAssets.Select(id => new { id }) } })
                    };
                case ("GET", AlbumPath):
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = JsonContent.Create(new { assets = albumAssets.Select(id => new { id }) })
                    };
                case ("PUT", AlbumPath + "/assets"):
                    var payload = await request.Content!.ReadFromJsonAsync<AddAssetsRequest>(cancellationToken);
                    Batches.Add(Assert.IsType<AddAssetsRequest>(payload).Ids);
                    return new HttpResponseMessage(HttpStatusCode.OK);
                default:
                    throw new InvalidOperationException($"Unexpected Immich request: {request.Method} {request.RequestUri}");
            }
        }
    }

    private sealed record AddAssetsRequest(string[] Ids);
}
