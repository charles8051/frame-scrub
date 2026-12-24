// Copyright 2026 Charles Lee
// SPDX-License-Identifier: PolyForm-Small-Business-1.0.0

using System.Net.Sockets;
using System.Text;
using FrameScrub.Core.Control;

namespace FrameScrub.Control;

/// <summary>Current-user-only live-control IPC server hosting one desktop window.</summary>
public sealed class ControlServer : IAsyncDisposable
{
    private readonly int _pid;
    private readonly int _window;
    private readonly string _liveDir;
    private readonly string _recordPath;
    private readonly string _endpoint;
    private readonly Func<ControlRequest, CancellationToken, Task<ControlResponse>> _handler;
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _connections = new(ControlLimits.MaxConnections, ControlLimits.MaxConnections);
    private Task? _acceptLoop;
    private Socket? _unixListener;
    private bool _disposed;

    public int Pid => _pid;
    public int Window => _window;
    public string Endpoint => _endpoint;
    public string RecordPath => _recordPath;

    public ControlServer(
        int window,
        Func<ControlRequest, CancellationToken, Task<ControlResponse>> handler,
        string? liveDirOverride = null)
    {
        ArgumentNullException.ThrowIfNull(handler);
        _pid = Environment.ProcessId;
        _window = window;
        _liveDir = liveDirOverride is not null ? Path.GetFullPath(liveDirOverride) : LivePaths.GetLiveDirectory();
        _endpoint = LiveRecord.EndpointName(_pid, _window);
        _recordPath = LivePaths.GetRecordPath(_liveDir, _pid, _window);
        _handler = handler;
    }

    public void Start(string? videoPath = null, string? state = "empty")
    {
        LiveSecurity.EnsureSecureDirectory(_liveDir);
        UpdateRecord(videoPath, state);

        _acceptLoop = OperatingSystem.IsWindows()
            ? Task.Run(() => AcceptWindowsLoopAsync(_cts.Token))
            : Task.Run(() => AcceptUnixLoopAsync(_cts.Token));
    }

    public void UpdateRecord(string? videoPath, string? state)
    {
        if (_disposed)
            return;

        try
        {
            var record = new LiveRecord(
                Version: ControlLimits.CurrentVersion,
                Pid: _pid,
                Window: _window,
                Endpoint: _endpoint,
                VideoPath: videoPath,
                State: state);
            LiveSecurity.WriteSecureFile(_recordPath, ControlCodec.EncodeLiveRecord(record));
        }
        catch
        {
            // Best-effort discovery update during shutdown/race.
        }
    }

    private async Task AcceptWindowsLoopAsync(CancellationToken ct)
    {
        bool first = true;
        while (!ct.IsCancellationRequested)
        {
            var server = LiveSecurity.CreateWindowsPipeServer(_endpoint, isFirstInstance: first);
            first = false;

            try
            {
                await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await server.DisposeAsync().ConfigureAwait(false);
                break;
            }
            catch
            {
                await server.DisposeAsync().ConfigureAwait(false);
                continue;
            }

            _ = Task.Run(() => HandleStreamAsync(server, ct), CancellationToken.None);
        }
    }

    private async Task AcceptUnixLoopAsync(CancellationToken ct)
    {
        string sockPath = LivePaths.GetSocketPath(_liveDir, _endpoint);
        TryDeleteFile(sockPath);

        _unixListener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        _unixListener.Bind(new UnixDomainSocketEndPoint(sockPath));
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(sockPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        _unixListener.Listen(16);

        while (!ct.IsCancellationRequested)
        {
            Socket client;
            try
            {
                client = await _unixListener.AcceptAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch
            {
                continue;
            }

            var stream = new NetworkStream(client, ownsSocket: true);
            _ = Task.Run(() => HandleStreamAsync(stream, ct), CancellationToken.None);
        }
    }

    private async Task HandleStreamAsync(Stream stream, CancellationToken ct)
    {
        if (!await _connections.WaitAsync(0, ct).ConfigureAwait(false))
        {
            try
            {
                var busy = ControlCodec.EncodeResponse(
                    ControlResponse.Error.Of(ControlErrors.ServerBusy, "Maximum connections reached."));
                await using var w = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: false) { AutoFlush = true };
                await w.WriteLineAsync(busy.AsMemory(), ct).ConfigureAwait(false);
            }
            catch { }
            return;
        }

        try
        {
            await using (stream.ConfigureAwait(false))
            using (var reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false, leaveOpen: true))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true, NewLine = "\n" })
            {
                while (!ct.IsCancellationRequested)
                {
                    string? line;
                    try
                    {
                        line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (IOException)
                    {
                        break;
                    }

                    if (line is null)
                        break;

                    var decoded = ControlCodec.DecodeRequest(line);
                    ControlResponse response;
                    if (!decoded.IsOk)
                    {
                        response = new ControlResponse.Error(decoded.Error!);
                    }
                    else
                    {
                        try
                        {
                            response = await _handler(decoded.Value!, ct).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException)
                        {
                            response = ControlResponse.Error.Of(ControlErrors.WindowClosed, "Window is closing.");
                        }
                        catch (Exception ex)
                        {
                            response = ControlResponse.Error.Of(ControlErrors.RequestFailed, ex.Message);
                        }
                    }

                    string outLine = ControlCodec.EncodeResponse(response);
                    await writer.WriteLineAsync(outLine.AsMemory(), ct).ConfigureAwait(false);
                }
            }
        }
        catch
        {
            // Client disconnected.
        }
        finally
        {
            _connections.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;
        _disposed = true;

        await _cts.CancelAsync().ConfigureAwait(false);
        _unixListener?.Dispose();

        if (_acceptLoop is not null)
        {
            try
            {
                await _acceptLoop.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch { }
        }

        TryDeleteFile(_recordPath);
        if (!OperatingSystem.IsWindows())
            TryDeleteFile(LivePaths.GetSocketPath(_liveDir, _endpoint));

        _cts.Dispose();
        _connections.Dispose();
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch { }
    }
}
