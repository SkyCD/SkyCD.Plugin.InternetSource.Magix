using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Networking;

namespace SkyCD.Plugin.InternetSource.Magix.Tests;

internal sealed class TestHttpClientService(
    Func<HttpRequestMessage, HttpResponseMessage>? send = null) : IHttpClientService
{
    public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken,
        TimeSpan minimumRequestInterval = default) =>
        Task.FromResult(send?.Invoke(request) ?? throw new InvalidOperationException("Unexpected HTTP request."));
}
