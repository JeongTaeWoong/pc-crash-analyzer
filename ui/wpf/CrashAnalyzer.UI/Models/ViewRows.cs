using System.Windows;
using System.Windows.Media;

namespace CrashAnalyzer.UI.Models;

// 시안 2-4 화면의 목록 한 줄씩 (2026-11-02). 값은 엔진 응답을 옮겨 담기만 한다.

/// <summary>원인 후보 순위 한 줄 (막대). Index = -1 이면 '기타 n개'.</summary>
public sealed class RankRow
{
    public int Index { get; init; }
    public string Name { get; init; } = "";
    public double Probability { get; init; }
    public bool IsFirst { get; init; }
    public bool IsSelected { get; init; }
    public string Tip { get; init; } = "";          // 근거 (마우스를 올리면 보임, 2026-11-02)
    public bool IsWeak { get; init; }               // 엔진이 약한 진단이라고 한 기록 (2026-12-10) — 1순위를 '가장 의심'이라고 하지 않는다

    public Brush RowBg => IsSelected ? Ui.AccentSoft : Brushes.Transparent;
    public FontWeight Weight => IsFirst ? FontWeights.SemiBold : FontWeights.Normal;
    public Brush NameFg => Index < 0 ? Ui.DimFg : Ui.StrongFg;
    public Brush PctFg => IsFirst ? Ui.Accent : Ui.StrongFg;
    public Brush BarFill => IsFirst ? Ui.Accent : (Index < 0 ? Ui.Hex("#B9CBC1") : Ui.Accent2);
    // 2026-11-17 추가: 숫자 옆에 순위로 말한 의심 정도 ('가장 의심' / '의심' / '낮음'). '기타' 줄은 숫자만
    public string PctText => Index < 0 ? Ui.Pct(Probability)
        : Ui.Pct(Probability) + " · " + (IsFirst && IsWeak ? "약한 추정" : Ui.SuspicionShort(IsFirst, Probability));
}

/// <summary>점검 진행 한 줄. Kind = done / now / later</summary>
public sealed class ProgressRow
{
    public string Num { get; init; } = "";
    public string Text { get; init; } = "";
    public string State { get; init; } = "";
    public string Kind { get; init; } = "later";
    public string Sub { get; init; } = "";          // 점검 진행 탭: 대상 · 시간 · 확률 (2026-11-02)

    public Brush Fg => Kind == "now" ? Ui.StrongFg : (Kind == "done" ? Ui.DimFg : Ui.FaintFg);
    public Brush NumFg => Kind == "now" ? Ui.Accent : Ui.FaintFg;
    public Brush StateFg => Kind == "now" ? Ui.Accent : Fg;
    public FontWeight Weight => Kind == "now" ? FontWeights.SemiBold : FontWeights.Normal;
}

/// <summary>해결 방법 표 한 줄</summary>
public sealed class RemedyRow
{
    public int Index { get; init; }
    public string RemedyId { get; init; } = "";
    public string Label { get; init; } = "";
    public double Success { get; init; }
    public string State { get; init; } = "";
    public string RateText => Ui.Pct(Success);
}

/// <summary>"문제 순간에 실행 중이던 후보" 한 줄</summary>
public sealed class MomentRow
{
    public string Name { get; init; } = "";
    public bool Present { get; init; }
    public double Probability { get; init; }
    public bool IsFirst { get; init; }

    public Brush Bg => IsFirst ? Ui.Hex("#F1F5F3") : Ui.Hex("#FFFFFF");
    public FontWeight Weight => IsFirst ? FontWeights.SemiBold : FontWeights.Normal;
    public string State => (Present ? "실행 중이었음" : "기록에 없음") + " · " + Ui.Pct(Probability);
    public Brush StateFg => Present ? Ui.Accent : Ui.FaintFg;
}

/// <summary>조치 카드의 진행 기록 한 줄 (2026-11-02 추가)</summary>
public sealed class ExecEventRow
{
    public string Text { get; init; } = "";
    public string Kind { get; init; } = "info";

    public Brush Fg => Kind switch
    {
        "apply" => Ui.Accent,
        "rollback" => Ui.Hex("#B9741F"),
        "error" => Ui.Red,
        "done" => Ui.StrongFg,
        _ => Ui.DimFg,
    };
}

/// <summary>블랙박스 기록 탭의 ① ② ③ 흐름 카드 (2026-11-02 확정안 2-4-C)</summary>
public sealed class FlowRow
{
    public string Head { get; init; } = "";    // "① 21:26"
    public string Title { get; init; } = "";   // "게임 시작"
    public string Body { get; init; } = "";    // "othergame.exe"
    public bool Crash { get; init; }

    public Brush Bg => Crash ? Ui.Hex("#FDE7E9") : Ui.Hex("#F6F9F7");
    public Brush HeadFg => Crash ? Ui.Red : Ui.Accent;
    public Brush TitleFg => Crash ? Ui.Red : Ui.StrongFg;
    public Brush BodyFg => Crash ? Ui.Hex("#8E2A20") : Ui.DimFg;
}
