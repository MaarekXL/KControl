using System.Net.Http;
using Grpc.Core;
using Grpc.Net.Client;
using PmnMinerApp.Protocols;

namespace PmnMinerApp.Services;

internal sealed class NodeSyncService : IDisposable
{
    private readonly HttpClient _http = new(new SocketsHttpHandler { UseProxy = false });

    internal async Task<bool?> ReadAsync(string address, int port, CancellationToken ct)
    {
        if (port is < 1 or > 65535 || !Uri.TryCreate($"http://{FormatHost(address)}:{port}", UriKind.Absolute, out var endpoint)
            || !endpoint.IsLoopback || endpoint.AbsolutePath != "/" || endpoint.UserInfo.Length != 0
            || endpoint.Query.Length != 0 || endpoint.Fragment.Length != 0)
            return null;

        using var channel = GrpcChannel.ForAddress(endpoint, new GrpcChannelOptions
        {
            HttpClient = _http,
            MaxReceiveMessageSize = 64 * 1024
        });
        try
        {
            var client = new RPC.RPCClient(channel);
            using var call = client.MessageStream(deadline: DateTime.UtcNow.AddSeconds(2), cancellationToken: ct);
            const ulong id = 1;
            await call.RequestStream.WriteAsync(new KaspadRequest { Id = id, GetSyncStatusRequest = new() }).ConfigureAwait(false);
            if (!await call.ResponseStream.MoveNext(ct).ConfigureAwait(false)) return null;

            var response = call.ResponseStream.Current;
            return response.Id == id && response.GetSyncStatusResponse is { Error: null } status ? status.IsSynced : null;
        }
        catch (RpcException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
        catch (RpcException) when (ct.IsCancellationRequested)
        {
            throw new OperationCanceledException(ct);
        }
    }

    private static string FormatHost(string address) =>
        address.Contains(':') && !address.StartsWith('[') ? $"[{address}]" : address;

    public void Dispose() => _http.Dispose();
}
