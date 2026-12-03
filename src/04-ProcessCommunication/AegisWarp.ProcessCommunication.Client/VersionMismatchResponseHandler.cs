using System.Net;
using System.Net.Http;
using AegisWarp.ProcessCommunication.Common;

namespace AegisWarp.ProcessCommunication.Client;

public sealed record PeerAuthorizationFailureInfo(
    string? ClientProcessPath,
    string? ServiceProcessPath,
    string? ClientVersion,
    string? ServiceVersion,
    bool IsClientOutdated);

public sealed class VersionMismatchResponseHandler : DelegatingHandler
{
    public event EventHandler<PeerAuthorizationFailureInfo>? UnauthorizedResponseReceived;
    public event EventHandler<PeerAuthorizationFailureInfo>? ClientVersionMismatchDetected;

    public PeerAuthorizationFailureInfo? LastFailure { get; private set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        HttpResponseMessage response = await base.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            string? clientPath = TryGetHeader(response, HttpConfiguration.ClientProcessPath);
            string? servicePath = TryGetHeader(response, HttpConfiguration.ServiceProcessPath);
            string? clientVersionRaw = TryGetHeader(response, HttpConfiguration.ClientProcessVersion);
            string? serviceVersionRaw = TryGetHeader(response, HttpConfiguration.ServiceProcessVersion);

            bool isOutdated = Version.TryParse(clientVersionRaw, out Version? clientVer)
                              && Version.TryParse(serviceVersionRaw, out Version? serviceVer)
                              && clientVer < serviceVer;

            var info = new PeerAuthorizationFailureInfo(
                clientPath,
                servicePath,
                clientVersionRaw,
                serviceVersionRaw,
                isOutdated);

            LastFailure = info;
            UnauthorizedResponseReceived?.Invoke(this, info);
            if (isOutdated)
            {
                ClientVersionMismatchDetected?.Invoke(this, info);
            }
        }

        return response;
    }

    private static string? TryGetHeader(HttpResponseMessage response, string headerName) =>
        response.Headers.TryGetValues(headerName, out IEnumerable<string>? values)
            ? values.FirstOrDefault()
            : null;
}
