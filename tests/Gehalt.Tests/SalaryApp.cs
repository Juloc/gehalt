using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Base.Web;
using Gehalt.Engine;
using Microsoft.Extensions.DependencyInjection;

namespace Gehalt.Tests;

/// <summary>One app for all salary tests of a class (a start costs the migrations), and the calls of a signed-in person to its JSON doors: the cookie, the Origin and <c>X-Base: 1</c> a changing request carries.</summary>
public sealed class SalaryApp : IAsyncLifetime
{
    private AppKit? _kit;

    public async ValueTask InitializeAsync()
    {
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(AppKit.DatabaseVariable))) _kit = await AppKit.StartAsync(background: false);
    }

    public async ValueTask DisposeAsync()
    {
        if (_kit is not null) await _kit.DisposeAsync();
    }

    /// <summary>The app; skips the test without a database on a developer's machine and fails it in CI (TEST-01).</summary>
    internal AppKit Kit
    {
        get
        {
            _ = AppKit.Database();
            return _kit ?? throw new InvalidOperationException("the app did not start");
        }
    }

    public async Task<Person> PersonAsync(string name, string role = "member")
    {
        var (id, token) = await Kit.AddPersonAsync(name, role);
        return new Person(this, id, token);
    }

    /// <summary>The JSON doors the app declares under /api/salary, as "METHOD path?query" (the query names are the plain input values of a GET that the path does not carry).</summary>
    public IReadOnlyList<string> Doors()
    {
        var options = Kit.App.Services.GetRequiredService<BaseAppOptions>();
        return ServiceEndpoints.Declared(Kit.App.Services, options.Doors)
            .Where(e => e.Path.StartsWith("/api/salary/", StringComparison.Ordinal))
            .Select(e =>
            {
                var (input, _) = ServiceTypesOf(e.Service);
                var query = e.Method != "GET" ? [] : input.GetProperties().Select(p => char.ToLowerInvariant(p.Name[0]) + p.Name[1..]).Where(n => !e.Path.Contains("{" + n + "}", StringComparison.OrdinalIgnoreCase)).ToArray();
                return $"{e.Method} {e.Path}" + (query.Length == 0 ? "" : "?" + string.Join("&", query));
            }).Order().ToList();
    }

    private static (Type In, Type Out) ServiceTypesOf(Type t)
    {
        for (var b = t.BaseType; b is not null; b = b.BaseType)
            if (b.IsGenericType && b.GetGenericTypeDefinition() == typeof(Base.Service.Service<,>)) return (b.GenericTypeArguments[0], b.GenericTypeArguments[1]);
        throw new InvalidOperationException(t.Name);
    }

    /// <summary>A person of the app (member of it) with the calls they make.</summary>
    public sealed class Person(SalaryApp app, Guid id, string token)
    {
        public Guid Id => id;

        public async Task<HttpResponseMessage> SendAsync(string method, string url, object? body = null)
        {
            var request = new HttpRequestMessage(new HttpMethod(method), url);
            request.Headers.Add("Cookie", Base.Service.Cookies.SessionName(new Base.Service.AppId(GehaltHost.AppIdValue), https: false) + "=" + token);
            request.Headers.Add("Origin", "http://localhost");
            request.Headers.Add("X-Base", "1");
            if (body is not null) request.Content = JsonContent.Create(body);
            return await app.Kit.Client.SendAsync(request);
        }

        /// <summary>A form as a page posts it (the X-Base header stands for the form token).</summary>
        public async Task<HttpResponseMessage> PostFormAsync(string url, IEnumerable<KeyValuePair<string, string>> fields)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new FormUrlEncodedContent(fields) };
            request.Headers.Add("Cookie", Base.Service.Cookies.SessionName(new Base.Service.AppId(GehaltHost.AppIdValue), https: false) + "=" + token);
            request.Headers.Add("Origin", "http://localhost");
            request.Headers.Add("X-Base", "1");
            return await app.Kit.Client.SendAsync(request);
        }

        /// <summary>The answer must be a success; returns its JSON (None answers an empty element).</summary>
        public async Task<JsonElement> OkAsync(string method, string url, object? body = null)
        {
            using var response = await SendAsync(method, url, body);
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.IsSuccessStatusCode, $"{method} {url}: {(int)response.StatusCode} {text}");
            return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
        }

        public async Task<(HttpStatusCode Status, string Code, JsonElement Fields)> FailAsync(string method, string url, object? body = null)
        {
            using var response = await SendAsync(method, url, body);
            var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
            Assert.False(response.IsSuccessStatusCode, $"{method} {url} should fail");
            return (response.StatusCode, json.GetProperty("error").GetString()!, json.TryGetProperty("fields", out var f) ? f.Clone() : default);
        }

        public async Task<Guid> AddEventAsync(string date, CompensationProfileInput profile, string type = "salary", string title = "Event") =>
            (await OkAsync("POST", "/api/salary/history", new { effectiveDate = date, eventType = type, title, profile = Json(profile) })).GetGuid();

        public Task<JsonElement> AddOtherAsync(string type, decimal amount) =>
            OkAsync("POST", "/api/salary/other-income", new { incomeType = type, monthlyAmount = amount, validFrom = "2026-01-01" });
    }

    /// <summary>The profile as the doors take it (camel case, as the engine's own options write it).</summary>
    public static JsonElement Json(CompensationProfileInput profile) => JsonSerializer.SerializeToElement(profile, ProfileHistory.JsonOptions);
}
