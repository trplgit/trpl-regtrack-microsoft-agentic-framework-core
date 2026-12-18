using Insights.Worker.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Xunit;

namespace Insights.UnitTests;

/// <summary>
/// CodeAnt CWE-862: with no token configured the Kubernetes probes must keep working, but the full
/// /health diagnostic must not be readable by anyone.
/// </summary>
public sealed class HealthCheckTokenMiddlewareTests
{
    private const string Token = "unit-test-token";

    [Theory]
    [InlineData("/health/ready")]
    [InlineData("/health/live")]
    public async Task Probes_stay_open_when_no_token_is_configured(string path)
        => Assert.Equal((true, 200), await RunAsync(path, configured: null, supplied: null));

    [Theory]
    [InlineData("/health", null)]
    [InlineData("/health/", null)]
    [InlineData("/health", "anything")]
    [InlineData("/health", "")]
    [InlineData("/health/readyish", null)]
    public async Task Full_diagnostic_is_refused_when_no_token_is_configured(string path, string? supplied)
        => Assert.Equal((false, 401), await RunAsync(path, configured: null, supplied));

    [Theory]
    [InlineData("/health")]
    [InlineData("/health/ready")]
    [InlineData("/health/live")]
    public async Task Configured_token_is_required_everywhere(string path)
    {
        Assert.Equal((true, 200), await RunAsync(path, Token, Token));
        Assert.Equal((false, 401), await RunAsync(path, Token, "wrong"));
        Assert.Equal((false, 401), await RunAsync(path, Token, null));
    }

    private static async Task<(bool Passed, int Status)> RunAsync(string path, string? configured, string? supplied)
    {
        var passed = false;
        var middleware = new HealthCheckTokenMiddleware(
            _ => { passed = true; return Task.CompletedTask; },
            Options.Create(new HealthCheckAuthConfig { Token = configured! }));

        var context = new DefaultHttpContext();
        context.Request.Path = path;
        if (supplied is not null)
            context.Request.Headers[HealthCheckTokenMiddleware.HeaderName] = supplied;

        await middleware.InvokeAsync(context);
        return (passed, context.Response.StatusCode);
    }
}
