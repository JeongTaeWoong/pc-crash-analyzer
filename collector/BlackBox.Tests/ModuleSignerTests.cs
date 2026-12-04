using BlackBox.Marking;
using Xunit;

namespace BlackBox.Tests;

/// <summary>
/// 서명자 이름 읽기 (2026-12-03 낮). 어느 PC 에서나 같은 결과가 나오는 것만 시험한다:
/// 읽을 수 없으면 예외 없이 null. 실제 값(Edge 의 ffmpeg.dll → "Microsoft Corporation")은 스파이크와 게스트 기록으로 확인했다
/// (collector/NOTES.md 12/3 낮).
/// </summary>
public class ModuleSignerTests
{
    [Fact]
    public void MissingFile_ReturnsNull()
    {
        Assert.Null(ModuleSigner.TryRead(Path.Combine(Path.GetTempPath(), "pca-no-such-file-" + Guid.NewGuid().ToString("N") + ".dll")));
    }

    [Fact]
    public void UnsignedFile_ReturnsNull()
    {
        string path = Path.Combine(Path.GetTempPath(), "pca-unsigned-" + Guid.NewGuid().ToString("N") + ".dll");
        File.WriteAllText(path, "not a signed file");
        try { Assert.Null(ModuleSigner.TryRead(path)); }
        finally { File.Delete(path); }
    }

    [Fact]
    public void EmptyPath_ReturnsNull()
    {
        Assert.Null(ModuleSigner.TryRead(""));
    }

    [Fact]
    public void SignedFile_IfAny_GivesAPlainName()
    {
        // 이 시험을 돌리는 dotnet.exe 는 서명된 파일이다. 서명자 이름이 무엇인지는 고정하지 않는다 — 읽혔다면 "CN=" 같은
        // 꼬리표 없이 이름만 와야 한다. 읽히지 않는 환경이면 null 이고 그것도 통과다.
        string? host = Environment.ProcessPath;
        if (host is null) return;
        string? name = ModuleSigner.TryRead(host);
        if (name is null) return;
        Assert.DoesNotContain("CN=", name);
        Assert.Equal(name.Trim(), name);
        Assert.NotEqual("", name);
    }
}
