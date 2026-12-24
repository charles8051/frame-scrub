// Copyright 2026 Charles Lee
// SPDX-License-Identifier: PolyForm-Small-Business-1.0.0

using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;

namespace FrameScrub.Control;

/// <summary>Current-user-only ACL and permission enforcement for live-control IPC.</summary>
internal static class LiveSecurity
{
    public static void EnsureSecureDirectory(string directory)
    {
        if (OperatingSystem.IsWindows())
        {
            var security = new DirectorySecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            var currentSid = WindowsIdentity.GetCurrent().User
                ?? throw new InvalidOperationException("Cannot resolve current Windows user SID.");
            security.SetOwner(currentSid);
            security.AddAccessRule(new FileSystemAccessRule(
                currentSid,
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));

            if (!Directory.Exists(directory))
                Directory.CreateDirectory(directory);
            new DirectoryInfo(directory).SetAccessControl(security);
            return;
        }

        Directory.CreateDirectory(directory);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    public static void WriteSecureFile(string path, string content)
    {
        string tempPath = path + ".tmp." + Environment.ProcessId;
        File.WriteAllText(tempPath, content);

        if (OperatingSystem.IsWindows())
        {
            var security = new FileSecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            var currentSid = WindowsIdentity.GetCurrent().User
                ?? throw new InvalidOperationException("Cannot resolve current Windows user SID.");
            security.SetOwner(currentSid);
            security.AddAccessRule(new FileSystemAccessRule(
                currentSid,
                FileSystemRights.FullControl,
                AccessControlType.Allow));
            new FileInfo(tempPath).SetAccessControl(security);
        }
        else
        {
            File.SetUnixFileMode(tempPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        File.Move(tempPath, path, overwrite: true);
    }

    public static bool IsSafeDirectory(string directory)
    {
        if (!Directory.Exists(directory))
            return false;

        if (!OperatingSystem.IsWindows())
            return true;

        try
        {
            var info = new DirectoryInfo(directory);
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
                return false;
            var security = info.GetAccessControl();
            return HasOnlyTrustedWriters(security);
        }
        catch
        {
            return false;
        }
    }

    public static bool IsSafeFile(string path)
    {
        if (!File.Exists(path))
            return false;

        var info = new FileInfo(path);
        if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
            return false;

        if (!OperatingSystem.IsWindows())
            return true;

        try
        {
            var security = info.GetAccessControl();
            return HasOnlyTrustedWriters(security);
        }
        catch
        {
            return false;
        }
    }

    public static NamedPipeServerStream CreateWindowsPipeServer(string pipeName, bool isFirstInstance)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Named pipes with Windows ACLs are Windows-only.");

        var pipeSecurity = new PipeSecurity();
        pipeSecurity.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);

        var currentSid = WindowsIdentity.GetCurrent().User
            ?? throw new InvalidOperationException("Cannot resolve current Windows user SID.");
        var networkSid = new SecurityIdentifier(WellKnownSidType.NetworkSid, null);

        pipeSecurity.SetOwner(currentSid);
        pipeSecurity.AddAccessRule(new PipeAccessRule(
            networkSid,
            PipeAccessRights.FullControl,
            AccessControlType.Deny));
        pipeSecurity.AddAccessRule(new PipeAccessRule(
            currentSid,
            PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance,
            AccessControlType.Allow));

        // NamedPipeServerStreamAcl.Create rejects PipeOptions.CurrentUserOnly when combined with an
        // explicit PipeSecurity descriptor. The descriptor itself restricts access to the current
        // user only and denies network logons; clients still open with PipeOptions.CurrentUserOnly.
        var options = PipeOptions.Asynchronous;
        if (isFirstInstance)
            options |= PipeOptions.FirstPipeInstance;

        return NamedPipeServerStreamAcl.Create(
            pipeName,
            PipeDirection.InOut,
            NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte,
            options,
            inBufferSize: 64 * 1024,
            outBufferSize: 64 * 1024,
            pipeSecurity);
    }

    public static bool TryVerifyPipeServerProcessId(NamedPipeClientStream pipe, out int serverPid)
    {
        serverPid = 0;
        if (!OperatingSystem.IsWindows())
            return true;

        bool got = GetNamedPipeServerProcessId(pipe.SafePipeHandle, out uint pid);
        if (!got)
            return false;
        serverPid = unchecked((int)pid);
        return true;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static bool HasOnlyTrustedWriters(FileSystemSecurity security)
    {
        var currentSid = WindowsIdentity.GetCurrent().User;
        var systemSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var adminsSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);

        var rules = security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier));
        if (rules.Count == 0)
            return false;

        const FileSystemRights WriteMask =
            FileSystemRights.Write
            | FileSystemRights.WriteData
            | FileSystemRights.AppendData
            | FileSystemRights.CreateFiles
            | FileSystemRights.CreateDirectories
            | FileSystemRights.Delete
            | FileSystemRights.DeleteSubdirectoriesAndFiles
            | FileSystemRights.ChangePermissions
            | FileSystemRights.TakeOwnership
            | FileSystemRights.Modify
            | FileSystemRights.FullControl;

        foreach (FileSystemAccessRule rule in rules)
        {
            if (rule.AccessControlType != AccessControlType.Allow)
                continue;
            if ((rule.FileSystemRights & WriteMask) == 0)
                continue;

            var sid = rule.IdentityReference as SecurityIdentifier;
            if (sid is null)
                return false;
            if (currentSid is not null && sid.Equals(currentSid))
                continue;
            if (sid.Equals(systemSid) || sid.Equals(adminsSid))
                continue;
            return false;
        }

        return true;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(
        Microsoft.Win32.SafeHandles.SafePipeHandle pipe,
        out uint serverProcessId);
}
