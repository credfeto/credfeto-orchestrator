using System;
using System.Net.Http;

namespace Credfeto.Orchestrator.GitHub;

// The HttpClient the tool asks the cfwf MCP server with: connections are opened address by address with a short
// connect timeout each (AddressByAddressConnector)
public static class CfwfMcpHttpClient
{
    public static HttpClient Create()
    {
        return Create(new AddressByAddressConnector());
    }

    public static HttpClient Create(AddressByAddressConnector connector)
    {
        SocketsHttpHandler? handler = new()
        {
            ConnectCallback = (context, cancellationToken) =>
                connector.ConnectAsync(endPoint: context.DnsEndPoint, cancellationToken: cancellationToken),
            PooledConnectionLifetime = TimeSpan.FromMinutes(1),
        };

        try
        {
            HttpClient client = new(handler: handler, disposeHandler: true);
            handler = null;

            return client;
        }
        finally
        {
            handler?.Dispose();
        }
    }
}
