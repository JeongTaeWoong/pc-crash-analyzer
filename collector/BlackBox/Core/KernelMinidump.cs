using System.Text;

namespace BlackBox.Core;

/// <summary>
/// 블루스크린의 작은 메모리 덤프(C:\Windows\Minidump\*.dmp, "PAGEDU64" · 덤프 종류 4)에서 블루스크린 코드 · 인자와 원인 드라이버를 읽는다.
/// 읽기만 한다. 2026-12-09 (정태웅: "10번 드라이버 이름 탐색 방안 모색").
///
/// 구조의 출처와 확인 정도:
///  - 머리(0x2000 바이트): 공개된 파서 kdmp-parser(0vercl0k)의 Header64 정의 — BugCheckCode @0x38, 인자 4개(u64) @0x40, DumpType @0xF98.
///  - 머리 뒤(0x2000)의 분류 덤프(triage) 머리 · 드라이버 목록 · 문자열 풀: Microsoft 가 공개하지 않았다(**미확인 구조**). ULONG 18개
///    (…, DriverListOffset @+0x30, DriverCount @+0x34, StringPoolOffset @+0x38, …)와 드라이버 항목 0x90 바이트(이름 오프셋 ULONG, 맞춤,
///    LDR_DATA_TABLE_ENTRY64 — DllBase @+0x38, SizeOfImage @+0x48), 문자열 = ULONG 글자 수 + UTF-16 으로 읽고,
///    실험실 가상 PC(Windows 11 26300)의 NotMyFault 블루스크린 덤프 하나에서 값이 맞는 것을 확인했다(드라이버 170개 · 이름 · 주소 범위).
///    그래서 읽은 값이 말이 되지 않으면(드라이버 수 · 이름 · 주소) 아무것도 지어내지 않고 원인을 '모름'으로 둔다.
///  - 원인 드라이버: 블루스크린 코드마다 '문제를 일으킨 명령의 주소'가 담긴 인자(Microsoft Learn 의 Bug Check Code Reference)를 골라
///    그 주소를 품은 드라이버를 찾는다 — 0xD1 · 0x0A 인자 4, 0x50 인자 3, 0x3B · 0x7E · 0x1E · 0x1000007E · 0x1000008E 인자 2.
/// </summary>
public static class KernelMinidump
{
    public sealed record Driver(string Name, ulong Base, uint Size);
    public sealed record Result(string Status, uint BugCheck, ulong[] Params, int DriverCount, string? Culprit, string? Why);

    /// <summary>파일 하나를 읽는다. 예외를 던지지 않는다 — 읽지 못하면 Status 가 "unavailable".</summary>
    public static Result Read(string path)
    {
        try { return Parse(File.ReadAllBytes(path)); }
        catch (Exception ex) { return new Result("unavailable", 0, Array.Empty<ulong>(), 0, null, $"{ex.GetType().Name}: {ex.Message}"); }
    }

    public static Result Parse(byte[] b)
    {
        static Result No(string why) => new("unavailable", 0, Array.Empty<ulong>(), 0, null, why);
        if (b.Length < 0x2080) return No("파일이 너무 작음");
        if (Encoding.ASCII.GetString(b, 0, 8) != "PAGEDU64") return No("64비트 커널 덤프가 아님");
        uint code = U32(b, 0x38);
        var p = new ulong[4];
        for (int i = 0; i < 4; i++) p[i] = U64(b, 0x40 + 8 * i);
        if (U32(b, 0xF98) != 4) return new Result("ok", code, p, 0, null, "작은 메모리 덤프(종류 4)가 아니라 드라이버 목록을 읽지 않음");

        const int t = 0x2000;
        uint listOff = U32(b, t + 0x30), count = U32(b, t + 0x34);
        const int entry = 0x90;
        if (count == 0 || count > 4096 || listOff < t || (long)listOff + (long)count * entry > b.Length)
            return new Result("ok", code, p, 0, null, "드라이버 목록의 위치가 맞지 않음(구조가 다른 판일 수 있음)");
        var drivers = new List<Driver>();
        for (int i = 0; i < count; i++)
        {
            int e = (int)listOff + i * entry;
            string? name = DumpString(b, U32(b, e));
            ulong dllBase = U64(b, e + 8 + 0x30);
            uint size = U32(b, e + 8 + 0x40);
            if (name is null || dllBase == 0 || size == 0) return new Result("ok", code, p, 0, null, $"드라이버 항목 {i} 을(를) 읽지 못함(구조가 다른 판일 수 있음)");
            drivers.Add(new Driver(name, dllBase, size));
        }
        ulong? addr = AddressParam(code, p);
        if (addr is null) return new Result("ok", code, p, drivers.Count, null, "이 블루스크린 코드는 문제를 일으킨 명령의 주소를 인자에 담지 않음");
        var hit = drivers.FirstOrDefault(d => addr.Value >= d.Base && addr.Value < d.Base + d.Size);
        return hit is null
            ? new Result("ok", code, p, drivers.Count, null, $"주소 0x{addr.Value:X} 를 품은 드라이버가 목록에 없음")
            : new Result("ok", code, p, drivers.Count, ShortName(hit.Name), $"인자의 주소 0x{addr.Value:X} 가 {ShortName(hit.Name)} 안");
    }

    /// <summary>블루스크린 코드마다 '문제를 일으킨 명령의 주소'가 들어 있는 인자(Microsoft Learn Bug Check Code Reference).</summary>
    public static ulong? AddressParam(uint code, ulong[] p) => code switch
    {
        0xD1 or 0x0A => p[3],                                  // IRQL_NOT_LESS_OR_EQUAL 계열: 인자 4 = 메모리를 참조한 명령의 주소
        0x50 => p[2],                                          // PAGE_FAULT_IN_NONPAGED_AREA: 인자 3 = 메모리를 참조한 명령의 주소
        0x3B or 0x7E or 0x1E or 0x1000007E or 0x1000008E => p[1], // 예외가 난 명령의 주소
        _ => null,
    };

    /// <summary>"\SystemRoot\system32\drivers\myfault.sys" → "myfault.sys"</summary>
    public static string ShortName(string path)
    {
        int i = path.LastIndexOfAny(new[] { '\\', '/' });
        return i >= 0 ? path[(i + 1)..] : path;
    }

    private static string? DumpString(byte[] b, uint off)
    {
        if (off == 0 || off + 4 > b.Length) return null;
        uint n = U32(b, (int)off);
        if (n == 0 || n > 512 || off + 4 + n * 2 > b.Length) return null;
        string s = Encoding.Unicode.GetString(b, (int)off + 4, (int)n * 2);
        return s.Any(c => char.IsControl(c)) ? null : s;
    }

    private static uint U32(byte[] b, int o) => BitConverter.ToUInt32(b, o);
    private static ulong U64(byte[] b, int o) => BitConverter.ToUInt64(b, o);
}
