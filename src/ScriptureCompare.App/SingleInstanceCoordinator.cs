using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ScriptureCompare.App;

internal sealed record SingleInstanceRequest(string[] Arguments, string WorkingDirectory);

/// <summary>
/// Keeps one application instance per Windows user and interactive session.
/// Later launches send their command-line arguments to the primary instance.
/// </summary>
internal sealed class SingleInstanceCoordinator : IDisposable
{
    private const int MaximumMessageBytes = 64 * 1024;
    private readonly Mutex _mutex;
    private readonly string _pipeName;
    private readonly CancellationTokenSource _cancellation = new();
    private bool _ownsMutex;
    private bool _disposed;

    public SingleInstanceCoordinator(string? profileScope = null)
    {
        var identity = BuildIdentity(profileScope);
        _pipeName = $"ScriptureCompare.SingleInstance.{identity}";
        _mutex = new Mutex(false, $"Local\\ScriptureCompare.SingleInstance.{identity}");

        try
        {
            _ownsMutex = _mutex.WaitOne(0, false);
        }
        catch (AbandonedMutexException)
        {
            _ownsMutex = true;
        }
    }

    public bool IsPrimaryInstance => _ownsMutex;

    public void StartListening(Action<SingleInstanceRequest> requestReceived)
    {
        ArgumentNullException.ThrowIfNull(requestReceived);
        if (!IsPrimaryInstance) throw new InvalidOperationException("只有主实例可以监听后续启动请求。");

        _ = ListenAsync(requestReceived, _cancellation.Token);
    }

    public async Task<bool> NotifyPrimaryAsync(string[] arguments)
    {
        var request = new SingleInstanceRequest(arguments, Environment.CurrentDirectory);
        var payload = JsonSerializer.SerializeToUtf8Bytes(request);
        if (payload.Length > MaximumMessageBytes) return false;

        for (var attempt = 0; attempt < 8; attempt++)
        {
            try
            {
                await using var client = new NamedPipeClientStream(
                    ".",
                    _pipeName,
                    PipeDirection.Out,
                    PipeOptions.Asynchronous);
                using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(400));
                await client.ConnectAsync(timeout.Token).ConfigureAwait(false);

                var header = new byte[sizeof(int)];
                BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);
                await client.WriteAsync(header).ConfigureAwait(false);
                await client.WriteAsync(payload).ConfigureAwait(false);
                await client.FlushAsync().ConfigureAwait(false);
                return true;
            }
            catch (Exception exception) when (exception is IOException or TimeoutException or OperationCanceledException)
            {
                if (attempt < 7) await Task.Delay(100).ConfigureAwait(false);
            }
        }

        return false;
    }

    private async Task ListenAsync(Action<SingleInstanceRequest> requestReceived, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(
                    _pipeName,
                    PipeDirection.In,
                    1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);

                var header = new byte[sizeof(int)];
                if (!await ReadExactlyAsync(server, header, cancellationToken).ConfigureAwait(false)) continue;
                var payloadLength = BinaryPrimitives.ReadInt32LittleEndian(header);
                if (payloadLength is <= 0 or > MaximumMessageBytes) continue;

                var payload = new byte[payloadLength];
                if (!await ReadExactlyAsync(server, payload, cancellationToken).ConfigureAwait(false)) continue;
                var request = JsonSerializer.Deserialize<SingleInstanceRequest>(payload);
                if (request is not null) requestReceived(request);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception) when (exception is IOException or JsonException)
            {
                // A malformed or abruptly disconnected local client must not stop future activation requests.
            }
        }
    }

    private static async Task<bool> ReadExactlyAsync(Stream stream, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        var received = 0;
        while (received < buffer.Length)
        {
            var count = await stream.ReadAsync(buffer[received..], cancellationToken).ConfigureAwait(false);
            if (count == 0) return false;
            received += count;
        }

        return true;
    }

    private static string BuildIdentity(string? profileScope)
    {
        string userIdentity;
        try
        {
            userIdentity = WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName;
        }
        catch
        {
            userIdentity = Environment.UserName;
        }

        var sessionIdentity = $"{userIdentity}|{Process.GetCurrentProcess().SessionId}";
        if (profileScope is not null)
        {
            var scope = Path.TrimEndingDirectorySeparator(Path.GetFullPath(profileScope)).ToUpperInvariant();
            sessionIdentity += "|profile:" + scope;
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sessionIdentity)))[..24];
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cancellation.Cancel();
        _cancellation.Dispose();

        if (_ownsMutex)
        {
            try { _mutex.ReleaseMutex(); }
            catch (ApplicationException) { }
            _ownsMutex = false;
        }

        _mutex.Dispose();
    }
}
