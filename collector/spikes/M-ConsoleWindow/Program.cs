// 스파이크 M — 콘솔 없는 창 프로그램이 콘솔 프로그램(fltmc.exe)을 띄울 때
// (1) 콘솔 창이 새로 생기는가 (2) 그 창이 전경을 가져가는가 (3) CreateNoWindow = true 면 사라지는가.
// 배경: 11/20 참여자 제보 — 참여자판 설치 뒤 전체 화면 게임이 알트탭한 것처럼 바탕화면으로 나간다.
//
// 읽기 전용: 창 목록과 전경 창을 읽기만 한다. 창 제목은 읽지 않고, 콘솔 계열이 아닌 창·프로그램 이름은 적지 않는다.
// 이 프로그램에는 콘솔이 없으므로 결과는 파일로 남긴다(기본: exe 옆 result.txt, 첫 인자로 경로 지정).
//
// 주의: 가설이 맞으면 실행 중 전경 창이 네 번쯤 바뀐다. 전체 화면 게임이 떠 있을 때는 돌리지 않는다.
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

var consoleClasses = new HashSet<string>(StringComparer.Ordinal)
{
    "ConsoleWindowClass",             // 기존 콘솔 호스트(conhost)
    "CASCADIA_HOSTING_WINDOW_CLASS",  // Windows 터미널(기본 터미널로 넘겨받은 경우)
    "PseudoConsoleWindow",
};

var log = new StringBuilder();

// 보기만 하는 방식: --watch <초> [결과 파일] — 아무것도 띄우지 않고, 그동안 새로 보인 콘솔 창과 콘솔 창이 전경이 된 횟수만 센다.
// 참여자판을 실제로 켜 두고 기록 단추를 눌러 볼 때 옆에서 돌린다(0.9.1 확인용, 11/27).
if (args.Length >= 2 && args[0] == "--watch" && int.TryParse(args[1], out int watchSec))
{
    string watchOut = args.Length > 2 ? args[2] : Path.Combine(AppContext.BaseDirectory, "watch.txt");
    var known = VisibleTopLevel();
    var seen = new List<string>();
    int consoleForeground = 0, appWindows = 0;
    // fltmc 가 실제로 돌았는지도 함께 센다 — "콘솔 창 0개"가 "기록이 없었다"와 구별되게. 부모가 참여자판인 것을 따로 센다.
    var fltmcRuns = new Dictionary<uint, string>();
    IntPtr last = GetForegroundWindow();
    var t = Stopwatch.StartNew();
    // Sleep 의 기본 단위는 약 15ms 라서 17ms 만에 끝나는 fltmc 를 놓친다(11/27 첫 감시가 그랬을 수 있다) — 이 프로그램이 도는 동안만 1ms 로.
    timeBeginPeriod(1);
    int loops = 0;
    while (t.Elapsed.TotalSeconds < watchSec)
    {
        loops++;
        var blackBox = new HashSet<uint>();
        var fltmc = new List<(uint Pid, uint Parent)>();
        SnapshotProcesses(blackBox, fltmc);
        foreach (var (pid, parent) in fltmc)
            if (!fltmcRuns.ContainsKey(pid)) fltmcRuns[pid] = $"{(blackBox.Contains(parent) ? "byBlackBox" : "other")}@{t.Elapsed.TotalSeconds:0.00}s";
        foreach (var h in VisibleTopLevel())
        {
            if (!known.Add(h)) continue;
            string cls = ClassOf(h);
            if (consoleClasses.Contains(cls)) seen.Add($"{cls}@{t.Elapsed.TotalSeconds:0.00}s");
            GetWindowThreadProcessId(h, out uint owner);
            if (blackBox.Contains(owner)) appWindows++; // 질문 창·알림 등 참여자판이 띄운 창
        }
        var fg = GetForegroundWindow();
        if (fg != last)
        {
            if (fg != IntPtr.Zero && consoleClasses.Contains(ClassOf(fg))) consoleForeground++;
            last = fg;
        }
        Thread.Sleep(3); // CPU 를 한 코어 다 쓰지 않게 쉰다
    }
    timeEndPeriod(1);
    File.WriteAllText(watchOut,
        $"at={DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss} watchedSec={watchSec} loopMs={t.Elapsed.TotalMilliseconds / Math.Max(1, loops):0.0} fltmcRuns={fltmcRuns.Count}({string.Join(",", fltmcRuns.Values)}) " +
        $"newConsoleWindows={seen.Count}({string.Join(",", seen)}) consoleBecameForeground={consoleForeground} blackBoxWindowsSeen={appWindows}\n",
        Encoding.UTF8);
    return 0;
}

string outPath = args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "result.txt");
log.AppendLine($"at={DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss} os={Environment.OSVersion.VersionString} thisProcessHasConsole={GetConsoleWindow() != IntPtr.Zero}");

var cases = new (string Label, string Exe, string Arguments)[]
{
    ("fltmc", "fltmc.exe", "filters"),         // 수집기가 실제로 부르는 것(수십 ms 로 끝난다)
    ("ping-1s", "PING.EXE", "-n 2 127.0.0.1"), // 같은 방식으로 1초쯤 살아 있는 것 — 짧아서 못 본 것인지 가리기 위해
};
foreach (var c in cases)
    foreach (bool noWindow in new[] { false, true })
    {
        try { Run(c.Label, c.Exe, c.Arguments, noWindow); }
        catch (Exception ex) { log.AppendLine($"[{c.Label}] CreateNoWindow={noWindow} status=unavailable reason={ex.GetType().Name}: {ex.Message}"); }
        Thread.Sleep(1500);
    }

File.WriteAllText(outPath, log.ToString(), Encoding.UTF8);
return 0;

void Run(string label, string exe, string arguments, bool noWindow)
{
    var before = VisibleTopLevel();
    var fgBefore = GetForegroundWindow();
    var lastFg = fgBefore;
    var consoleWindows = new Dictionary<IntPtr, string>();
    int otherNewWindows = 0;
    var seenOther = new HashSet<IntPtr>();
    var fgChanges = new List<string>();
    bool consoleTookForeground = false;

    // StateSnapshotter.CaptureFilterDrivers 와 같은 설정 — CreateNoWindow 만 바꿔 본다
    var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, exe), arguments)
    { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = noWindow };

    var sw = Stopwatch.StartNew();
    using var p = Process.Start(psi)!;
    var stdout = p.StandardOutput.ReadToEndAsync();
    var stderr = p.StandardError.ReadToEndAsync();

    // 자식이 끝나고 300ms 뒤까지 쉬지 않고 본다(창이 수십 ms 만 떠 있을 수 있다)
    long exitAt = -1;
    while (sw.ElapsedMilliseconds < 15000)
    {
        foreach (var h in VisibleTopLevel())
        {
            if (before.Contains(h) || consoleWindows.ContainsKey(h) || seenOther.Contains(h)) continue;
            string cls = ClassOf(h);
            if (consoleClasses.Contains(cls)) consoleWindows[h] = $"{cls}@{sw.ElapsedMilliseconds}ms";
            else { seenOther.Add(h); otherNewWindows++; }
        }
        var fg = GetForegroundWindow();
        if (fg != lastFg)
        {
            bool isConsole = fg != IntPtr.Zero && (consoleWindows.ContainsKey(fg) || consoleClasses.Contains(ClassOf(fg)));
            if (isConsole) consoleTookForeground = true;
            fgChanges.Add($"{sw.ElapsedMilliseconds}ms:{(isConsole ? "console" : fg == fgBefore ? "back-to-first" : fg == IntPtr.Zero ? "none" : "other")}");
            lastFg = fg;
        }
        if (exitAt < 0 && p.HasExited) exitAt = sw.ElapsedMilliseconds;
        if (exitAt >= 0 && sw.ElapsedMilliseconds - exitAt > 300) break;
    }

    int outChars = stdout.Wait(3000) ? stdout.Result.Length : -1;
    int errChars = stderr.Wait(3000) ? stderr.Result.Length : -1;
    log.AppendLine(
        $"[{label}] CreateNoWindow={noWindow} exit={(p.HasExited ? p.ExitCode : -999)} ranMs={exitAt} stdoutChars={outChars} stderrChars={errChars} " +
        $"newConsoleWindows={consoleWindows.Count}({string.Join(",", consoleWindows.Values)}) otherNewWindows={otherNewWindows} " +
        $"consoleTookForeground={consoleTookForeground} foregroundBackAtEnd={GetForegroundWindow() == fgBefore} " +
        $"foregroundChanges=[{string.Join(" ", fgChanges)}]");
}

static HashSet<IntPtr> VisibleTopLevel()
{
    var set = new HashSet<IntPtr>();
    EnumWindows((h, _) => { if (IsWindowVisible(h)) set.Add(h); return true; }, IntPtr.Zero);
    return set;
}

static string ClassOf(IntPtr h)
{
    var sb = new StringBuilder(256);
    return GetClassName(h, sb, sb.Capacity) > 0 ? sb.ToString() : "";
}

[DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
[DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
[DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
[DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);
[DllImport("kernel32.dll")] static extern IntPtr GetConsoleWindow();
[DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

/// 프로세스 목록 한 번(Toolhelp32 — 이름·PID·부모 PID 만 읽는다): 참여자판의 PID 들과 지금 떠 있는 fltmc.exe.
static void SnapshotProcesses(HashSet<uint> blackBox, List<(uint Pid, uint Parent)> fltmc)
{
    IntPtr snap = CreateToolhelp32Snapshot(0x00000002 /* TH32CS_SNAPPROCESS */, 0);
    if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return;
    try
    {
        var e = new ProcessEntry32 { dwSize = (uint)Marshal.SizeOf<ProcessEntry32>() };
        if (!Process32FirstW(snap, ref e)) return;
        do
        {
            if (string.Equals(e.szExeFile, "PcBlackBox.exe", StringComparison.OrdinalIgnoreCase)) blackBox.Add(e.th32ProcessID);
            else if (string.Equals(e.szExeFile, "fltmc.exe", StringComparison.OrdinalIgnoreCase)) fltmc.Add((e.th32ProcessID, e.th32ParentProcessID));
        } while (Process32NextW(snap, ref e));
    }
    finally { CloseHandle(snap); }
}

[DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);
[DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(IntPtr hSnapshot, ref ProcessEntry32 lppe);
[DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32NextW(IntPtr hSnapshot, ref ProcessEntry32 lppe);
[DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr hObject);
[DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint uPeriod);
[DllImport("winmm.dll")] static extern uint timeEndPeriod(uint uPeriod);

delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
struct ProcessEntry32
{
    public uint dwSize, cntUsage, th32ProcessID;
    public IntPtr th32DefaultHeapID;
    public uint th32ModuleID, cntThreads, th32ParentProcessID;
    public int pcPriClassBase;
    public uint dwFlags;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
}
