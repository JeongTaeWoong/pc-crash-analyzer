using System.Runtime.InteropServices;
using System.Text;

namespace BlackBox.Marking;

/// <summary>
/// "fltmc filters" 출력 읽기 (2026-12-03 분리). 읽기만 한다.
///
/// 고친 문제: 한글 Windows 에서 fltmc 는 제목 줄("필터 이름 ...")과 오류 글을 CP949 바이트로 쓴다
/// (12/3 실제 바이트 확인: Windows 10 19045 게스트의 제목 줄 C7 CA C5 CD = "필터", Windows 11 26300 호스트의 오류 글도 CP949.
/// 콘솔 코드 페이지가 65001 이어도 같았다). 수집기는 시작할 때 콘솔 출력을 UTF-8 로 바꾸므로 그 바이트를 UTF-8 로 읽어
/// 제목 줄이 "����" 가 되고, "필터"로 시작하는 줄을 거르던 검사에 걸리지 않아 **제목 줄이 필터 드라이버 하나로 기록됐다**.
/// 엔진은 그 이름을 모르는 커널 필터로 보고 원인 후보 2순위와 첫 점검 단계에 올렸다(깨끗한 Windows 10, Godot 크래시 기록).
///
/// 지금: (1) 바이트를 직접 받아 UTF-8 로 읽을 수 있으면 UTF-8, 아니면 시스템 OEM 코드 페이지로 읽는다.
///       (2) 제목은 언어가 아니라 **모양**으로 건너뛴다 — 구분선(-----) 다음 줄부터가 필터다.
///       (3) 구분선이 없는 출력이면 예전 방식(제목·구분선 줄 제외)으로 읽되 ASCII 가 아닌 첫 낱말은 버린다.
/// 미확인: 한국어·영어가 아닌 Windows 의 출력 모양. 구분선이 있으면 같은 방식으로 읽힌다.
/// </summary>
public static class FltmcOutput
{
    [DllImport("kernel32.dll")]
    private static extern uint GetOEMCP();

    /// <summary>fltmc 가 쓴 바이트를 글로. 엄격한 UTF-8 로 읽히면 UTF-8, 아니면 OEM 코드 페이지(실패하면 UTF-8 대체 문자).</summary>
    public static string Decode(byte[] bytes)
    {
        if (bytes.Length == 0) return "";
        try { return new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException) { }
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding((int)GetOEMCP()).GetString(bytes);
        }
        catch { return Encoding.UTF8.GetString(bytes); }
    }

    /// <summary>출력에서 필터 이름만. 순서는 fltmc 가 준 그대로.</summary>
    public static List<string> ParseFilterNames(string stdout)
    {
        var lines = stdout.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        int sep = lines.FindIndex(l => l.StartsWith("---"));
        IEnumerable<string> rows = sep >= 0
            ? lines.Skip(sep + 1).Where(l => !l.StartsWith("-"))
            : lines.Where(l => !l.StartsWith("-") && !l.StartsWith("필터") && !l.StartsWith("Filter"));
        var names = new List<string>();
        foreach (var row in rows)
        {
            string first = row.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
            if (first.Contains('�')) continue;                       // 잘못 읽힌 글은 이름이 아니다
            if (sep < 0 && first.Any(c => c > 0x7F)) continue;           // 구분선 없는 출력: 번역된 제목 줄일 수 있다
            names.Add(first);
        }
        return names;
    }
}
