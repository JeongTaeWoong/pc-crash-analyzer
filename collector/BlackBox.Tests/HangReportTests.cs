using System.Text.Json;
using BlackBox.Core;
using BlackBox.Marking;
using BlackBox.Sources;
using Xunit;

namespace BlackBox.Tests;

/// <summary>
/// Windows 의 응답 없음 보고서(WER 1001 AppHangXProcB1)가 적은 '기다리던 상대' (2026-12-04).
/// 실험실 기록 5건의 메시지를 본떴다: "… P1: ChartRenderHost.exe … P5: 165888 P6: CloudNoteSync.exe P7: 1.0.0.0 …".
/// </summary>
public class HangReportTests
{
    private const string XProcMessage =
        "오류 버킷 2252562956393941318, 유형 5 이벤트 이름: AppHangXProcB1 응답: 사용할 수 없음 Cab ID: 0  문제 서명: P1: ChartRenderHost.exe P2: 1.0.0.0 " +
        "P3: 6ada0000 P4: d107 P5: 165888 P6: CloudNoteSync.exe P7: 1.0.0.0 P8:  P9:  P10:   첨부 파일:";
    private const string AloneMessage =
        "오류 버킷 , 유형 0 이벤트 이름: AppHangB1 응답: 사용할 수 없음 Cab ID: 0  문제 서명: P1: InvoiceExport.exe P2: 1.0.0.0 P3: 6ada0000 P4: 2cd5 P5: 67246336 P6:  P7:  P8:  P9:  P10:";

    [Fact]
    public void The_waited_process_is_read_from_the_property_or_from_the_message()
    {
        Assert.Equal("CloudNoteSync.exe", EventLogSource.WaitedProcess("CloudNoteSync.exe", XProcMessage, "ChartRenderHost.exe"));
        // 속성 자리가 비었거나 다른 값이면 메시지의 "P6: 이름.exe" 로 읽는다
        Assert.Equal("CloudNoteSync.exe", EventLogSource.WaitedProcess("", XProcMessage, "ChartRenderHost.exe"));
        Assert.Equal("CloudNoteSync.exe", EventLogSource.WaitedProcess("1.0.0.0", XProcMessage, "ChartRenderHost.exe"));
        Assert.Equal("CloudNoteSync.exe", EventLogSource.WaitedProcess(null, XProcMessage, "ChartRenderHost.exe"));
    }

    [Fact]
    public void Nothing_is_written_when_the_report_names_no_other_process()
    {
        Assert.Null(EventLogSource.WaitedProcess("", AloneMessage, "InvoiceExport.exe"));
        Assert.Null(EventLogSource.WaitedProcess(null, null, "InvoiceExport.exe"));
        // 자기 자신을 가리키면 '다른 프로그램을 기다렸다'가 아니다
        Assert.Null(EventLogSource.WaitedProcess("ChartRenderHost.exe", null, "chartrenderhost.exe"));
        // 경로처럼 보이는 값은 이름이 아니다 — 이름만 읽는다
        Assert.Null(EventLogSource.WaitedProcess(@"C:\Users\me\app.exe", null, "a.exe"));
    }

    [Fact]
    public void The_engine_snapshot_carries_the_waited_process_and_the_old_report_mark()
    {
        var mark = new DateTimeOffset(2026, 12, 4, 4, 18, 6, TimeSpan.FromHours(9));
        var events = new List<SignalEvent>
        {
            new(mark.AddSeconds(-70), "eventlog", Json.Serialize(new { log = "Application", id = 1001, provider = "Windows Error Reporting",
                subject = "LiveKernelEvent 0x193", werEventType = "LiveKernelEvent", staleReport = true, message = "…" })),
            new(mark.AddSeconds(-1), "eventlog", Json.Serialize(new { log = "Application", id = 1001, provider = "Windows Error Reporting",
                subject = "ChartRenderHost.exe", werEventType = "AppHangXProcB1", waitingOnProcess = "CloudNoteSync.exe", message = XProcMessage })),
            new(mark.AddSeconds(-2), "eventlog", Json.Serialize(new { log = "Application", id = 1002, provider = "Application Hang",
                subject = "ChartRenderHost.exe", message = "…" })),
        };
        var snapshot = EngineSnapshotBuilder.Build(mark, "manual", null, events, new EngineFacts(), null, null, null, new ManualMark("freeze", "ChartRenderHost.exe"));
        var list = JsonDocument.Parse(Json.Serialize(snapshot)).RootElement.GetProperty("events");

        Assert.Equal(3, list.GetArrayLength());
        Assert.True(list[0].GetProperty("stale_report").GetBoolean());
        Assert.False(list[0].TryGetProperty("waiting_on", out _));
        Assert.Equal("CloudNoteSync.exe", list[1].GetProperty("waiting_on").GetString());
        Assert.False(list[1].TryGetProperty("stale_report", out _));
        Assert.False(list[2].TryGetProperty("waiting_on", out _));   // 1002 에는 그 칸이 없다
        // 보고의 유형 이름도 행에 실린다 — 1001 만 갖는 값이다
        Assert.Equal("LiveKernelEvent", list[0].GetProperty("wer_event_type").GetString());
        Assert.Equal("AppHangXProcB1", list[1].GetProperty("wer_event_type").GetString());
        Assert.False(list[2].TryGetProperty("wer_event_type", out _));
    }

    [Fact]
    public void A_merged_hang_report_keeps_the_waited_process()
    {
        var cls = TriggerClassifier.Classify("Application", 1002, "Application Hang", null);
        var first = new EventLogTrigger(DateTimeOffset.Now, "Application", 1002, "Application Hang", null, "test", "ChartRenderHost.exe", 4242, null, "hang-1002",
            null, null, null, null, cls);
        var report = new EventLogTrigger(DateTimeOffset.Now, "Application", 1001, "Windows Error Reporting", null, XProcMessage, "ChartRenderHost.exe", null, null, "hang-1001",
            "AppHangXProcB1", null, null, null, TriggerClassifier.Classify("Application", 1001, "Windows Error Reporting", "AppHangXProcB1"), null, "CloudNoteSync.exe");
        var snapshot = EngineSnapshotBuilder.Build(DateTimeOffset.Now, first.Kind, first, new List<SignalEvent>(), new EngineFacts(),
            null, null, null, null, new List<EventLogTrigger> { report });
        var merged = JsonDocument.Parse(Json.Serialize(snapshot)).RootElement.GetProperty("merged_triggers");
        Assert.Equal("CloudNoteSync.exe", merged[0].GetProperty("waiting_on").GetString());
    }
}
