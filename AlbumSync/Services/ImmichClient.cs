using System.Text;
using System.Text.Json;
using System.Net.Http.Json;
using ImmichAlbumSync.Auth;
using ImmichAlbumSync.Models;

namespace ImmichAlbumSync.Services;

public class ImmichClient(HttpClient http)
{
    public static ImmichClient Create(ImmichSettings s)
    {
        var handler = new ImmichAuthHandler(s.ApiKey)
        {
            InnerHandler = new HttpClientHandler()
        };

        var client = new HttpClient(handler)
        {
            BaseAddress = new Uri(s.BaseUrl),
            Timeout = TimeSpan.FromSeconds(s.RequestTimeoutSeconds)
        };

        return new ImmichClient(client);
    }

    public async Task<HashSet<string>> GetAlbumAssets(string albumId)
    {
        var json = await http.GetStringAsync($"/api/albums/{albumId}");
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.TryGetProperty("assets", out var assets))
        {
            return assets.EnumerateArray()
                .Select(x => x.GetProperty("id").GetString()!)
                .ToHashSet();
        }

        // Immich v3 omits assets from the album details response.
        var assetIds = await SearchAssetIds("albumIds", [albumId]);
        return assetIds.ToHashSet();
    }

    public async Task AddAssets(string albumId, IEnumerable<string> ids)
    {
        var payload = JsonSerializer.Serialize(new { ids });
        var res = await http.PutAsync(
            $"/api/albums/{albumId}/assets",
            new StringContent(payload, Encoding.UTF8, "application/json")
        );
        res.EnsureSuccessStatusCode();
    }

    public async Task<List<PersonAsset>> SearchByPersonIds(IEnumerable<string> personIds)
    {
        var assetIds = await SearchAssetIds("personIds", personIds.ToArray());
        return assetIds.Select(id => new PersonAsset(AssetId: id, Confidence: 1.0)).ToList();
    }

    private async Task<List<string>> SearchAssetIds(string filter, string[] ids)
    {
        const string path = "/api/search/metadata";
        var results = new List<string>();
        var page = 1;

        while (true)
        {
            using var res = await http.PostAsJsonAsync(path, new Dictionary<string, object>
            {
                [filter] = ids,
                ["page"] = page
            });
            if (!res.IsSuccessStatusCode)
            {
                throw new HttpRequestException(
                    $"Immich POST {path} with {filter} on page {page} failed with HTTP {(int)res.StatusCode}.",
                    null,
                    res.StatusCode);
            }

            var json = await res.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            var assetsElement = doc.RootElement.GetProperty("assets");
            results.AddRange(assetsElement.GetProperty("items").EnumerateArray()
                .Select(x => x.GetProperty("id").GetString()!));

            if (!assetsElement.TryGetProperty("nextPage", out var nextPage) ||
                nextPage.ValueKind == JsonValueKind.Null ||
                (nextPage.ValueKind == JsonValueKind.String && nextPage.GetString() == ""))
            {
                return results;
            }

            // Immich can return a string even though the request requires an integer.
            if (!int.TryParse(nextPage.ToString(), out var nextPageNumber) || nextPageNumber <= page)
            {
                throw new JsonException($"Immich returned an invalid next page after page {page}.");
            }

            page = nextPageNumber;
        }
    }

    // Returns a sequence of (Id, Name) tuples for people
    public async Task<IEnumerable<(string Id, string Name)>> GetPeople()
    {
        var results = new List<(string Id, string Name)>();
        var page = 0;
        var hasNextPage = true;

        while (hasNextPage)
        {
            var url = page == 0 ? "/api/people" : $"/api/people?page={page}";
            var json = await http.GetStringAsync(url);
            using var doc = JsonDocument.Parse(json);

            // API returns { "people": [...], "hasNextPage": bool, "total": int, "hidden": int }
            var peopleArray = doc.RootElement.GetProperty("people");
            var people = peopleArray.EnumerateArray()
                .Select(el =>
                {
                    var id = el.GetProperty("id").GetString()!;
                    string name;
                    if (el.TryGetProperty("name", out var nameProp) && nameProp.ValueKind == JsonValueKind.String)
                    {
                        name = nameProp.GetString()!;
                    }
                    else
                    {
                        var first = el.TryGetProperty("firstName", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString() : null;
                        var last = el.TryGetProperty("lastName", out var l) && l.ValueKind == JsonValueKind.String ? l.GetString() : null;
                        name = string.Join(' ', new[] { first, last }.Where(x => !string.IsNullOrWhiteSpace(x)));
                    }

                    return (Id: id, Name: name ?? string.Empty);
                })
                .Where(p => !string.IsNullOrWhiteSpace(p.Name))
                .ToList();

            results.AddRange(people);

            // Check if there's a next page
            if (doc.RootElement.TryGetProperty("hasNextPage", out var nextPageProp) && nextPageProp.GetBoolean())
            {
                page++;
            }
            else
            {
                hasNextPage = false;
            }
        }

        return results;
    }

    // Returns a sequence of (Id, Name) tuples for albums
    public async Task<IEnumerable<(string Id, string Name)>> GetAlbums()
    {
        var json = await http.GetStringAsync("/api/albums");
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.EnumerateArray()
            .Select(el =>
            {
                var id = el.GetProperty("id").GetString()!;
                string name;
                if (el.TryGetProperty("albumName", out var nameProp) && nameProp.ValueKind == JsonValueKind.String)
                {
                    name = nameProp.GetString()!;
                }
                else if (el.TryGetProperty("title", out var titleProp) && titleProp.ValueKind == JsonValueKind.String)
                {
                    name = titleProp.GetString()!;
                }
                else
                {
                    name = string.Empty;
                }

                return (Id: id, Name: name);
            })
            .ToList();
    }
}

