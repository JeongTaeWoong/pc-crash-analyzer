// Spike (2026-12-04): can the collector see WHAT a not-responding window's thread is waiting for?
//   WaitChainSpike target sleep|mutex|process [sec]   - a window whose UI thread blocks in a known way (the thing to observe)
//   WaitChainSpike probe [sec]                         - every second: visible windows that Windows calls hung, and their wait chain
// Read-only: EnumWindows / IsWindowVisible / IsHungAppWindow / GetWindowThreadProcessId (user32), and the Wait Chain
// Traversal API (advapi32: OpenThreadWaitChainSession / GetThreadWaitChain / CloseThreadWaitChainSession). Nothing is sent
// to any window and no process is opened for writing.
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

if (args.Length == 0) { Console.WriteLine("usage: target sleep|mutex|process [sec] | probe [sec]"); return; }
int sec = args.Length > (args[0] == "probe" ? 1 : 2) && int.TryParse(args[^1], out var n) ? n : 20;

if (args[0] == "target")
{
    string mode = args.Length > 1 ? args[1] : "sleep";
    var form = new Form { Text = "WaitChainSpike target (" + mode + ")", Width = 420, Height = 140 };
    form.Shown += (_, _) =>
    {
        Console.WriteLine($"target pid {Environment.ProcessId} ui-thread {GetCurrentThreadId()} mode {mode}: blocking for {sec}s");
        switch (mode)
        {
            case "mutex":
            {
                var m = new Mutex(false, "WaitChainSpike-" + Environment.ProcessId);
                var held = new ManualResetEventSlim();
                new Thread(() => { m.WaitOne(); held.Set(); Console.WriteLine($"holder thread {GetCurrentThreadId()}"); Thread.Sleep(sec * 1000); m.ReleaseMutex(); }) { IsBackground = true }.Start();
                held.Wait();
                m.WaitOne();          // UI thread waits for a mutex another thread of this process owns
                m.ReleaseMutex();
                break;
            }
            case "process":
            {
                using var child = Process.Start(new ProcessStartInfo("ping.exe", $"-n {sec + 1} 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true })!;
                Console.WriteLine($"child pid {child.Id}");
                child.WaitForExit();  // UI thread waits for another process to end
                break;
            }
            case "mutex-native":
            {
                // the same, with the Win32 wait a native program makes (the CLR's own wait is a multi-object wait, which WCT does not follow)
                IntPtr m = CreateMutexW(IntPtr.Zero, false, "WaitChainSpikeN-" + Environment.ProcessId);
                var held = new ManualResetEventSlim();
                new Thread(() => { WaitForSingleObject(m, 0xFFFFFFFF); held.Set(); Console.WriteLine($"holder thread {GetCurrentThreadId()}"); Thread.Sleep(sec * 1000); ReleaseMutex(m); }) { IsBackground = true }.Start();
                held.Wait();
                WaitForSingleObject(m, 0xFFFFFFFF);
                ReleaseMutex(m);
                break;
            }
            case "process-native":
            {
                using var child = Process.Start(new ProcessStartInfo("ping.exe", $"-n {sec + 1} 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true })!;
                Console.WriteLine($"child pid {child.Id}");
                WaitForSingleObject(child.Handle, 0xFFFFFFFF);
                break;
            }
            case "sendmessage":
            {
                // waits for ANOTHER process's window to answer: that window belongs to a second target started with mode sleep
                IntPtr other = FindWindowW(null, "WaitChainSpike target (sleep)");
                Console.WriteLine($"other window {(other == IntPtr.Zero ? "not found" : "found")}");
                if (other != IntPtr.Zero) SendMessageW(other, 0 /* WM_NULL */, IntPtr.Zero, IntPtr.Zero);
                break;
            }
            default: Thread.Sleep(sec * 1000); break;
        }
        form.Close();
    };
    Application.Run(form);
    return;
}

IntPtr wct = OpenThreadWaitChainSession(0, IntPtr.Zero);   // 0 = synchronous session
if (wct == IntPtr.Zero) { Console.WriteLine($"OpenThreadWaitChainSession failed: {Marshal.GetLastWin32Error()}"); return; }
const int NodeSize = 280, MaxNodes = 16;
IntPtr buf = Marshal.AllocHGlobal(NodeSize * MaxNodes);
for (int i = 0; i < sec; i++)
{
    var hung = new List<(IntPtr Hwnd, uint Pid, uint Tid)>();
    var swEnum = Stopwatch.StartNew();
    int visible = 0;
    EnumWindows((h, _) => { if (IsWindowVisible(h)) { visible++; if (IsHungAppWindow(h)) { uint tid = GetWindowThreadProcessId(h, out uint pid); hung.Add((h, pid, tid)); } } return true; }, IntPtr.Zero);
    double enumMs = swEnum.Elapsed.TotalMilliseconds;
    foreach (var g in hung.DistinctBy(x => x.Tid))
    {
        var sw = Stopwatch.StartNew();
        string pname = "?"; try { using var p = Process.GetProcessById((int)g.Pid); pname = p.ProcessName; } catch { }
        int count = MaxNodes;
        bool ok = GetThreadWaitChain(wct, IntPtr.Zero, 0x1 | 0x4 | 0x8, g.Tid, ref count, buf, out int cycle);
        var sb = new StringBuilder($"t+{i}s hung window pid {g.Pid} ({pname}) thread {g.Tid}: ");
        if (!ok) sb.Append($"GetThreadWaitChain failed {Marshal.GetLastWin32Error()}");
        else
        {
            sb.Append($"{count} node(s){(cycle != 0 ? " CYCLE" : "")} ->");
            for (int k = 0; k < Math.Min(count, MaxNodes); k++)
            {
                IntPtr nd = buf + k * NodeSize;
                int type = Marshal.ReadInt32(nd, 0), status = Marshal.ReadInt32(nd, 4);
                if (type == 8) sb.Append($" [Thread pid {Marshal.ReadInt32(nd, 8)} tid {Marshal.ReadInt32(nd, 12)} {Status(status)} wait {Marshal.ReadInt32(nd, 16)}ms]");
                else
                {
                    string name = Marshal.PtrToStringUni(nd + 8, 128) ?? "";
                    int z = name.IndexOf('\0'); if (z >= 0) name = name[..z];
                    sb.Append($" [{Type(type)} {Status(status)}{(name.Length > 0 ? " name=" + name : "")}]");
                }
            }
        }
        Console.WriteLine(sb + $"  ({sw.Elapsed.TotalMilliseconds:0.0} ms)");
    }
    if (hung.Count == 0) Console.WriteLine($"t+{i}s no hung window ({visible} visible windows checked in {enumMs:0.00} ms)");
    Thread.Sleep(1000);
}
Marshal.FreeHGlobal(buf);
CloseThreadWaitChainSession(wct);

static string Type(int t) => t switch { 1 => "CriticalSection", 2 => "SendMessage", 3 => "Mutex", 4 => "Alpc", 5 => "Com", 6 => "ThreadWait", 7 => "ProcessWait", 8 => "Thread", 9 => "ComActivation", 10 => "Unknown", 11 => "SocketIo", 12 => "SmbIo", _ => "type" + t };
static string Status(int s) => s switch { 1 => "NoAccess", 2 => "Running", 3 => "Blocked", 4 => "PidOnly", 5 => "PidOnlyRpcss", 6 => "Owned", 7 => "NotOwned", 8 => "Abandoned", 9 => "Unknown", 10 => "Error", _ => "status" + s };

[DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
[DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
[DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr h);
[DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
[DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
[DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateMutexW(IntPtr sa, bool initialOwner, string name);
[DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
[DllImport("kernel32.dll")] static extern bool ReleaseMutex(IntPtr h);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowW(string? cls, string title);
[DllImport("user32.dll")] static extern IntPtr SendMessageW(IntPtr h, uint msg, IntPtr w, IntPtr l);
[DllImport("advapi32.dll", SetLastError = true)] static extern IntPtr OpenThreadWaitChainSession(uint flags, IntPtr callback);
[DllImport("advapi32.dll", SetLastError = true)] static extern void CloseThreadWaitChainSession(IntPtr h);
[DllImport("advapi32.dll", SetLastError = true)]
static extern bool GetThreadWaitChain(IntPtr h, IntPtr context, uint flags, uint threadId, ref int nodeCount, IntPtr nodes, out int isCycle);

delegate bool EnumWindowsProc(IntPtr h, IntPtr l);

// wct.h WAITCHAIN_NODE_INFO (280 bytes on x64), read by offset: ObjectType @0, ObjectStatus @4, then a union @8 of
//   LockObject { WCHAR ObjectName[128]; LARGE_INTEGER Timeout; BOOL Alertable; } and
//   ThreadObject { DWORD ProcessId @8, ThreadId @12, WaitTime @16, ContextSwitches @20 }.
