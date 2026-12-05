using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Conex360.Application.Identity;
using Conex360.Domain.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Conex360.IntegrationTests;

public sealed class IdentityHttpTests
{
    private sealed class Factory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.UseEnvironment("Development").ConfigureAppConfiguration((_, c) =>
            c.AddInMemoryCollection(new Dictionary<string, string?> { ["Authentication:AllowInsecureDevelopmentCookies"] = "true", ["Authentication:AllowedOrigins:0"] = "http://localhost" })).ConfigureServices(s => IdentityTestHost.Configure(s, false));
    }
    [Theory]
    [InlineData("GET", "/api/v1/organization/context", true, true)]
    [InlineData("GET", "/api/v1/inventory/warehouses", true, true)]
    [InlineData("GET", "/api/v1/catalog/products", true, true)]
    [InlineData("GET", "/api/v1/catalog/barcode", true, true)]
    [InlineData("GET", "/api/v1/pos/customers", true, true)]
    [InlineData("POST", "/api/v1/pos/quote", true, true)]
    [InlineData("POST", "/api/v1/pos/sales", true, true)]
    [InlineData("GET", "/api/v1/pos/checkout-results/{operationId:guid}", true, true)]
    [InlineData("GET", "/api/v1/pos/sales", false, true)]
    [InlineData("POST", "/api/v1/pos/customers", false, true)]
    [InlineData("GET", "/api/v1/catalog/suppliers", false, true)]
    [InlineData("GET", "/api/v1/inventory/stock", false, true)]
    [InlineData("POST", "/api/v1/organization/users", false, false)]
    [InlineData("POST", "/api/v1/pos/sales/{id}/returns", false, false)]
    public async Task CheckoutRoleUsesRestrictedEndpointPolicies(string method, string route, bool cashierAllowed, bool staffAllowed)
    {
        await using var factory = new Factory();
        var services = factory.Services;
        var endpoint = services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Single(e => e.RoutePattern.RawText == route && e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Contains(method));
        var policy = await AuthorizationPolicy.CombineAsync(services.GetRequiredService<IAuthorizationPolicyProvider>(),
            endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>());
        var authorization = services.GetRequiredService<IAuthorizationService>();
        var user = new ClaimsPrincipal(new ClaimsIdentity([], "test"));
        var now = DateTimeOffset.UtcNow;
        foreach (var (role, allowed) in new[] { (MembershipRoles.Cashier, cashierAllowed), (MembershipRoles.Staff, staffAllowed), (MembershipRoles.Administrator, true) })
        {
            var context = new DefaultHttpContext();
            context.Items[typeof(SessionData)] = new SessionData(
                new(1, Guid.NewGuid(), "test@example.invalid", "Test", "", Guid.NewGuid(), true, false, 0, null, 1),
                new(Guid.NewGuid(), [], 1, Guid.NewGuid(), 1, 1, now, now, now.AddHours(1), null),
                [new(1, 1, 1, "Test", role)]);
            Assert.Equal(allowed, (await authorization.AuthorizeAsync(user, context, policy!)).Succeeded);
        }
    }
    [Fact]
    public async Task ProtectedEndpointsDefaultDenyAndNeverRedirectToHtml()
    {
        await using var factory = new Factory(); using var c = factory.CreateClient();
        foreach (var path in new[] { "/api/v1/auth/session", "/api/v1/business/", "/api/v1/business/logo", "/api/v1/pos/sales", "/api/v1/pos/customers" })
        {
            var response = await c.GetAsync(path);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Null(response.Headers.Location);
            Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        }
    }
    [Fact]
    public async Task LoginRejectsMissingCsrfAndForeignOriginBeforeDependencyAccess()
    {
        await using var factory = new Factory(); using var c = factory.CreateClient();
        var input = new { email = "synthetic@example.invalid", password = "incorrect" };
        Assert.True(factory.Services.GetRequiredService<AuthPolicy>().AllowInsecureDevelopmentCookies);
        var missing = await c.PostAsJsonAsync("/api/v1/auth/login", input);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Contains("CSRF_REJECTED", await missing.Content.ReadAsStringAsync());
        var csrf = (await c.GetFromJsonAsync<JsonElement>("/api/v1/auth/csrf")).GetProperty("token").GetString();
        c.DefaultRequestHeaders.Add("X-CSRF-TOKEN", csrf);
        c.DefaultRequestHeaders.Add("Origin", "https://attacker.invalid");
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/v1/auth/login", input)).StatusCode);
        c.DefaultRequestHeaders.Remove("Origin");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await c.PostAsJsonAsync("/api/v1/auth/login", input)).StatusCode);
    }
    [Fact]
    public async Task LoginThrottleRejectsWithoutDatabaseOrPasswordDisclosure()
    {
        await using var factory = new Factory(); using var c = factory.CreateClient();
        HttpResponseMessage? response = null;
        for (var i = 0; i < 13; i++) response = await c.PostAsJsonAsync("/api/v1/auth/login", new { email = "a@example.invalid", password = "incorrect" });
        Assert.Equal(HttpStatusCode.TooManyRequests, response!.StatusCode);
    }
}
