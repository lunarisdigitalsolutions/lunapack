using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO.Abstractions;
using System.Runtime.InteropServices;

namespace Lunapack.Cli.Packs.Lifecycle;

internal sealed class LifecycleHookContainment : IDisposable
{
    private const int ErrorAccessDenied = 5;
    private const int ErrorInvalidParameter = 87;
    private const int ErrorAlreadyExists = 183;
    private const int ErrorMoreData = 234;
    private const int JobExitCode = 1;
    private const int JobObjectBasicAccountingInformation = 1;
    private const int JobObjectBasicProcessIdList = 3;
    private const int JobObjectExtendedLimitInformation = 9;
    private const int MacDescendantSettleMilliseconds = 25;
    private const int SupervisorProcessCount = 1;
    private const int WindowsDescendantSettleMilliseconds = 10;
    private const int WindowsInitialProcessIdCapacity = 16;
    private const uint JobObjectAllAccess = 0x001F;
    private const uint JobObjectLimitKillOnJobClose = 0x2000;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint ProcessTerminate = 0x0001;
    private const uint Synchronize = 0x00100000;
    private const uint WaitFailed = 0xFFFFFFFF;
    private const uint WaitObjectZero = 0;
    private const uint WaitTimeout = 0x00000102;
    private const uint WindowsProcessExitWaitMilliseconds = 25;
    private static readonly TimeSpan _windowsJobDrainTimeout = TimeSpan.FromSeconds(4);

    private readonly IFileSystem _fileSystem;
    private readonly LifecycleHookJobHandle? _jobHandle;
    private readonly ConcurrentDictionary<int, byte> _macProcessIds = new();
    private readonly ConcurrentDictionary<int, byte> _macProcessGroupIds = new();

    private LifecycleHookContainment(IFileSystem fileSystem, LifecycleHookJobHandle? jobHandle)
    {
        _fileSystem = fileSystem;
        _jobHandle = jobHandle;
    }

    public static LifecycleHookContainment Create(IFileSystem fileSystem, string controlPath)
    {
        if (OperatingSystem.IsWindows())
        {
            return new LifecycleHookContainment(fileSystem, OpenWindowsJob(controlPath));
        }

        if (LifecycleHookUnixNativeMethods.SetSessionId() < 0)
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                "Unable to isolate lifecycle hook process group."
            );
        }

        if (
            OperatingSystem.IsLinux()
            && LifecycleHookUnixNativeMethods.ProcessControl(
                LifecycleHookUnixNativeMethods.ChildSubreaperOption,
                1,
                0,
                0,
                0
            ) < 0
        )
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                "Unable to retain orphaned lifecycle hook processes."
            );
        }

        return new LifecycleHookContainment(fileSystem, null);
    }

    public static LifecycleHookJobHandle? CreateWindowsJobForSupervisor(string controlPath)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        var jobName = GetWindowsJobName(controlPath);
        var handle = LifecycleHookWindowsNativeMethods.CreateJobObject(nint.Zero, jobName);
        var lastError = Marshal.GetLastPInvokeError();
        var jobHandle = new LifecycleHookJobHandle(handle);
        if (jobHandle.IsInvalid)
        {
            throw new Win32Exception(lastError, "Unable to create lifecycle hook job object.");
        }

        if (lastError == ErrorAlreadyExists)
        {
            jobHandle.Dispose();
            throw new Win32Exception(
                lastError,
                "Lifecycle hook Windows job name is already in use."
            );
        }

        try
        {
            EnableWindowsJobKillOnClose(jobHandle);
            return jobHandle;
        }
        catch
        {
            jobHandle.Dispose();
            throw;
        }
    }

    public async Task<bool> HasActiveDescendantsAsync(CancellationToken cancellationToken)
    {
        if (_jobHandle is not null)
        {
            return HasWindowsJobDescendants(_jobHandle);
        }

        if (OperatingSystem.IsLinux())
        {
            ReapLinuxChildren();
            return HasLinuxDescendants();
        }

        return await HasMacDescendantsAsync(cancellationToken);
    }

    public Task TrackMacDescendantsAsync(int rootProcessId, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }

        return TrackMacProcessesAsync(rootProcessId, cancellationToken);
    }

    public static void Kill(Process process)
    {
        if (!OperatingSystem.IsWindows())
        {
            if (KillUnixProcess(-process.Id))
            {
                return;
            }
        }

        if (!process.HasExited)
        {
            process.Kill(entireProcessTree: true);
        }
    }

    public async Task AbortAsync()
    {
        if (_jobHandle is not null)
        {
            await DrainWindowsJobAsync(
                _jobHandle,
                retainedProcessId: Environment.ProcessId,
                allowedActiveProcessCount: SupervisorProcessCount,
                _windowsJobDrainTimeout
            );
            return;
        }

        if (OperatingSystem.IsLinux())
        {
            KillLinuxDescendantGroups(_fileSystem);
        }

        if (OperatingSystem.IsMacOS())
        {
            await KillMacDescendantsAsync();
        }

        var result = LifecycleHookUnixNativeMethods.Kill(
            -Environment.ProcessId,
            LifecycleHookUnixNativeMethods.SignalKill
        );
        if (result < 0)
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                "Unable to terminate lifecycle hook process group."
            );
        }
    }

    public void Complete()
    {
        if (_jobHandle is not null)
        {
            if (HasWindowsJobDescendants(_jobHandle))
            {
                throw new InvalidOperationException(
                    "Lifecycle hook descendants remain while completing Windows job cleanup."
                );
            }
        }
    }

    public void Dispose()
    {
        _jobHandle?.Dispose();
    }

    private static LifecycleHookJobHandle OpenWindowsJob(string controlPath)
    {
        var handle = LifecycleHookWindowsNativeMethods.OpenJobObject(
            JobObjectAllAccess,
            inheritHandle: false,
            GetWindowsJobName(controlPath)
        );
        var jobHandle = new LifecycleHookJobHandle(handle);
        if (jobHandle.IsInvalid)
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                "Unable to open lifecycle hook job object."
            );
        }

        if (
            !LifecycleHookWindowsNativeMethods.AssignProcessToJobObject(
                jobHandle.DangerousGetHandle(),
                LifecycleHookWindowsNativeMethods.GetCurrentProcess()
            )
        )
        {
            var error = Marshal.GetLastWin32Error();
            jobHandle.Dispose();
            throw new Win32Exception(
                error,
                $"Unable to constrain lifecycle hook processes in a Windows job (error {error})."
            );
        }

        return jobHandle;
    }

    private static string GetWindowsJobName(string controlPath)
    {
        var identifier = Path.GetFileNameWithoutExtension(controlPath);
        return string.IsNullOrWhiteSpace(identifier)
            ? throw new InvalidOperationException("Lifecycle hook job control path is invalid.")
            : $"Local\\LunaPack-Lifecycle-{identifier}";
    }

    private static void EnableWindowsJobKillOnClose(LifecycleHookJobHandle jobHandle)
    {
        var limits = new LifecycleHookJobLimitInformation
        {
            LimitFlags = JobObjectLimitKillOnJobClose,
        };
        if (
            !LifecycleHookWindowsNativeMethods.SetInformationJobObject(
                jobHandle.DangerousGetHandle(),
                JobObjectExtendedLimitInformation,
                ref limits,
                (uint)Marshal.SizeOf<LifecycleHookJobLimitInformation>()
            )
        )
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                "Unable to enable lifecycle hook Windows job kill-on-close."
            );
        }
    }

    internal static async Task DrainWindowsJobFromParentAsync(
        LifecycleHookJobHandle jobHandle,
        bool forceTermination = false
    )
    {
        if (!forceTermination)
        {
            try
            {
                await DrainWindowsJobAsync(
                    jobHandle,
                    retainedProcessId: null,
                    allowedActiveProcessCount: 0,
                    _windowsJobDrainTimeout
                );
            }
            catch (Exception exception)
                when (exception is Win32Exception or InvalidOperationException)
            {
                forceTermination = true;
            }
        }

        if (forceTermination)
        {
            await ForceTerminateWindowsJobAsync(jobHandle);
        }
    }

    private static bool HasWindowsJobDescendants(LifecycleHookJobHandle jobHandle) =>
        GetWindowsJobActiveProcessCount(jobHandle) > SupervisorProcessCount;

    private static uint GetWindowsJobActiveProcessCount(LifecycleHookJobHandle jobHandle)
    {
        var accounting = default(LifecycleHookJobAccounting);
        var succeeded = LifecycleHookWindowsNativeMethods.QueryInformationJobObject(
            jobHandle.DangerousGetHandle(),
            JobObjectBasicAccountingInformation,
            ref accounting,
            (uint)Marshal.SizeOf<LifecycleHookJobAccounting>(),
            out _
        );
        if (!succeeded)
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                "Unable to inspect lifecycle hook Windows job."
            );
        }

        return accounting.ActiveProcesses;
    }

    private static async Task DrainWindowsJobAsync(
        LifecycleHookJobHandle jobHandle,
        int? retainedProcessId,
        int allowedActiveProcessCount,
        TimeSpan timeout
    )
    {
        var elapsed = Stopwatch.StartNew();
        while (true)
        {
            foreach (var processId in QueryWindowsJobProcessIds(jobHandle))
            {
                var remaining = timeout - elapsed.Elapsed;
                if (remaining <= TimeSpan.Zero)
                {
                    throw new InvalidOperationException(
                        "Timed out waiting for lifecycle hook Windows job descendants to exit."
                    );
                }

                if (processId != retainedProcessId)
                {
                    TerminateWindowsJobProcess(jobHandle, processId, remaining);
                }
            }

            if (GetWindowsJobActiveProcessCount(jobHandle) <= allowedActiveProcessCount)
            {
                return;
            }

            if (elapsed.Elapsed >= timeout)
            {
                throw new InvalidOperationException(
                    "Timed out waiting for lifecycle hook Windows job descendants to exit."
                );
            }

            await Task.Delay(WindowsDescendantSettleMilliseconds);
        }
    }

    private static async Task ForceTerminateWindowsJobAsync(LifecycleHookJobHandle jobHandle)
    {
        var processHandles = new Dictionary<int, nint>();
        var terminationRequested = false;
        var elapsed = Stopwatch.StartNew();
        try
        {
            while (elapsed.Elapsed < _windowsJobDrainTimeout)
            {
                uint? activeProcesses = null;
                try
                {
                    CaptureWindowsJobProcessHandles(jobHandle, processHandles);
                    activeProcesses = GetWindowsJobActiveProcessCount(jobHandle);
                }
                catch (Win32Exception)
                {
                    // Retry Job inspection while the caller retains the Job handle.
                }

                var allProcessHandlesSignaled = ReleaseWindowsJobProcessHandles(processHandles);
                if (activeProcesses == 0 && allProcessHandlesSignaled && terminationRequested)
                {
                    return;
                }

                if (
                    !terminationRequested
                    && LifecycleHookWindowsNativeMethods.TerminateJobObject(
                        jobHandle.DangerousGetHandle(),
                        JobExitCode
                    )
                )
                {
                    terminationRequested = true;
                }

                await Task.Delay(WindowsDescendantSettleMilliseconds);
            }

            throw new InvalidOperationException(
                "Timed out reaping the lifecycle hook Windows job."
            );
        }
        finally
        {
            foreach (var processHandle in processHandles.Values)
            {
                _ = LifecycleHookWindowsNativeMethods.CloseHandle(processHandle);
            }
        }
    }

    private static void CaptureWindowsJobProcessHandles(
        LifecycleHookJobHandle jobHandle,
        Dictionary<int, nint> processHandles
    )
    {
        foreach (var processId in QueryWindowsJobProcessIds(jobHandle))
        {
            if (processHandles.ContainsKey(processId))
            {
                continue;
            }

            var processHandle = LifecycleHookWindowsNativeMethods.OpenProcess(
                ProcessQueryLimitedInformation | Synchronize,
                inheritHandle: false,
                (uint)processId
            );
            if (processHandle == nint.Zero)
            {
                var error = Marshal.GetLastWin32Error();
                if (error is ErrorInvalidParameter or ErrorAccessDenied)
                {
                    continue;
                }

                throw new Win32Exception(
                    error,
                    $"Unable to open lifecycle hook process {processId} for reaping."
                );
            }

            if (
                !LifecycleHookWindowsNativeMethods.IsProcessInJob(
                    processHandle,
                    jobHandle.DangerousGetHandle(),
                    out var isInJob
                )
            )
            {
                var error = Marshal.GetLastWin32Error();
                _ = LifecycleHookWindowsNativeMethods.CloseHandle(processHandle);
                throw new Win32Exception(
                    error,
                    $"Unable to verify lifecycle hook process {processId} membership."
                );
            }

            if (isInJob)
            {
                processHandles[processId] = processHandle;
            }
            else
            {
                _ = LifecycleHookWindowsNativeMethods.CloseHandle(processHandle);
            }
        }
    }

    private static bool ReleaseWindowsJobProcessHandles(Dictionary<int, nint> processHandles)
    {
        foreach (var (processId, processHandle) in processHandles.ToArray())
        {
            var waitResult = LifecycleHookWindowsNativeMethods.WaitForSingleObject(
                processHandle,
                milliseconds: 0
            );
            if (waitResult == WaitObjectZero)
            {
                _ = LifecycleHookWindowsNativeMethods.CloseHandle(processHandle);
                processHandles.Remove(processId);
            }
        }

        return processHandles.Count == 0;
    }

    private static int[] QueryWindowsJobProcessIds(LifecycleHookJobHandle jobHandle)
    {
        const int processIdListHeaderLength = 2 * sizeof(uint);
        var processIdCapacity = WindowsInitialProcessIdCapacity;
        while (true)
        {
            var informationLength = checked(
                processIdListHeaderLength + (processIdCapacity * IntPtr.Size)
            );
            var information = Marshal.AllocHGlobal(informationLength);
            try
            {
                var succeeded = LifecycleHookWindowsNativeMethods.QueryInformationJobObject(
                    jobHandle.DangerousGetHandle(),
                    JobObjectBasicProcessIdList,
                    information,
                    (uint)informationLength,
                    out _
                );
                var error = succeeded ? 0 : Marshal.GetLastWin32Error();
                if (!succeeded && error != ErrorMoreData)
                {
                    throw new Win32Exception(
                        error,
                        "Unable to enumerate lifecycle hook Windows job processes."
                    );
                }

                var assignedProcessCount = unchecked((uint)Marshal.ReadInt32(information, 0));
                var listedProcessCount = unchecked(
                    (uint)Marshal.ReadInt32(information, sizeof(uint))
                );
                if (!succeeded || listedProcessCount > (uint)processIdCapacity)
                {
                    processIdCapacity = Math.Max(
                        checked(processIdCapacity * 2),
                        checked((int)Math.Max(assignedProcessCount, listedProcessCount))
                    );
                    continue;
                }

                var processIds = new int[checked((int)listedProcessCount)];
                for (var index = 0; index < processIds.Length; index++)
                {
                    var processId = Marshal.ReadIntPtr(
                        information,
                        processIdListHeaderLength + (index * IntPtr.Size)
                    );
                    processIds[index] = checked((int)processId.ToInt64());
                }

                return processIds;
            }
            finally
            {
                Marshal.FreeHGlobal(information);
            }
        }
    }

    private static void TerminateWindowsJobProcess(
        LifecycleHookJobHandle jobHandle,
        int processId,
        TimeSpan remaining
    )
    {
        var processHandle = LifecycleHookWindowsNativeMethods.OpenProcess(
            ProcessQueryLimitedInformation | ProcessTerminate | Synchronize,
            inheritHandle: false,
            (uint)processId
        );
        if (processHandle == nint.Zero)
        {
            var error = Marshal.GetLastWin32Error();
            if (error is ErrorInvalidParameter or ErrorAccessDenied)
            {
                return;
            }

            throw new Win32Exception(
                error,
                $"Unable to open lifecycle hook process {processId} for termination."
            );
        }

        try
        {
            if (
                !LifecycleHookWindowsNativeMethods.IsProcessInJob(
                    processHandle,
                    jobHandle.DangerousGetHandle(),
                    out var isInJob
                )
            )
            {
                WaitForWindowsProcessToExit(processHandle, processId, remaining);
                return;
            }

            if (!isInJob)
            {
                return;
            }

            _ = LifecycleHookWindowsNativeMethods.TerminateProcess(processHandle, JobExitCode);
            WaitForWindowsProcessToExit(processHandle, processId, remaining);
        }
        finally
        {
            _ = LifecycleHookWindowsNativeMethods.CloseHandle(processHandle);
        }
    }

    private static void WaitForWindowsProcessToExit(
        nint processHandle,
        int processId,
        TimeSpan remaining
    )
    {
        var waitMilliseconds = (uint)
            Math.Max(
                1,
                Math.Min(
                    WindowsProcessExitWaitMilliseconds,
                    Math.Ceiling(remaining.TotalMilliseconds)
                )
            );
        var waitResult = LifecycleHookWindowsNativeMethods.WaitForSingleObject(
            processHandle,
            waitMilliseconds
        );
        if (waitResult != WaitObjectZero && waitResult != WaitTimeout)
        {
            throw new Win32Exception(
                waitResult == WaitFailed ? Marshal.GetLastWin32Error() : 0,
                $"Unable to reap lifecycle hook process {processId}."
            );
        }
    }

    private bool HasLinuxDescendants()
    {
        var (parents, _) = ReadLinuxProcessRelationships(_fileSystem);
        foreach (var processId in parents.Keys)
        {
            if (IsDescendantOfSupervisor(processId, parents))
            {
                return true;
            }
        }

        return false;
    }

    private static void KillLinuxDescendantGroups(IFileSystem fileSystem)
    {
        var (parents, groups) = ReadLinuxProcessRelationships(fileSystem);
        var descendantGroups = groups
            .Where(pair => IsDescendantOfSupervisor(pair.Key, parents))
            .Select(pair => pair.Value)
            .Where(groupId => groupId != Environment.ProcessId)
            .Distinct()
            .ToArray();
        foreach (var groupId in descendantGroups)
        {
            _ = KillUnixProcess(-groupId);
        }
    }

    private static (
        Dictionary<int, int> Parents,
        Dictionary<int, int> Groups
    ) ReadLinuxProcessRelationships(IFileSystem fileSystem)
    {
        var parents = new Dictionary<int, int>();
        var groups = new Dictionary<int, int>();
        foreach (var processDirectory in fileSystem.Directory.EnumerateDirectories("/proc"))
        {
            var processIdText = fileSystem.Path.GetFileName(processDirectory);
            if (
                !int.TryParse(
                    processIdText,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out var processId
                )
                || processId == Environment.ProcessId
            )
            {
                continue;
            }

            try
            {
                var stat = fileSystem.File.ReadAllText(
                    fileSystem.Path.Combine(processDirectory, "stat")
                );
                var commandEnd = stat.LastIndexOf(')');
                if (commandEnd < 0)
                {
                    continue;
                }

                var fields = stat[(commandEnd + 2)..].Split(' ');
                if (
                    fields.Length > 2
                    && int.TryParse(
                        fields[1],
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out var parentProcessId
                    )
                    && int.TryParse(
                        fields[2],
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out var processGroupId
                    )
                )
                {
                    parents[processId] = parentProcessId;
                    groups[processId] = processGroupId;
                }
            }
            catch (IOException)
            {
                // A process can exit while /proc is being inspected.
            }
            catch (UnauthorizedAccessException)
            {
                // A process can disappear or become inaccessible during inspection.
            }
        }

        return (parents, groups);
    }

    private static void ReapLinuxChildren()
    {
        while (LifecycleHookUnixNativeMethods.WaitProcess(-1, out _, 1) > 0) { }
    }

    private static bool IsDescendantOfSupervisor(int processId, Dictionary<int, int> parents)
    {
        var visited = new HashSet<int>();
        var currentProcessId = processId;
        while (
            visited.Add(currentProcessId)
            && parents.TryGetValue(currentProcessId, out var parentProcessId)
        )
        {
            if (parentProcessId == Environment.ProcessId)
            {
                return true;
            }

            currentProcessId = parentProcessId;
        }

        return false;
    }

    private async Task<bool> HasMacDescendantsAsync(CancellationToken cancellationToken)
    {
        await RefreshMacDescendantsAsync(rootProcessId: null, cancellationToken);
        if (_macProcessIds.IsEmpty)
        {
            await Task.Delay(MacDescendantSettleMilliseconds, cancellationToken);
            await RefreshMacDescendantsAsync(rootProcessId: null, cancellationToken);
        }

        return !_macProcessIds.IsEmpty;
    }

    private async Task TrackMacProcessesAsync(
        int rootProcessId,
        CancellationToken cancellationToken
    )
    {
        await RefreshMacDescendantsAsync(rootProcessId, cancellationToken);
        while (!cancellationToken.IsCancellationRequested)
        {
            await Task.Delay(MacDescendantSettleMilliseconds, cancellationToken);
            await RefreshMacDescendantsAsync(rootProcessId: null, cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();
    }

    private async Task RefreshMacDescendantsAsync(
        int? rootProcessId,
        CancellationToken cancellationToken
    )
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo("/bin/ps")
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
            },
        };
        process.StartInfo.ArgumentList.Add("-axo");
        process.StartInfo.ArgumentList.Add("pid=,ppid=,pgid=");
        process.Start();
        var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        var processRows =
            new Dictionary<int, (int ProcessId, int ParentProcessId, int ProcessGroupId)>();
        foreach (
            var row in (await outputTask).Split(
                '\n',
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
            )
        )
        {
            if (ParseMacProcessRow(row) is { } processRow)
            {
                processRows[processRow.ProcessId] = processRow;
            }
        }
        var activeProcessIds = new HashSet<int>(processRows.Keys);
        foreach (var processId in _macProcessIds.Keys)
        {
            if (!activeProcessIds.Contains(processId))
            {
                _macProcessIds.TryRemove(processId, out _);
            }
        }

        if (rootProcessId is not null)
        {
            _macProcessIds.TryAdd(rootProcessId.Value, 0);
        }

        foreach (var processRow in processRows.Values)
        {
            if (
                processRow.ProcessId == process.Id
                || processRow.ProcessId == Environment.ProcessId
                || !IsMacDescendant(processRow, processRows)
            )
            {
                continue;
            }

            _macProcessIds.TryAdd(processRow.ProcessId, 0);
            if (processRow.ProcessGroupId != Environment.ProcessId)
            {
                _macProcessGroupIds.TryAdd(processRow.ProcessGroupId, 0);
            }
        }

        var activeGroups = new HashSet<int>(
            _macProcessIds.Keys.Select(processId =>
                processRows.TryGetValue(processId, out var row) ? row.ProcessGroupId : 0
            )
        );
        foreach (var groupId in _macProcessGroupIds.Keys)
        {
            if (!activeGroups.Contains(groupId))
            {
                _macProcessGroupIds.TryRemove(groupId, out _);
            }
        }
    }

    internal static (int ProcessId, int ParentProcessId, int ProcessGroupId)? ParseMacProcessRow(
        string row
    )
    {
        var fields = row.Split(
            [' ', '\t', '\r'],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
        );
        if (
            fields.Length < 3
            || !int.TryParse(
                fields[0],
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var processId
            )
            || !int.TryParse(
                fields[1],
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var parentProcessId
            )
            || !int.TryParse(
                fields[2],
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var processGroupId
            )
        )
        {
            return null;
        }

        return (processId, parentProcessId, processGroupId);
    }

    private bool IsMacDescendant(
        (int ProcessId, int ParentProcessId, int ProcessGroupId) row,
        Dictionary<int, (int ProcessId, int ParentProcessId, int ProcessGroupId)> rows
    )
    {
        if (
            row.ProcessGroupId == Environment.ProcessId
            || _macProcessGroupIds.ContainsKey(row.ProcessGroupId)
        )
        {
            return true;
        }

        var parentProcessId = row.ParentProcessId;
        var visited = new HashSet<int>();
        while (visited.Add(parentProcessId) && rows.TryGetValue(parentProcessId, out var parent))
        {
            if (
                parentProcessId == Environment.ProcessId
                || _macProcessIds.ContainsKey(parentProcessId)
            )
            {
                return true;
            }

            parentProcessId = parent.ParentProcessId;
        }

        return false;
    }

    private async Task KillMacDescendantsAsync()
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            await RefreshMacDescendantsAsync(rootProcessId: null, CancellationToken.None);
            foreach (var groupId in _macProcessGroupIds.Keys.ToArray())
            {
                _ = KillUnixProcess(-groupId);
            }

            foreach (var processId in _macProcessIds.Keys.ToArray())
            {
                if (processId != Environment.ProcessId)
                {
                    _ = KillUnixProcess(processId);
                }
            }

            await Task.Delay(MacDescendantSettleMilliseconds);
        }

        await RefreshMacDescendantsAsync(rootProcessId: null, CancellationToken.None);
        foreach (var processId in _macProcessIds.Keys.ToArray())
        {
            if (processId != Environment.ProcessId)
            {
                _ = KillUnixProcess(processId);
            }
        }
    }

    private static bool KillUnixProcess(int processIdOrGroup)
    {
        var result = LifecycleHookUnixNativeMethods.Kill(
            processIdOrGroup,
            LifecycleHookUnixNativeMethods.SignalKill
        );
        if (result == 0)
        {
            return true;
        }

        var error = Marshal.GetLastWin32Error();
        if (error == LifecycleHookUnixNativeMethods.NoSuchProcess)
        {
            return false;
        }

        throw new Win32Exception(
            error,
            $"Unable to terminate lifecycle hook process {processIdOrGroup}."
        );
    }
}
