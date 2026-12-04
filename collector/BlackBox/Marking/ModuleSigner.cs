using System.Security.Cryptography.X509Certificates;

namespace BlackBox.Marking;

/// <summary>
/// 실행 파일·DLL 에 박힌(embedded) Authenticode 서명의 서명자 이름 (2026-12-03 낮). 읽기만 한다.
///
/// 왜: 대상 프로세스에 로드된 모듈이 "그 프로그램의 자기 부품인가, 끼어든 다른 것인가"를 엔진은 제조사(버전 정보의 CompanyName)로
/// 가른다. 그런데 버전 정보가 아예 없는 DLL 이 있다 — Edge 폴더의 ffmpeg.dll 이 그렇다. 12/3 웹 사례에서 엔진은 그 DLL 을
/// 남의 것으로 보고 2순위 후보·첫 점검("의심 프로그램 종료 → ffmpeg.dll")에 올렸다. 서명자 이름은 그런 파일에도 있다.
///   스파이크(12/3, 호스트 Windows 11 26300, Edge 158.0.4370.45 · Chrome 158):
///     msedge.exe  CompanyName "Microsoft Corporation"  서명자 "Microsoft Corporation"
///     ffmpeg.dll  CompanyName 없음 · FileVersion 없음   서명자 "Microsoft Corporation"
///     chrome.exe / chrome_elf.dll / optimization_guide_internal.dll  서명자 "Google LLC"
///     파일 하나에 4~40 ms.
///
/// 하지 않는 것:
///   - 서명이 유효한지 **검증하지 않는다**. 인증서의 이름만 읽는다. 진단용 단서이지 신뢰 판정이 아니다 — 수집기는 적기만 한다.
///   - 카탈로그 서명뿐인 파일(Windows 에 들어 있는 대부분의 파일)과 서명 없는 파일은 이름이 없다(null). 오류가 아니다.
/// 미확인: 서명이 둘 이상(이중 서명)인 파일에서 어느 서명자가 읽히는지.
/// </summary>
public static class ModuleSigner
{
    /// <summary>박힌 서명의 서명자 이름(인증서 주체의 CN). 없거나 읽지 못하면 null — 예외를 내지 않는다.</summary>
    public static string? TryRead(string path)
    {
        try
        {
            using var cert = X509Certificate.CreateFromSignedFile(path);
            using var cert2 = new X509Certificate2(cert);
            string name = cert2.GetNameInfo(X509NameType.SimpleName, false);
            return string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        }
        catch
        {
            return null;   // 서명 없음 · 카탈로그 서명뿐 · 파일 없음 · 접근 불가
        }
    }
}
