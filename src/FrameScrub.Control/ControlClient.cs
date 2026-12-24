// Copyright 2026 Charles Lee
// SPDX-License-Identifier: PolyForm-Small-Business-1.0.0

using System.Diagnostics;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Text;
using FrameScrub.Core.Control;

namespace FrameScrub.Control;

/// <summary>Client for discovering and driving live frame-scrub windows.</summary>
public static class ControlClient
{
    public static IReadOnlyList<LiveRecord> ListLiveWindows(string? liveDirOverride = null)
    {
        string liveDir = liveDirOverride is not null ? Path.GetFullPath(liveDirOverride) : LivePaths.GetLiveDirectory();
        if (!LiveSecurity.IsSafeDirectory(liveDir))
            return [];

        var results = new List<LiveRecord>();
        foreach (string file in Directory.EnumerateFiles(liveDir, "*.json"))
        {
            string name = Path.GetFileName(file);
            if (!LivePaths.TryParseRecordFileName(name, out int pid, out int window))
                continue;
            if (!LiveSecurity.IsSafeFile(file))
                continue;

            string json;
            try
            {
                json = File.ReadAllText(file);
            }
            catch
            {
                continue;
            }

            var decoded = ControlCodec.DecodeLiveRecord(json, pid, window);
            if (!decoded.IsOk)
                continue;

            if (!IsProcessAlive(pid))
            {
                TryDeleteStale(file);
                continue;
            }

            results.Add(decoded.Value!);
        }

        return results.OrderBy(r => r.Pid).ThenBy(r => r.Window).ToList();
    }

    public static ControlResult<LiveRecord> ResolveTarget(int? pid = null, string? liveDirOverride = null)
    {
        var live = ListLiveWindows(liveDirOverride);
        if (pid is { } targetPid)
        {
            var matches = live.Where(r => r.Pid == targetPid).ToList();
            return matches.Count switch
            {
                0 => ControlResult<LiveRecord>.Fail(ControlErrors.WindowNotFound, $"No live frame-scrub window with pid {targetPid}."),
                1 => ControlResult<LiveRecord>.Ok(matches[0]),
                _ => ControlResult<LiveRecord>.Ok(matches[0]),
            };
        }

        return live.Count switch
        {
            0 => ControlResult<LiveRecord>.Fail(ControlErrors.WindowNotFound, "No live frame-scrub window found."),
            1 => ControlResult<LiveRecord>.Ok(live[0]),
            _ => ControlResult<LiveRecord>.Fail(ControlErrors.WindowAmbiguous, "Multiple live frame-scrub windows found; specify --pid."),
        };
    }

    public static async Task<ControlResponse> SendAsync(
        LiveRecord target,
        ControlRequest request,
        string? liveDirOverride = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(request);

        var connectTimeout = timeout ?? TimeSpan.FromSeconds(10);
        using var stream = await ConnectAsync(target, liveDirOverride, connectTimeout, cancellationToken).ConfigureAwait(false);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
        using var reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false, leaveOpen: true);

        string line = ControlCodec.EncodeRequest(request);
        await writer.WriteLineAsync(line.AsMemory(), cancellationToken).ConfigureAwait(false);

        string? responseLine = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
        var decoded = ControlCodec.DecodeResponse(responseLine);
        return decoded.IsOk ? decoded.Value! : new ControlResponse.Error(decoded.Error!);
    }

    private static async Task<Stream> ConnectAsync(
        LiveRecord target,
        string? liveDirOverride,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsWindows())
        {
            var pipe = new NamedPipeClientStream(
                ".",
                target.Endpoint,
                PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            try
            {
                await pipe.ConnectAsync(timeout, cancellationToken).ConfigureAwait(false);
                if (!LiveSecurity.TryVerifyPipeServerProcessId(pipe, out int serverPid) || serverPid != target.Pid)
                {
                    await pipe.DisposeAsync().ConfigureAwait(false);
                    throw new InvalidOperationException(
                        $"Pipe server PID mismatch: expected {target.Pid}, got {serverPid}.");
                }
                return pipe;
            }
            catch
            {
                await pipe.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }

        string liveDir = liveDirOverride is not null ? Path.GetFullPath(liveDirOverride) : LivePaths.GetLiveDirectory();
        string sockPath = LivePaths.GetSocketPath(liveDir, target.Endpoint);
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(sockPath), cancellationToken).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static bool IsProcessAlive(int pid)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            return !proc.HasExited;
        }
        catch
        {
            return false;
        }
    }

    private static void TryDeleteStale(string path)
    {
        try { File.Delete(path); } catch { }
    }
}
