using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace IsolatedWorker;

// The job is attached by CreateProcess itself. Even termination of the worker between
// process creation and receipt publication cannot strand a suspended or running fixture.
internal sealed class OwnedFixture : IDisposable
{
    private readonly SafeFileHandle job;
    private readonly CancellationTokenRegistration cancellation;
    internal Process App { get; }

    internal OwnedFixture(string folder, Action check, CancellationToken token)
    {
        var exe = Path.GetFullPath(
            Path.Combine(AppContext.BaseDirectory, "..", "WinFormsTestApp", "WinFormsTestApp.exe")
        );
        if (Environment.GetEnvironmentVariable("FLAUI_ISOLATION_FIXTURE") == "1")
        {
            throw new InvalidOperationException("Unexpected fixture mode");
        }

        job = CreateJobObject(0, null);
        try
        {
            if (job.IsInvalid)
            {
                throw new Win32Exception();
            }

            const uint killOnClose = 0x2000;
            const int extendedLimitInformation = 9;
            var limits = new Limits { Flags = killOnClose };
            Require(SetInformationJobObject(job, extendedLimitInformation, ref limits, Marshal.SizeOf<Limits>()));
            check();
            var created = CreateSuspended(exe);
            using var process = new SafeFileHandle(created.Process, true);
            using var thread = new SafeFileHandle(created.Thread, true);
            App = Process.GetProcessById(created.Id);
            cancellation = token.Register(job.Dispose);
            try
            {
                using var self = Process.GetCurrentProcess();
                if (App.SessionId != self.SessionId || App.HasExited)
                {
                    throw new InvalidOperationException("Unexpected fixture session or lifetime");
                }

                Jobs.WriteReceipt(
                    folder,
                    "owner",
                    new
                    {
                        App.Id,
                        App.SessionId,
                        StartUtcTicks = App.StartTime.ToUniversalTime().Ticks,
                        Executable = exe,
                    }
                );
                check();
                Require(ResumeThread(thread) == 1);
            }
            catch
            {
                App.Dispose();
                throw;
            }
        }
        catch
        {
            cancellation.Dispose();
            job.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        cancellation.Dispose();
        job.Dispose();
        using (App)
        {
            if (!App.WaitForExit(5000))
            {
                throw new InvalidOperationException("Fixture termination unconfirmed. Inspect owner.json.");
            }
        }
    }

    private ProcessInfo CreateSuspended(string exe)
    {
        nuint length = 0;
        _ = InitializeProcThreadAttributeList(0, 1, 0, ref length);
        Require(length > 0);
        var list = Marshal.AllocHGlobal(checked((nint)length));
        try
        {
            Require(InitializeProcThreadAttributeList(list, 1, 0, ref length));
            try
            {
                const int jobList = 0x2000D;
                var handle = job.DangerousGetHandle();
                Require(UpdateProcThreadAttribute(list, 0, jobList, ref handle, (nuint)nint.Size, 0, 0));
                var startup = new Startup { Size = Marshal.SizeOf<Startup>(), Attributes = list };
                const uint extendedStartup = 0x80000;
                const uint suspended = 4;
                Require(
                    CreateProcess(exe, 0, 0, 0, false, extendedStartup | suspended, 0, 0, ref startup, out var info)
                );
                return info;
            }
            finally
            {
                DeleteProcThreadAttributeList(list);
                GC.KeepAlive(job);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(list);
        }
    }

    private static void Require(bool success)
    {
        if (!success)
        {
            throw new Win32Exception();
        }
    }

    // Win-x64 JOBOBJECT_EXTENDED_LIMIT_INFORMATION and STARTUPINFOEXW.
    [StructLayout(LayoutKind.Explicit, Size = 144)]
    private struct Limits
    {
        [FieldOffset(16)]
        public uint Flags;
    }

    [StructLayout(LayoutKind.Explicit, Size = 112)]
    private struct Startup
    {
        [FieldOffset(0)]
        public int Size;

        [FieldOffset(104)]
        public nint Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo
    {
        public nint Process;
        public nint Thread;
        public int Id;
        public int ThreadId;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateJobObject(nint attributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(SafeFileHandle job, int kind, ref Limits limits, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool InitializeProcThreadAttributeList(nint list, int count, int flags, ref nuint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UpdateProcThreadAttribute(
        nint list,
        int flags,
        nint key,
        ref nint value,
        nuint size,
        nint previous,
        nint returned
    );

    [DllImport("kernel32.dll")]
    private static extern void DeleteProcThreadAttributeList(nint list);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcess(
        string application,
        nint command,
        nint processSecurity,
        nint threadSecurity,
        bool inherit,
        uint flags,
        nint environment,
        nint directory,
        ref Startup startup,
        out ProcessInfo created
    );

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint ResumeThread(SafeFileHandle thread);
}
