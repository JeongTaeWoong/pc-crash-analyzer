using System.Text;
using BlackBox.Core;
using Xunit;

namespace BlackBox.Tests;

// 2026-12-09: 블루스크린 미니덤프에서 원인 드라이버 읽기. 실제 덤프는 저장소에 넣지 않으므로(*.dmp) 같은 배치의 바이트를 만들어 시험한다.
public class KernelMinidumpTests
{
    private static byte[] Dump(uint code, ulong[] p, uint dumpType, (string Name, ulong Base, uint Size)[] drivers)
    {
        var b = new byte[0x8000];
        Encoding.ASCII.GetBytes("PAGEDU64").CopyTo(b, 0);
        BitConverter.GetBytes(code).CopyTo(b, 0x38);
        for (int i = 0; i < 4; i++) BitConverter.GetBytes(p[i]).CopyTo(b, 0x40 + 8 * i);
        BitConverter.GetBytes(dumpType).CopyTo(b, 0xF98);
        const int list = 0x2100, pool = 0x6000;
        BitConverter.GetBytes((uint)list).CopyTo(b, 0x2000 + 0x30);
        BitConverter.GetBytes((uint)drivers.Length).CopyTo(b, 0x2000 + 0x34);
        int at = pool;
        for (int i = 0; i < drivers.Length; i++)
        {
            int e = list + i * 0x90;
            BitConverter.GetBytes((uint)at).CopyTo(b, e);
            BitConverter.GetBytes(drivers[i].Base).CopyTo(b, e + 8 + 0x30);
            BitConverter.GetBytes(drivers[i].Size).CopyTo(b, e + 8 + 0x40);
            BitConverter.GetBytes((uint)drivers[i].Name.Length).CopyTo(b, at);
            Encoding.Unicode.GetBytes(drivers[i].Name).CopyTo(b, at + 4);
            at += 4 + drivers[i].Name.Length * 2 + 2;
        }
        return b;
    }

    private static readonly (string, ulong, uint)[] Drivers =
    {
        (@"\SystemRoot\system32\ntoskrnl.exe", 0xFFFFF804E8C00000, 0x1450000),
        (@"\??\C:\WINDOWS\System32\drivers\myfault.sys", 0xFFFFF8047F5D0000, 0xB000),
    };

    [Fact]
    public void The_address_in_the_bugcheck_parameter_names_the_driver()
    {
        // 실험실 가상 PC 의 NotMyFault 덤프와 같은 값(0xD1, 인자 4 = 메모리를 참조한 명령의 주소)
        var r = KernelMinidump.Parse(Dump(0xD1, new ulong[] { 0xFFFFC30033712050, 2, 0, 0xFFFFF8047F5D1E35 }, 4, Drivers));
        Assert.Equal("ok", r.Status);
        Assert.Equal(0xD1u, r.BugCheck);
        Assert.Equal(2, r.DriverCount);
        Assert.Equal("myfault.sys", r.Culprit);
    }

    [Fact]
    public void Codes_without_an_address_parameter_or_odd_files_name_nothing()
    {
        // 0x124(하드웨어)는 주소 인자가 없다 — 코드만 읽고 원인 드라이버는 비운다
        var hw = KernelMinidump.Parse(Dump(0x124, new ulong[] { 0, 0xFFFFF8047F5D1E35, 0, 0 }, 4, Drivers));
        Assert.Equal("ok", hw.Status);
        Assert.Null(hw.Culprit);
        // 큰 덤프(종류 1)는 드라이버 목록을 읽지 않는다
        Assert.Null(KernelMinidump.Parse(Dump(0xD1, new ulong[] { 0, 2, 0, 0xFFFFF8047F5D1E35 }, 1, Drivers)).Culprit);
        // 주소를 품은 드라이버가 없으면 지어내지 않는다
        Assert.Null(KernelMinidump.Parse(Dump(0xD1, new ulong[] { 0, 2, 0, 0x1234 }, 4, Drivers)).Culprit);
        // 커널 덤프가 아닌 파일
        Assert.Equal("unavailable", KernelMinidump.Parse(new byte[0x3000]).Status);
        // 드라이버 목록의 위치가 파일 밖이면(다른 판의 구조) 모름
        var bad = Dump(0xD1, new ulong[] { 0, 2, 0, 0xFFFFF8047F5D1E35 }, 4, Drivers);
        BitConverter.GetBytes(0xFFFFFFF0u).CopyTo(bad, 0x2000 + 0x30);
        Assert.Null(KernelMinidump.Parse(bad).Culprit);
    }

    [Fact]
    public void A_missing_folder_is_written_down_not_thrown()
    {
        var snap = new Dictionary<string, object?>();
        BlackBox.Marking.EngineSnapshotBuilder.AddKernelMinidumps(snap, DateTimeOffset.Now, Path.Combine(Path.GetTempPath(), "no-such-minidump-" + Guid.NewGuid().ToString("N")));
        Assert.True(snap.ContainsKey("minidump_status"));
        Assert.False(snap.ContainsKey("minidumps"));
    }
}
