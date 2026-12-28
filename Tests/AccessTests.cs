using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Gestao_FDC.Models.Enums;
using Gestao_FDC.Tests.Support;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Gestao_FDC.Tests;

public class AccessTests : IDisposable
{
    private readonly ApiFactory _factory = new();
    private readonly HttpClient _client;

    public AccessTests() => _client = _factory.CreateClient();

    [Fact]
    public async Task EveryRouteExceptLogin_RejectsRequestsWithoutToken() => await AssertAllRoutesRejectAsync();

    [Fact]
    public async Task EveryRouteExceptLogin_RejectsTokenSignedWithAnotherKey()
    {
        var token = new JwtSecurityToken(
            issuer: "Gestao-FDC",
            audience: "Gestao-FDC-Clients",
            claims: [new Claim(ClaimTypes.Role, nameof(UserRole.Admin))],
            expires: DateTime.UtcNow.AddHours(1),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32)), SecurityAlgorithms.HmacSha256));
        UseToken(new JwtSecurityTokenHandler().WriteToken(token));

        await AssertAllRoutesRejectAsync();
    }

    [Fact]
    public async Task Attendant_CanSeeOrders_ButNotFinancialOrUsers()
    {
        UseToken(await LoginAsync("admin", "Admin@123"));
        var created = await _client.PostAsJsonAsync("/api/users", new
        {
            username = "atendente",
            password = "Senha@123",
            fullName = "Atendente",
            role = (int)UserRole.Atendente
        });
        created.EnsureSuccessStatusCode();

        UseToken(await LoginAsync("atendente", "Senha@123"));

        Assert.Equal(HttpStatusCode.OK, await GetStatusAsync("/api/orders"));
        Assert.Equal(HttpStatusCode.Forbidden, await GetStatusAsync("/api/financial/transactions"));
        Assert.Equal(HttpStatusCode.Forbidden, await GetStatusAsync("/api/financial/summary"));
        Assert.Equal(HttpStatusCode.Forbidden, await GetStatusAsync("/api/users"));
    }

    [Fact]
    public void Production_DoesNotStart_WithoutOwnKey()
    {
        using var factory = new ApiFactory("Production");

        var error = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());

        Assert.Contains("Jwt__Key", error.Message);
    }

    private async Task AssertAllRoutesRejectAsync()
    {
        var routes = _factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .SelectMany(e => e.Metadata.GetRequiredMetadata<HttpMethodMetadata>().HttpMethods
                .Select(method => (Method: method, Path: "/" + e.RoutePattern.RawText!.Replace("{id}", "1"))))
            .Where(r => !r.Path.Equals("/api/Auth/login", StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert.NotEmpty(routes);

        foreach (var (method, path) in routes)
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), path);
            using var response = await _client.SendAsync(request);

            Assert.True(response.StatusCode == HttpStatusCode.Unauthorized, $"{method} {path}: {response.StatusCode}");
        }
    }

    private async Task<HttpStatusCode> GetStatusAsync(string path) => (await _client.GetAsync(path)).StatusCode;

    private async Task<string> LoginAsync(string username, string password)
    {
        var response = await _client.PostAsJsonAsync("/api/auth/login", new { username, password });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
    }

    private void UseToken(string token) =>
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }
}
