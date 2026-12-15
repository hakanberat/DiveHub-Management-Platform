using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using DiveHub.Application;

namespace DiveHub.Web.Services;

public sealed class DiveLogbookApiClient(HttpClient client)
{
    public async Task<IReadOnlyList<DiveLogEntryDto>> ListAsync(
        string token,
        string? search,
        CancellationToken ct = default)
    {
        var url = "api/customer/logbook?pageSize=100";
        if (!string.IsNullOrWhiteSpace(search))
            url += "&search=" + Uri.EscapeDataString(search.Trim());
        using var response = await SendAsync(HttpMethod.Get, url, token, null, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<List<DiveLogEntryDto>>(cancellationToken: ct) ?? [];
    }

    public async Task<DiveLogbookStats> GetStatsAsync(
        string token,
        CancellationToken ct = default)
    {
        using var response = await SendAsync(HttpMethod.Get, "api/customer/logbook/stats", token, null, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<DiveLogbookStats>(cancellationToken: ct)
            ?? new DiveLogbookStats(0, 0, 0, null, null);
    }

    public async Task<DiveLogEntryDto?> GetAsync(
        string token,
        long id,
        CancellationToken ct = default)
    {
        using var response = await SendAsync(HttpMethod.Get, $"api/customer/logbook/{id}", token, null, ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<DiveLogEntryDto>(cancellationToken: ct);
    }

    public async Task<HttpStatusCode> CreateAsync(
        string token,
        SaveDiveLogEntryRequest request,
        CancellationToken ct = default)
    {
        using var response = await SendAsync(HttpMethod.Post, "api/customer/logbook", token, request, ct);
        return response.StatusCode;
    }

    public async Task<HttpStatusCode> UpdateAsync(
        string token,
        long id,
        SaveDiveLogEntryRequest request,
        CancellationToken ct = default)
    {
        using var response = await SendAsync(HttpMethod.Put, $"api/customer/logbook/{id}", token, request, ct);
        return response.StatusCode;
    }

    public async Task<HttpStatusCode> DeleteAsync(
        string token,
        long id,
        byte[] rowVersion,
        CancellationToken ct = default)
    {
        using var response = await SendAsync(
            HttpMethod.Delete,
            $"api/customer/logbook/{id}",
            token,
            new DeleteDiveLogEntryRequest(rowVersion),
            ct);
        return response.StatusCode;
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string url,
        string token,
        object? body,
        CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        return await client.SendAsync(request, ct);
    }
}
