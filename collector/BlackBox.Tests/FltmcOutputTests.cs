using System.Text;
using BlackBox.Marking;
using Xunit;

namespace BlackBox.Tests;

/// <summary>
/// "fltmc filters" 출력 읽기. 첫 자료는 2026-12-03 Windows 10 Enterprise 22H2(19045, 한글) 게스트에서 받은 실제 바이트다
/// (제목 줄이 CP949 — UTF-8 로는 읽히지 않는다).
/// </summary>
public class FltmcOutputTests
{
    private const string Win10KoreanBase64 =
        "DQrHysXNIMDMuKcgICAgICAgICAgICAgICAgICAgICAgILn4yKMgwM69usXPvbogICCw7bW1ICAgICAgICAgIMfBt7nA0w0KLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tLS0tICAtLS0tLS0tLS0tLS0tLSAgLS0tLS0tLS0tLS0tICAtLS0tLS0tDQpiaW5kZmx0ICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgMSAgICAgICA0MDk4MDAgICAgICAgICAwDQpXZEZpbHRlciAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgMyAgICAgICAzMjgwMTAgICAgICAgICAwDQpzdG9ycW9zZmx0ICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgMCAgICAgICAyNDQwMDAgICAgICAgICAwDQp3Y2lmcyAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgMCAgICAgICAxODk5MDAgICAgICAgICAwDQpDbGRGbHQgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgMCAgICAgICAxODA0NTEgICAgICAgICAwDQpGaWxlQ3J5cHQgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgMCAgICAgICAxNDExMDAgICAgICAgICAwDQpsdWFmdiAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgMSAgICAgICAxMzUwMDAgICAgICAgICAwDQpucHN2Y3RyaWcgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgMSAgICAgICAgNDYwMDAgICAgICAgICAwDQpXb2YgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgMSAgICAgICAgNDA3MDAgICAgICAgICAwDQpGaWxlSW5mbyAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgMyAgICAgICAgNDA1MDAgICAgICAgICAwDQo=";

    private static readonly string[] Win10Filters =
        { "bindflt", "WdFilter", "storqosflt", "wcifs", "CldFlt", "FileCrypt", "luafv", "npsvctrig", "Wof", "FileInfo" };

    [Fact]
    public void KoreanHeaderReadAsUtf8_IsNotAFilter()
    {
        // 고치기 전의 읽기: CP949 바이트를 UTF-8 로. 제목 줄이 "����" 로 시작한다.
        string wrong = Encoding.UTF8.GetString(Convert.FromBase64String(Win10KoreanBase64));
        Assert.Contains('�', wrong);
        Assert.Equal(Win10Filters, FltmcOutput.ParseFilterNames(wrong));
    }

    [Fact]
    public void KoreanHeaderDecoded_IsNotAFilter()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        string text = Encoding.GetEncoding(949).GetString(Convert.FromBase64String(Win10KoreanBase64));
        Assert.StartsWith("필터", text.TrimStart());
        Assert.Equal(Win10Filters, FltmcOutput.ParseFilterNames(text));
    }

    [Fact]
    public void EnglishOutput_GivesTheSameNames()
    {
        string text = "\r\nFilter Name                     Num Instances    Altitude    Frame\r\n" +
                      "------------------------------  -------------  ------------  -----\r\n" +
                      "bindflt                                 1       409800         0\r\n" +
                      "UCPD                                    5       385250.5       0\r\n" +
                      "WdFilter                                5       328010         0\r\n";
        Assert.Equal(new[] { "bindflt", "UCPD", "WdFilter" }, FltmcOutput.ParseFilterNames(text));
    }

    [Fact]
    public void NoSeparatorLine_FallsBackAndDropsTranslatedHeader()
    {
        string text = "필터 이름   번호 인스턴스\r\nbindflt   1\r\nWdFilter  3\r\n";
        Assert.Equal(new[] { "bindflt", "WdFilter" }, FltmcOutput.ParseFilterNames(text));
        Assert.Equal(new[] { "bindflt" }, FltmcOutput.ParseFilterNames("Filter Name  Num\r\nbindflt 1\r\n"));
    }

    [Fact]
    public void EmptyOutput_GivesNoNames()
    {
        Assert.Empty(FltmcOutput.ParseFilterNames(""));
        Assert.Empty(FltmcOutput.ParseFilterNames("\r\n\r\n"));
        Assert.Equal("", FltmcOutput.Decode(Array.Empty<byte>()));
    }

    [Fact]
    public void Decode_ReadsUtf8AsUtf8_AndOtherBytesWithoutThrowing()
    {
        Assert.Equal("필터 abc", FltmcOutput.Decode(Encoding.UTF8.GetBytes("필터 abc")));
        // CP949 바이트: 이 PC 의 OEM 코드 페이지가 949 이면 한글로, 아니면 다른 글자로 읽히지만 필터 이름(ASCII)은 그대로다.
        string text = FltmcOutput.Decode(Convert.FromBase64String(Win10KoreanBase64));
        Assert.Equal(Win10Filters, FltmcOutput.ParseFilterNames(text));
    }
}
