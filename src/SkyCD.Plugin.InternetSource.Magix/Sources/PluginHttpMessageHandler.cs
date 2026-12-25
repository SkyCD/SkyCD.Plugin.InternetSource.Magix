using SkyCD.SDK.Networking;

namespace SkyCD.Plugin.InternetSource.Magix.Sources;

internal sealed class PluginHttpMessageHandler(IHttpClientService httpClient) : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var address = request.RequestUri;
        var response = await httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);

        if (response.RequestMessage?.RequestUri is { } effectiveAddress && effectiveAddress != address)
        {
            response.Dispose();
            throw new HttpRequestException("The MAGIX installer request was redirected.");
        }

        return response;
    }
}
