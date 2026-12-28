using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Gestao_FDC.Models.Enums;
using Gestao_FDC.Tests.Support;
using Xunit;

namespace Gestao_FDC.Tests;

public class ApiTests : IDisposable
{
    private readonly ApiFactory _factory = new();
    private readonly HttpClient _client;

    public ApiTests() => _client = _factory.CreateClient();

    [Fact]
    public async Task Swagger_IsAvailable()
    {
        var response = await _client.GetAsync("/swagger/v1/swagger.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Login_ReturnsUnauthorized_WhenPasswordIsWrong()
    {
        var response = await _client.PostAsJsonAsync("/api/auth/login", new { username = "admin", password = "errada" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Users_RequireAdminToken()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.GetAsync("/api/users")).StatusCode);

        await LoginAsAdminAsync();

        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/api/users")).StatusCode);
    }

    [Fact]
    public async Task CreateOrder_UpdatesStockAndRevenue()
    {
        await LoginAsAdminAsync();
        var product = await GetTrackedProductAsync();
        var id = product.GetProperty("id").GetInt32();
        var stock = product.GetProperty("stockQuantity").GetInt32();

        var response = await PostOrderAsync(id, 2);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var updated = await _client.GetFromJsonAsync<JsonElement>($"/api/products/{id}");
        Assert.Equal(stock - 2, updated.GetProperty("stockQuantity").GetInt32());

        var orders = await _client.GetFromJsonAsync<JsonElement>("/api/orders");
        var total = product.GetProperty("price").GetDecimal() * 2;
        Assert.Equal(total, orders[0].GetProperty("total").GetDecimal());

        var transactions = await _client.GetFromJsonAsync<JsonElement>("/api/financial/transactions");
        var revenue = Assert.Single(transactions.EnumerateArray());
        Assert.Equal(total, revenue.GetProperty("amount").GetDecimal());
        Assert.Equal(orders[0].GetProperty("id").GetInt32(), revenue.GetProperty("orderId").GetInt32());
    }

    [Fact]
    public async Task CreateOrder_ReturnsBadRequest_WhenStockIsInsufficient()
    {
        await LoginAsAdminAsync();
        var product = await GetTrackedProductAsync();

        var response = await PostOrderAsync(product.GetProperty("id").GetInt32(), 9999);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private async Task LoginAsAdminAsync()
    {
        var response = await _client.PostAsJsonAsync("/api/auth/login", new { username = "admin", password = "Admin@123" });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", body.GetProperty("token").GetString());
    }

    private async Task<JsonElement> GetTrackedProductAsync()
    {
        var products = await _client.GetFromJsonAsync<JsonElement>("/api/products");
        return products.EnumerateArray().First(p => p.GetProperty("trackStock").GetBoolean());
    }

    private Task<HttpResponseMessage> PostOrderAsync(int productId, int quantity) =>
        _client.PostAsJsonAsync("/api/orders", new
        {
            orderType = (int)OrderType.Delivery,
            items = new[] { new { productId, quantity } }
        });

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }
}
